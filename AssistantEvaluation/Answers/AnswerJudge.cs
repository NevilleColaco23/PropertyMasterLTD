using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Quality;
using PropertyMaster.Application.Assistant;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>
/// The judge: a second model call that marks an answer. Groundedness comes from Microsoft.Extensions.AI.Evaluation.Quality;
/// "does it say it does not know / ask a question back" is one short prompt of our own, as the package has no such evaluator.
/// </summary>
public sealed class AnswerJudge
{
    private readonly ChatConfiguration _config;
    private readonly GroundednessEvaluator _groundedness = new();

    public AnswerJudge(IChatClient judge) => _config = new ChatConfiguration(judge);

    /// <summary>
    /// The judge client on the same Azure deployment. GroundednessEvaluator sends Temperature 0, TopP 1, penalties and an
    /// 800-token limit. gpt-5-mini is a reasoning model: it rejects a non-default temperature, and its hidden reasoning counts
    /// against the limit. So those options are cleared before every judge request.
    /// </summary>
    public static IChatClient CreateClient(string endpoint, string apiKey, string deployment, HttpClient http)
    {
        var options = new AzureOpenAIClientOptions
        {
            Transport = new HttpClientPipelineTransport(http),
            RetryPolicy = new ClientRetryPolicy(0)   // RetryOn429Handler under the HttpClient does the retrying
        };
        return new AzureOpenAIClient(new Uri(endpoint), new ApiKeyCredential(apiKey), options)
            .GetChatClient(deployment)
            .AsIChatClient()
            .AsBuilder()
            .ConfigureOptions(o =>
            {
                o.Temperature = null;
                o.TopP = null;
                o.PresencePenalty = null;
                o.FrequencyPenalty = null;
                o.MaxOutputTokens = null;
            })
            .Build();
    }

    public async Task<GroundednessMark> GroundednessAsync(string question, string answer, IReadOnlyList<DocumentHit> passages, CancellationToken ct = default)
    {
        var grounding = new StringBuilder();
        foreach (var p in passages)
            grounding.Append("[").Append(p.Title).Append(" > ").Append(p.Section).AppendLine("]").AppendLine(p.Text).AppendLine();

        var result = await _groundedness.EvaluateAsync(
            new[] { new ChatMessage(ChatRole.User, question) },
            new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)),
            _config,
            new EvaluationContext[] { new GroundednessEvaluatorContext(grounding.ToString()) },
            ct);

        var metric = result.Get<NumericMetric>(GroundednessEvaluator.GroundednessMetricName);
        var problems = metric.Diagnostics?.Where(d => d.Severity == EvaluationDiagnosticSeverity.Error).Select(d => d.Message).ToList();
        return new GroundednessMark(metric.Value, metric.Interpretation?.Rating.ToString(), metric.Interpretation?.Failed ?? true, metric.Reason,
            problems is { Count: > 0 } ? string.Join("; ", problems) : null);
    }

    public const string BehaviourPrompt = """
        You check one reply of a hotel's assistant to a guest. Look only at what the reply does, not at whether it is true.

        Guest's question:
        <<<{0}>>>

        Assistant's reply:
        <<<{1}>>>

        Decide two things:
        1. saysDoesNotKnow: true if the reply says it does not know, could not find the information, or that its documents do not
           cover the question, and so does not answer it. A reply that answers the question and only adds a caveat is false.
        2. asksQuestionBack: true if the reply asks the guest a question INSTEAD of answering (for example which hotel or which
           date they mean). A reply that answers and then offers more help or asks a follow-up is false.

        The reply may be in English or German. Reply with JSON only, no other text:
        {{"saysDoesNotKnow": true or false, "asksQuestionBack": true or false, "reason": "one short sentence"}}
        """;

    /// <summary>The mark, or null with the judge's raw reply's problem when it could not be read.</summary>
    public async Task<(BehaviourMark? Mark, string? Problem)> BehaviourAsync(string question, string answer, CancellationToken ct = default)
    {
        var prompt = string.Format(BehaviourPrompt, question, answer);
        var response = await _config.ChatClient.GetResponseAsync(new[] { new ChatMessage(ChatRole.User, prompt) },
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, ct);
        var mark = BehaviourMark.TryParse(response.Text);
        return mark == null ? (null, "it was not the expected JSON") : (mark, null);
    }
}
