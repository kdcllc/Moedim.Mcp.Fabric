using System.Net;
using System.Text.Encodings.Web;
using DotNetEnv.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Tools;

namespace Moedim.Mcp.Fabric.Extensions;

/// <summary>
/// Composes the HTTP transport of the server.
/// </summary>
public static class HttpHostExtensions
{
    private const string McpPath = "/mcp";
    private const string HealthPath = "/health";
    private const string PolicyName = "FabricMcpUser";
    private const string LogCategory = "Moedim.Mcp.Fabric.HttpHost";

    /// <summary>
    /// Builds the HTTP host. With <c>Authentication:Enabled</c> the MCP endpoint requires a single-tenant Entra ID
    /// token and calls Fabric on behalf of the user; without it the server may only bind to loopback.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="port">The port to listen on.</param>
    /// <param name="disableHttpsRedirect">Whether HTTPS redirection is disabled.</param>
    /// <param name="configure">Optional hook that runs before the services are registered.</param>
    /// <returns>The configured application.</returns>
    public static WebApplication BuildFabricHttpApp(
        string[] args,
        int port,
        bool disableHttpsRedirect,
        Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Load environment variables from .env file
        builder.Configuration.AddDotNetEnv();
        builder.Logging.AddConsole();
        configure?.Invoke(builder);

        var authSection = builder.Configuration.GetSection(FabricAuthOptions.SectionName);
        var auth = authSection.Get<FabricAuthOptions>() ?? new FabricAuthOptions();
        var httpSection = builder.Configuration.GetSection(HttpServerOptions.SectionName);
        var http = httpSection.Get<HttpServerOptions>() ?? new HttpServerOptions();

        var httpOptions = builder.Services
            .AddOptions<HttpServerOptions>()
            .Bind(httpSection)
            .ValidateOnStart();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<HttpServerOptions>, HttpServerOptionsValidator>());

        // Kestrel:Endpoints listens in addition to the address below, so it must obey the same rule.
        var kestrelSection = builder.Configuration.GetSection("Kestrel:Endpoints");
        httpOptions.Validate(
            _ => auth.Enabled || kestrelSection.GetChildren().All(endpoint => IsLoopbackUrl(endpoint["Url"])),
            "Kestrel:Endpoints contains a non-loopback address; set Authentication:Enabled=true to expose the server");

        // Such an endpoint exposes the server even when Http:BindAddress is loopback.
        var exposedEndpoint = auth.Enabled
            && kestrelSection.GetChildren().Any(endpoint => !IsLoopbackUrl(endpoint["Url"]));
        httpOptions.Validate(
            options => !exposedEndpoint || options.AllowedHosts.Any(host => !string.IsNullOrWhiteSpace(host)),
            "Http:AllowedHosts is required when Kestrel:Endpoints contains a non-loopback address");

        var exposed = exposedEndpoint || !http.IsLoopbackBind();
        string[] publicHosts = exposed
            ? [.. http.AllowedHosts.Where(host => !string.IsNullOrWhiteSpace(host))]
            : [];

        ConfigureHostFiltering(builder.Services, exposed, publicHosts);

        builder.Services.AddFabricSemanticModel(builder.Configuration);
        builder.AddFabricTelemetry();
        builder.Services.AddHealthChecks();

        var mcp = builder.Services.AddMcpServer();
        if (auth.Enabled)
        {
            builder.Services.AddFabricOnBehalfOf(builder.Configuration);
            AddFabricAuthentication(builder.Services, auth, http);

            // No sessions, so one user's session can never be reused by another.
            mcp.WithHttpTransport(options => options.Stateless = true);
        }
        else
        {
            // AddFabricOnBehalfOf binds these when auth is enabled; the HTTP options validator needs them always.
            builder.Services.AddOptions<FabricAuthOptions>().Bind(authSection);
            mcp.WithHttpTransport();
        }

        mcp.WithTools<FabricSemanticModelTools>();

        builder.WebHost.ConfigureKestrel(options => Listen(options, http, port));

        var app = builder.Build();

        // Runs before the forwarded headers, so that the Host header the server received is checked and
        // X-Forwarded-Host cannot satisfy the allowlist. Health probes send the pod address as Host.
        app.UseWhen(
            context => !context.Request.Path.StartsWithSegments(HealthPath),
            branch => branch.UseHostFiltering());

