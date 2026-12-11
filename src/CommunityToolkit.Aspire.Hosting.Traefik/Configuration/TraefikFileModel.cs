// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using YamlDotNet.Serialization;

namespace CommunityToolkit.Aspire.Hosting.Traefik;

/// <summary>
/// The shape of Traefik's file-provider (dynamic) configuration that <see cref="TraefikDynamicConfiguration"/> writes.
/// </summary>
/// <remarks>
/// <para>
/// Only the sections Aspire generates are modeled, keyed as in the file provider. Properties left <see langword="null"/>
/// are omitted (see <see cref="TraefikDynamicConfiguration"/>), so Traefik's defaults apply, and properties are written in
/// declaration order. Middleware options stay untyped: each middleware type has its own options, which
/// <see cref="TraefikOptionMap"/> holds.
/// </para>
/// <para>
/// See <see href="https://doc.traefik.io/traefik/reference/routing-configuration/http/routing/router/"/>,
/// <see href="https://doc.traefik.io/traefik/reference/routing-configuration/http/load-balancing/service/"/> and
/// <see href="https://doc.traefik.io/traefik/reference/routing-configuration/tcp/routing/router/"/>.
/// </para>
/// </remarks>
internal static class TraefikFileModel
{
    /// <summary>
    /// The root of a file-provider configuration file.
    /// </summary>
    public sealed class Document
    {
        /// <summary>
        /// The HTTP routers, services and middlewares.
        /// </summary>
        [YamlMember(Alias = "http")]
        public HttpConfiguration? Http { get; set; }

        /// <summary>
        /// The TCP routers and services.
        /// </summary>
        [YamlMember(Alias = "tcp")]
        public TransportConfiguration? Tcp { get; set; }

        /// <summary>
        /// The UDP routers and services.
        /// </summary>
        [YamlMember(Alias = "udp")]
        public TransportConfiguration? Udp { get; set; }
    }

    /// <summary>
    /// The <c>http</c> section of the configuration.
    /// </summary>
    public sealed class HttpConfiguration
    {
        /// <summary>
        /// The HTTP routers by name.
        /// </summary>
        [YamlMember(Alias = "routers", DefaultValuesHandling = DefaultValuesHandling.OmitEmptyCollections)]
        public Dictionary<string, HttpRouter> Routers { get; } = [];

        /// <summary>
        /// The HTTP services by name.
        /// </summary>
        [YamlMember(Alias = "services", DefaultValuesHandling = DefaultValuesHandling.OmitEmptyCollections)]
        public Dictionary<string, HttpService> Services { get; } = [];

        /// <summary>
        /// The middlewares by name, each with a single entry from its type, such as <c>basicAuth</c>, to its options.
        /// </summary>
        [YamlMember(Alias = "middlewares", DefaultValuesHandling = DefaultValuesHandling.OmitEmptyCollections)]
        public Dictionary<string, Dictionary<string, Dictionary<string, object>>> Middlewares { get; } = [];

        /// <summary>
        /// The transports to HTTPS backends by name, which set how Traefik verifies their certificates.
        /// </summary>
        [YamlMember(Alias = "serversTransports", DefaultValuesHandling = DefaultValuesHandling.OmitEmptyCollections)]
        public Dictionary<string, ServersTransport> ServersTransports { get; } = [];

        /// <summary>
        /// Gets a value indicating whether the section has no routers, services, middlewares or transports, so it can be
        /// left out.
        /// </summary>
        [YamlIgnore]
        public bool IsEmpty => Routers.Count == 0 && Services.Count == 0 && Middlewares.Count == 0 && ServersTransports.Count == 0;
    }

    /// <summary>
    /// An HTTP router, which matches requests and sends them to a service.
    /// </summary>
    public sealed class HttpRouter
    {
        /// <summary>
        /// The rule that requests must match, such as <c>Host(`app.example.com`)</c>.
        /// </summary>
        [YamlMember(Alias = "rule")]
        public required string Rule { get; set; }

        /// <summary>
        /// The entry points the router listens on.
        /// </summary>
        [YamlMember(Alias = "entryPoints")]
        public required string[] EntryPoints { get; set; }

        /// <summary>
        /// The name of the service that receives the matched requests.
        /// </summary>
        [YamlMember(Alias = "service")]
        public required string Service { get; set; }

        /// <summary>
        /// The priority among routers whose rules match the same request; Traefik prefers longer rules when it isn't set.
        /// </summary>
        [YamlMember(Alias = "priority")]
        public int? Priority { get; set; }

        /// <summary>
        /// The middlewares of the router. Those defined in the same file need no <c>@file</c> provider suffix.
        /// </summary>
        [YamlMember(Alias = "middlewares")]
        public string[]? Middlewares { get; set; }

