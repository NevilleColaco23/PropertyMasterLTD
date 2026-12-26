using System.ClientModel;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using PropertyMaster.Application.Assistant;

namespace PropertyMaster.Infrastructure.Assistant;

public enum AssistantProvider { Ollama, Gemini, AzureOpenAI }

/// <summary>
/// The "AI" configuration section. Endpoint, Model and DeploymentName are not secret and can live in appsettings;
/// ApiKey must NOT: it comes from user-secrets locally and from Key Vault / App Settings (AI__ApiKey) in Azure.
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "AI";

    public const string OllamaDefaultEndpoint = "http://localhost:11434/v1";
    public const string OllamaDefaultModel = "qwen2.5:7b";
    public const string GeminiEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai/";
    public const string GeminiDefaultModel = "gemini-2.5-flash";

    public AssistantProvider Provider { get; set; } = AssistantProvider.Ollama;

    /// <summary>Ollama: its OpenAI-compatible URL. Gemini: leave empty (fixed). Azure OpenAI: your resource's endpoint.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Ollama and Gemini: the model name. Azure OpenAI: the model behind the deployment (optional).</summary>
    public string? Model { get; set; }

    /// <summary>Azure OpenAI only: the name of your deployment.</summary>
    public string? DeploymentName { get; set; }

    public string? ApiKey { get; set; }

    /// <summary>
    /// Azure OpenAI only: the deployment of the embedding model (text-embedding-3-large) used for document search.
    /// Empty = no document search: the document tool is not offered and the assistant works as before.
    /// </summary>
    public string? EmbeddingDeploymentName { get; set; }

    /// <summary>
    /// The most tokens the model may produce in one answer. Reasoning models (gpt-5) count their hidden reasoning against it,
    /// so a small value gives empty answers: 1500 is the tested default.
    /// </summary>
    public int MaxOutputTokens { get; set; } = 1500;

    /// <summary>
    /// The same limit for turning a Query Builder sentence into a query. Higher, because the catalog makes that prompt long
    /// and an answer that is cut off cannot be used.
    /// </summary>
    public int QuerySuggestMaxOutputTokens { get; set; } = 3000;

    /// <summary>How long to wait for the provider before telling the user it is not reachable.</summary>
    public int TimeoutSeconds { get; set; } = 90;
}

/// <summary>
/// Builds the chat completion service for the configured provider. The ONLY place that knows the providers: Ollama and
/// Gemini both speak the OpenAI chat API, so they use the stable OpenAI connector with their own endpoint; Azure OpenAI
/// uses its own stable connector. The rest of the code only sees <see cref="IChatCompletionService"/>.
/// </summary>
// SKEXP0010: Semantic Kernel marks the OpenAI connector's custom-endpoint constructor "experimental" although the package is stable.
// It is how Ollama and Gemini (both OpenAI-compatible) are reached, so it is allowed here, in this one file.
#pragma warning disable SKEXP0010
public static class AssistantProviderFactory
{
    /// <summary>Throws InvalidOperationException (with what to set) when the configuration is incomplete.</summary>
    public static IChatCompletionService Create(AssistantOptions o, HttpClient? http = null, ILoggerFactory? logs = null)
    {
        switch (o.Provider)
        {
            case AssistantProvider.Ollama:
                // Ollama ignores the key but the OpenAI client requires one
                return new OpenAIChatCompletionService(ModelOf(o), new Uri(EndpointOf(o)), Fallback(o.ApiKey, "ollama"), null, http, logs);

            case AssistantProvider.Gemini:
                if (string.IsNullOrWhiteSpace(o.ApiKey))
                    throw new InvalidOperationException("AI:ApiKey is required for the Gemini provider (set it in user-secrets or Azure App Settings, never in appsettings).");
                return new OpenAIChatCompletionService(ModelOf(o), new Uri(EndpointOf(o)), o.ApiKey, null, http, logs);

            case AssistantProvider.AzureOpenAI:
                if (string.IsNullOrWhiteSpace(o.Endpoint) || string.IsNullOrWhiteSpace(o.DeploymentName) || string.IsNullOrWhiteSpace(o.ApiKey))
                    throw new InvalidOperationException("The Azure OpenAI provider needs AI:Endpoint, AI:DeploymentName and AI:ApiKey.");
                return new Microsoft.SemanticKernel.Connectors.AzureOpenAI.AzureOpenAIChatCompletionService(
                    o.DeploymentName, o.Endpoint, o.ApiKey, string.IsNullOrWhiteSpace(o.Model) ? null : o.Model, http, logs);

            default:
                throw new InvalidOperationException($"Unknown AI provider '{o.Provider}'. Use Ollama, Gemini or AzureOpenAI.");
        }
    }

    public static string EndpointOf(AssistantOptions o) => o.Provider switch
    {
        AssistantProvider.Gemini => AssistantOptions.GeminiEndpoint,
        AssistantProvider.Ollama => Fallback(o.Endpoint, AssistantOptions.OllamaDefaultEndpoint),
        _ => o.Endpoint ?? ""
    };

    public static string ModelOf(AssistantOptions o) => o.Provider switch
    {
        AssistantProvider.Gemini => Fallback(o.Model, AssistantOptions.GeminiDefaultModel),
        AssistantProvider.Ollama => Fallback(o.Model, AssistantOptions.OllamaDefaultModel),
        _ => o.DeploymentName ?? ""
    };

    private static string Fallback(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}

/// <summary>Turns what the AI provider throws into the two cases the user gets a friendly message for.</summary>
public static class AssistantErrorMapper
{
    /// <summary>The 429 or unreachable case, or null when the exception is something else (a bug, or the caller cancelled).</summary>
    public static AssistantProviderException? Map(Exception ex, CancellationToken callerToken = default)
    {
        if (callerToken.IsCancellationRequested) return null;

        for (var e = ex; e != null; e = e.InnerException!)
        {
            switch (e)
            {
                case HttpOperationException { StatusCode: HttpStatusCode.TooManyRequests }:
                case ClientResultException { Status: 429 }:
                    return new AssistantProviderException(AssistantProviderFailure.Busy, ex);

                case HttpOperationException:
                case ClientResultException:
                case HttpRequestException:
                case System.Net.Sockets.SocketException:
                case TaskCanceledException: // the HTTP timeout (the caller's own cancellation was ruled out above)
                case TimeoutException:
                    return new AssistantProviderException(AssistantProviderFailure.Unreachable, ex);
            }
        }
        return null;
    }
}
