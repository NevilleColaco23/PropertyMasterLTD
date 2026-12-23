using System.Text;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>Hit@1, Hit@5 and mean reciprocal rank over the answerable questions of one group.</summary>
public sealed record RankMetrics(int Questions, double HitAt1, double HitAt5, double MeanReciprocalRank);

/// <summary>What one MinScore would do: answerable questions that keep a correct section, unanswerable ones that return nothing.</summary>
public sealed record ThresholdRow(double MinScore, int AnswerableKept, int Answerable, int UnanswerableRejected, int Unanswerable)
{
    public double KeptPercent => RetrievalMetrics.Percent(AnswerableKept, Answerable);
    public double RejectedPercent => RetrievalMetrics.Percent(UnanswerableRejected, Unanswerable);
}

/// <summary>The metric calculations. Pure functions on saved hits: nothing here calls Azure.</summary>
public static class RetrievalMetrics
{
    public const int SweepFromPercent = 50;
    public const int SweepToPercent = 90;

    /// <summary>A hit is correct when its file and section are one of the question's accepted pairs.</summary>
    public static bool IsCorrect(EvalQuestion question, RankedHit hit) =>
        question.Accepted.Any(a => SameText(a.File.Replace('\\', '/'), hit.File.Replace('\\', '/')) && SameText(a.Section, hit.Section));

    /// <summary>The 1-based rank of the first correct hit among the first <paramref name="k"/> hits, or null.</summary>
    public static int? FirstCorrectRank(QuestionResult result, int k = 5)
    {
        var hits = result.Hits.Take(k).ToList();
        for (var i = 0; i < hits.Count; i++)
            if (IsCorrect(result.Question, hits[i])) return i + 1;
        return null;
    }

    /// <summary>Hit@1, Hit@5 and MRR (reciprocal rank within the top 5, 0 when no correct hit) over the answerable questions only.</summary>
    public static RankMetrics Rank(IEnumerable<QuestionResult> results)
    {
        var answerable = results.Where(r => r.Question.Answerable).ToList();
        if (answerable.Count == 0) return new RankMetrics(0, 0, 0, 0);
        var ranks = answerable.Select(r => FirstCorrectRank(r, 5)).ToList();
        return new RankMetrics(
            answerable.Count,
            ranks.Count(r => r == 1) / (double)answerable.Count,
            ranks.Count(r => r != null) / (double)answerable.Count,
            ranks.Sum(r => r is { } rank ? 1.0 / rank : 0) / answerable.Count);
    }

    /// <summary>True when, with this MinScore, at least one correct hit is kept.</summary>
    public static bool KeepsCorrect(QuestionResult result, double minScore) =>
        result.Hits.Any(h => h.Score >= minScore && IsCorrect(result.Question, h));

    /// <summary>True when, with this MinScore, every hit is dropped.</summary>
    public static bool ReturnsNothing(QuestionResult result, double minScore) => result.Hits.All(h => h.Score < minScore);

    public static ThresholdRow AtThreshold(IReadOnlyList<QuestionResult> results, double minScore)
    {
        var answerable = results.Where(r => r.Question.Answerable).ToList();
        var unanswerable = results.Where(r => !r.Question.Answerable).ToList();
        return new ThresholdRow(minScore,
            answerable.Count(r => KeepsCorrect(r, minScore)), answerable.Count,
            unanswerable.Count(r => ReturnsNothing(r, minScore)), unanswerable.Count);
    }

    /// <summary>Every MinScore from 0.50 to 0.90 in steps of 0.01. Counted in whole percents, so there is no floating-point drift.</summary>
    public static IReadOnlyList<ThresholdRow> Sweep(IReadOnlyList<QuestionResult> results, int fromPercent = SweepFromPercent, int toPercent = SweepToPercent) =>
        Enumerable.Range(fromPercent, toPercent - fromPercent + 1).Select(p => AtThreshold(results, p / 100.0)).ToList();

    /// <summary>The threshold with the highest kept% + rejected%. On a tie the lower value wins, so recall is preferred.</summary>
    public static ThresholdRow Recommend(IReadOnlyList<ThresholdRow> sweep)
    {
        if (sweep.Count == 0) throw new ArgumentException("The sweep is empty.", nameof(sweep));
        var best = sweep[0];
        foreach (var row in sweep.Skip(1))
            if (row.KeptPercent + row.RejectedPercent > best.KeptPercent + best.RejectedPercent + 1e-9) best = row;
        return best;
    }

    /// <summary>Answerable questions whose first hit is not a correct section.</summary>
    public static IReadOnlyList<QuestionResult> MissedAtRankOne(IEnumerable<QuestionResult> results) =>
        results.Where(r => r.Question.Answerable && FirstCorrectRank(r, 5) != 1).ToList();

    /// <summary>Unanswerable questions that still return a hit with this MinScore.</summary>
    public static IReadOnlyList<QuestionResult> FalseAnswers(IEnumerable<QuestionResult> results, double minScore) =>
        results.Where(r => !r.Question.Answerable && !ReturnsNothing(r, minScore)).ToList();

    /// <summary>Answerable questions that lose every correct section with this MinScore.</summary>
    public static IReadOnlyList<QuestionResult> DroppedAnswers(IEnumerable<QuestionResult> results, double minScore) =>
        results.Where(r => r.Question.Answerable && !KeepsCorrect(r, minScore)).ToList();

    public static double Percent(int part, int whole) => whole == 0 ? 0 : 100.0 * part / whole;

    // Headings may be typed in a different Unicode form (ä as one character or as a + combining mark)
    private static bool SameText(string a, string b) =>
        string.Equals(a.Normalize(NormalizationForm.FormC), b.Normalize(NormalizationForm.FormC), StringComparison.Ordinal);
}