        /// <summary>
        /// The TLS settings of the router, or <see langword="null"/> for plain HTTP.
        /// </summary>
        [YamlMember(Alias = "tls")]
        public RouterTls? Tls { get; set; }
    }

    /// <summary>
    /// The <c>tls</c> section of a router. Empty, it enables TLS with the default certificate.
    /// </summary>
    public sealed class RouterTls
    {
        /// <summary>
        /// The certificate resolver that obtains the router's certificate, or <see langword="null"/> to use the default certificate.
        /// </summary>
        [YamlMember(Alias = "certResolver")]
        public string? CertResolver { get; set; }

        /// <summary>
        /// Whether a TCP router passes the TLS connection to the backend as is.
        /// </summary>
        [YamlMember(Alias = "passthrough")]
        public bool? Passthrough { get; set; }
    }

    /// <summary>
    /// An HTTP service, which forwards requests to backends.
    /// </summary>
    public sealed class HttpService
    {
        /// <summary>
        /// The load balancer that distributes requests between the backends.
        /// </summary>
        [YamlMember(Alias = "loadBalancer")]
        public required HttpLoadBalancer LoadBalancer { get; set; }
    }

    /// <summary>
    /// The load balancer of an HTTP service.
    /// </summary>
    public sealed class HttpLoadBalancer
    {
        /// <summary>
        /// The backends. Docker labels pin the server port and scheme instead (see <see cref="TraefikDockerLabels"/>), so
        /// they leave it <see langword="null"/>.
        /// </summary>
        [YamlMember(Alias = "servers")]
        public HttpServer[]? Servers { get; set; }

        /// <summary>
        /// Whether the request's <c>Host</c> header is forwarded to the backend; Traefik's default is <see langword="true"/>.
        /// </summary>
        [YamlMember(Alias = "passHostHeader")]
        public bool? PassHostHeader { get; set; }

        /// <summary>
        /// The sticky-session settings, or <see langword="null"/> to balance every request.
        /// </summary>
        [YamlMember(Alias = "sticky")]
        public Sticky? Sticky { get; set; }

        /// <summary>
        /// The active health check, or <see langword="null"/> to send requests without checking the backends.
        /// </summary>
        [YamlMember(Alias = "healthCheck")]
        public HealthCheck? HealthCheck { get; set; }

        /// <summary>
        /// The name of the transport to the backends, or <see langword="null"/> for Traefik's default one.
        /// </summary>
        [YamlMember(Alias = "serversTransport")]
        public string? ServersTransport { get; set; }
    }

    /// <summary>
    /// A transport to HTTPS backends.
    /// </summary>
    public sealed class ServersTransport
    {
        /// <summary>
        /// The server name sent (SNI) and verified, or <see langword="null"/> for the host of the backend address.
        /// </summary>
        [YamlMember(Alias = "serverName")]
        public string? ServerName { get; set; }

        /// <summary>
        /// Whether the backend's certificate is accepted without verification.
        /// </summary>
        [YamlMember(Alias = "insecureSkipVerify")]
        public bool? InsecureSkipVerify { get; set; }

        /// <summary>
        /// The trusted certificate authorities. Traefik reads each item as PEM content or as the path of a PEM file in its
        /// container.
        /// </summary>
        [YamlMember(Alias = "rootCAs")]
        public string[]? RootCAs { get; set; }
    }

    /// <summary>
    /// A backend of an HTTP service.
    /// </summary>
    public sealed class HttpServer
    {
        /// <summary>
        /// The URL of the backend. Its scheme picks the protocol, such as <c>h2c://</c> for HTTP/2 without TLS.
        /// </summary>
        [YamlMember(Alias = "url")]
        public required string Url { get; set; }
    }

    /// <summary>
    /// The sticky-session settings of an HTTP load balancer.
    /// </summary>
    public sealed class Sticky
    {
        /// <summary>
        /// The cookie that pins a client to a backend.
        /// </summary>
        [YamlMember(Alias = "cookie")]
        public required StickyCookie Cookie { get; set; }
    }

    /// <summary>
    /// The cookie of a sticky session.
    /// </summary>
    public sealed class StickyCookie
    {
        /// <summary>
        /// The cookie name, or <see langword="null"/> for a name Traefik derives from the service.
        /// </summary>
        [YamlMember(Alias = "name")]
        public string? Name { get; set; }

        /// <summary>
        /// Whether the cookie is only sent over HTTPS.
        /// </summary>
        [YamlMember(Alias = "secure")]
        public bool Secure { get; set; }

