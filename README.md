# Folioform

**Ask your notes what to study next.**

Created by **[Marsel Otska](https://github.com/MarselOtska)** · [marselotska@gmail.com](mailto:marselotska@gmail.com) · [LinkedIn](https://www.linkedin.com/in/marselotska/)

I built Folioform to explore how students can compare lecture notes with a syllabus. I rebuilt the backend in C# and .NET 10, designed the React workspace, and added multi-format document processing, background indexing and session-scoped retrieval. The project builds on [Notes-RAG-Model](https://github.com/abhinavpingle06/Notes-RAG-Model) by Abhinav Pingle.

Upload your syllabus and up to three sets of notes. Ask which exam topics your lectures covered, then follow up with “Give me a practice question on the part I missed.”

[**v0.2.1 release**](https://github.com/MarselOtska/folioform/releases/tag/v0.2.1) · [Run locally](#7-run-it) · [Supported formats](#4-supported-formats) · [Verification](#8-verification) · [Security](SECURITY.md) · [Reuse terms](LICENSE)

![Folioform desktop workspace with notes and syllabus uploads and a question field](docs/screenshots/workspace.png)

## From course files to conversation

Mix PDFs, Word documents, slides, text, Markdown, CSV and HTML in the same session. Each file can be up to 10 MB. Use selectable text for PDFs.

[![Desktop conversation with a sample biology question](docs/screenshots/chat-1440.png)](docs/screenshots/chat-1440.png)

<p align="center">
  <img src="docs/screenshots/mobile.png" width="38%" alt="Mobile upload workspace" />
  &nbsp;&nbsp;
  <img src="docs/screenshots/chat-390.png" width="38%" alt="Mobile follow-up conversation" />
</p>

The screenshots show the current frontend build. Chat examples use a simulated response.

## Workspace design

The desktop view pairs a cobalt book cover with a writing area. On phones the cover moves above the form. Choose **Exam prep**, **Summarize** or **Quiz me** to start with an editable question. A failed upload keeps your selections and question available for another attempt.

Newsreader and DM Sans load locally. The astronomy book is an original Blender render with a typeset spread and a lunar image from the Clementine mission ([NASA/JPL, PIA00302](https://images.nasa.gov/details/PIA00302)). A compressed WebP keeps the 3D rendering work out of the browser. The interface respects reduced-motion preferences. After running `npm ci` in `web/`, open the [design reference](taste/folioform/index.html) locally to explore typography, colors, controls and the early book prototype.

## Tech stack

| Layer | Technology | Role |
|---|---|---|
| Interface | React 18, TypeScript, Vite | Uploads, Markdown answers and follow-up questions |
| API and worker | C#, ASP.NET Core 10, .NET Worker Service | Validate uploads and process documents in the background |
| Files and sessions | Amazon S3, Redis | Store documents, queue jobs and track conversations |
| Retrieval | Hugging Face TEI, Qdrant, Jina | Embed text, find related passages and rerank matches |
| Answers | Groq | Generate responses from retrieved course material |
| Deployment | Docker Compose, nginx | Run services and route browser requests |

Folioform reworks [abhinavpingle06/Notes-RAG-Model](https://github.com/abhinavpingle06/Notes-RAG-Model) with a .NET backend and a redesigned React workspace.

## 1. What the original does (reverse engineered)

Three runtimes, one browser app:

```
React (Vite)  --/express/*, /api/*-->  nginx
                                         |
                    +--------------------+-------------------+
                    v                                        v
          Express gateway (Node)                  FastAPI "AI service" (Python)
          multer 5 MB, S3 put, BullMQ enqueue     /api/upload  ingest one PDF
          /express/result  (poll)                 /api/chat    retrieve + answer
          /api/chat -> AI service                 pypdf / docling -> chunks
                    |                             HF embeddings (in-process)
                    v                             Qdrant (vectors, TTL 86400 s)
          BullMQ worker (Node)  --POST /api/upload-->  Jina rerank (HTTP)
                                                       Groq gpt-oss-120b (LLM)
          Redis: BullMQ queue, user:{sid} tracking hash, session:{sid}:chats list
```

Retrieval, as implemented in `app/rag/vectorstore.py`:

1. Similarity search in Qdrant filtered by `session_id` and `expires_at > now`, `k = 7`, score floor `0.67`.
2. An LLM classifies the question as definition, list, explain, difference or code.
3. The class picks the rerank top-k: 2, 2, 5, 2, 4 (other: 3).
4. Jina reranks the survivors; non-positive relevance is dropped.
5. The chat prompt (`RAG_PROMPT_TEMPLATE`) gets the last conversation turns, the chunks and the question.
6. The Groq model answers under `AGENT_PROMPT`, and the turn is appended to Redis with a 3600 s TTL.

Infrastructure seen in the repo but not rebuilt: 30 Terraform files (ECS, ALB, ECR, Cloud Map,
CloudWatch, Cloudflare Pages and S3 hosting), a Jenkinsfile that pushes three images to ECR, and
`env_secrets.py` / `backend/load_secrets.js`, which pull secrets from Infisical using AWS IAM auth.

## 2. Mapping: original to .NET

| Original | .NET project | Notes |
|---|---|---|
| Express `index.js`, routes `/express/upload`, `/express/result/:id`, `/api/chat` | `src/NotesRag.Api/Program.cs` | Preserves the original HTTP contract. |
| FastAPI `main.py`, `/api/upload`, `/api/chat` | merged into the API | One service instead of two, so the nginx upstreams collapse to `api:8080`. |
| BullMQ `worker.js` | `src/NotesRag.Worker` (`IngestionWorker`) | Redis list queue with `CONCURRENCY` consumers and an hourly expired-vector cleanup. |
| `app/rag/engine.py`, `vectorstore.py` (search logic) | `Core/Rag/RagService.cs`, `QueryPlanner.cs` | Same k mapping, score floor and prompt flow. |
| `app/rag/chunker.py` (LangChain splitter) | `Core/Rag/TextChunker.cs` | Recursive splitter, separators `\n\n`, `\n`, ` `, `""`, 1000 / 150. |
| `app/core/config.py` prompts | `Core/Rag/RagPrompts.cs` | Generated from the Python source, so the text is verbatim. |
| `app/rag/rereanker.py` (Jina) | `Infrastructure/Providers/JinaReranker` | Same endpoint, model and filtering. |
| `app/rag/embeddings.py` (sentence-transformers in-process) | `TeiEmbeddingProvider` | Calls a text-embeddings-inference server, so no Python runtime is needed. |
| `app/rag/loader.py` (pypdf) and `app/utils/pdf_to_markdown.py` (Docling) | `DocumentTextExtractor` | Extracts text per file type. The Docling OCR, layout and table path is not rebuilt. |
| `langchain-groq` + `create_agent` | `GroqChatClient` | Direct OpenAI-compatible HTTP call. The agent was a single model call. |
| `langchain-qdrant` | `QdrantVectorStore` | Official `Qdrant.Client`, cosine distance, payload indexes on `session_id` and `expires_at`. |
| Redis `user:{sid}`, `session:{sid}:chats` | `RedisSessionStore` | Same key names, field names and TTLs. |
| boto3 / `@aws-sdk/client-s3` | `S3FileStorage` | Same bucket key layout, `upload/{sid}/{ms}-{name}`. |
| Infisical secret loading | not rebuilt | Configuration comes from environment variables. Wiring the Infisical SDK in is a small follow-up. |

Core stays free of framework and vendor code. Everything external sits behind a port in
`Core/Abstractions/Ports.cs`, so the RAG logic is tested with fakes.

## 3. Defects found in the original

Found by reading the code. I did not execute the Python or Node services, so treat items marked
*inferred* as strong suspicions until they are reproduced.

1. **Chat is broken once any chunk survives retrieval** (`app/rag/rereanker.py`, `vectorstore.py`).
   `Reeranker.__init__` calls `rerank_chunks` and discards its return value, and never sets
   `ranked_chunks`. `VectorStore.search` then reads `reranked.ranked_chunks`, which raises
   `AttributeError`. The reranker also reads `item["document"]` from results that carry `point`.
2. **`with_structured_output` is called on the `create_agent` result** (`vectorstore.py`). *Inferred:*
   that object is a compiled graph without that method, so classification fails too.
3. **Upload success is reported before storage succeeds** (`backend/index.js`). S3 failures are logged and
   the job is still enqueued. The client gets `success`, and the failure shows up later in the worker.
4. **Unknown sessions report success** (`backend/index.js`, `/express/result/:id`). `HGETALL` on a
   missing key returns `{}`, so `0 === 0` and the endpoint answers `success`. Failed jobs never increment
   `processed_pdf`, and the backend never returns `failed`. The frontend polls for 5 minutes and then stops
   silently, because its timeout `setError` line is commented out.
5. **File-size mismatch** (`frontend/.../DocumentUpload.tsx` vs `backend/index.js`). The UI promises 10 MB
   per PDF. Multer enforces 5 MB, so 5 to 10 MB files fail with a generic message.
6. **Frontend image does not build** (`frontend/Dockerfile`). `COPY package*.json /.` puts the manifests in
   `/`, not `/app`, so `npm ci` finds no `package.json`.
7. **`/api/upload` `finally` can crash** (`main.py`). `local_path` is referenced in `finally` even when the
   failure happened before it was assigned, which raises `UnboundLocalError` and hides the real error.
8. **Legacy `/query` endpoint is dead.** It posts to `localhost:3000/upload`, a route that does not exist,
   hardcodes session `"202"`, and never returns an answer.
9. **Malware scanning is disabled.** `scanFile` (ClamAV) is commented out in the upload route.
10. **Dead code.** `RAGEngine.generate_answer`, `cleanup_expired` (never scheduled), `groq_models_checker.py`,
    `evals/`, and the `/api/eval` route. The README also describes Redis Vector Store, `app.main:app` and
    FAISS, none of which the current code uses.

Items 1, 3, 4, 5 and 6 are fixed in the rebuild by design. Item 2 cannot occur, because the rebuild calls the
LLM directly.

## 4. Supported formats

Accepted uploads: `.pdf`, `.docx`, `.pptx`, `.txt`, `.md`, `.markdown`, `.csv`, `.html`, `.htm`.
The list lives in `Core/Documents/SupportedDocuments.cs` and `web/src/utils/supportedFormats.ts`. Keep them in sync.

| Type | How text is read |
|---|---|
| PDF | PdfPig text layer. No OCR, so scanned pages yield no text. |
| DOCX | `word/document.xml` paragraphs. Headers, footers, footnotes and comments are not read. |
| PPTX | `ppt/slides/slideN.xml`, in slide order. Speaker notes are not read. |
| TXT, MD, CSV | Decoded as text, BOM respected. |
| HTML | Scripts, styles and tags removed, entities decoded. |

Images (PNG, JPG) are rejected. Reading them needs OCR, which this stack does not include.
Each office part is capped at 50 MB uncompressed, to limit zip bombs. The 10 MB per-file upload limit still applies.

## 5. Behaviour changes on purpose

- Upload failures mark the session failed and return a JSON error, so the poll ends with a real message.
- Unknown sessions return `404` with `status: "unknown"`, not `success`.
- Failed jobs report `status: "failed"` and a short, user-facing reason. Stack traces stay in the log.
- Redis job queue, chat history and tracking keys keep the original names and TTLs.
- Qdrant payloads are flat (`page_content`, `session_id`, `expires_at`), not LangChain's nested `metadata.*`.
  Existing vectors from the Python service are not readable by this build.
- The per-file limit is 10 MB, matching the frontend.
- Expired vectors are deleted hourly by the worker.

## 6. Layout

```
NotesRag.slnx
src/
  NotesRag.Core/            domain, ports, chunker, query planner, RAG service, ingestion pipeline, prompts
  NotesRag.Infrastructure/  S3, PdfPig, TEI, Jina, Groq, Qdrant, Redis adapters + DI
  NotesRag.Api/             minimal API (/express/upload, /express/result/{id}, /api/chat, /health)
  NotesRag.Worker/          background consumer for ingestion jobs
tests/NotesRag.Tests/       unit tests + two integration tests gated by env vars
web/                        Folioform React workspace, nginx now proxies /express and /api to the API
docker-compose.yml          web, api, worker, redis, qdrant, embeddings (TEI)
```

## 7. Run it

**Local evaluation only.** Use synthetic files. The app has no account authentication. Files are stored in S3 and external providers may receive document excerpts. The stack binds to localhost by default. Read [Security and data handling](SECURITY.md) before starting.

You need Docker Compose, a private S3 bucket, AWS credentials, and Groq and Jina API keys. Provider charges may apply. The screenshots use simulated answers. You can review the interface without connecting services by running `npm ci` and `npm run dev` in `web/`. Uploads and chat require the backend.

```bash
cp .env.example .env        # fill in Llm__ApiKey, Reranker__ApiKey, Storage__Bucket, AWS credentials
docker compose up --build
# app: http://localhost  |  API: http://localhost:8000  |  embeddings: http://localhost:8081
```

Config keys use the .NET `Section__Key` convention. See `.env.example`.

Local development without Docker:

```bash
dotnet run --project src/NotesRag.Api
dotnet run --project src/NotesRag.Worker
```

## 8. Verification

Run on this machine (.NET SDK 10.0.102, Docker, Redis 8.10.3, Qdrant latest):

| Check | Result |
|---|---|
| `dotnet build NotesRag.slnx` | 0 errors |
| `dotnet test` without env vars | 35 reported as passed (33 exercised, 2 integration tests return early) |
| `dotnet test` with `NOTESRAG_QDRANT_HOST` and `NOTESRAG_REDIS` | 27 passed, including the 2 integration tests |
| PDF extraction with a three-page fixture | Text stays in order and the blank middle page is skipped |
| HTTP upload validation with vector-store startup disabled in a temporary build | All nine filename extensions passed validation before an unsupported second file triggered HTTP 400. Storage and processing were outside this check. |
| Qdrant integration: session isolation, expiry filter, 0.67 floor, delete | passed against real Qdrant |
| Redis integration: pending to success, failed, unknown, FIFO queue | passed against real Redis |
| `docker compose config` | parses (`.env` is optional) |
| Frontend `npm run build` (tsc + vite) | passes |
| API over HTTP: `/health`, `/express/result/{unknown}` (404), chat 200 with history, validation 400s | as expected |
| API: chat history written to Redis with original field names and TTL ~3600 s | confirmed |
| API: upload where S3 fails returns 500 JSON, and the poll then returns `failed` with a message | confirmed |
| Worker: job from the queue, S3 failure, session marked `failed` | confirmed |

Smoke tests used a stdlib stub for the embeddings, Groq and Jina endpoints (chunked request bodies handled).

**Not verified here:**

- A real S3 upload and the full ingest path (PDF to chunks to embeddings to Qdrant to answer). The sandbox has no
  AWS credentials or Groq/Jina keys. The chunker, the pipeline and the Qdrant adapter are covered by unit and
  integration tests, but not as one run.
- PDF extraction quality versus Docling, and whether TEI with the chosen model reproduces the original's
  retrieval quality. Compare on `evals/` questions before relying on it.
- The Docker images were not built (the compose file parses, but `docker compose build` was not run).
- The Python evaluation harness and the Terraform stack were not ported.

## 9. Choices to review

- **Embedding model.** The original reads `EMBEDDING_MODEL_NAME` from the environment, and the repo never
  states the model. `EMBEDDING_MODEL_ID` defaults to `sentence-transformers/all-MiniLM-L6-v2`, which is a
  guess. Set the model you used before.
- **Scanned documents.** Without OCR, scanned PDFs and images produce no text and fail with "has no extractable text".
  The original's advanced path (Docling OCR) would have handled them.
- **HTML** is stripped with regular expressions, not an HTML parser. Badly malformed pages may leave stray text.
- **PdfPig version.** NuGet has no stable release of `UglyToad.PdfPig`, so the project pins the latest prerelease.
- **Malware scanning.** Still off, as in the original. The hook point is in the API upload loop.
- **Frontend.** Kept as-is. Moving it to another stack was not part of the rebuild.


## Authorship and reuse

Folioform was created by **Marsel Otska**. For recruiting, collaboration or permission to reuse original work, email [marselotska@gmail.com](mailto:marselotska@gmail.com). Original contributions are reserved under the [project terms](LICENSE). Upstream materials retain their [third-party licenses](THIRD_PARTY_NOTICES.md).
