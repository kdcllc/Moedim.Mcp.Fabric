using System.ComponentModel.DataAnnotations;
using System.Net;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Services;
using Moedim.Mcp.Fabric.Services.Http;
using Moedim.Mcp.Fabric.Services.Query;

namespace Moedim.Mcp.Fabric.Extensions;

/// <summary>
/// Extension methods for registering Fabric services in the dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    private const string PowerBiScope = "https://analysis.windows.net/powerbi/api/.default";
    private const string FabricCoreScope = "https://api.fabric.microsoft.com/.default";
    private const int MaxRetryAttempts = 3;

    /// <summary>
    /// Adds Fabric Semantic Model services to the DI container with full configuration validation.
    /// </summary>
    /// <param name="services">The service collection</param>
    /// <param name="configuration">Application configuration</param>
    /// <returns>The service collection for chaining</returns>
    public static IServiceCollection AddFabricSemanticModel(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<FabricOptions>()
            .Bind(configuration.GetSection("Fabric"))
            .Validate(options => ValidateDataAnnotations(options), "Fabric options are invalid")
            .Validate(options => !string.IsNullOrWhiteSpace(options.WorkspaceId), "Fabric:WorkspaceId must be configured")
            .Validate(options => Uri.TryCreate(options.ApiBaseUrl, UriKind.Absolute, out _), "Fabric:ApiBaseUrl must be a valid absolute URI")
            .Validate(options => Uri.TryCreate(options.FabricApiBaseUrl, UriKind.Absolute, out _), "Fabric:FabricApiBaseUrl must be a valid absolute URI")
            .Validate(options => options.HttpTimeoutSeconds > 0, "Fabric:HttpTimeoutSeconds must be greater than zero")
            .ValidateOnStart();

        services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
        services.TryAddSingleton(sp => new CachingTokenCredential(sp.GetRequiredService<TokenCredential>()));

        // TryAdd, so that an earlier AddFabricOnBehalfOf keeps its per-user credential.
        services.TryAddKeyedSingleton<TokenCredential>(
            FabricHttpClientNames.OutboundCredentialKey,
            (sp, _) => sp.GetRequiredService<CachingTokenCredential>());

        services.AddFabricHttpClient(FabricHttpClientNames.PowerBi, options => options.ApiBaseUrl, PowerBiScope);
        services.AddFabricHttpClient(FabricHttpClientNames.FabricCore, options => options.FabricApiBaseUrl, FabricCoreScope);

        services.AddSingleton<ArrowDaxQueryExecutor>();
        services.AddSingleton<JsonDaxQueryExecutor>();
        services.AddSingleton<IDaxQueryExecutor>(sp =>
            sp.GetRequiredService<IOptions<FabricOptions>>().Value.QueryEndpoint == FabricQueryEndpoint.Json
                ? sp.GetRequiredService<JsonDaxQueryExecutor>()
                : sp.GetRequiredService<ArrowDaxQueryExecutor>());

        services.AddScoped<IFabricSemanticModelService, FabricSemanticModelService>();

        return services;
    }

    /// <summary>
    /// Switches the outbound Fabric and Power BI calls to the On-Behalf-Of flow, so they run as the user of the
    /// current HTTP request. May be called before or after <see cref="AddFabricSemanticModel"/>.
    /// </summary>
    /// <param name="services">The service collection</param>
    /// <param name="configuration">Application configuration; the Authentication section is bound</param>
    /// <returns>The service collection for chaining</returns>
    public static IServiceCollection AddFabricOnBehalfOf(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<FabricAuthOptions>()
            .Bind(configuration.GetSection(FabricAuthOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FabricAuthOptions>, FabricAuthOptionsValidator>());

        services.AddHttpContextAccessor();
        services.TryAddSingleton<IUserAssertionAccessor, HttpContextUserAssertionAccessor>();
        services.TryAddSingleton<IOnBehalfOfClient, MsalOnBehalfOfClient>();
        services.TryAddSingleton<OnBehalfOfTokenCredential>();

        services.RemoveAllKeyed<TokenCredential>(FabricHttpClientNames.OutboundCredentialKey);
        services.AddKeyedSingleton<TokenCredential>(
            FabricHttpClientNames.OutboundCredentialKey,
            (sp, _) => sp.GetRequiredService<OnBehalfOfTokenCredential>());

        return services;
    }

    /// <summary>
    /// Registers a named HTTP client with resilience and per-request authentication.
    /// </summary>
    private static void AddFabricHttpClient(
        this IServiceCollection services,
        string name,
        Func<FabricOptions, string> baseUrl,
        string scope)
    {
        var builder = services.AddHttpClient(name, (sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<FabricOptions>>().Value;

            // The trailing slash keeps the last path segment when resolving relative request URIs.
            client.BaseAddress = new Uri(baseUrl(options).TrimEnd('/') + "/");

            // Timeouts are owned by the resilience pipeline; HttpClient must not cut retries short.
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        });

        // Handlers run in registration order: resilience is outer, so every retry re-enters the auth handler.
        builder.AddStandardResilienceHandler().Configure(ConfigureResilience);
        builder.AddHttpMessageHandler(sp => new FabricAuthHandler(
            sp.GetRequiredKeyedService<TokenCredential>(FabricHttpClientNames.OutboundCredentialKey),
            scope));
    }

    /// <summary>
    /// Tunes the standard resilience pipeline for long-running DAX queries.
    /// </summary>
    private static void ConfigureResilience(HttpStandardResilienceOptions resilience, IServiceProvider serviceProvider)
    {
        var options = serviceProvider.GetRequiredService<IOptions<FabricOptions>>().Value;
        var attemptTimeout = TimeSpan.FromSeconds(options.QueryTimeoutSeconds);

        resilience.AttemptTimeout.Timeout = attemptTimeout;
        resilience.TotalRequestTimeout.Timeout = (attemptTimeout * 3) + TimeSpan.FromSeconds(10);

        // The library requires the sampling duration to be at least twice the attempt timeout.
        if (resilience.CircuitBreaker.SamplingDuration < attemptTimeout * 2)
        {
            resilience.CircuitBreaker.SamplingDuration = attemptTimeout * 2;
        }

        resilience.Retry.MaxRetryAttempts = MaxRetryAttempts;
        resilience.Retry.ShouldRetryAfterHeader = true;

        // Transient covers 408, 429, 5xx and transport failures. A 400 is a bad query and is never retried.
        resilience.Retry.ShouldHandle = args => ValueTask.FromResult(
            args.Outcome.Result?.StatusCode != HttpStatusCode.BadRequest
            && HttpClientResiliencePredicates.IsTransient(args.Outcome));
    }

    /// <summary>
    /// Validates data annotations on the FabricOptions object.
    /// </summary>
    private static bool ValidateDataAnnotations(FabricOptions options)
    {
        var validationResults = new List<ValidationResult>();
        var context = new ValidationContext(options);
        return Validator.TryValidateObject(options, context, validationResults, true);
    }
}