        if (http.TrustForwardedHeaders)
        {
            var forwarded = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor
                    | ForwardedHeaders.XForwardedProto
                    | ForwardedHeaders.XForwardedHost,
                // Empty, for a loopback server, accepts any forwarded host.
                AllowedHosts = publicHosts
            };

            TrustProxies(forwarded, http);
            if (forwarded.KnownProxies.Count == 0 && forwarded.KnownIPNetworks.Count == 0)
            {
                app.Services.GetRequiredService<ILoggerFactory>()
                    .CreateLogger(LogCategory)
                    .LogWarning(
                        "Http:TrustForwardedHeaders is trusting forwarded headers from any source; "
                        + "set Http:KnownProxies or Http:KnownNetworks");
            }

            app.UseForwardedHeaders(forwarded);
        }

        var redirect = !disableHttpsRedirect && !app.Environment.IsDevelopment();
        if (redirect)
        {
            app.UseHttpsRedirection();
        }

        // Reject browser requests from unknown origins (DNS rebinding protection)
        app.UseLocalOriginGuard(http.AllowedOrigins);
        app.UseRouting();

        if (auth.Enabled)
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseWhen(
                context => context.Request.Path.StartsWithSegments(McpPath),
                branch => branch.UseMiddleware<OnBehalfOfGateMiddleware>());
        }

        var endpoint = app.MapMcp(McpPath);
        if (auth.Enabled)
        {
            endpoint.RequireAuthorization(PolicyName);
        }

        app.MapHealthChecks(HealthPath).AllowAnonymous();

        LogStartup(app, auth.Enabled, http.BindAddress, port, redirect);

        return app;
    }

    /// <summary>
    /// Gets the messages of a startup options validation failure.
    /// </summary>
    /// <param name="exception">The exception thrown at startup.</param>
    /// <returns>Every distinct failure message, or null when the exception is not only options validation failures.</returns>
    internal static IReadOnlyList<string>? GetStartupValidationErrors(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // Distinct: validating the HTTP options reads the authentication options, so their failures are reported twice.
        return exception switch
        {
            OptionsValidationException validation => validation.Failures.Distinct().ToArray(),
            AggregateException aggregate when aggregate.InnerExceptions.Count > 0
                && aggregate.InnerExceptions.All(inner => inner is OptionsValidationException)
                => aggregate.InnerExceptions.Cast<OptionsValidationException>().SelectMany(inner => inner.Failures).Distinct().ToArray(),
            _ => null
        };
    }

    // Invalid entries are skipped, not thrown on: options validation reports them when the host starts.
    private static void TrustProxies(ForwardedHeadersOptions forwarded, HttpServerOptions http)
    {
        // The defaults trust loopback; only the configured proxies are trusted, or any source when there are none.
        forwarded.KnownIPNetworks.Clear();
        forwarded.KnownProxies.Clear();

        foreach (var value in http.KnownProxies)
        {
            if (HttpServerOptions.TryParseIpAddress(value, out var proxy))
            {
                forwarded.KnownProxies.Add(proxy!);
            }
        }

        foreach (var value in http.KnownNetworks)
        {
            if (HttpServerOptions.TryParseNetwork(value, out var network))
            {
                forwarded.KnownIPNetworks.Add(network);
            }
        }
    }

    private static void ConfigureHostFiltering(IServiceCollection services, bool exposed, string[] publicHosts)
    {
        // The web host adds its own filter for every path, which would apply the list to the health checks too.
        // The type is internal to ASP.NET Core, hence the match by name.
        foreach (var filter in services
            .Where(descriptor => descriptor.ServiceType == typeof(IStartupFilter)
                && descriptor.ImplementationType?.Name == "HostFilteringStartupFilter")
            .ToList())
        {
            services.Remove(filter);
        }

        services.PostConfigure<HostFilteringOptions>(options =>
        {
            options.AllowedHosts = exposed
                ? publicHosts
                : ["localhost", "127.0.0.1", "[::1]"];
            options.AllowEmptyHosts = false;
            options.IncludeFailureMessage = false;
        });
    }

    private static void AddFabricAuthentication(IServiceCollection services, FabricAuthOptions auth, HttpServerOptions http)
    {
        services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.Authority = auth.GetAuthority();
                options.MapInboundClaims = false;

                // Replaced as a whole, so that no configuration-bound issuer or audience is accepted as well.
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateAudience = true,
                    ValidAudiences = [auth.GetAudience(), auth.ClientId],
                    ValidateIssuer = true,
                    ValidIssuers = auth.GetValidIssuers(),
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidateIssuerSigningKey = true
                };
                options.Events = new JwtBearerEvents
                {
                    OnAuthenticationFailed = context =>
                    {
                        // Only the exception type: messages may quote parts of the token.
                        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                            .CreateLogger(LogCategory)
                            .LogWarning("Bearer token rejected: {Reason}", context.Exception.GetType().Name);
                        return Task.CompletedTask;
                    }
                };
            })
            .AddScheme<McpAuthenticationOptions, PublicUrlMcpAuthenticationHandler>(
                McpAuthenticationDefaults.AuthenticationScheme,
                "MCP Authentication",
                options =>
                {
                    var metadata = new ProtectedResourceMetadata
                    {
                        AuthorizationServers = [auth.GetAuthority()],
                        ScopesSupported = [$"{auth.GetAudience()}/{auth.Scope}"]
                    };
                    if (!string.IsNullOrEmpty(http.PublicBaseUrl))
                    {
                        metadata.Resource = http.PublicBaseUrl.TrimEnd('/') + McpPath;
                    }

                    options.ResourceMetadata = metadata;
                });

        services.AddAuthorizationBuilder().AddPolicy(PolicyName, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => HasScope(context, auth.Scope)));
    }

    private static bool HasScope(AuthorizationHandlerContext context, string scope)
        => context.User.FindAll("scp")
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal);

    private static void Listen(KestrelServerOptions options, HttpServerOptions http, int port)
    {
        if (!http.IsLoopbackBind())
        {
            if (http.BindAddress is "0.0.0.0" or "*"
                || string.Equals(http.BindAddress, "any", StringComparison.OrdinalIgnoreCase))
            {
                options.ListenAnyIP(port);
                return;
            }

            if (IPAddress.TryParse(http.BindAddress, out var address))
            {
                options.Listen(address, port);
                return;
            }
        }

        // Also the fallback for an unknown address, which validation rejects before the server starts.
        options.ListenLocalhost(port);
    }

    private static bool IsLoopbackUrl(string? url)
    {
        if (url is null)
        {
            return false;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Host is "localhost" or "127.0.0.1" or "[::1]";
    }

    private static void LogStartup(WebApplication app, bool authEnabled, string bindAddress, int port, bool redirect)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);

        app.Lifetime.ApplicationStarted.Register(() =>
        {
            logger.LogInformation("Fabric Semantic Model MCP Server initialized [HTTP Mode]");
            logger.LogInformation("Endpoint: {Path} on port {Port}, bind address {BindAddress}", McpPath, port, bindAddress);
            logger.LogInformation(
                "Authentication: {Authentication}; HTTPS redirection: {Redirection}",
                authEnabled ? "Enabled" : "Disabled",
                redirect ? "Enabled" : "Disabled");
            logger.LogInformation("Available tools: {Tools}", string.Join(", ", ToolCatalog.GetToolNames()));
        });
    }

    // The SDK builds its challenge from the request and ignores Http:PublicBaseUrl. Setting
    // McpAuthenticationOptions.ResourceMetadataUri instead would serve the document only to requests whose host
    // and scheme match, which fails behind a TLS-terminating proxy, so only the challenge is replaced.
    private sealed class PublicUrlMcpAuthenticationHandler(
        IOptionsMonitor<McpAuthenticationOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IOptions<HttpServerOptions> httpOptions)
        : McpAuthenticationHandler(options, logger, encoder)
    {
        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            var url = OnBehalfOfGateMiddleware.GetResourceMetadataUrl(Request, httpOptions.Value);
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            Response.Headers.Append("WWW-Authenticate", $"Bearer resource_metadata=\"{url}\"");
            return Task.CompletedTask;
        }
    }
}
