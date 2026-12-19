# Job-based Web Crawler

Submit a URL, crawl it asynchronously, and explore the result as a tree of pages. Each page shows its **Domain Link Ratio**: internal links divided by all outgoing links. Sites rendered client-side by JavaScript (React, Angular, Vue, Blazor WebAssembly, …) are detected and crawled in a headless browser.

| | |
|---|---|
| **Backend** | .NET 10 (LTS) · ASP.NET Core Minimal APIs · EF Core 10 + Npgsql · RabbitMQ.Client 7 · Polly (via `Microsoft.Extensions.Http.Resilience`) · AngleSharp · Playwright (headless Chromium) · OpenTelemetry |
| **Infrastructure** | PostgreSQL 18 · RabbitMQ 4.2 (quorum queues) · Docker Compose · Aspire Dashboard (OTLP) |
| **Frontend** | React 19 · Vite 8 · TypeScript (strict) · React Router · TanStack Query · zod · Vitest |
| **Quality** | 199 unit tests + 19 integration tests (Testcontainers, real PostgreSQL/RabbitMQ, real Chromium, local HTML, SPA, redirect, encoding, robots.txt and depth-race fixtures) · 61 frontend tests · Playwright end-to-end tests against the full stack · GitHub Actions |

> **Why .NET 10 instead of .NET 8:** the assignment names .NET 8. Support for .NET 8 ended on 10 Nov 2026, so a production service started today should use the current LTS, .NET 10. Nothing in the code depends on .NET 10–only features in a way that matters for the design: the C# features used are cosmetic, and `Guid.CreateVersion7` and `Base64Url` exist since .NET 9.

---

## Quick start

Requirements: Docker (Compose v2). Everything else runs in containers.

```bash
docker compose up --build
```

This starts the core stack: it crawls server-rendered HTML.

> **Sites built with React, Angular, Vue or Blazor need the Renderer.** Their HTML has almost no links until JavaScript runs, so the core stack finds only the start page. Job Details says so when it happens.

**JavaScript rendering** (the Renderer service with headless Chromium) is in a second compose file. Its image is the slowest to build and the browser needs up to 3 GB of RAM:

```bash
docker compose -f docker-compose.yml -f compose.rendering.yaml up --build
```

Without the Renderer, a job asked for `Auto` (or nothing) is stored and shown as `Never`, and `Always` is rejected with a validation error. The Start Crawl form replaces the rendering options with a note and the command above. When a crawled site turns out to be client-side rendered, Job Details explains why its links are missing and how to crawl it with rendering. The UI learns what the server can do from `GET /api/capabilities`.

| What | URL |
|---|---|
| **UI** | http://localhost:3000 |
| API + OpenAPI (Scalar UI) | http://localhost:8080/scalar · http://localhost:8080/openapi/v1.json |
| API health | http://localhost:8080/health/live · http://localhost:8080/health/ready |
| Worker / Renderer health | `docker compose port worker 8080` / `docker compose port renderer 8080`, then `/health/ready` (ports are ranges so the services can scale) |
| RabbitMQ management (crawler/crawler) | http://localhost:15672 |
| Traces, structured logs and metrics (Aspire Dashboard) | http://localhost:18888 |

You can scale out workers and renderers independently. Replicas compete for messages on their queue:

```bash
docker compose -f docker-compose.yml -f compose.rendering.yaml up --build --scale worker=3 --scale renderer=2
```

### Reviewing in 10 minutes

