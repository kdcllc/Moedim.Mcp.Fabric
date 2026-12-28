using System.Net;
using DotNetEnv.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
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

        builder.Services.AddOptions<FabricAuthOptions>().Bind(authSection);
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
            mcp.WithHttpTransport();
        }

        mcp.WithTools<FabricSemanticModelTools>();

        builder.WebHost.ConfigureKestrel(options => Listen(options, http, port));

        var app = builder.Build();

        if (http.TrustForwardedHeaders)
        {
            var forwarded = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor
                    | ForwardedHeaders.XForwardedProto
                    | ForwardedHeaders.XForwardedHost
            };

            // The operator opted in, and the proxy address is not known in advance.
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            app.UseForwardedHeaders(forwarded);
        }

        var redirect = !disableHttpsRedirect && !app.Environment.IsDevelopment();
        if (redirect)
        {
            app.UseHttpsRedirection();
        }

        // Reject browser requests from non-local origins (DNS rebinding protection)
        app.UseLocalOriginGuard();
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
    /// <returns>Every failure message, or null when the exception is not only options validation failures.</returns>
    internal static IReadOnlyList<string>? GetStartupValidationErrors(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            OptionsValidationException validation => validation.Failures.ToArray(),
            AggregateException aggregate when aggregate.InnerExceptions.Count > 0
                && aggregate.InnerExceptions.All(inner => inner is OptionsValidationException)
                => aggregate.InnerExceptions.Cast<OptionsValidationException>().SelectMany(inner => inner.Failures).ToArray(),
            _ => null
        };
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
                    ValidIssuers =
                    [
                        $"https://login.microsoftonline.com/{auth.TenantId}/v2.0",
                        $"https://sts.windows.net/{auth.TenantId}/"
                    ],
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
            .AddMcp(options =>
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
}
