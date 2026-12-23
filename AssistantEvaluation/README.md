# AssistantEvaluation

Measures the **retrieval quality** of the assistant's document search: for a set of test questions, does the search find
the right section of the demo documents, and which `AI:Documents:MinScore` separates relevant from irrelevant matches?
There is no chat model and no AI judge: only embeddings and search.

It calls Azure OpenAI, so it is **not** part of the CI test step. CI builds it (it is in `testAngularAPI.sln`) and runs
the unit tests of its metrics (`APIUnitProject.Tests/AssistantTests/RetrievalMetricsTests.cs`), which make no network calls.

## What it does

1. Loads `scripts/demo-documents/{en,de}/*.md`. The title is the first `# heading`, as the Assistant Documents screen takes it.
2. Splits them with the real `DocumentChunker` and embeds every chunk with the real `AzureOpenAiEmbeddingService`
   (the same `EmbeddedText` an import sends).
3. Keeps the chunks in an in-memory store (no MongoDB) that applies the property and embedding-model filters and scores
   like Atlas cosine: `(1 + cosine) / 2`.
4. Runs every question in `questions.json` once through the real `DocumentSearch` with MinScore 0 and TopK 5.
5. Computes from the saved scores, with no further Azure calls:
   - Hit@1, Hit@5 and mean reciprocal rank for the answerable questions, in total and per language
   - for each MinScore from 0.50 to 0.90 (step 0.01): the share of answerable questions that keep a correct section,
     and the share of unanswerable questions that return nothing
   - a recommended MinScore: the highest kept% + rejected%, ties to the lower value
   - the failures, each with its top 3 sections and scores: answerable questions not ranked first, unanswerable questions
     that still return a section at the recommended value, and answerable questions dropped at the recommended value

It never changes MinScore or any other setting.

## Results

Run of 2026-12-23 (UTC) with `text-embedding-3-large`, 10 documents, 50 chunks, 32 questions (21 answerable, 11 not):

| Questions | Hit@1 | Hit@5 | MRR |
|---|---:|---:|---:|
| All (21 answerable) | 90.5% | 100.0% | 0.952 |
| English (11) | 100.0% | 100.0% | 1.000 |
| German (10) | 80.0% | 100.0% | 0.900 |

| MinScore | Answerable kept | Unanswerable returning nothing | |
|---:|---:|---:|---|
| 0.65 | 21/21 (100%) | 5/11 (45.5%) | |
| **0.69** | **21/21 (100%)** | **7/11 (63.6%)** | **default** |
| 0.70 | 20/21 (95.2%) | 7/11 (63.6%) | |
| 0.71 | 20/21 (95.2%) | 9/11 (81.8%) | |
| 0.72 | 18/21 (85.7%) | 10/11 (90.9%) | |
| 0.73 | 17/21 (81.0%) | 11/11 (100%) | highest kept% + rejected% |

With the default **MinScore 0.69**:

- **Keeps** a correct section for 21 of 21 answerable questions (100%). The lowest correct top score is 0.693 ("Can I bring my dog along?").
- **Rejects** 7 of 11 unanswerable questions (63.6%). Vlogging (0.724, the house rules' Visitors section), room service (0.718), laundry (0.709) and gym (0.705) still return a section, so the model's instruction to answer only from the returned text has to handle them.

Both German misses at rank 1 have the right section at rank 2: late cancellation (behind free cancellation) and escape routes (behind the alarm section).
Related and unrelated scores overlap between 0.69 and 0.73: 0.71 would reject 9 of 11 unanswerable questions but drop the dog question, and 0.73 (the tool's recommendation, which weighs both sides equally) would reject all 11 but also drop the Sunday breakfast (0.711), smoking (0.715) and free cancellation (0.727) questions. The default stays at 0.69, which keeps every answerable question. Re-run after changing the embedding model, the chunking or the documents.

## Settings

Read from **WebApi's user secrets** (same `UserSecretsId`) and **environment variables** only; `appsettings.json` is not
read. Needed:

- `AI:Provider` = `AzureOpenAI`
- `AI:Endpoint`
- `AI:ApiKey`
- `AI:EmbeddingDeploymentName` (text-embedding-3-large, 3072 dimensions)

Optional: `AI:Documents:ChunkSize`, `AI:Documents:ChunkOverlap` (defaults 1200 / 150, as in production) and
`AI:Documents:MinScore` (only shown in the report for comparison; the search itself runs with 0).

As environment variables use `__` for `:` (`AI__EmbeddingDeploymentName`). No value is ever printed or written to the
report except the embedding deployment name.

## Run

```bash
dotnet run --project AssistantEvaluation                 # full run (calls Azure: about 50 chunk + 32 question embeddings)
dotnet run --project AssistantEvaluation -- --validate   # checks questions.json against the documents, no Azure calls
```

Exit codes: `0` done, `1` embeddings not configured (the reason is printed, setting names only), `2` bad input
(`questions.json` or the demo documents), `3` embedding provider error.

## Output

A short summary on the console, and the full result in `AssistantEvaluation/results/` (git-ignored):

- `retrieval-<yyyyMMdd-HHmmss>.md`: tables and failure lists
- `retrieval-<yyyyMMdd-HHmmss>.json`: the same, machine-readable, with every question's top 5 hits and scores

Neither holds document text, embeddings, endpoints or keys.

## questions.json

```json
{ "id": "en-02", "language": "en", "question": "My flight lands at 1 am, how do I get my key?",
  "accepted": [ { "file": "en/check-in-guide.md", "section": "Late arrival" },
                { "file": "de/check-in-anleitung.md", "section": "Späte Anreise" } ] }
```

- `file` is relative to `scripts/demo-documents`, `section` is the heading exactly as in the file.
- A hit counts as correct when its file and section are one of the accepted pairs. The matching section in the other
  language is accepted too, because both documents say the same.
- `"accepted": []` marks a question the documents cannot answer; the ideal result is that nothing is returned.
- Run with `--validate` after editing: it fails on a section that does not exist.
