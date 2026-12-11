// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Cryptography.X509Certificates;

namespace CommunityToolkit.Aspire.Hosting.Traefik;

/// <summary>
/// Options for sticky sessions, which send the requests of a client to the same replica of a routed resource.
/// </summary>
/// <remarks>
/// Traefik sets a cookie on the first response, naming the server that answered, and sends later requests with that
/// cookie to the same server for as long as it is healthy.
/// See <see href="https://doc.traefik.io/traefik/reference/routing-configuration/http/load-balancing/service/#sticky-sessions"/>.
/// </remarks>
[AspireDto]
public sealed class TraefikStickySessionOptions
{
    /// <summary>
    /// Gets or sets the name of the cookie. When <see langword="null"/>, Traefik derives a name from the service.
    /// </summary>
    public string? CookieName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the cookie is only sent over HTTPS.
    /// </summary>
    public bool Secure { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the cookie is hidden from scripts in the browser. Defaults to
    /// <see langword="true"/>, because the cookie only matters to Traefik.
    /// </summary>
    public bool HttpOnly { get; set; } = true;

    /// <summary>
    /// Gets or sets the <c>SameSite</c> attribute of the cookie. When <see langword="null"/>, the cookie has none.
    /// </summary>
    public TraefikSameSiteMode? SameSite { get; set; }

    /// <summary>
    /// Gets or sets how long the cookie lasts, in seconds. When <see langword="null"/>, it lasts until the browser is
    /// closed.
    /// </summary>
    public int? MaxAgeSeconds { get; set; }
}

/// <summary>
/// The <c>SameSite</c> attribute of a cookie set by Traefik.
/// </summary>
public enum TraefikSameSiteMode
{
    /// <summary>
    /// The cookie is sent with cross-site requests too. Browsers require <see cref="TraefikStickySessionOptions.Secure"/>
    /// with it.
    /// </summary>
    None,

    /// <summary>
    /// The cookie is sent with top-level cross-site navigations, but not with other cross-site requests.
    /// </summary>
    Lax,

    /// <summary>
    /// The cookie is only sent with same-site requests.
    /// </summary>
    Strict,
}

/// <summary>
/// Options for the active health check Traefik runs against the servers of a route. Traefik stops sending requests to
/// a server whose check fails, and starts again once it passes.
/// </summary>
/// <remarks>
/// The check uses the scheme and port of the routed endpoint.
/// See <see href="https://doc.traefik.io/traefik/reference/routing-configuration/http/load-balancing/service/#health-check"/>.
/// </remarks>
[AspireDto]
public sealed class TraefikHealthCheckOptions
{
    /// <summary>
    /// Gets or sets the path of the health check, for example <c>/health</c>.
    /// </summary>
    public string Path { get; set; } = "/";

    /// <summary>
    /// Gets or sets the number of seconds between checks. When <see langword="null"/>, Traefik's default (30 seconds).
    /// </summary>
    public int? IntervalSeconds { get; set; }

    /// <summary>
    /// Gets or sets the number of seconds after which a check fails. When <see langword="null"/>, Traefik's default
    /// (5 seconds).
    /// </summary>
    public int? TimeoutSeconds { get; set; }

    /// <summary>
    /// Gets or sets the status code a healthy server answers with. When <see langword="null"/>, any 2xx or 3xx code.
    /// </summary>
    public int? Status { get; set; }

    /// <summary>
    /// Gets or sets the HTTP method of the check. When <see langword="null"/>, <c>GET</c>.
    /// </summary>
    public string? Method { get; set; }

    /// <summary>
    /// Gets or sets the value of the <c>Host</c> header of the check, for a server that only answers on its public name.
    /// </summary>
    public string? Hostname { get; set; }
}

/// <summary>
/// Options for the TLS connection from Traefik to an HTTPS backend: the server name it verifies and the certificate
/// authorities it trusts.
/// </summary>
/// <remarks>
/// <para>
/// By default Traefik verifies an HTTPS backend's certificate against the public certificate authorities of its image
/// and the host name of the backend address, such as <c>api</c> on the Docker Compose network or
/// <c>host.docker.internal</c> in run mode. A backend with a self-signed, internal, or development certificate fails that
/// check, and the route answers <c>500</c>. Trust its certificate authority with <see cref="RootCertificateAuthorities"/>
/// and set <see cref="ServerName"/> to a name in its certificate, or, for development only, skip the verification.
/// </para>
/// <para>
/// The options become a Traefik <c>serversTransport</c> named after the route. Docker labels can't define one, so at
/// publish time it is defined in the managed Traefik's own file configuration and the labels reference it. A Traefik
/// used with <c>PublishAsExternal</c> can't receive it; configure the transport on the external Traefik instead.
/// See <see href="https://doc.traefik.io/traefik/reference/routing-configuration/http/load-balancing/serverstransport/"/>.
/// </para>
/// </remarks>
[AspireDto]
public sealed class TraefikBackendTlsOptions
{
    /// <summary>
    /// Gets or sets the server name Traefik sends (SNI) and verifies the backend's certificate against, for example
    /// <c>localhost</c> for the ASP.NET Core developer certificate. When <see langword="null"/>, the host of the backend
    /// address.
    /// </summary>
    public string? ServerName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Traefik accepts any certificate from the backend, without checking its
    /// chain or name.
    /// </summary>
    /// <remarks>
    /// The connection is still encrypted, but anyone who can intercept it can impersonate the backend. Prefer
    /// <see cref="RootCertificateAuthorities"/>, and don't use it for traffic that leaves the host.
    /// </remarks>
    public bool InsecureSkipVerify { get; set; }

    /// <summary>
    /// Gets or sets the certificate authorities Traefik trusts for the backend's certificate. They replace the public
    /// authorities for this backend.
    /// </summary>
    /// <remarks>
    /// <para>
    /// As in Traefik's <c>rootCAs</c>, each item is either PEM content, one or more certificates
    /// (<c>-----BEGIN CERTIFICATE-----</c>), or the absolute path of a PEM file. <see cref="AddRootCertificateAuthority"/>
    /// adds an <see cref="X509Certificate2"/> as PEM. The items are checked when the application starts, because Traefik
    /// would only report a problem when the route is used.
    /// </para>
    /// <para>
    /// A path is read by Traefik, so it is a path <strong>inside the Traefik container</strong>, such as
    /// <c>/certs/internal-ca.pem</c>, not on the machine that runs the AppHost or on the deployment host. Mount the
    /// file there yourself, for example with <c>traefik.WithBindMount("./certs", "/certs", isReadOnly: true)</c>; at
    /// publish time the bind mount's source is a path on the deployment host. Aspire can't check that the file exists:
    /// a missing or unreadable file only shows up in Traefik's log, and the route answers <c>500</c>. PEM content has no
    /// such risk, because it is written into Traefik's configuration.
    /// </para>
    /// </remarks>
    public IList<string> RootCertificateAuthorities { get; set; } = [];

    /// <summary>
    /// Adds a certificate authority that Traefik trusts for the backend's certificate, written as PEM to
    /// <see cref="RootCertificateAuthorities"/>.
    /// </summary>
    /// <param name="certificate">The certificate authority. Only its public certificate is used, never its private key.</param>
    /// <returns>These options, for chaining.</returns>
    public TraefikBackendTlsOptions AddRootCertificateAuthority(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        RootCertificateAuthorities.Add(certificate.ExportCertificatePem());
        return this;
    }
}