        /// <summary>
        /// Whether the cookie is hidden from scripts in the browser.
        /// </summary>
        [YamlMember(Alias = "httpOnly")]
        public bool HttpOnly { get; set; }

        /// <summary>
        /// <c>none</c>, <c>lax</c> or <c>strict</c>.
        /// </summary>
        [YamlMember(Alias = "sameSite")]
        public string? SameSite { get; set; }

        /// <summary>
        /// The lifetime of the cookie in seconds, or <see langword="null"/> for a session cookie.
        /// </summary>
        [YamlMember(Alias = "maxAge")]
        public int? MaxAge { get; set; }
    }

    /// <summary>
    /// The active health check of an HTTP load balancer. Traefik stops routing to a backend while it fails.
    /// </summary>
    public sealed class HealthCheck
    {
        /// <summary>
        /// The path requested on each backend.
        /// </summary>
        [YamlMember(Alias = "path")]
        public required string Path { get; set; }

        /// <summary>
        /// A Go duration, such as <c>10s</c>.
        /// </summary>
        [YamlMember(Alias = "interval")]
        public string? Interval { get; set; }

        /// <summary>
        /// A Go duration, such as <c>2s</c>.
        /// </summary>
        [YamlMember(Alias = "timeout")]
        public string? Timeout { get; set; }

        /// <summary>
        /// The status code that counts as healthy, or <see langword="null"/> for any <c>2xx</c> or <c>3xx</c> response.
        /// </summary>
        [YamlMember(Alias = "status")]
        public int? Status { get; set; }

        /// <summary>
        /// The HTTP method of the check, or <see langword="null"/> for <c>GET</c>.
        /// </summary>
        [YamlMember(Alias = "method")]
        public string? Method { get; set; }

        /// <summary>
        /// The <c>Host</c> header of the check, or <see langword="null"/> for the backend's address.
        /// </summary>
        [YamlMember(Alias = "hostname")]
        public string? Hostname { get; set; }
    }

    /// <summary>
    /// The <c>tcp</c> or <c>udp</c> section, which has the shape of <c>http</c> without middlewares.
    /// </summary>
    public sealed class TransportConfiguration
    {
        /// <summary>
        /// The routers by name.
        /// </summary>
        [YamlMember(Alias = "routers")]
        public Dictionary<string, TransportRouter> Routers { get; } = [];

        /// <summary>
        /// The services by name.
        /// </summary>
        [YamlMember(Alias = "services")]
        public Dictionary<string, TransportService> Services { get; } = [];
    }

    /// <summary>
    /// A TCP or UDP router. UDP routers have no rule, priority or TLS: a UDP entry point forwards everything to one
    /// service.
    /// </summary>
    public sealed class TransportRouter
    {
        /// <summary>
        /// The entry points the router listens on.
        /// </summary>
        [YamlMember(Alias = "entryPoints")]
        public required string[] EntryPoints { get; set; }

        /// <summary>
        /// The name of the service that receives the connections.
        /// </summary>
        [YamlMember(Alias = "service")]
        public required string Service { get; set; }

        /// <summary>
        /// The TCP rule, such as <c>HostSNI(`db.example.com`)</c>; always <see langword="null"/> for UDP.
        /// </summary>
        [YamlMember(Alias = "rule")]
        public string? Rule { get; set; }

        /// <summary>
        /// The priority among TCP routers whose rules match the same connection.
        /// </summary>
        [YamlMember(Alias = "priority")]
        public int? Priority { get; set; }

        /// <summary>
        /// The TLS settings of a TCP router, or <see langword="null"/> for plain TCP.
        /// </summary>
        [YamlMember(Alias = "tls")]
        public RouterTls? Tls { get; set; }
    }

    /// <summary>
    /// A TCP or UDP service, which forwards connections to backends.
    /// </summary>
    public sealed class TransportService
    {
        /// <summary>
        /// The load balancer that distributes connections between the backends.
        /// </summary>
        [YamlMember(Alias = "loadBalancer")]
        public required TransportLoadBalancer LoadBalancer { get; set; }
    }

    /// <summary>
    /// The load balancer of a TCP or UDP service.
    /// </summary>
    public sealed class TransportLoadBalancer
    {
        /// <summary>
        /// The backends.
        /// </summary>
        [YamlMember(Alias = "servers")]
        public required TransportServer[] Servers { get; set; }
    }

    /// <summary>
    /// A backend of a TCP or UDP service.
    /// </summary>
    public sealed class TransportServer
    {
        /// <summary>
        /// The <c>host:port</c> of the backend. TCP and UDP servers are addresses, not URLs.
        /// </summary>
        [YamlMember(Alias = "address")]
        public required string Address { get; set; }
    }
}
