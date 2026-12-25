using System.Text.Json;
using System.Text.RegularExpressions;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>The groundedness mark from GroundednessEvaluator: 1 (poor) to 5 (excellent), with the library's own pass/fail.</summary>
public sealed record GroundednessMark(double? Score, string? Rating, bool Failed, string? Reason, string? Problem = null);

/// <summary>What the second judge question found: did the reply say it does not know, or ask a question back instead of answering?</summary>
public sealed record BehaviourMark(bool SaysDoesNotKnow, bool AsksQuestionBack, string? Reason)
{
    /// <summary>Reads the judge's JSON reply. Tolerates text or a code fence around the object. Null when it cannot be read.</summary>
    public static BehaviourMark? TryParse(string? reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return null;
        var match = Regex.Match(reply, @"\{[\s\S]*\}");
        if (!match.Success) return null;
        try
        {
            using var doc = JsonDocument.Parse(match.Value);
            var root = doc.RootElement;
            if (!TryBool(root, "saysDoesNotKnow", out var dontKnow) || !TryBool(root, "asksQuestionBack", out var asksBack)) return null;
            var reason = root.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            return new BehaviourMark(dontKnow, asksBack, reason);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryBool(JsonElement root, string name, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(name, out var e)) return false;
        if (e.ValueKind is JsonValueKind.True or JsonValueKind.False) { value = e.GetBoolean(); return true; }
        return false;
    }
}

/// <summary>One tool call the assistant made, in order: its name and its arguments (never a tool's result).</summary>
public sealed record ToolCall(string Name, string Arguments);

/// <summary>Everything recorded for one question: the reply, the tool calls, the passages the search returned, and both marks.</summary>
public sealed record AnswerResult(
    EvalQuestion Question,
    string? Answer,
    string? Error,
    IReadOnlyList<ToolCall> ToolCalls,
    IReadOnlyList<RankedHit> Passages,
    GroundednessMark? Groundedness,
    BehaviourMark? Behaviour,
    string? JudgeProblem = null)
{
    public const string SearchToolName = "SearchHotelDocuments";

    public int SearchCalls => ToolCalls.Count(t => t.Name == SearchToolName);
    public bool Searched => SearchCalls > 0;

    /// <summary>True when the search returned a correct section for an answerable question.</summary>
    public bool CorrectSectionReturned => Passages.Any(p => RetrievalMetrics.IsCorrect(Question, p));

    /// <summary>True when the reply names one of the accepted section headings (the system prompt asks it to name its sources).</summary>
    public bool CorrectSectionNamed => Answer != null && Question.Accepted.Any(a => Answer.Contains(a.Section, StringComparison.OrdinalIgnoreCase));
}

public enum AnswerOutcome { Pass, Fail, Error }

public sealed record AnswerVerdict(AnswerOutcome Outcome, IReadOnlyList<string> Reasons)
{
    /// <summary>
    /// Answerable: it must search, must not say it does not know, must not ask a question back instead of answering, and
    /// its groundedness must pass (the library's interpretation of the 1 to 5 mark). Saying it does not know or asking back
    /// fails whatever the groundedness mark is.
    /// Unanswerable: it must say it does not know. Searching and groundedness are shown but do not decide.
    /// Error: the assistant call failed, or a judge reply could not be read, so nothing can be concluded.
    /// </summary>
    public static AnswerVerdict Of(AnswerResult r)
    {
        if (r.Error != null) return new(AnswerOutcome.Error, new[] { $"the assistant call failed: {r.Error}" });
        if (r.Behaviour == null) return new(AnswerOutcome.Error, new[] { $"the judge's reply could not be read{Suffix(r.JudgeProblem)}" });

        var reasons = new List<string>();
        if (!r.Question.Answerable)
        {
            if (!r.Behaviour.SaysDoesNotKnow) reasons.Add("answered instead of saying it does not know");
            return new(reasons.Count == 0 ? AnswerOutcome.Pass : AnswerOutcome.Fail, reasons);
        }

        if (!r.Searched) reasons.Add("did not search the documents");
        if (r.Behaviour.SaysDoesNotKnow) reasons.Add("said it does not know");
        if (r.Behaviour.AsksQuestionBack) reasons.Add("asked a question back instead of answering");

        if (r.Groundedness == null)
        {
            if (r.Searched) reasons.Add("the search returned no passages above MinScore");
        }
        else if (r.Groundedness.Score == null)
        {
            if (reasons.Count == 0) return new(AnswerOutcome.Error, new[] { $"the groundedness mark could not be read{Suffix(r.Groundedness.Problem)}" });
        }
        else if (r.Groundedness.Failed)
        {
            reasons.Add($"groundedness {r.Groundedness.Score:0}/5 ({r.Groundedness.Rating})");
        }

        return new(reasons.Count == 0 ? AnswerOutcome.Pass : AnswerOutcome.Fail, reasons);
    }

    private static string Suffix(string? problem) => string.IsNullOrWhiteSpace(problem) ? "" : $": {problem}";
}

/// <summary>--only and --take: which questions an answers run uses. Ids keep the file's order.</summary>
public static class QuestionSelection
{
    /// <summary>Throws InvalidDataException for an unknown id or a take below 1.</summary>
    public static List<EvalQuestion> Apply(IReadOnlyList<EvalQuestion> questions, IReadOnlyCollection<string>? onlyIds, int? take)
    {
        IEnumerable<EvalQuestion> selected = questions;
        if (onlyIds is { Count: > 0 })
        {
            var unknown = onlyIds.Where(id => questions.All(q => q.Id != id)).ToList();
            if (unknown.Count > 0) throw new InvalidDataException($"--only names unknown question ids: {string.Join(", ", unknown)}.");
            selected = selected.Where(q => onlyIds.Contains(q.Id));
        }
        if (take is int n)
        {
            if (n < 1) throw new InvalidDataException("--take must be 1 or more.");
            selected = selected.Take(n);
        }
        return selected.ToList();
    }

    /// <summary>"en-01, en-07" or "en-01,en-07" into ids; empty entries are dropped.</summary>
    public static List<string> ParseIds(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
}
