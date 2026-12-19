# Submission summary: Job-based Web Crawler

Repository: https://github.com/Perkovsky/AltevaTechAssessmentWebCrawler
Run: `docker compose up --build`, then open http://localhost:3000. The README's [Reviewing in 10 minutes](README.md#reviewing-in-10-minutes) gives a short tour.

## What I implemented

Every requirement of the assignment is implemented, including both optional items (job cancellation and a GitHub Actions pipeline).

* **Services.**
  * **Crawl API** (Service A): creates, reads, lists and cancels jobs.
  * **Crawl Worker** (Service B): fetches pages, extracts links, computes the Domain Link Ratio and advances the job.
  * **Renderer**, added on top: crawls JavaScript-rendered sites in headless Chromium.
  * Supporting services: RabbitMQ, PostgreSQL and a React (Vite) UI, all run with Docker Compose.
* **Job lifecycle.** A job is `Pending → Running → Completed | Failed | Canceled`. It records created, started and completed timestamps, a failure reason, and progress counters.
* **API.**
  * Create a job: `{ url, maxDepth? = 2, maxPages? = 200 }`.
  * Read a job's status and summary, and its page tree with links and ratios.
  * List the history: keyset-paginated, newest first.
  * Cancel a job.
* **Crawling rules.**
  * HTML only.
  * Relative links are resolved; fragments are ignored.
  * A normalized URL is crawled at most once per job.
  * A page limit applies per job.
  * HTTP has timeouts, retries and a per-host circuit breaker.
  * Domain Link Ratio = internal links ÷ all outgoing links; `mailto:`, `tel:` and other schemes are ignored; 0 when a page has no links.
* **UI.** Three screens:
  * Start Crawl;
  * Job Details, with polling progress, then the tree of pages with ratios and links;
  * History.

  Each screen has loading and error states.
* **Quality.**
  * 199 unit tests, including URL normalization and the ratio.
  * 19 integration tests against real PostgreSQL and RabbitMQ (Testcontainers) on local HTML fixtures.
  * 61 frontend tests.
  * Playwright end-to-end tests against the running stack.
  * Structured JSON logs with `JobId`/`CorrelationId`, OpenTelemetry traces and metrics, and `/health/live` and `/health/ready` on every service.
  * CI is green.

## Key decisions

1. **One message per page, not per job.** Pages of one job are crawled in parallel by every worker. A failure affects one page. The idempotency key is the page row itself.
2. **Idempotency comes from the database, not from memory.**
   * A page is claimed with a conditional `UPDATE … WHERE status = 'Pending'`.
   * Pages are unique on `(job_id, url)` and edges on `(page_id, target_url)`, with `ON CONFLICT DO NOTHING`.
   * The job row is locked for each short write transaction. This keeps the page budget and the completion check exact with any number of workers.
   * A test replays messages three ways and checks that nothing is duplicated.
3. **Transactional outbox.** Each state change and the messages it causes are committed together, then published with publisher confirms. A committed change cannot lose its message.
4. **Two failure layers.**
   * Target-site problems (timeouts, 5xx) are retried in-process and then recorded as the page's result.
   * Our own infrastructure failures go to delayed retry queues (5 s, 30 s, 2 min), then to a DLQ. Poison messages go to the DLQ at once.
   * When a message is dead-lettered, its page is marked `Failed`, so the job still finishes. A watchdog fails jobs that stall.
5. **SQL designed for the read paths.**
   * Progress counters live on the job row, so polling is a primary-key lookup.
   * Writes are set-based (`unnest`).
   * History uses keyset pagination with UUIDv7 keys.
   * The tree is one indexed query.
6. **Security.** The crawler fetches arbitrary URLs, so an SSRF guard checks every connection after DNS resolution. The browser's traffic goes through the same policy via an egress proxy.
7. **.NET 10 instead of .NET 8.** Support for .NET 8 ended in November 2026, so a new service should use the current LTS. Nothing in the design depends on it.

## Priorities

* **First:** the domain rules with unit tests. Then the data model and the idempotent write transaction, the messaging topology with retries and the DLQ, and an end-to-end integration test. API, UI, Compose and docs came after. This follows the rubric: correctness and event-driven robustness carry the most weight, and everything else depends on them.
* **After the core:**
  * JavaScript rendering, because real sites built as client-side apps came back as one page with no links;
  * fixes for edge cases found by reviewing the crawler's weak points: redirects to another host, shortest depth under parallel processing, `<meta charset>`, robots.txt;
  * end-to-end tests.

  The README lists them separately from the required scope.
* **Cut:** SSE/SignalR (polling is cheap here), `Crawl-delay` and a rate limit shared across workers, authentication, a DLQ replay tool, and data retention.

The implementation goes well beyond the suggested 4 hours. I built it core-first and kept every addition separate and documented, so the required scope can be reviewed on its own.

## Trade-offs and assumptions

* **"Starting domain"** is the exact host of the start URL, as specified. The one extension: if the start URL redirects to another host, that host counts as internal too. Otherwise a site like `python.org` → `www.python.org` stops after one page.
* **Stored links are capped** at 2,000 per page. The ratio is always computed from all of them.
* **The page budget counts scheduled pages,** so 404s and non-HTML pages use it up.
* **JavaScript rendering is a heuristic:** app-shell detection and a settle wait. `renderMode: Always` and `renderMode: Never` override the detection.

## What I would do next

1. Honour `Crawl-delay`, and add per-host rate limiting shared across workers (a token bucket in PostgreSQL or Redis).
2. Push progress with SSE, backed by PostgreSQL `LISTEN/NOTIFY`.
3. Add a DLQ admin endpoint (inspect and replay) and alerts on DLQ depth.
4. Add retention or partitioning for `page_edges`, and contract tests between the OpenAPI document and the frontend's zod schemas.

The full reasoning, limitations and operational details are in the [README](README.md).