1. `docker compose up --build`, open http://localhost:3000.
2. **Start Crawl** with `https://books.toscrape.com/` (a sandbox made for scraping practice). With the defaults (depth 2, 200 pages) it finishes in a few seconds. **Job Details** polls the progress, then shows the tree. Every page has its Domain Link Ratio, HTTP status, and error if it failed.
3. Try `https://python.org/` with depth 1. It redirects to `www.python.org`, which the job records as its canonical host ("Starting domain: python.org → www.python.org"), so the site's links still count as internal.
4. **History** lists the jobs, newest first.
5. Open http://localhost:15672 (crawler/crawler) to see the queues, retry tiers and DLQs, and http://localhost:18888 for traces and structured logs with `JobId` on every line.
6. With rendering on (the second command above), crawl a client-side-rendered site, e.g. the Blazor WebAssembly blog `https://alvinashcraft.com/` with depth 2 and 40 pages. Its server HTML is a "Loading…" shell with no links, so the job switches to the browser (the "JS rendered" badges; about 50 s with one renderer replica).
7. For the code, start with [Architecture](#architecture), [Event-driven design](#event-driven-design) and `CrawlPageStore`, the write transaction where idempotency, the page budget, shortest depth and job completion meet.

### Running locally without containers for the apps

```bash
docker compose up -d postgres rabbitmq
cd backend
dotnet run --project src/Crawler.Api      # http://localhost:8080 (applies migrations in Development)
dotnet run --project src/Crawler.Worker   # http://localhost:8081
dotnet run --project src/Crawler.Renderer # http://localhost:8082 (needs Chromium, see below)
cd ../frontend && npm ci && npm run dev    # http://localhost:5173 (proxies /api to :8080)
```

### Tests

```bash
cd backend && dotnet test            # unit + integration (integration needs Docker running;
                                     # the fixture installs Playwright's headless Chromium on first run)
cd frontend && npm test && npm run lint && npm run typecheck
```

End-to-end tests (Playwright) drive the UI against the running stack, which crawls the backend's HTML fixtures served by an extra container. `compose.e2e.yaml` adds that container and allows crawling its private address:

```bash
docker compose -f docker-compose.yml -f compose.e2e.yaml up -d --build
cd frontend && npx playwright install chromium && npm run e2e
```

---

## Architecture

```mermaid
flowchart LR
    UI[React SPA<br/>nginx] -->|/api| API[Crawl API<br/>Service A]
    API -->|job + root page + outbox row<br/>one transaction| DB[(PostgreSQL)]
    API -. outbox dispatcher .-> MQ{{RabbitMQ<br/>crawler.commands}}
    MQ -->|crawl-page| W[Crawl Worker<br/>Service B, N replicas]
    W -->|plain HTTP| WEB((Websites))
    W -->|page outcome + edges + child pages<br/>+ outbox rows, one transaction| DB
    W -. app shell detected:<br/>render-page via outbox .-> MQ
    MQ -->|render-page| R[Renderer<br/>Service C, M replicas]
    R -->|headless Chromium<br/>via SSRF-filtering proxy| WEB
    R -->|same idempotent write path| DB
    W & R -. outbox dispatcher .-> MQ
    W & R -->|transient failure| RQ[retry.1..3<br/>TTL queues per pipeline]
    RQ -->|TTL expiry| MQ
    W & R -->|poison / retries exhausted| DLQ[crawler.crawl-page.dlq<br/>crawler.render-page.dlq]
```

**Three deployable processes** share one solution:

```
backend/src
├── Crawler.Domain          entities, URL normalization, Domain Link Ratio, crawl scope (no dependencies)
├── Crawler.Application     use cases (create/cancel/query jobs, process a page), ports, DTOs, metrics
├── Crawler.Infrastructure  EF Core model + migrations, SQL write path, outbox, RabbitMQ (topology, consumer base
│                           with retry/DLQ routing), HTTP fetcher, SSRF guard, HTML parser + app-shell detector
├── Crawler.ServiceDefaults logging, OpenTelemetry, health endpoints (shared host setup)
├── Crawler.Api             Service A: REST API + `migrate` command
├── Crawler.Worker          Service B: plain-HTTP crawling (crawl-page queue), stalled-job watchdog
└── Crawler.Renderer        Service C: headless-Chromium crawling (render-page queue), browser pool, egress proxy
```

Dependencies point inwards. Domain depends on nothing. Application owns the interfaces (`IPageFetcher`, `IPageRenderer`, `ICrawlPageStore`, …), and Infrastructure implements them. API, Worker and Renderer are thin adapters. Only the Renderer depends on Playwright, and only its image contains a browser.

### Work distribution: one message per page

A job is not one big message. Each discovered page is its own `CrawlPageMessage`, which gives:

* **Horizontal scale and fairness:** pages of one job are crawled in parallel by every worker replica, and many jobs interleave.
* **Small units of failure:** a poison page or a slow site affects one message, not the whole job.
* **Simple idempotency:** the natural key is `(jobId, pageId)`, which is the page row itself.

Job completion is detected in the same transaction that records a page outcome. When `pages_processed == pages_total`, the job becomes `Completed`.

### JavaScript rendering: a separate Renderer service

Many sites build their links in the browser: the server returns an app shell (`<div id="root"></div>` plus a bundle) and JavaScript renders the content. A plain HTTP fetch sees no links there. Rendering every page in a browser would be correct but ~50× more expensive (1–5 s and hundreds of MB of RAM per page versus ~50 ms), so it is done only where needed, by a separate service that scales on its own:

* **Render mode per job** (`renderMode` in `POST /api/jobs`): `Auto` (default), `Always` or `Never`.
* **Auto:** the Worker fetches the page with plain HTTP as usual. If the HTML looks like an app shell *and* has at most `Crawl:Rendering:AutoMaxInternalLinks` (2) internal links, the page is not recorded. It is handed over to the Renderer instead, and the job remembers that the site is client-side rendered (`js_rendering_detected`). The job's later pages then go straight to the Renderer, without the wasted plain fetch. The app-shell detector (`AngleSharpLinkExtractor.DetectClientRendering`) looks for:
  * framework bootstrap scripts, e.g. `blazor.webassembly.js`;
  * an empty mount point (`#root`, `#app`, `#__next`, `#__nuxt`, `app-root`, `[ng-version]`, …);
  * a `<noscript>` asking to enable JavaScript on a page with almost no content;
  * scripts with almost no server-rendered text and no links.

  Server-side rendered apps (Next.js SSR, etc.) ship real links in their HTML and stay on the fast path.
* **Hand-over is transactional and idempotent:** `RequestRenderingAsync` stamps `crawl_pages.render_requested_at` (only once, only while `Pending`) and writes a `crawler.render-page.v1` outbox row in the same transaction. From then on, only a *rendered* result may complete that page, so a late plain-fetch duplicate cannot overwrite it.
* **The Renderer** consumes `crawler.render-page`. It loads the page in headless Chromium (Playwright), waits for the app to settle, serializes the DOM and runs the **same** pipeline as the Worker: link extraction, normalization, ratio, and the idempotent `CompletePageAsync` (with outbox for children). Each page is marked `fetch_mode = Rendered` (shown as a "JS rendered" badge in the UI).
* **Waiting for the app:** `load` → network idle → "quiet page". The page counts as quiet after 1.5 s without DOM mutations, finished resource loads or late timer ticks; a late tick means the page was busy or starved of CPU. Hard caps are 20 s for navigation and 10 s for settling. This is a heuristic, like in every rendering crawler. It is tuned for frameworks that spend a second or more between receiving data and rendering it, such as Blazor WebAssembly.
* **Shared resources within a job** (`JobResourceCache`): client-side apps load the same bundle on every page. A Blazor WebAssembly site loads ~50 files and several MB. Sub-resources the browser downloaded for one page (scripts, WASM, styles, JSON and fragments fetched by the app) are replayed to the job's later pages from memory.
  * A job is a snapshot, so short `max-age`/`must-revalidate` values (sites often send `max-age=30`) are ignored within it.
  * `no-store`, responses that set cookies and page documents are never cached.
  * The cache is partitioned per job, size-limited (512 MB) and expires 10 min after last use.
  * Entries only ever come from responses received through the egress proxy, so the cache cannot bypass the SSRF policy.
  * On alvinashcraft.com about 95 responses served ~2,500 requests.
* **Where the time goes** (measured, warm cache, Blazor WebAssembly): ~0.1 s document, ~1.8 s for the app to boot its runtime, fetch data and render, and 1.5 s of quiet-period safety margin. The browser is mostly CPU-bound, so throughput scales with CPU. Each replica renders **one page per CPU core**: `RENDERER_CPUS` in `.env` sets both the container's CPU limit and the concurrency (default 4). Running 4 pages on 2 CPUs was ~30 % faster but left half of the pages half-rendered. Measured for 40 pages: 2 CPUs ≈ 100 s, 4 CPUs ≈ 48 s, two 4-CPU replicas (`--scale renderer=2`) ≈ 29 s.
* **Browser pool:** one Chromium per process, a fresh isolated context (cookies, storage) per page, concurrency limited to `MaxConcurrentPages`, the browser replaced every 200 pages or after a crash, and images, media and fonts not downloaded. Service workers are blocked and downloads refused. The process launches Chromium at start-up and fails fast if it is missing.
* **SSRF in a browser** is harder than in an HTTP client: scripts, iframes, redirects and WebSockets can request anything. Chromium is therefore started with **all traffic forced through an in-process egress proxy on loopback** (loopback included via `<-loopback>`, with QUIC and non-proxied WebRTC disabled). The proxy resolves each target itself and connects only to addresses the same `NetworkAddressPolicy` allows. It uses the shared `SafeSocketConnector`, the same code as the Worker's `ConnectCallback`, so DNS rebinding is covered too. Blocked targets get `403`.
* **Container:** a regular Ubuntu .NET image (Chromium needs system libraries), non-root, `init: true` to reap browser processes, and CPU/memory limits.

### Data model (PostgreSQL)

| Table | Purpose | Key constraints / indexes |
|---|---|---|
| `crawl_jobs` | job, status, limits, timestamps, progress counters | PK `id` (**UUIDv7**, time-ordered → append-mostly B-tree); `ix (created_at DESC, id DESC)` for history; partial `ix (updated_at) WHERE status IN ('Pending','Running')` for the watchdog; CHECK constraints on status/limits/counters |
| `crawl_pages` | one row per **unique normalized URL per job**: depth, discovering parent, outcome, link counts, ratio | **`UNIQUE (job_id, url)`**, which is the de-duplication key; `parent_page_id` self-FK forms the discovery tree |
| `page_edges` | every distinct outgoing link of a page (parent → target URL, internal flag) | **`PK (page_id, target_url)`** |
| `outbox_messages` | transactional outbox | partial `ix (id) WHERE dispatched_at IS NULL` |

Performance notes:

* **Progress counters live on the job row** (`pages_total / processed / failed`). Polling `GET /api/jobs/{id}` is a primary-key lookup, never a `COUNT(*)` over pages.
* **Set-based writes:** edges and child pages are inserted with `unnest(@array)` in one statement each, not row by row.
* **History uses keyset pagination** on `(created_at, id)` with a row-value comparison. It stays O(limit) at any depth, with no `OFFSET` scans and no total count.
* **Reads use `AsNoTracking`** and projections. The tree is one indexed query (`WHERE job_id = …`), bounded by `maxPages`, and is assembled in memory in O(n).
* URLs are capped at 2048 chars so the `(job_id, url)` index never hits PostgreSQL's B-tree entry limit.

---

## Event-driven design

### Message schema

Exchange `crawler.commands` (direct). Two pipelines carry the same payload:

| Routing key → queue | Consumer | `type` |
|---|---|---|
| `crawl-page` → `crawler.crawl-page` | Worker (plain HTTP) | `crawler.crawl-page.v1` |
| `render-page` → `crawler.render-page` | Renderer (headless Chromium) | `crawler.render-page.v1` |

Each pipeline has its own retry tiers (`crawler.<pipeline>.retry.{1,2,3}`) and DLQ (`crawler.<pipeline>.dlq`). The retry/DLQ logic is one shared consumer base class (`PageMessageConsumer`).

```jsonc
// body (application/json, camelCase)
{
  "jobId": "01a28f63-0fdd-71ad-a2f4-b054d4133f10", // GUID
  "pageId": 42,                                    // crawl_pages.id; (jobId, pageId) is the idempotency key
  "url": "https://example.com/about",              // informational; the DB row is the source of truth
  "depth": 1
}
```

| AMQP property / header | Value |
|---|---|
| `type` | `crawler.crawl-page.v1` or `crawler.render-page.v1`. Contract changes are additive; a breaking change gets a new type |
| `message_id` | UUIDv7, stable across retries |
| `correlation_id` | the `jobId`. It appears in every log line as `JobId`/`CorrelationId` |
| `delivery_mode` | persistent |
| `traceparent` / `tracestate` | W3C trace context. One trace spans API request → publish → consume → HTTP fetch → SQL |
| `x-retry-count` | broker-level retries already done (absent on the first attempt) |
| `x-dead-letter-reason`, `x-exception-type`, `x-exception-message`, `x-failed-at` | added when routed to the DLQ |

Messages are published by a **transactional outbox**, so a committed state change can never lose its message. The API writes *job + root page + outbox row* in one transaction. The worker writes *page outcome + edges + new child pages + their outbox rows* in one transaction. A dispatcher in each process claims rows with `FOR UPDATE SKIP LOCKED`, publishes them with **publisher confirms** and `mandatory=true`, and marks them dispatched. It is woken in-process right after commit and also polls as a fallback.

### Idempotency strategy (at-least-once delivery)

A duplicate can come from a broker redelivery after a lost ack, from the outbox re-publishing after a crash, or from a retry racing the original. Duplicates are neutralised by database constraints, not by in-memory state:

1. **Page claim:** the outcome is written with `UPDATE crawl_pages … WHERE id = @page AND status = 'Pending'`. If zero rows change, the delivery is a duplicate, the transaction rolls back and nothing else is written. The handler also checks this before fetching, to save the HTTP call.
2. **Job row lock:** each write transaction starts with `SELECT … FROM crawl_jobs WHERE id = @job FOR UPDATE`. This serializes concurrent completions of the same job, which makes the page budget (`max_pages`) and the "all processed → Completed" check exact even with many workers. The lock is held only for the short DB transaction; HTTP fetching happens before it.
3. **Edges:** natural primary key `(page_id, target_url)` with `ON CONFLICT DO NOTHING`.
4. **Child pages:** `UNIQUE (job_id, url)` with `NOT EXISTS` and `ON CONFLICT DO NOTHING`. A URL is scheduled at most once per job, whoever discovers it first.
5. **Counters** change only in the same transaction as a successful page claim, so a replay can never double-count.

The integration test `Redelivered_crawl_messages_do_not_duplicate_pages_or_edges` covers three replays: through the broker, through the handler, and straight into the store's write transaction. It asserts that row counts and progress don't change.

### Retry policy: what is transient

There are two layers, because they handle different failures:

| Layer | Handles | Policy |
|---|---|---|
| **Browser (Renderer)** | the *target website* in the browser: navigation timeout, `net::ERR_*`, HTTP ≥ 400 | The browser has no retry policy of its own, so **transient** failures (timeout, `net::ERR_*`, `5xx`, `429`) are retried through the message layer's delay tiers below; nothing is written before. On the last attempt the page is recorded as `Failed`, like the HTTP layer does. `4xx` and blocked destinations are recorded at once. A crashed or disconnected browser is an infrastructure failure: the message is retried and the browser relaunched. |
| **HTTP (in-process, Polly)** | the *target website*: connection errors, attempt timeouts, `408`, `429`, `5xx` | 10 s per attempt, 2 retries with exponential back-off and jitter, 45 s total; a circuit breaker **per target host**. If the page still fails it is recorded as `Failed` with the reason. That is a valid crawl result, **not** a message failure. 4xx, non-HTML and SSRF-blocked targets are not retried. |
| **Message (broker, delayed retry)** | *our own infrastructure*: PostgreSQL transient errors (`NpgsqlException.IsTransient`, serialization failure, deadlock, lock timeout, admin shutdown), `TimeoutException`, I/O and socket errors, RabbitMQ connection errors, plus **unexpected exceptions** (likely bugs, so they stay replayable) | Republished to `crawler.crawl-page.retry.{1,2,3}` with TTLs of **5 s, 30 s and 2 min**. On expiry each tier dead-letters back to the main queue (`x-dead-letter-strategy: at-least-once`). After the last tier the message goes to the DLQ. |

The retry is "republish to a TTL queue, then ack", not `nack`. A `nack(requeue)` would hot-loop without any delay. If the republish itself fails (broker down), the delivery is `nack`ed with requeue. The quorum queue's `x-delivery-limit: 10` is the final backstop: a message that keeps killing the process before it can be acked is dead-lettered by the broker.

### DLQ handling

`crawler.crawl-page.dlq` and `crawler.render-page.dlq` (quorum, via exchange `crawler.dlx`) receive:

* **Poison messages**, immediately with no retries: malformed JSON, wrong `type`, missing required fields, or references to a page or job that doesn't exist.
* **Retries exhausted:** transient or unexpected failures that survived all three retry tiers.
* **Delivery limit exceeded:** set by the broker through the main queue's dead-letter exchange.

Every DLQ message keeps its original body and `message_id` and carries the reason, exception type and message, and a timestamp. When a message is dead-lettered, the worker also **marks that page `Failed`** (best effort, idempotent), so the job can still reach a terminal state instead of waiting forever. If even that is impossible, a **stalled-job watchdog** in the worker fails `Running` jobs with no progress for 15 minutes. Operators can inspect messages and move them back with the RabbitMQ management UI (*Move messages*) after a fix. Replays are safe because processing is idempotent.

### Graceful shutdown

On `SIGTERM` the consumer cancels its subscription, so no new deliveries arrive. In-flight pages get up to 20 s to finish (compose sets `stop_grace_period: 30s`). Anything still running is `nack`ed back to the queue unchanged.

---

## Crawling rules

* **Scope:** only pages on the *starting domain* are crawled. External links are recorded and counted but never fetched.
* **Starting domain:** the exact host of the job's start URL, compared case-insensitively with IDN converted to punycode. The port and scheme are ignored. `www.example.com` and `example.com` are therefore different domains, as the spec defines.
  * **Exception: the start URL redirects to another host** (e.g. `example.com` → `www.example.com`, or a moved domain). That host is stored as the job's `canonicalHost` and is internal too. Otherwise every link on the site would count as external and the crawl would stop at one page.
* **Redirects:** a page that redirects within the domain is recorded under its **final URL** (e.g. `/docs` → `/docs/`). If the job already has that URL, the page is `Skipped` as a redirect to a known page, so no URL is processed twice. A page (other than the start URL) that redirects **outside** the domain is `Skipped` with the target in its error; foreign content is never analysed as if it were the site's.
* **Normalization** (`UrlNormalizer`):
  * resolve relative links against the page URL, or against `<base href>` when present (and against the final URL after redirects)
  * accept only `http`/`https`, so `mailto:`, `tel:`, `javascript:`, `data:` and the like are ignored
  * drop the fragment, user-info and default ports
  * lower-case scheme and host
  * resolve dot-segments, and use `/` for an empty path
  * strip tabs and newlines inside hrefs, as browsers do
  * keep the query string verbatim
* **Duplicates:** a normalized URL is crawled at most once per job. The tree shows each page once, under the parent of its shortest discovery path, which makes it a BFS spanning tree.
* **Depth:** the root is depth 0. Pages at `maxDepth` are fetched and analysed, but their links are not followed. The default is 2 and the allowed range is 0–5.
  * **Depth is always the shortest distance from the start URL,** even though pages are processed in parallel and discovery is therefore not strictly breadth-first. A page can first be found through a longer path, for example when the shorter path goes through a slow page.
  * Whether a page's links are followed is decided in the write transaction from its depth *as stored now*.
  * A known page reached by a shorter path gets the lower depth and the new parent. If it was already processed, its stored internal links are expanded again, transitively.
  * The integration test `Pages_keep_their_shortest_depth_even_when_a_longer_path_finds_them_first` reproduces the race with a deliberately slow page.
* **Max pages:** 200 by default, 1–1000 allowed. This counts *scheduled* pages and is enforced atomically.
* **robots.txt** (RFC 9309, minimal) is checked by the Worker before a page is fetched or handed to the Renderer, so it covers both.
  * The Worker fetches `/robots.txt` once per job and origin and caches the parsed rules in memory (`Crawl:Robots`, on by default).
  * The group for the crawler's product token (`CrawlerBot`) applies, else `*`. The longest matching `Allow`/`Disallow` pattern wins, `Allow` wins ties, and `*` and `$` work as wildcards.
  * What a fetch result means: a `4xx` means no rules. A `5xx` or an unreachable file means everything is disallowed, as the RFC requires, because the rules are unknown.
  * A disallowed page is recorded as `Skipped` with the deciding rule, e.g. `Disallowed by robots.txt (Disallow: /private/)`. A disallowed start URL fails the job with that reason.
  * The links *to* a disallowed page still count in their page's Domain Link Ratio: robots.txt limits fetching, not what a page links to.
* **Character encoding** is detected the way browsers do it: a byte order mark, then the `Content-Type` charset, then `<meta charset>` (or `http-equiv`) in the first 1024 bytes, then UTF-8. `iso-8859-1` and `us-ascii` are decoded as `windows-1252`, as the WHATWG Encoding Standard requires.
* **HTML only:** responses whose `Content-Type` is not `text/html` or `application/xhtml+xml` are recorded as `Skipped`. Links with obvious binary extensions (`.pdf`, `.png`, `.zip`, …) are not scheduled, to save the page budget, but they still count as outgoing links.
* **Domain Link Ratio** = internal ÷ total, where *total* is the number of **distinct** valid http(s) links on the page, **excluding links to the page itself** (e.g. `#section`). A page with no links has ratio 0.
* **Limits:** responses over 2 MB are truncated, at most 5 redirects are followed, and each worker opens at most 4 concurrent connections per target host.
* **SSRF protection:** the crawler never connects to loopback, private, link-local (e.g. `169.254.169.254` cloud metadata), CGNAT or multicast addresses. The check runs inside the socket `ConnectCallback`, after DNS resolution, on every connection including redirects, which also defeats DNS rebinding. URLs with literal private hosts are rejected at job creation with `400`. Set `Crawl__Http__AllowPrivateNetworks=true` to crawl local sites; this is enabled in Development and in tests.
* **Job outcome:** if the start URL itself fails (404, DNS error, non-HTML) the job is `Failed` with a reason. Failures of other pages are recorded per page, and the job still completes.

## API

| Method & path | Description |
|---|---|
| `POST /api/jobs` `{ url, maxDepth?, maxPages?, renderMode? }` (`Auto` \| `Always` \| `Never`) | `202 Accepted` + `Location`, body `{ jobId }`. `400` gives a validation problem; `429` means rate-limited (30/min per client IP) |
| `GET /api/jobs/{jobId}` | status, timestamps, failure reason, progress `{ pagesTotal, pagesProcessed, pagesFailed, percent }`, `renderMode`, `jsRenderingDetected` |
| `GET /api/jobs/{jobId}/tree` | hierarchical result `{ root: { url, depth, status, httpStatus, title, totalLinks, internalLinks, externalLinks, domainLinkRatio, fetchMode (Static \| Rendered), children[] } }` |
| `GET /api/jobs/{jobId}/pages/{pageId}/links` | the outgoing links of one page, loaded lazily by the UI |
| `GET /api/jobs?limit=20&cursor=…` | history, most recent first, `{ items, nextCursor }` |
| `POST /api/jobs/{jobId}/cancel` | `204`, or `409` if the job already finished |
| `GET /api/capabilities` | `{ jsRendering }`: whether this deployment runs the Renderer, so the UI offers only what works |

Errors are RFC 9457 `application/problem+json` and include a `traceId`. A database or broker outage returns `503` with `Retry-After`.

## Observability

* **Structured JSON logs** go to stdout outside Development. Every worker log line has scopes for `JobId`, `CorrelationId`, `MessageId`, `PageId`, `Url` and `Attempt`, plus `TraceId`/`SpanId`.
* **Distributed tracing** uses OpenTelemetry, with W3C context carried through the outbox and AMQP headers. One trace shows the HTTP request, the publish, the consume, the page fetch and the SQL.
* **Metrics** include ASP.NET Core, HttpClient, runtime and Npgsql metrics, plus business counters: `crawler.pages.processed{status, fetch_mode}`, `crawler.pages.rendering_requested`, `crawler.jobs.created`, `crawler.messages.retried`, `crawler.messages.dead_lettered` and `crawler.messages.duplicates`.
* **Health:**
  * `/health/live` reports that the process is up and has no dependency checks, so a DB outage doesn't trigger restart loops.
  * `/health/ready` checks PostgreSQL and RabbitMQ; on the worker and renderer also that the consumer is attached; on the renderer also that Chromium is running.
* In Compose, all of this is exported over OTLP to the **Aspire Dashboard** at http://localhost:18888.

## Delivery and operations

* **Images:** one multi-stage `backend/Dockerfile` with three targets: `api`, `worker` and `renderer`. The API and Worker images are **chiseled** (distroless) .NET images that run as non-root without a shell. The Renderer image is regular Ubuntu with Chromium installed by the Playwright driver from the publish output, also non-root. The frontend runs on `nginx-unprivileged` with CSP and other security headers, long-term caching for hashed assets, and `/api` reverse-proxied.
* **Migrations** run as a one-shot `migrations` service (`dotnet Crawler.Api.dll migrate`) before the API and worker start. Applications don't migrate on startup in production, which avoids replicas racing each other.
* **Configuration:** options classes are validated at startup (`ValidateOnStart`). Secrets come from the environment and `.env`; see `.env.example`.
* **Build hygiene:** central package management, `TreatWarningsAsErrors`, .NET analyzers at `latest-recommended`, and nullable reference types enabled.
* **CI:** `.github/workflows/ci.yml` builds and tests the backend (including the Testcontainers integration tests), lints, typechecks, tests and builds the frontend, builds every container image, then starts the stack and runs the Playwright end-to-end tests against it. Dependabot covers NuGet, npm, Docker and Actions with weekly, grouped **minor and patch** updates. Major versions are upgraded deliberately, with the release notes read.

---

## Priorities, trade-offs and what's next

A one-page version of this section, with the key decisions, is in [SUMMARY.md](SUMMARY.md).

### What I built first, and why

1. **Domain rules with unit tests:** URL normalization, ratio, crawl scope. They carry the largest share of the grade (correctness and edge cases) and everything else depends on them.
2. **The data model and the idempotent write transaction.** This is the heart of the event-driven requirements: unique keys, conditional claim, job lock and outbox. Getting it right first made retries and the DLQ straightforward.
3. **The messaging topology** (retry tiers, DLQ, delivery limit) and the consumer's failure routing.
4. **An end-to-end integration test** against real PostgreSQL and RabbitMQ with HTML fixtures. It proves the whole pipeline and exact ratios, not just the units.
5. API, UI, Compose, observability and docs.

### What I added after the core, and why

Everything below came **after** the required scope was complete and tested. It is listed here, apart from the core, so it is clear what was asked for and what is extra. Each item has its own tests and reuses the existing write path and messaging instead of adding a new one.

**JavaScript rendering (the Renderer service).** The assignment does not ask for it. It came out of testing on real sites. A Blazor WebAssembly blog finished as "Completed, 1 page, 0 links", which is correct by the rules but useless: its server HTML is an empty app shell, and many modern sites are built that way. I added it under three constraints:

* **No change to the core contract.** Rendering reuses the same message schema, idempotent write path, outbox, retry tiers and DLQ through its own pipeline. The Worker's fast path is unchanged for server-rendered sites, and `renderMode: Never` gives exactly the original behaviour.
* **Cost only where needed.** In `Auto` mode, a page goes to the browser only when its HTML looks like an app shell. A browser is ~50× more expensive per page than an HTTP fetch, so it is a separate service that scales and is resource-limited on its own.
* **No new attack surface.** A browser runs untrusted JavaScript, so all of its traffic goes through the same SSRF policy as the Worker. It goes through an in-process egress proxy and is not just checked at the start URL.

It also shows the extensibility of the design: a new way of fetching pages was a new consumer plus one port (`IPageRenderer`), with no change to the data model beyond four additive columns (`render_mode` and `js_rendering_detected` on jobs, `fetch_mode` and `render_requested_at` on pages).

**Edge cases from a review of the crawler's weak points.** I went through where "correct by the rules" still gives a wrong result on real sites, and checked each case against a live site or a test that reproduces it:

* **A start URL that redirects to another host.** `python.org` redirects to `www.python.org`. By the literal rule every link on the site was then external, and the crawl stopped after one page. The host the start URL redirects to is now the job's `canonicalHost` and counts as internal; the UI shows it.
  * A page that redirects off-site is `Skipped`, not analysed as if it were part of the site.
  * A page that redirects within the site is recorded under its final URL. If that URL is already in the job, the page is not processed twice.
* **Shortest depth under parallel processing.** Pages are processed in parallel, so a page could be found first through a longer path and keep the larger depth, and then its links were not followed. The depth decision moved into the write transaction: it uses the page's current depth, lowers it when a shorter path appears, and re-expands pages that were already processed. An integration test reproduces the race with a deliberately slow page.
* **Character encoding.** A page that declares its charset only in `<meta charset>`, e.g. `windows-1251`, was decoded as UTF-8 and got a garbled title. Encoding is now detected the way browsers do it.
* **Retries in the Renderer.** The browser has no HTTP retry policy of its own, so a single timeout failed a page that the Worker would have retried. Transient render failures now go through the existing message retry tiers.
* **robots.txt.** It was first on the "cut" list. It is the first question about any crawler, and a minimal RFC 9309 implementation turned out to be small and isolated in the Worker (`Allow`/`Disallow`, no `Crawl-delay`).

**Making the result easy to review and to keep green.**

* **A fast default stack.** The Renderer moved to `compose.rendering.yaml`, so `docker compose up` does not build Chromium. [Reviewing in 10 minutes](#reviewing-in-10-minutes) gives a short path through the system.
* **End-to-end tests.** Playwright drives the UI against the full stack crawling a fixture site: Start Crawl → progress → tree → History. CI builds every image and runs these tests.
* **Dependabot** is limited to grouped minor and patch updates; major upgrades are deliberate.

### What I cut, and why

* **SSE/SignalR progress:** polling (1.5 s, stopped automatically at a terminal state) is cheap because the job read is a primary-key lookup. Push adds infrastructure without changing the design.
* **`Crawl-delay` and shared rate limiting:** robots.txt `Allow`/`Disallow` rules are honoured, but `Crawl-delay` is not. Politeness is otherwise limited to per-host connection caps and the per-host circuit breaker, which are per worker process.
* **Authentication and multi-tenancy:** out of scope for the exercise. The API has a per-IP rate limit on job creation.
* **A DLQ replay endpoint or tool:** the management UI's *Move messages* is enough for now, since replays are idempotent.
* **Data retention:** old jobs are kept forever. Outbox rows are cleaned up after 1 day.

### Known limitations

* The starting domain is an exact host match, so subdomains and `www` variants count as external, unless the start URL itself redirects to them. The spec defines it this way, but a "registrable domain" option would be more useful.
* Redirects are followed by the HTTP client, so a page that redirects off-domain is still downloaded once before it is skipped.
* robots.txt is checked for the URL being crawled, not for the target of a redirect within the site. `Crawl-delay` is ignored.
* Re-expanding a page reached by a shorter path uses its stored edges, which are capped at 2,000 per page.
* JavaScript rendering is heuristic. App-shell detection can miss unusual setups (use `Always`), and the settle wait can stop before a very slow app has rendered. Links that only appear after user interaction (clicks, infinite scroll) are not discovered.
* In `Auto`, the first page of a client-rendered site is fetched twice (plain, then in the browser). Its plain fetch is not stored.
* Rendered pages have no per-host circuit breaker: transient failures are retried through the message retry tiers, one page at a time.
* Canceling stops new work immediately, but pages already being fetched finish; their results are discarded.
* The page budget counts scheduled pages, so pages that turn out to be non-HTML or `404` still use budget.
* At most 2,000 edges are stored per page. The ratio is always computed from all links.
* Publishing uses one confirm-enabled channel per process, serialized. That is plenty at crawl speed; a channel pool would be the next step for high fan-out.
* The tree endpoint returns the whole tree. That is fine up to the 1,000-page cap but would need paging or lazy loading beyond it.

### Next steps with more time

1. Browser hardening for untrusted content at scale: run the Renderer in its own network segment with an egress-only firewall as defence in depth behind the proxy, use seccomp/AppArmor profiles, and keep Chromium updated through Dependabot on the Playwright package.
2. Render many URLs of one client-side app in a single warm tab (client-side navigation instead of a fresh page load), which saves the per-page runtime boot. It needs router-specific handling and weakens per-page isolation.
3. `Crawl-delay` and per-host rate limiting **shared across workers**, e.g. a token bucket in PostgreSQL or Redis. The robots.txt cache could also move to a shared store, so that each worker does not fetch it once per job.
4. SSE progress streaming backed by PostgreSQL `LISTEN/NOTIFY`.
5. A DLQ admin endpoint (list, inspect, replay) and alerts on DLQ depth and retry rate.
6. A registrable-domain scope option (public-suffix list) and `<link rel="canonical">` handling.
7. Partitioning or retention for `page_edges` (the largest table) and an archival job.
8. Contract tests between the API and the frontend's zod schemas, generated from the OpenAPI document.
9. Kubernetes manifests or a Helm chart with liveness/readiness probes and KEDA autoscaling of workers and renderers on their queue depths.
