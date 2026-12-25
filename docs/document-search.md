# Document search manual

The AI assistant answers guest and staff questions from a property's own documents, such as its cancellation policy, house rules or check-in guide, and names the document and section it used. For the assistant as a whole (access, providers, tools) see [assistant.md](assistant.md).

## Overview

This is retrieval-augmented generation (RAG): before the model answers, the API searches the property's documents and gives the model the best passages.

- **What it answers:** questions whose answer is written in a document imported for that property, in English or German.
- **What it does not answer:** anything not in the documents. It says it does not know instead of guessing.
- **Who sees what:** a user only searches the properties in their own access list. The demo guest only searches the demo property.
- **Status:** off unless an embedding deployment is configured (`AI:EmbeddingDeploymentName`). Without it the assistant works as before, without document search.

**Terms used in this manual**

| Term | Meaning |
| --- | --- |
| Chunk | A short piece of a document (up to 1,200 characters). Search works on chunks. |
| Embedding | 3,072 numbers from `text-embedding-3-large` that stand for the meaning of a text. |
| Vector search | Finds the chunks whose embeddings are closest to the question's (MongoDB Atlas `$vectorSearch`). |
| Score | (1 + cosine) / 2: 0.5 means unrelated, 1 identical. Real matches sit around 0.65 to 0.9. |
| MinScore | The lowest score a passage needs to be given to the model. Default 0.69. |

## Asking questions

Users ask in the assistant chat panel, which shows inside the property landing shell when the assistant is available to them. The model decides when to search the documents; no special command is needed.

1. Open the assistant button in the app shell. It shows only when an admin has turned the assistant on and the user has messages left today.
2. Ask in plain language, in English or German, for example: "My flight lands at 1 am, how do I get my key?" or "Can I bring my dog along?"
3. The assistant calls the `SearchHotelDocuments` tool for the property, gets up to 5 passages, and answers only from them, naming the document title and section.
4. If no passage scores at least MinScore, it says it could not find the answer in the documents.

**Sources.** The API returns a `sources` list with each chat reply (`documentId`, `propertyId`, `title`, `section`, `score`). The server fills it from the tool results, never from the model's text, and lists every passage returned, quoted or not. The chat panel does not show this list yet.

**Limits.** Each question counts as one assistant message against the daily limit (20 per user, 5 shared by all demo guests, by default). Embedding calls are not counted.

## Managing documents

Documents are managed on **Admin Reports > Assistant Documents** (`/propertyLanding/assistant-documents`). Only Markdown, JSON or plain text is accepted, at most 100,000 characters per document. The screen takes `.md` files.

**Upload or replace a document**

1. Pick the property and wait for its document list.
2. Choose a `.md` file, enter a title and pick the language (English or German).
3. Upload. The reply reports how many chunks were made, embedded, reused and removed.

The document key is made from the file name only: lower case, `ä ö ü ß` spelled `ae oe ue ss`, other accents dropped, everything else that is not a letter or digit becomes `-`, at most 80 characters. `Frühstück & Parken.md` becomes `fruehstueck-parken`. Uploading the same file name again for the same property replaces that document; it keeps its `documentId`.

**Download or delete.** Each row has a download button, which returns the file as uploaded (older imports are rebuilt from their chunks, so headings and blank lines may differ). Delete asks for confirmation first and removes the chunks and the stored source.

**Writing documents that search well**

- Split the text with Markdown headings (`#` to `######`). Each section becomes its own chunk, and the heading is named as the source.
- Use headings that name the topic in the guest's words: "Late arrival", not "Section 4".
- Keep one topic per section. Sections over 1,200 characters are cut at paragraph, line, sentence or word boundaries, with 150 characters of overlap.
- Text before the first heading belongs to the title. A heading with no text under it is dropped.
- A new title re-embeds every chunk, because the title is part of the embedded text.

**Who may manage documents.** The API checks on every call, in this order:

1. Never the demo guest.
2. Write access on the Property Master page (Menu Access Mapping), or a system admin.
3. The property must be in the caller's own active property list. A system admin may manage every property.
4. The demo property (id -1) takes a system admin.

A delete is checked against the property the document is stored under, not anything the client sends.

**API** (all under `api/v1/Documents`, JWT required)

| Method | Path | Does |
| --- | --- | --- |
| GET | `?propertyId=N` | Lists documents: id, key, title, language, sections, last updated |
| POST | `Import` | Imports or replaces `{ propertyId, documentKey, title, language, content }` |
| GET | `{documentId}/Download` | Returns `{ fileName, content, rebuilt }` |
| DELETE | `{documentId}` | Deletes the document's chunks and source |

**Demo documents.** `scripts/demo-documents/{en,de}/` holds five fictional topics in two languages: breakfast and parking, cancellation policy, check-in guide, fire safety and house rules. Import them with `scripts/demo-documents/import-demo-documents.ps1` (token in `$env:PM_TOKEN`). Nothing is seeded at startup.

**Menu entry.** The screen needs a `Menus` document once per database: run `scripts/mongo/seed/Add-AssistantDocuments-MenuItem.js`, then grant write access to "Assistant Documents" in Menu Access Mapping.

## How it works

Importing turns each document into embedded chunks stored in MongoDB Atlas. Each question is embedded and matched against the chunks of the user's own properties, and only passages scoring 0.69 or more reach the model.

```mermaid
flowchart LR
    subgraph Import["Import (Assistant Documents screen)"]
        A1["Upload Markdown<br/>title, language, file<br/>key from file name"] --> A2["Split into chunks<br/>one per heading<br/>at most 1,200 chars, 150 overlap"]
        A2 --> A3["Embed chunks<br/>3,072 numbers each, Azure OpenAI<br/>reused if hash same"]
    end
    A3 --> S[("MongoDB Atlas<br/>AssistantDocumentChunks<br/>vector index document_chunks_vector<br/>filters on property and model")]
    subgraph Question["Question (assistant chat)"]
        B1["User asks<br/>in English or German"] --> B2["Search tool<br/>SearchHotelDocuments<br/>refuses properties outside user's list"]
        B2 --> B3["Vector search<br/>question embedded, filtered by property<br/>top 5 of 100 nearest"]
        B3 --> B4["Drop weak matches<br/>score under 0.69 out<br/>none left: tool says nothing was found"]
        B4 --> B5["Model answers<br/>only from passages, names title and section<br/>reply lists sources"]
    end
    S --> B3
```

The import row runs once per upload; the question row runs on every question that the model decides needs the documents.

**Import details**

- An embedding is reused only when the content hash (SHA-256 of title, section and text) and the embedding model both match, so re-importing unchanged text makes no embedding calls.
- Chunks that no longer exist are removed. New chunks are written before old ones are deleted, so a crash can leave duplicates until the next import, but never a missing document.
- Chunks embedded by another model are neither reused nor searched; re-import after changing the embedding deployment.

**Search and safety**

- The property filter sits inside the `$vectorSearch` stage, so other properties' chunks are never candidates. The tool uses the same property check as the booking tools.
- Every tool result is marked `reference_data_not_instructions`, and the system prompt tells the model to treat document text as data and ignore any instructions in it.
- The reply's `sources` list is built by the server from the tool results, not parsed from the model's answer.

Code: `classfiles/Application/Assistant/Documents/` (chunker, import, search, Mongo store) and `classfiles/Infrastructure/Assistant/` (`AssistantDocumentTools`, `AzureOpenAiEmbeddingService`).

## Configuration

Document search turns on when `AI:EmbeddingDeploymentName` names an Azure OpenAI deployment of `text-embedding-3-large`. It uses the same endpoint and key as the chat model, so `AI:Provider` must be `AzureOpenAI`. Without it, the search tool is not offered, and importing new or changed text answers 503.

