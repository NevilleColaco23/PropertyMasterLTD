using PropertyMaster.Application.Assistant;
using PropertyMaster.Infrastructure.Assistant;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>For each question: ask the real assistant, then the judge. A failure on one question is recorded and the run carries on.</summary>
public static class AnswerRunner
{
    public static async Task<List<AnswerResult>> RunAsync(IReadOnlyList<EvalQuestion> questions, AnswerHarness harness, AnswerJudge judge,
        Action<string> log, CancellationToken ct = default)
    {
        var results = new List<AnswerResult>();
        for (var i = 0; i < questions.Count; i++)
        {
            var q = questions[i];
            log($"[{i + 1}/{questions.Count}] {q.Id}: asking the assistant...");

            AnswerHarness.Turn turn;
            try
            {
                turn = await harness.AskAsync(q.Question, ct);
            }
            catch (Exception ex) when (ex is AssistantProviderException or TimeoutException || AssistantErrorMapper.Map(ex, ct) != null)
            {
                log($"  {q.Id}: the assistant call failed ({ex.Message}); carrying on");
                results.Add(new AnswerResult(q, null, ex.Message, Array.Empty<ToolCall>(), Array.Empty<RankedHit>(), null, null));
                continue;
            }

            var passages = turn.Passages.Select(h => new RankedHit(h.DocumentId, h.Section, h.Language, h.Score)).ToList();
            GroundednessMark? groundedness = null;
            BehaviourMark? behaviour = null;
            string? judgeProblem = null;
            try
            {
                log($"  {q.Id}: judging...");
                (behaviour, judgeProblem) = await judge.BehaviourAsync(q.Question, turn.Reply, ct);
                if (turn.Passages.Count > 0) groundedness = await judge.GroundednessAsync(q.Question, turn.Reply, turn.Passages, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                judgeProblem = $"the judge call failed: {ex.Message}";
                log($"  {q.Id}: {judgeProblem}; carrying on");
                behaviour = null;
            }

            results.Add(new AnswerResult(q, turn.Reply, null, turn.ToolCalls, passages, groundedness, behaviour, judgeProblem));
        }
        return results;
    }
}
