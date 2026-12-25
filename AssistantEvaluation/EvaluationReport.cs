using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>A question's result as the report shows it.</summary>
public sealed record QuestionReport(string Id, string Language, string Question, bool Answerable, IReadOnlyList<AcceptedSection> Accepted,
    int? FirstCorrectRank, IReadOnlyList<RankedHit> Hits);

/// <summary>Everything one run measured. Holds questions, sections and scores; never document text, embeddings, endpoints or keys.</summary>
public sealed record EvaluationReport(
    DateTime GeneratedAtUtc,
    string EmbeddingModel,
    int Documents,
    int Chunks,
    int TopK,
    double ConfiguredMinScore,
    RankMetrics All,
    RankMetrics English,
    RankMetrics German,
    ThresholdRow Recommended,
    ThresholdRow AtConfiguredMinScore,
    IReadOnlyList<ThresholdRow> Sweep,
    IReadOnlyList<string> MissedAtRankOne,
    IReadOnlyList<string> FalseAnswersAtRecommended,
    IReadOnlyList<string> DroppedAnswersAtRecommended,
    IReadOnlyList<QuestionReport> Questions)
{
    public static EvaluationReport Build(IReadOnlyList<QuestionResult> results, string embeddingModel, int documents, int chunks, int topK,
        double configuredMinScore, DateTime nowUtc)
    {
        var sweep = RetrievalMetrics.Sweep(results);
        var recommended = RetrievalMetrics.Recommend(sweep);
        return new EvaluationReport(
            nowUtc, embeddingModel, documents, chunks, topK, configuredMinScore,
            RetrievalMetrics.Rank(results),
            RetrievalMetrics.Rank(results.Where(r => r.Question.Language == "en")),
            RetrievalMetrics.Rank(results.Where(r => r.Question.Language == "de")),
            recommended,
            RetrievalMetrics.AtThreshold(results, configuredMinScore),
            sweep,
            RetrievalMetrics.MissedAtRankOne(results).Select(r => r.Question.Id).ToList(),
            RetrievalMetrics.FalseAnswers(results, recommended.MinScore).Select(r => r.Question.Id).ToList(),
            RetrievalMetrics.DroppedAnswers(results, recommended.MinScore).Select(r => r.Question.Id).ToList(),
            results.Select(r => new QuestionReport(r.Question.Id, r.Question.Language, r.Question.Question, r.Question.Answerable,
                r.Question.Accepted, RetrievalMetrics.FirstCorrectRank(r), r.Hits)).ToList());
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping // keeps ä, ö, ü readable in a local file
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public string ToConsoleSummary()
    {
        var s = new StringBuilder();
        s.AppendLine($"Documents {Documents}, chunks {Chunks}, questions {Questions.Count} ({Questions.Count(q => q.Answerable)} answerable), TopK {TopK}");
        s.AppendLine();
        s.AppendLine("            Questions  Hit@1    Hit@5    MRR");
        foreach (var (name, m) in Groups()) s.AppendLine($"  {name,-9} {m.Questions,9}  {P(m.HitAt1 * 100),-7}  {P(m.HitAt5 * 100),-7}  {F(m.MeanReciprocalRank)}");
        s.AppendLine();
        s.AppendLine("  MinScore  answerable kept  unanswerable returning nothing");
        foreach (var row in Sweep.Where(r => Math.Round(r.MinScore * 100) % 5 == 0 && r.MinScore is >= 0.595 and <= 0.805))
            s.AppendLine($"  {F2(row.MinScore),-8}  {P(row.KeptPercent),15}  {P(row.RejectedPercent),30}");
        s.AppendLine();
        s.AppendLine($"Not ranked first: {MissedAtRankOne.Count} answerable question(s)");
        s.AppendLine($"Recommended MinScore {F2(Recommended.MinScore)}: keeps {P(Recommended.KeptPercent)} of answerable, " +
                     $"returns nothing for {P(Recommended.RejectedPercent)} of unanswerable " +
                     $"({DroppedAnswersAtRecommended.Count} dropped, {FalseAnswersAtRecommended.Count} false answer(s))");
        s.AppendLine($"Configured MinScore {F2(ConfiguredMinScore)}: keeps {P(AtConfiguredMinScore.KeptPercent)}, returns nothing for {P(AtConfiguredMinScore.RejectedPercent)}");
        return s.ToString();
    }

    public string ToMarkdown()
    {
        var byId = Questions.ToDictionary(q => q.Id);
        var s = new StringBuilder();
        s.AppendLine("# Document search retrieval evaluation");
        s.AppendLine();
        s.AppendLine($"- Run: {GeneratedAtUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC");
        s.AppendLine($"- Embedding model: `{EmbeddingModel}`");
        s.AppendLine($"- Documents: {Documents}, chunks: {Chunks}");
        s.AppendLine($"- Questions: {Questions.Count} ({Questions.Count(q => q.Answerable)} answerable, {Questions.Count(q => !q.Answerable)} not answerable)");
        s.AppendLine($"- Search: real `DocumentSearch` with MinScore 0 and TopK {TopK}, in-memory store scoring (1 + cosine) / 2. Thresholds are computed from these scores.");
        s.AppendLine();

        s.AppendLine("## Ranking (answerable questions)");
        s.AppendLine();
        s.AppendLine("| Group | Questions | Hit@1 | Hit@5 | MRR |");
        s.AppendLine("|---|---:|---:|---:|---:|");
        foreach (var (name, m) in Groups()) s.AppendLine($"| {name} | {m.Questions} | {P(m.HitAt1 * 100)} | {P(m.HitAt5 * 100)} | {F(m.MeanReciprocalRank)} |");
        s.AppendLine();

        s.AppendLine("## MinScore");
        s.AppendLine();
        s.AppendLine($"- **Recommended: {F2(Recommended.MinScore)}** (the highest answerable-kept % + unanswerable-rejected %; ties go to the lower value). " +
                     $"Keeps a correct section for {Recommended.AnswerableKept}/{Recommended.Answerable} answerable questions ({P(Recommended.KeptPercent)}) and returns nothing for " +
                     $"{Recommended.UnanswerableRejected}/{Recommended.Unanswerable} unanswerable ones ({P(Recommended.RejectedPercent)}).");
        s.AppendLine($"- Configured now: {F2(ConfiguredMinScore)}: {P(AtConfiguredMinScore.KeptPercent)} kept, {P(AtConfiguredMinScore.RejectedPercent)} returning nothing.");
        s.AppendLine("- This is a recommendation only; nothing was changed.");
        s.AppendLine();
        s.AppendLine("| MinScore | Answerable kept | Unanswerable returning nothing | |");
        s.AppendLine("|---:|---:|---:|---|");
        foreach (var row in Sweep)
        {
            var marks = new List<string>();
            if (row.MinScore == Recommended.MinScore) marks.Add("recommended");
            if (Math.Abs(row.MinScore - ConfiguredMinScore) < 1e-9) marks.Add("configured");
            s.AppendLine($"| {F2(row.MinScore)} | {row.AnswerableKept}/{row.Answerable} ({P(row.KeptPercent)}) | {row.UnanswerableRejected}/{row.Unanswerable} ({P(row.RejectedPercent)}) | {string.Join(", ", marks)} |");
        }
        s.AppendLine();

        s.AppendLine("## Failures");
        s.AppendLine();
        FailureList(s, "Answerable questions not ranked first", MissedAtRankOne.Select(id => byId[id]),
            q => q.FirstCorrectRank is { } r ? $"first correct section at rank {r}" : "no correct section in the top 5");
        FailureList(s, $"Unanswerable questions that still return a section at {F2(Recommended.MinScore)}", FalseAnswersAtRecommended.Select(id => byId[id]),
            q => $"top score {F(q.Hits.FirstOrDefault()?.Score ?? 0)}");
        FailureList(s, $"Answerable questions dropped at {F2(Recommended.MinScore)}", DroppedAnswersAtRecommended.Select(id => byId[id]),
            q => BestCorrectScore(q) is { } best ? $"best correct score {F(best)}" : "no correct section in the top 5");

        s.AppendLine("## All questions");
        s.AppendLine();
        s.AppendLine("| Id | Lang | Question | Expected | Rank | Top hit | Score |");
        s.AppendLine("|---|---|---|---|---:|---|---:|");
        foreach (var q in Questions)
        {
            var top = q.Hits.FirstOrDefault();
            var expected = q.Answerable ? string.Join("<br>", q.Accepted.Select(a => $"{a.File} › {a.Section}")) : "(none)";
            s.AppendLine($"| {q.Id} | {q.Language} | {Cell(q.Question)} | {Cell(expected)} | {(q.FirstCorrectRank?.ToString(CultureInfo.InvariantCulture) ?? "-")} | " +
                         $"{(top == null ? "-" : Cell($"{top.File} › {top.Section}"))} | {(top == null ? "-" : F(top.Score))} |");
        }
        return s.ToString();
    }

    private static void FailureList(StringBuilder s, string heading, IEnumerable<QuestionReport> questions, Func<QuestionReport, string> note)
    {
        var list = questions.ToList();
        s.AppendLine($"### {heading} ({list.Count})");
        s.AppendLine();
        if (list.Count == 0) { s.AppendLine("None."); s.AppendLine(); return; }
        foreach (var q in list)
        {
            s.AppendLine($"- **{q.Id}** ({q.Language}) \"{q.Question}\": {note(q)}");
            foreach (var h in q.Hits.Take(3))
                s.AppendLine($"  - {F(h.Score)} {h.File} › {h.Section}{(IsCorrect(q, h) ? " (correct)" : "")}");
        }
        s.AppendLine();
    }

    private static bool IsCorrect(QuestionReport q, RankedHit h) =>
        RetrievalMetrics.IsCorrect(new EvalQuestion(q.Id, q.Language, q.Question, q.Accepted), h);

    private static double? BestCorrectScore(QuestionReport q) =>
        q.Hits.Where(h => IsCorrect(q, h)).Select(h => (double?)h.Score).Max();

    private IEnumerable<(string, RankMetrics)> Groups() => new[] { ("All", All), ("English", English), ("German", German) };

    private static string Cell(string text) => text.Replace("|", "\\|").Replace("\n", " ");
    private static string P(double percent) => percent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    private static string F(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static string F2(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
