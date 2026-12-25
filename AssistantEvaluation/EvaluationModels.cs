namespace PropertyMaster.AssistantEvaluation;

/// <summary>A section that counts as a correct answer: the document file (relative to scripts/demo-documents) and its heading.</summary>
public sealed record AcceptedSection(string File, string Section);

/// <summary>One test question. No accepted sections means the documents cannot answer it.</summary>
public sealed record EvalQuestion(string Id, string Language, string Question, IReadOnlyList<AcceptedSection> Accepted)
{
    public bool Answerable => Accepted.Count > 0;
}

/// <summary>One search hit, as the evaluation keeps it: where it came from and its score. Never the text or the embedding.</summary>
public sealed record RankedHit(string File, string Section, string Language, double Score);

/// <summary>A question and the hits the search returned for it, best first.</summary>
public sealed record QuestionResult(EvalQuestion Question, IReadOnlyList<RankedHit> Hits);
