// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable ASPIREPIPELINES003

using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Publishing;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.Serialization;

using CommunityToolkit.Aspire.Testing;

namespace CommunityToolkit.Aspire.Hosting.Traefik.Tests;

/// <summary>
/// Covers <see cref="TraefikRouteOptions.BackendTls"/>, which becomes a Traefik serversTransport.
/// </summary>
public class TraefikBackendTlsTests(ITestOutputHelper testOutputHelper)
{
    private static readonly string CertificateAuthority = CreateCertificateAuthorityPem();

    [Fact]
    public async Task RunModeDefinesTheTransportInTheRoutesFile()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");

        var api = builder.AddContainer("api", "image")
            .WithHttpsEndpoint(targetPort: 8443)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.dev.localhost");
                route.BackendTls = new TraefikBackendTlsOptions
                {
                    ServerName = "localhost",
                    RootCertificateAuthorities = [CertificateAuthority],
                };
            });

        using var app = builder.Build();

        EndpointAllocation.Allocate(api.Resource, "https", hostPort: 50001, containerHost: "api", containerPort: 8443);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        Assert.Contains("        - url: https://api:8443\n        serversTransport: api\n", yaml);
        Assert.Contains("  serversTransports:\n    api:\n      serverName: localhost\n      rootCAs:\n      - |-\n        -----BEGIN CERTIFICATE-----\n", yaml);

        // The certificate keeps its line breaks when the file is read back.
        var document = new DeserializerBuilder().Build().Deserialize<Dictionary<object, object>>(yaml);
        var transports = (Dictionary<object, object>)((Dictionary<object, object>)document["http"])["serversTransports"];
        var rootCAs = (List<object>)((Dictionary<object, object>)transports["api"])["rootCAs"];
        Assert.Equal(CertificateAuthority, Assert.Single(rootCAs));
        Assert.DoesNotContain("insecureSkipVerify", yaml);
    }

    [Fact]
    public async Task RunModeCanSkipVerification()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");

        var api = builder.AddContainer("api", "image")
            .WithHttpsEndpoint(targetPort: 8443)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.dev.localhost");
                route.BackendTls = new TraefikBackendTlsOptions { InsecureSkipVerify = true };
            });

        using var app = builder.Build();

        EndpointAllocation.Allocate(api.Resource, "https", hostPort: 50001, containerHost: "api", containerPort: 8443);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        Assert.Contains("  serversTransports:\n    api:\n      insecureSkipVerify: true\n", yaml);
        Assert.Contains("        serversTransport: api\n", yaml);
    }

    [Fact]
    public void PublishDefinesTheTransportInTraefiksFileAndReferencesItFromTheLabels()
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        var traefik = builder.AddTraefik("traefik");

        builder.AddContainer("api", "myregistry/api")
            .WithHttpsEndpoint(targetPort: 8443)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.example.com");
                route.BackendTls = new TraefikBackendTlsOptions
                {
                    ServerName = "api.internal",
                    RootCertificateAuthorities = [CertificateAuthority],
                };
            });

        using var app = builder.Build();
        app.Run();

        var compose = File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml"));
        Assert.Contains("traefik.http.services.api.loadbalancer.server.scheme: \"https\"", compose);
        Assert.Contains("traefik.http.services.api.loadbalancer.serverstransport: \"api@file\"", compose);
        // The managed Traefik's own file, which Docker Compose mounts as a config.
        Assert.Contains("serversTransports:", compose);
        Assert.Contains("serverName: api.internal", compose);
        Assert.Contains("-----BEGIN CERTIFICATE-----", compose);
        Assert.Contains("target: \"/etc/traefik/dynamic/aspire.yml\"", compose);
    }

    [Fact]
    public void PublishToExternalTraefikThrows()
    {
        using var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish);
        builder.AddDockerComposeEnvironment("compose");

        var traefik = builder.AddTraefik("traefik")
            .PublishAsExternal("proxy");

        builder.AddContainer("api", "image")
            .WithHttpsEndpoint(targetPort: 8443)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.example.com");
                route.BackendTls = new TraefikBackendTlsOptions { InsecureSkipVerify = true };
            });

        using var app = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: true));
        Assert.Contains("external Traefik", exception.Message);
    }

    [Fact]
    public void HttpEndpointThrows()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");

        builder.AddContainer("api", "image")
            .WithHttpEndpoint(targetPort: 8080)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.dev.localhost");
                route.BackendTls = new TraefikBackendTlsOptions { InsecureSkipVerify = true };
            });

        using var app = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false));
        Assert.Equal("The Traefik route 'api' of resource 'api' sets BackendTls, but its endpoint 'http' isn't HTTPS.", exception.Message);
    }

    [Theory]
    [InlineData("certs/ca.pem")]
    [InlineData("C:\\certs\\ca.pem")]
    [InlineData("\\\\server\\certs\\ca.pem")]
    [InlineData("/certs/ca.pem\n/certs/other.pem")]
    public void CertificateAuthorityThatIsNeitherPemNorContainerPathThrows(string authority)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ApplyRoutesWithAuthorities(authority));
        Assert.Contains("of the Traefik route 'api' of resource 'api'", exception.Message);
        Assert.Contains("is neither a PEM certificate nor an absolute path inside the Traefik container", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void EmptyCertificateAuthorityThrows(string? authority)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ApplyRoutesWithAuthorities(authority!));
        Assert.EndsWith("is empty.", exception.Message);
    }

    public static TheoryData<string, string> InvalidPem => new()
    {
        { "-----BEGIN PRIVATE KEY-----\nMAA=\n-----END PRIVATE KEY-----", "it contains a 'PRIVATE KEY' block" },
        { CertificateAuthority + "\n-----BEGIN PRIVATE KEY-----\nMAA=\n-----END PRIVATE KEY-----", "it contains a 'PRIVATE KEY' block" },
        { "-----BEGIN CERTIFICATE-----\nnot base64!\n-----END CERTIFICATE-----", "its first block has no matching END line, or its base64 data is malformed" },
        { "-----BEGIN CERTIFICATE-----\nnot base64!\n-----END CERTIFICATE-----\n" + CertificateAuthority, "its first block has no matching END line, or its base64 data is malformed" },
        { CertificateAuthority.Replace("-----END CERTIFICATE-----", "", StringComparison.Ordinal), "its first block has no matching END line" },
        { CertificateAuthority + "\n-----BEGIN CERTIFICATE-----\nMIIB", "the block after certificate 1 has no matching END line" },
        { "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----", "certificate 1 can't be read" },
    };

    [Theory]
    [MemberData(nameof(InvalidPem))]
    public void InvalidPemCertificateAuthorityThrows(string authority, string problem)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ApplyRoutesWithAuthorities(authority));
        Assert.Contains("isn't valid PEM", exception.Message);
        Assert.Contains(problem, exception.Message);
    }

    [Fact]
    public void ContainerPathsAndBundlesOfSeveralCertificatesAreAccepted()
    {
        // A CA bundle, such as an intermediate and its root, holds several certificates in one PEM text.
        var bundle = CertificateAuthority + "\n" + CreateCertificateAuthorityPem();

        ApplyRoutesWithAuthorities("/certs/internal-ca.pem", "/etc/ssl/certs/ca bundle.pem", bundle);
    }

    [Fact]
    public void AddRootCertificateAuthorityWritesOnlyThePublicCertificate()
    {
        using var certificate = CreateCertificateAuthority();

        var options = new TraefikBackendTlsOptions().AddRootCertificateAuthority(certificate);

        var value = Assert.Single(options.RootCertificateAuthorities);
        Assert.Equal(certificate.ExportCertificatePem(), value);
        Assert.DoesNotContain("PRIVATE KEY", value);
    }

    [Fact]
    public void AddRootCertificateAuthorityAppendsToTheExistingItemsAndChains()
    {
        using var first = CreateCertificateAuthority();
        using var second = CreateCertificateAuthority();
        var options = new TraefikBackendTlsOptions { RootCertificateAuthorities = ["/certs/internal-ca.pem"] };

        var returned = options.AddRootCertificateAuthority(first).AddRootCertificateAuthority(second);

        Assert.Same(options, returned);
        Assert.Equal(["/certs/internal-ca.pem", first.ExportCertificatePem(), second.ExportCertificatePem()], options.RootCertificateAuthorities);
    }

    [Fact]
    public void AddRootCertificateAuthorityRejectsNull()
    {
        var options = new TraefikBackendTlsOptions();

        Assert.Throws<ArgumentNullException>(() => options.AddRootCertificateAuthority(null!));
        Assert.Empty(options.RootCertificateAuthorities);
    }

    [Fact]
    public void AddRootCertificateAuthorityPassesValidation()
    {
        using var certificate = CreateCertificateAuthority();

        var options = new TraefikBackendTlsOptions().AddRootCertificateAuthority(certificate);

        Assert.Same(ValidationResult.Success, TraefikCertificateAuthorities.Validate(Assert.Single(options.RootCertificateAuthorities)));
    }

    [Theory]
    [InlineData("/certs/internal-ca.pem")]
    [InlineData("/etc/ssl/certs/ca bundle.pem")]
    public void ValidateAcceptsAContainerPath(string path)
    {
        Assert.Same(ValidationResult.Success, TraefikCertificateAuthorities.Validate(path));
    }

    [Fact]
    public void ValidateAcceptsABundleOfSeveralCertificates()
    {
        Assert.Same(ValidationResult.Success, TraefikCertificateAuthorities.Validate(CertificateAuthority + "\n" + CreateCertificateAuthorityPem()));
    }

    [Theory]
    [InlineData(null, "is empty.")]
    [InlineData("", "is empty.")]
    [InlineData("certs/ca.pem", "'certs/ca.pem' is neither a PEM certificate nor an absolute path inside the Traefik container, such as '/certs/ca.pem'.")]
    [InlineData("-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----", "isn't valid PEM: certificate 1 can't be read")]
    public void ValidateReturnsTheProblemWithoutThrowing(string? value, string message)
    {
        var result = TraefikCertificateAuthorities.Validate(value);

        Assert.NotNull(result);
        Assert.StartsWith(message, result.ErrorMessage);
        Assert.Equal([nameof(TraefikBackendTlsOptions.RootCertificateAuthorities)], result.MemberNames);
    }

    [Fact]
    public async Task RunModeWritesPathsAndCertificatesAsTraefikReadsThem()
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");
        using var certificate = CreateCertificateAuthority();

        var api = builder.AddContainer("api", "image")
            .WithHttpsEndpoint(targetPort: 8443)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.dev.localhost");
                route.BackendTls = new TraefikBackendTlsOptions { RootCertificateAuthorities = ["/certs/internal-ca.pem"] }
                    .AddRootCertificateAuthority(certificate);
            });

        using var app = builder.Build();

        EndpointAllocation.Allocate(api.Resource, "https", hostPort: 50001, containerHost: "api", containerPort: 8443);

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);

        var executionContext = app.Services.GetRequiredService<DistributedApplicationExecutionContext>();
        var yaml = await TraefikDynamicConfiguration.GenerateAsync(traefik.Resource, executionContext, CancellationToken.None);

        var document = new DeserializerBuilder().Build().Deserialize<Dictionary<object, object>>(yaml);
        var transports = (Dictionary<object, object>)((Dictionary<object, object>)document["http"])["serversTransports"];
        var rootCAs = (List<object>)((Dictionary<object, object>)transports["api"])["rootCAs"];
        Assert.Equal(["/certs/internal-ca.pem", certificate.ExportCertificatePem()], rootCAs.Cast<string>());
    }

    [Fact]
    public void PublishWritesAContainerPathAsIs()
    {
        using var workspace = TemporaryWorkspace.Create(testOutputHelper);
        var builder = TestDistributedApplicationBuilder.Create(DistributedApplicationOperation.Publish, workspace.Path);
        builder.Services.AddSingleton<IResourceContainerImageManager, MockImageBuilder>();

        builder.AddDockerComposeEnvironment("compose")
            .WithDashboard(enabled: false);

        var traefik = builder.AddTraefik("traefik")
            .WithBindMount("/srv/certs", "/certs", isReadOnly: true);

        builder.AddContainer("api", "myregistry/api")
            .WithHttpsEndpoint(targetPort: 8443)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.example.com");
                route.BackendTls = new TraefikBackendTlsOptions { RootCertificateAuthorities = ["/certs/internal-ca.pem"] };
            });

        using var app = builder.Build();
        app.Run();

        var compose = File.ReadAllText(Path.Combine(workspace.Path, "docker-compose.yaml"));
        Assert.Contains("- /certs/internal-ca.pem", compose);
        Assert.Contains("traefik.http.services.api.loadbalancer.serverstransport: \"api@file\"", compose);
    }

    private void ApplyRoutesWithAuthorities(params string[] authorities)
    {
        using var builder = TestDistributedApplicationBuilder.Create(testOutputHelper);

        var traefik = builder.AddTraefik("traefik");

        builder.AddContainer("api", "image")
            .WithHttpsEndpoint(targetPort: 8443)
            .WithTraefikRoute(traefik, route =>
            {
                route.Host = ReferenceExpression.Create($"api.dev.localhost");
                route.BackendTls = new TraefikBackendTlsOptions { RootCertificateAuthorities = [.. authorities] };
            });

        using var app = builder.Build();

        TraefikRoutingSubscriber.ApplyRoutes(app.Services.GetRequiredService<DistributedApplicationModel>(), isPublishMode: false);
    }

    private static string CreateCertificateAuthorityPem()
    {
        using var certificate = CreateCertificateAuthority();
        return certificate.ExportCertificatePem();
    }

    private static X509Certificate2 CreateCertificateAuthority()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Test CA", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));

        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
}