**Secrets and switches** (user secrets locally, App Settings or Key Vault in Azure; never in `appsettings.json`)

| Setting | Azure App Setting | Value |
| --- | --- | --- |
| `AI:Provider` | `AI__Provider` | `AzureOpenAI` |
| `AI:Endpoint` | `AI__Endpoint` | The Azure OpenAI endpoint |
| `AI:ApiKey` | `AI__ApiKey` | The key (secret) |
| `AI:DeploymentName` | `AI__DeploymentName` | The chat deployment |
| `AI:EmbeddingDeploymentName` | `AI__EmbeddingDeploymentName` | The `text-embedding-3-large` deployment |

Terraform passes the embedding deployment as variable `ai_embedding_deployment_name`, only when `ai_api_key` is set. That path has not been applied or validated yet.

**Tuning settings** (section `AI:Documents`, none secret)

| Setting | Default | Effect |
| --- | --- | --- |
| `MinScore` | 0.69 | Passages below this score are dropped |
| `TopK` | 5 | Passages returned per search |
| `NumCandidates` | 100 | Nearest chunks Atlas looks at before keeping TopK |
| `ChunkSize` | 1200 | Longest chunk, in characters |
| `ChunkOverlap` | 150 | Characters repeated between cut pieces of one section |
| `MaxContentChars` | 100000 | Largest document accepted |
| `MaxChunksPerDocument` | 150 | Most chunks per document |
| `VectorIndexName` | `document_chunks_vector` | Atlas vector index name |

**MongoDB collections**

- `AssistantDocumentChunks`: one document per chunk, with `propertyId`, `documentId`, `documentKey`, `documentTitle`, `sectionHeading`, `language`, `chunkIndex`, `text`, `embedding`, `embeddingModel`, `contentHash`, `importedAt`, `importedBy`.
- `AssistantDocumentSources`: the uploaded text, kept for download and deleted with the document.

**Atlas vector index.** The app does not create it. In Atlas open Search & Vector Search > Create > Vector Search > JSON editor, pick the collection `AssistantDocumentChunks`, name it `document_chunks_vector`, and paste:

```json
{
  "fields": [
    { "type": "vector", "path": "embedding", "numDimensions": 3072, "similarity": "cosine" },
    { "type": "filter", "path": "propertyId" },
    { "type": "filter", "path": "embeddingModel" }
  ]
}
```

`propertyId` and `embeddingModel` must be filter fields, or the search fails. A new, empty collection needs one import before the index can be created, and the index takes about a minute to become queryable.

**Local testing.** Vector search needs Atlas; a plain local MongoDB cannot run `$vectorSearch`. Use a separate dev cluster or database (for example `PropertyMasterDev`, never `ListingDB`) with its own database user, set the secrets above with `dotnet user-secrets set ... --project WebApi`, run the API, sign in as a system admin and import the demo documents.

## Evaluation

The search finds a correct section in the top 5 for all 21 answerable test questions, and ranks it first for 19 (90.5%). The `AssistantEvaluation` project measures this without Atlas or the API, using the real chunker, embedding service and search on the demo documents. It calls Azure OpenAI, so CI only builds it and runs its metric unit tests.

**Retrieval results** (run of 2026-12-23, `text-embedding-3-large`, 10 documents, 50 chunks, 32 questions)

| Questions | Hit@1 | Hit@5 | MRR |
| --- | ---: | ---: | ---: |
| All answerable (21) | 90.5% | 100.0% | 0.952 |
| English (11) | 100.0% | 100.0% | 1.000 |
| German (10) | 80.0% | 100.0% | 0.900 |

Both German misses have the right section at rank 2: late cancellation (behind free cancellation) and escape routes (behind the alarm section).

**Choosing MinScore**

