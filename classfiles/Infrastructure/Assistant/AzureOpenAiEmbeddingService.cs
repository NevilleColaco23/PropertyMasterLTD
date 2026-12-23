using System.ClientModel;
using Azure.AI.OpenAI;
using Microsoft.Extensions.Options;
using OpenAI.Embeddings;
using PropertyMaster.Application.Assistant;

namespace PropertyMaster.Infrastructure.Assistant;

/// <summary>
/// Turns text into embeddings with the Azure OpenAI deployment AI:EmbeddingDeploymentName (text-embedding-3-large),
/// on the same endpoint and key as the chat model. Only the AzureOpenAI provider has it; with any other provider, or with
/// no deployment name, <see cref="IsConfigured"/> is false and nothing here is called.
/// </summary>
public sealed class AzureOpenAiEmbeddingService : IEmbeddingService
{
    private readonly AssistantOptions _options;
    private readonly Lazy<EmbeddingClient> _client;

    public AzureOpenAiEmbeddingService(IOptions<AssistantOptions> options)
    {
        _options = options.Value;
        _client = new Lazy<EmbeddingClient>(() =>
            new AzureOpenAIClient(new Uri(_options.Endpoint!), new ApiKeyCredential(_options.ApiKey!)).GetEmbeddingClient(_options.EmbeddingDeploymentName!));
    }

    public bool IsConfigured => NotConfiguredReason.Length == 0;

    /// <summary>Every setting that stops the embedding service (names only, never values); empty when it is configured.</summary>
    public string NotConfiguredReason => Describe(_options);

    public static string Describe(AssistantOptions o)
    {
        var problems = new List<string>();
        if (o.Provider != AssistantProvider.AzureOpenAI) problems.Add($"AI:Provider is {o.Provider} and must be AzureOpenAI");
        if (string.IsNullOrWhiteSpace(o.Endpoint)) problems.Add("AI:Endpoint is empty");
        if (string.IsNullOrWhiteSpace(o.ApiKey)) problems.Add("AI:ApiKey is empty");
        if (string.IsNullOrWhiteSpace(o.EmbeddingDeploymentName)) problems.Add("AI:EmbeddingDeploymentName is empty");
        return string.Join("; ", problems);
    }

    public string ModelName => _options.EmbeddingDeploymentName?.Trim() ?? "";

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        if (!IsConfigured) throw new InvalidOperationException($"Embeddings are not configured: {NotConfiguredReason}.");
        if (texts.Count == 0) return Array.Empty<float[]>();
        try
        {
            var result = await _client.Value.GenerateEmbeddingsAsync(texts, cancellationToken: ct);
            return result.Value.OrderBy(e => e.Index).Select(e => e.ToFloats().ToArray()).ToList();
        }
        catch (Exception ex) when (AssistantErrorMapper.Map(ex, ct) is { } mapped)
        {
            throw mapped;
        }
    }
}
