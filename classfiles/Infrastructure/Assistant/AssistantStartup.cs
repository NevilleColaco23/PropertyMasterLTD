using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;
using Microsoft.SemanticKernel.ChatCompletion;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.DataQueries;

namespace PropertyMaster.Infrastructure.Assistant;

/// <summary>
/// Decides the feature "Assistant": may the signed-in caller use the assistant right now? It combines the master
/// switch, the demo guest switch, the user's own flag and end date, and the daily limits (see
/// <see cref="IAssistantAccessPolicy"/>). Declared in configuration as FeatureManagement:Assistant with this filter.
/// </summary>
[FilterAlias(AssistantFeature.FilterName)]
public class AssistantAccessFilter : IFeatureFilter
{
    private readonly IAssistantAccessPolicy _policy;
    private readonly IAssistantCallerContext _caller;

    public AssistantAccessFilter(IAssistantAccessPolicy policy, IAssistantCallerContext caller)
    {
        _policy = policy;
        _caller = caller;
    }

    public async Task<bool> EvaluateAsync(FeatureFilterEvaluationContext context) =>
        (await _policy.CheckAsync(_caller.Caller)).IsAllowed;
}

public static class AssistantStartup
{
    /// <summary>
    /// The one place the assistant is wired: the AI provider chosen by the "AI" configuration section, the Semantic
    /// Kernel agent and its tools, and the feature filter. Everything else uses IAssistantAgent and IFeatureManager.
    /// </summary>
    public static IServiceCollection AddMyAssistant(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AssistantOptions>(configuration.GetSection(AssistantOptions.SectionName));

        services.AddHttpClient(nameof(AssistantProviderFactory), (sp, http) =>
            http.Timeout = TimeSpan.FromSeconds(Math.Max(5, sp.GetRequiredService<IOptions<AssistantOptions>>().Value.TimeoutSeconds)));

        // Built on first use, so a missing key only affects the assistant (with the message saying what to set), never the app's startup
        services.AddSingleton<IChatCompletionService>(sp => AssistantProviderFactory.Create(
            sp.GetRequiredService<IOptions<AssistantOptions>>().Value,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(AssistantProviderFactory)),
            sp.GetService<ILoggerFactory>()));

        // Document questions (RAG). Everything is registered, but the tool is only offered when IEmbeddingService.IsConfigured
        services.AddSingleton(sp =>
        {
            var o = new DocumentOptions();
            configuration.GetSection(DocumentOptions.SectionName).Bind(o);
            o.DemoPropertyId = int.TryParse(configuration["GuestSettings:DemoPropertyId"], out var demo) ? demo : -1;
            return o;
        });
        services.AddSingleton<IEmbeddingService, AzureOpenAiEmbeddingService>();
        services.AddScoped<AssistantDocumentTools>();

        services.AddScoped<AssistantTools>();
        services.AddScoped<IAssistantAgent, SemanticKernelAssistantAgent>();
        services.AddScoped<IQuerySuggester, SemanticKernelQuerySuggester>();

        // Scoped, because the filter needs the current request's user
        services.AddScopedFeatureManagement(configuration.GetSection("FeatureManagement"))
            .AddFeatureFilter<AssistantAccessFilter>();

        return services;
    }
}
