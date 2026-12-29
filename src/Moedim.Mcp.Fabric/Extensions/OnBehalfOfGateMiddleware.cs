using System.Text;
using Azure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Services.Http;

namespace Moedim.Mcp.Fabric.Extensions;

/// <summary>
/// Lets an MCP request through only when the user's token can be exchanged for a Power BI token.
/// A failed exchange is a 401, or a 503 when the identity provider is unreachable;
/// there is no fallback to a server credential.
/// </summary>
internal sealed class OnBehalfOfGateMiddleware
{
    private const string PowerBiScope = "https://analysis.windows.net/powerbi/api/.default";
    private const string MetadataPath = "/.well-known/oauth-protected-resource/mcp";

    private readonly RequestDelegate _next;
    private readonly ILogger<OnBehalfOfGateMiddleware> _logger;
    private readonly IOptions<HttpServerOptions> _httpOptions;

    public OnBehalfOfGateMiddleware(
        RequestDelegate next,
        ILogger<OnBehalfOfGateMiddleware> logger,
        IOptions<HttpServerOptions> httpOptions)
    {
        _next = next;
        _logger = logger;
        _httpOptions = httpOptions;
    }

    public async Task InvokeAsync(HttpContext context, IOnBehalfOfClient client, IUserAssertionAccessor accessor)
    {
        var assertion = accessor.GetUserAssertion();
        if (string.IsNullOrEmpty(assertion))
        {
            await RejectAsync(context, null).ConfigureAwait(false);
            return;
        }

        try
        {
            await client
                .AcquireTokenOnBehalfOfAsync(assertion, [PowerBiScope], false, context.RequestAborted)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("On-Behalf-Of exchange unavailable: {Reason}", ex.GetType().Name);
            await UnavailableAsync(context).ConfigureAwait(false);
            return;
        }
        catch (MsalException ex) when (IsUnavailable(ex))
        {
            _logger.LogWarning("On-Behalf-Of exchange unavailable: {Reason} ({ErrorCode})", ex.GetType().Name, ex.ErrorCode);
            await UnavailableAsync(context).ConfigureAwait(false);
            return;
        }
        catch (MsalException ex)
        {
            // Neither the message nor the exception is logged: they could contain the token.
            _logger.LogWarning("On-Behalf-Of exchange failed: {Reason} ({ErrorCode})", ex.GetType().Name, ex.ErrorCode);
            await RejectAsync(context, (ex as MsalUiRequiredException)?.Claims).ConfigureAwait(false);
            return;
        }
        catch (AuthenticationFailedException ex)
        {
            _logger.LogWarning("On-Behalf-Of exchange failed: {Reason}", ex.GetType().Name);
            await RejectAsync(context, null).ConfigureAwait(false);
            return;
        }

        await _next(context).ConfigureAwait(false);
    }

    private static bool IsUnavailable(MsalException exception)
        => exception is MsalServiceException { StatusCode: >= 500 }
            || exception.ErrorCode == MsalError.RequestTimeout;

    private static async Task UnavailableAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "5";
        context.Response.ContentType = "text/plain";
        await context.Response.WriteAsync("Service Unavailable", context.RequestAborted).ConfigureAwait(false);
    }

    // Every 401 challenge takes the URL from here, so that clients are always sent to one metadata document.
    internal static string GetResourceMetadataUrl(HttpRequest request, HttpServerOptions options)
    {
        var baseUrl = string.IsNullOrEmpty(options.PublicBaseUrl)
            ? $"{request.Scheme}://{request.Host.ToUriComponent()}{request.PathBase.ToUriComponent()}"
            : new Uri(options.PublicBaseUrl).AbsoluteUri.TrimEnd('/');

        return baseUrl + MetadataPath;
    }

    private async Task RejectAsync(HttpContext context, string? claims)
    {
        var challenge = "Bearer error=\"invalid_token\", error_description=\"On-Behalf-Of exchange failed\", "
            + $"resource_metadata=\"{GetResourceMetadataUrl(context.Request, _httpOptions.Value)}\"";
        if (!string.IsNullOrEmpty(claims))
        {
            challenge += $", claims=\"{Convert.ToBase64String(Encoding.UTF8.GetBytes(claims))}\"";
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = challenge;
        context.Response.ContentType = "text/plain";
        await context.Response.WriteAsync("Unauthorized", context.RequestAborted).ConfigureAwait(false);
    }
}