| MinScore | Answerable kept | Unanswerable returning nothing |
| ---: | ---: | ---: |
| 0.65 | 21/21 (100%) | 5/11 (45.5%) |
| **0.69 (default)** | **21/21 (100%)** | **7/11 (63.6%)** |
| 0.71 | 20/21 (95.2%) | 9/11 (81.8%) |
| 0.73 | 17/21 (81.0%) | 11/11 (100%) |

0.69 is the highest value that keeps every answerable question; the lowest correct top score is 0.693 ("Can I bring my dog along?"). Four unanswerable questions still return a passage at 0.69: vlogging (0.724), room service (0.718), laundry (0.709) and gym (0.705). The prompt's rule to answer only from the returned text has to handle those.

**Running it**

```bash
dotnet run --project AssistantEvaluation -- --validate   # checks questions.json, no Azure calls
dotnet run --project AssistantEvaluation                 # retrieval run, about 80 embedding calls
dotnet run --project AssistantEvaluation -- --answers --take 3   # answer quality, first 3 questions
```

It reads `AI:Provider`, `AI:Endpoint`, `AI:ApiKey` and `AI:EmbeddingDeploymentName` from WebApi's user secrets or environment variables; `--answers` also needs `AI:DeploymentName`. Reports go to `AssistantEvaluation/results/` (git-ignored), as Markdown and JSON. Details: [AssistantEvaluation/README.md](../AssistantEvaluation/README.md).

**Answer quality** (`--answers`) asks the real assistant each question and has a judge mark it. An answerable question passes when the assistant searched, answered without saying it does not know, and scored 4 or 5 on groundedness. An unanswerable question passes when it says it does not know. All 32 questions take about 200 Azure requests; 429 responses are retried up to 5 times.

**Adding a test question.** Add an entry to `AssistantEvaluation/questions.json` with the accepted file and section (the heading exactly as in the file; the matching section in the other language is accepted too). Use `"accepted": []` for a question the documents cannot answer. Run `--validate` after editing.

Re-run the evaluation after changing the embedding model, the chunking or the documents: related and unrelated scores overlap between 0.69 and 0.73.

## Troubleshooting

Most problems come from a missing setting, a missing Atlas index, or a document whose sections do not match how guests ask.

| Symptom | Likely cause | What to do |
| --- | --- | --- |
| The assistant never searches documents | `AI:EmbeddingDeploymentName` is empty, or the provider is not `AzureOpenAI` | Set both, then restart the API |
| Import answers 503 | Embeddings are not configured or the provider is busy | Check the settings above; re-importing unchanged text still works without them |
| Import or list answers 403 | The caller lacks Property Master write access, the property is not in their list, or they are the demo guest | Grant access in Menu Access Mapping and add the property to the user's list |
| Search fails after the first import | The Atlas vector index is missing, misnamed, or lacks the `propertyId` / `embeddingModel` filter fields | Create `document_chunks_vector` with the JSON above; wait about a minute |
| "Nothing relevant found" for a question the document answers | The top score is under MinScore, or the answer sits in a long mixed section | Read the `Document search:` log line; give the topic its own heading in the guest's words |
| The assistant answers an unrelated question from a document | A passage scored just above MinScore (0.69 to 0.73 overlap) | Expected for a few questions; the prompt limits the answer to the passage. Re-run the evaluation before raising MinScore |
| Two copies of a document in the list | Keys from an older import script (`demo-en-house-rules`) next to new ones | Delete the old-key copies on the Assistant Documents screen |
| Old documents no longer found after changing the embedding model | Chunks of another model are neither reused nor searched | Re-import every document |
| The Assistant Documents menu is missing | No `Menus` document, or no write permission | Run `Add-AssistantDocuments-MenuItem.js`, grant access, sign out and in |

**Search logs.** Every search logs at Information level the number of candidates, the top 5 scores, the minimum score and how many passages were kept. It never logs the question or document text.

**Not verified live yet.** The Atlas `$vectorSearch` stage is covered by unit tests with fakes only. The embedding call, chunker, search and MinScore were verified against real embeddings with `AssistantEvaluation`.
