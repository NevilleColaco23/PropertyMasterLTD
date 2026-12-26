using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PropertyMaster.Application.Assistant;
using PropertyMaster.AssistantEvaluation;
using PropertyMaster.Infrastructure.Assistant;

// Measures how well the assistant's document search finds the right section for a question.
// Exit codes: 0 done, 1 embeddings (or, with --answers, the chat deployment) not configured, 2 bad input (questions.json,
// demo documents, arguments), 3 embedding provider error.
// --validate checks questions.json against the demo documents without calling Azure.
// --answers asks the real assistant every question and has a judge mark the answers (see README.md);
// --only en-01,en-07 and --take 3 limit which questions it uses.
// --queries turns the sentences of query-sentences.json into Query Builder queries and compares them with the expected ones;
// --queries --validate only checks that file, without Azure. --take 3 uses the first 3 sentences.

const string WebApiUserSecretsId = "aspnet-MyWarehouse-E99EEC75-3176-485B-AAB4-5452F05E7109"; // same id as WebApi.csproj
const int EvaluationPropertyId = 1001; // the answers run shows it to the assistant as the demo hotel's id, so a plain positive number
const int EmbedBatchSize = 16; // as DocumentImportHandler
const int TopK = 5;

Console.OutputEncoding = Encoding.UTF8;
var validateOnly = args.Contains("--validate");
var answersMode = args.Contains("--answers");
var onlyIds = ArgValue("--only") is { } only ? QuestionSelection.ParseIds(only) : null;
int? take = null;
if (ArgValue("--take") is { } takeText)
{
    if (!int.TryParse(takeText, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return Fail(2, "--take needs a whole number, for example --take 3.");
    take = n;
}
if ((args.Contains("--only") && onlyIds is not { Count: > 0 }) || (args.Contains("--take") && take == null))
    return Fail(2, "--only needs question ids (--only en-01,en-07) and --take a number (--take 3).");
var queriesMode = args.Contains("--queries");
if (queriesMode && (answersMode || onlyIds != null)) return Fail(2, "--queries cannot be combined with --answers or --only.");
if (!answersMode && !queriesMode && (onlyIds != null || take != null)) return Fail(2, "--only and --take are for --answers runs.");

var repoRoot = FindRepoRoot();
if (repoRoot == null) return Fail(2, "Could not find the repository root (testAngularAPI.sln). Run this from inside the repository.");

// Settings: WebApi's user secrets plus environment variables (AI__Provider, AI__ApiKey, ...). Values are never printed.
var configuration = new ConfigurationBuilder()
    .AddUserSecrets(WebApiUserSecretsId)
    .AddEnvironmentVariables()
    .Build();
var aiOptions = configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>() ?? new AssistantOptions();
if (queriesMode) return await RunQueriesAsync();

var documentOptions = new DocumentOptions();
configuration.GetSection(DocumentOptions.SectionName).Bind(documentOptions);
var configuredMinScore = documentOptions.MinScore;
documentOptions.MinScore = 0;   // keep every hit; thresholds are computed afterwards from the saved scores
documentOptions.TopK = TopK;

var embeddings = new AzureOpenAiEmbeddingService(Options.Create(aiOptions));
if (!validateOnly && !embeddings.IsConfigured) return Fail(1, $"Embeddings are not configured: {embeddings.NotConfiguredReason}.");
if (!validateOnly && answersMode && string.IsNullOrWhiteSpace(aiOptions.DeploymentName))
    return Fail(1, "The answers run needs the chat deployment: AI:DeploymentName is empty.");

// Questions and documents, checked before any Azure call
List<EvalQuestion> questions;
try { questions = LoadQuestions(Path.Combine(AppContext.BaseDirectory, "questions.json")); }
catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException) { return Fail(2, $"questions.json: {ex.Message}"); }

var documentsRoot = Path.Combine(repoRoot, "scripts", "demo-documents");
var documents = new List<(string File, string Title, string Language, IReadOnlyList<ChunkDraft> Drafts)>();
foreach (var language in new[] { "en", "de" })
{
    var folder = Path.Combine(documentsRoot, language);
    if (!Directory.Exists(folder)) return Fail(2, $"Missing folder scripts/demo-documents/{language}.");
    foreach (var path in Directory.GetFiles(folder, "*.md").OrderBy(p => p, StringComparer.Ordinal))
    {
        var content = File.ReadAllText(path, Encoding.UTF8);
        var title = TitleOf(content, Path.GetFileNameWithoutExtension(path));
        var drafts = DocumentChunker.Split(title, content, documentOptions.ChunkSize, documentOptions.ChunkOverlap);
        documents.Add(($"{language}/{Path.GetFileName(path)}", title, language, drafts));
    }
}

var sections = documents.SelectMany(d => d.Drafts.Select(c => new RankedHit(d.File, c.Section, d.Language, 0))).ToList();
var problems = questions.SelectMany(q => q.Accepted
        .Where(a => !sections.Any(s => RetrievalMetrics.IsCorrect(new EvalQuestion(q.Id, q.Language, q.Question, new[] { a }), s)))
        .Select(a => $"{q.Id}: no section \"{a.Section}\" in {a.File}"))
    .ToList();
if (problems.Count > 0) return Fail(2, "questions.json names sections that do not exist:\n  " + string.Join("\n  ", problems));

var chunkCount = documents.Sum(d => d.Drafts.Count);
Console.WriteLine($"{documents.Count} documents, {chunkCount} chunks, {questions.Count} questions ({questions.Count(q => q.Answerable)} answerable).");
List<EvalQuestion> selected;
try { selected = QuestionSelection.Apply(questions, onlyIds, take); }
catch (InvalidDataException ex) { return Fail(2, ex.Message); }
if (answersMode) Console.WriteLine($"Answers run: {selected.Count} question(s): {string.Join(", ", selected.Select(q => q.Id))}.");

if (validateOnly)
{
    Console.WriteLine("questions.json is valid. No Azure calls were made.");
    return 0;
}

Console.WriteLine($"Embedding model: {embeddings.ModelName}");
var store = new InMemoryDocumentChunkStore();
// The answers run waits and retries when Azure says 429; the retrieval run keeps failing fast (exit 3) as before
var retryingEmbeddings = answersMode ? new RetryingEmbeddingService(embeddings, Console.WriteLine) : null;
IEmbeddingService embedder = retryingEmbeddings ?? (IEmbeddingService)embeddings;
var search = new DocumentSearch(embedder, store, documentOptions, NullLogger<DocumentSearch>.Instance);
var results = new List<QuestionResult>();
try
{
    // Index: the real chunker's EmbeddedText, embedded by the real service, as the import does
    foreach (var doc in documents)
    {
        for (var i = 0; i < doc.Drafts.Count; i += EmbedBatchSize)
        {
            var batch = doc.Drafts.Skip(i).Take(EmbedBatchSize).ToList();
            var vectors = await embedder.EmbedAsync(batch.Select(b => b.EmbeddedText).ToList());
            if (vectors.Count != batch.Count || vectors.Any(v => v.Length != DocumentOptions.EmbeddingDimensions))
                return Fail(3, $"The embedding service returned an unexpected result for {doc.File} (expected {DocumentOptions.EmbeddingDimensions} numbers per text).");
            for (var j = 0; j < batch.Count; j++)
                store.Add(new DocumentChunk
                {
                    PropertyId = EvaluationPropertyId,
                    DocumentId = doc.File,
                    DocumentKey = Path.GetFileNameWithoutExtension(doc.File),
                    DocumentTitle = doc.Title,
                    SectionHeading = batch[j].Section,
                    Language = doc.Language,
                    ChunkIndex = batch[j].Index,
                    Text = batch[j].Text,
                    Embedding = vectors[j],
                    EmbeddingModel = embeddings.ModelName,
                    ContentHash = batch[j].ContentHash
                });
        }
    }
    Console.WriteLine($"Indexed {store.Count} chunks. {(answersMode ? "Asking the assistant..." : "Searching...")}");

    // Search: one call per question through the real DocumentSearch
    foreach (var q in answersMode ? new List<EvalQuestion>() : questions)
    {
        var hits = await search.SearchAsync(new[] { EvaluationPropertyId }, q.Question);
        results.Add(new QuestionResult(q, hits.Select(h => new RankedHit(h.DocumentId, h.Section, h.Language, h.Score)).ToList()));
    }
}
catch (AssistantProviderException ex)
{
    return Fail(3, $"Embedding provider error ({ex.Failure}): {ex.Message}");
}

if (answersMode)
    return await RunAnswersAsync();

if (results.All(r => r.Hits.Count == 0)) return Fail(3, "Every search came back empty. Check that the embedding deployment is text-embedding-3-large (3072 dimensions).");

var report = EvaluationReport.Build(results, embeddings.ModelName, documents.Count, chunkCount, TopK, configuredMinScore, DateTime.UtcNow);
var resultsDir = Path.Combine(repoRoot, "AssistantEvaluation", "results");
Directory.CreateDirectory(resultsDir);
var stamp = report.GeneratedAtUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
var markdownPath = Path.Combine(resultsDir, $"retrieval-{stamp}.md");
var jsonPath = Path.Combine(resultsDir, $"retrieval-{stamp}.json");
File.WriteAllText(markdownPath, report.ToMarkdown(), new UTF8Encoding(false));
File.WriteAllText(jsonPath, report.ToJson(), new UTF8Encoding(false));

Console.WriteLine();
Console.Write(report.ToConsoleSummary());
Console.WriteLine();
Console.WriteLine($"Full report: {markdownPath}");
Console.WriteLine($"             {jsonPath}");
return 0;

// The answers run: the real assistant with the production MinScore (the retrieval run searches with 0), then the judge
async Task<int> RunAnswersAsync()
{
    var answerOptions = new DocumentOptions();
    configuration.GetSection(DocumentOptions.SectionName).Bind(answerOptions);
    var answerSearch = new DocumentSearch(embedder, store, answerOptions, NullLogger<DocumentSearch>.Instance);

    var attemptTimeout = TimeSpan.FromSeconds(Math.Max(5, aiOptions.TimeoutSeconds));
    var chatHandler = new RetryOn429Handler("assistant chat", attemptTimeout, Console.WriteLine);
    var judgeHandler = new RetryOn429Handler("judge", attemptTimeout, Console.WriteLine);
    using var chatHttp = new HttpClient(chatHandler) { Timeout = Timeout.InfiniteTimeSpan };
    using var judgeHttp = new HttpClient(judgeHandler) { Timeout = Timeout.InfiniteTimeSpan };

    var chat = AssistantProviderFactory.Create(aiOptions, chatHttp);
    var harness = new AnswerHarness(chat, aiOptions, embedder, answerSearch, EvaluationPropertyId);
    var judge = new AnswerJudge(AnswerJudge.CreateClient(aiOptions.Endpoint!, aiOptions.ApiKey!, aiOptions.DeploymentName!, judgeHttp));

    var answers = await AnswerRunner.RunAsync(selected, harness, judge, Console.WriteLine);

    var calls = new AzureCallCounts(retryingEmbeddings!.Requests, chatHandler.Requests, judgeHandler.Requests,
        retryingEmbeddings.Retries + chatHandler.Retries + judgeHandler.Retries);
    var answerReport = new AnswerReport(DateTime.UtcNow, aiOptions.DeploymentName!.Trim(), embedder.ModelName, answerOptions.MinScore,
        questions.Count, answers, calls);

    var dir = Path.Combine(repoRoot!, "AssistantEvaluation", "results");
    Directory.CreateDirectory(dir);
    var answerStamp = answerReport.GeneratedAtUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    var md = Path.Combine(dir, $"answers-{answerStamp}.md");
    var json = Path.Combine(dir, $"answers-{answerStamp}.json");
    File.WriteAllText(md, answerReport.ToMarkdown(), new UTF8Encoding(false));
    File.WriteAllText(json, answerReport.ToJson(), new UTF8Encoding(false));

    Console.WriteLine();
    Console.Write(answerReport.ToConsoleSummary());
    Console.WriteLine();
    Console.WriteLine($"Full report: {md}");
    Console.WriteLine($"             {json}");
    return 0;
}

// The sentences run: the real suggester and the real checks of the API, with a fixed catalog and date. Needs no embeddings.
async Task<int> RunQueriesAsync()
{
    List<QuerySentence> sentences;
    try { sentences = QuerySentences.Load(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "query-sentences.json"), Encoding.UTF8)); }
    catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException) { return Fail(2, $"query-sentences.json: {ex.Message}"); }
    if (validateOnly)
    {
        Console.WriteLine($"query-sentences.json is valid: {sentences.Count} sentences. No Azure calls were made.");
        return 0;
    }
    if (aiOptions.Provider != AssistantProvider.AzureOpenAI || string.IsNullOrWhiteSpace(aiOptions.DeploymentName)
        || string.IsNullOrWhiteSpace(aiOptions.Endpoint) || string.IsNullOrWhiteSpace(aiOptions.ApiKey))
        return Fail(1, "The sentences run needs AI:Provider = AzureOpenAI, AI:Endpoint, AI:DeploymentName and AI:ApiKey.");

    if (take is { } n) sentences = sentences.Take(n).ToList();
    Console.WriteLine($"Turning {sentences.Count} sentences into queries...");
    // Each attempt has the 30 seconds of production; waiting after a 429 does not count
    var handler = new RetryOn429Handler("sentences", TimeSpan.FromSeconds(30), Console.WriteLine);
    using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    var suggester = new SemanticKernelQuerySuggester(AssistantProviderFactory.Create(aiOptions, http), Options.Create(aiOptions)) { TimeLimit = TimeSpan.FromMinutes(10) };

    var outcomes = await QuerySentences.RunAsync(sentences, suggester, Console.WriteLine);
    var markdown = QuerySentences.Report(outcomes, aiOptions.DeploymentName.Trim(), handler.Requests, DateTime.UtcNow);
    var dir = Path.Combine(repoRoot!, "AssistantEvaluation", "results");
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, $"queries-{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.md");
    File.WriteAllText(path, markdown, new UTF8Encoding(false));
    Console.WriteLine();
    Console.WriteLine(QuerySentences.Summary(outcomes));
    Console.WriteLine($"Azure requests: {handler.Requests}");
    Console.WriteLine($"Full report: {path}");
    return outcomes.All(o => o.Error != null) ? 3 : 0;
}

