using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>Azure requests counted during the run, including retries after a 429.</summary>
public sealed record AzureCallCounts(int Embeddings, int AssistantChat, int Judge, int RetriesAfter429)
{
    public int Total => Embeddings + AssistantChat + Judge;
}

/// <summary>
/// The answer evaluation's report. It holds the questions, the assistant's replies, the judge's marks and reasons, and the
/// sections and scores of the passages, but never their text, embeddings, endpoints or keys.
/// </summary>
public sealed record AnswerReport(
    DateTime GeneratedAtUtc,
    string ChatDeployment,
    string EmbeddingModel,
    double MinScore,
    int QuestionsInFile,
    IReadOnlyList<AnswerResult> Results,
    AzureCallCounts Calls)
{
    public static string Mark(GroundednessMark? g) =>
        g == null ? "n/a (no passages)" : g.Score is double s ? $"{s:0}/5 ({g.Rating})" : "could not be read";

    private static string YesNo(bool b) => b ? "yes" : "no";

    public static string Searched(AnswerResult r) => r.Searched ? $"yes ({r.SearchCalls} call{(r.SearchCalls == 1 ? "" : "s")})" : "no";

    public string ToConsoleSummary()
    {
        var s = new StringBuilder();
        var verdicts = Results.Select(r => (Result: r, Verdict: AnswerVerdict.Of(r))).ToList();
        s.AppendLine($"Answers: {Results.Count} of {QuestionsInFile} questions, chat deployment {ChatDeployment}, MinScore {MinScore.ToString("0.00", CultureInfo.InvariantCulture)}");
        s.AppendLine($"  Pass {verdicts.Count(v => v.Verdict.Outcome == AnswerOutcome.Pass)}, fail {verdicts.Count(v => v.Verdict.Outcome == AnswerOutcome.Fail)}, error {verdicts.Count(v => v.Verdict.Outcome == AnswerOutcome.Error)}");
        s.AppendLine($"  Azure requests: {Calls.Total} ({Calls.AssistantChat} assistant chat, {Calls.Embeddings} embedding, {Calls.Judge} judge), {Calls.RetriesAfter429} retried after 429");
        s.AppendLine();
        foreach (var (r, v) in verdicts)
        {
            s.AppendLine($"  {r.Question.Id,-6} {v.Outcome.ToString().ToUpperInvariant(),-5} searched {Searched(r),-12} groundedness {Mark(r.Groundedness)}" +
                         (v.Reasons.Count > 0 ? $"  [{string.Join("; ", v.Reasons)}]" : ""));
        }
        return s.ToString();
    }

    public string ToMarkdown()
    {
        var s = new StringBuilder();
        var verdicts = Results.Select(r => (Result: r, Verdict: AnswerVerdict.Of(r))).ToList();
        s.AppendLine("# Assistant answer evaluation");
        s.AppendLine();
        s.AppendLine($"- Run: {GeneratedAtUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC");
        s.AppendLine($"- Assistant and judge: Azure OpenAI deployment `{ChatDeployment}`; embeddings `{EmbeddingModel}`; MinScore {MinScore.ToString("0.00", CultureInfo.InvariantCulture)}");
        s.AppendLine($"- Questions: {Results.Count} of {QuestionsInFile}");
        s.AppendLine($"- Result: pass {verdicts.Count(v => v.Verdict.Outcome == AnswerOutcome.Pass)}, fail {verdicts.Count(v => v.Verdict.Outcome == AnswerOutcome.Fail)}, error {verdicts.Count(v => v.Verdict.Outcome == AnswerOutcome.Error)}");
        s.AppendLine($"- Azure requests: {Calls.Total} ({Calls.AssistantChat} assistant chat, {Calls.Embeddings} embedding, {Calls.Judge} judge), {Calls.RetriesAfter429} retried after 429");
        s.AppendLine("- Groundedness is GroundednessEvaluator's 1 to 5 mark (its prompt was tuned for GPT-4o, so treat it as a guide). " +
                     "An answerable question fails if the assistant did not search, said it does not know, or asked a question back, whatever the mark.");
        s.AppendLine();
        s.AppendLine("| Id | Outcome | Searched | Groundedness | Says it does not know | Asks back | Why |");
        s.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var (r, v) in verdicts)
            s.AppendLine($"| {r.Question.Id} | {v.Outcome} | {Searched(r)} | {Mark(r.Groundedness)} | {(r.Behaviour == null ? "?" : YesNo(r.Behaviour.SaysDoesNotKnow))} | " +
                         $"{(r.Behaviour == null ? "?" : YesNo(r.Behaviour.AsksQuestionBack))} | {Cell(string.Join("; ", v.Reasons))} |");
        s.AppendLine();

        foreach (var (r, v) in verdicts)
        {
            s.AppendLine($"## {r.Question.Id} ({r.Question.Language}): {r.Question.Question}");
            s.AppendLine();
            s.AppendLine($"- **Outcome: {v.Outcome}**{(v.Reasons.Count > 0 ? ": " + string.Join("; ", v.Reasons) : "")}");
            s.AppendLine($"- Expected: {(r.Question.Answerable ? string.Join(", ", r.Question.Accepted.Select(a => $"{a.File} › {a.Section}")) : "nothing (not answerable)")}");
            s.AppendLine($"- Searched the documents: {Searched(r)}. Tool calls: {(r.ToolCalls.Count == 0 ? "none" : string.Join(" → ", r.ToolCalls.Select(t => $"{t.Name} {t.Arguments}")))}");
            s.AppendLine($"- Passages returned: {(r.Passages.Count == 0 ? "none" : string.Join(", ", r.Passages.Select(p => $"{p.File} › {p.Section} {p.Score.ToString("0.000", CultureInfo.InvariantCulture)}{(RetrievalMetrics.IsCorrect(r.Question, p) ? " (correct)" : "")}")))}");
            if (r.Question.Answerable) s.AppendLine($"- Names the correct section in the answer: {YesNo(r.CorrectSectionNamed)}");
            s.AppendLine($"- Groundedness: {Mark(r.Groundedness)}{(string.IsNullOrWhiteSpace(r.Groundedness?.Reason) ? "" : $". Judge: {r.Groundedness!.Reason}")}{(r.Groundedness?.Problem is { } gp ? $" ({gp})" : "")}");
            s.AppendLine(r.Behaviour == null
                ? $"- Says it does not know / asks back: could not be read{(r.JudgeProblem is { } jp ? $" ({jp})" : "")}"
                : $"- Says it does not know: {YesNo(r.Behaviour.SaysDoesNotKnow)}; asks a question back: {YesNo(r.Behaviour.AsksQuestionBack)}. Judge: {r.Behaviour.Reason}");
            if (r.Error != null) s.AppendLine($"- Error: {r.Error}");
            s.AppendLine();
            if (r.Answer != null)
            {
                foreach (var line in r.Answer.Split('\n')) s.AppendLine("> " + line.TrimEnd('\r'));
                s.AppendLine();
            }
        }
        return s.ToString();
    }

    public string ToJson() => JsonSerializer.Serialize(new
    {
        generatedAtUtc = GeneratedAtUtc,
        chatDeployment = ChatDeployment,
        embeddingModel = EmbeddingModel,
        minScore = MinScore,
        questionsInFile = QuestionsInFile,
        azureRequests = Calls,
        results = Results.Select(r =>
        {
            var v = AnswerVerdict.Of(r);
            return new
            {
                id = r.Question.Id,
                language = r.Question.Language,
                question = r.Question.Question,
                answerable = r.Question.Answerable,
                outcome = v.Outcome.ToString(),
                reasons = v.Reasons,
                searched = r.Searched,
                searchCalls = r.SearchCalls,
                toolCalls = r.ToolCalls,
                passages = r.Passages,
                correctSectionReturned = r.CorrectSectionReturned,
                correctSectionNamed = r.CorrectSectionNamed,
                groundedness = r.Groundedness,
                behaviour = r.Behaviour,
                judgeProblem = r.JudgeProblem,
                error = r.Error,
                answer = r.Answer
            };
        })
    }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string Cell(string text) => text.Replace("|", "\\|").Replace("\n", " ");
}