string? ArgValue(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
}

static int Fail(int code, string message)
{
    Console.Error.WriteLine(message);
    return code;
}

static string? FindRepoRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "testAngularAPI.sln"))) return dir.FullName;
    }
    return null;
}

// As the Assistant Documents screen: the first "# Heading", else the file name
static string TitleOf(string content, string fileName)
{
    var match = Regex.Match(content.TrimStart('\uFEFF'), @"^\s*#\s+(.+)$", RegexOptions.Multiline);
    var title = match.Success ? match.Groups[1].Value.Trim() : fileName;
    return title.Length > 200 ? title[..200] : title;
}

static List<EvalQuestion> LoadQuestions(string path)
{
    var questions = JsonSerializer.Deserialize<List<EvalQuestion>>(File.ReadAllText(path, Encoding.UTF8), new JsonSerializerOptions(JsonSerializerDefaults.Web))
                    ?? throw new InvalidDataException("the file is empty.");
    foreach (var q in questions)
    {
        if (string.IsNullOrWhiteSpace(q.Id) || string.IsNullOrWhiteSpace(q.Question)) throw new InvalidDataException("every question needs an id and a question.");
        if (q.Language is not ("en" or "de")) throw new InvalidDataException($"{q.Id}: language must be \"en\" or \"de\".");
        if (q.Accepted == null) throw new InvalidDataException($"{q.Id}: \"accepted\" is missing (use [] for a question the documents cannot answer).");
    }
    var duplicate = questions.GroupBy(q => q.Id).FirstOrDefault(g => g.Count() > 1);
    if (duplicate != null) throw new InvalidDataException($"the id {duplicate.Key} is used twice.");
    return questions;
}
