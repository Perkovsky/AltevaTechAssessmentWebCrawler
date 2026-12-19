# Web Crawler — Frontend

React 19 + TypeScript (strict) single-page app for starting crawls, watching their progress and
exploring the resulting page tree. Built with Vite, React Router (data router), TanStack Query and
zod-validated API responses.

## Requirements

- Node.js ≥ 24 (npm 11)
- The backend API reachable at `http://localhost:8080` for local development (configurable)

## Getting started

```bash
npm ci
cp .env.example .env.local   # optional — adjust VITE_API_PROXY_TARGET
npm run dev                  # http://localhost:5173
```

The dev server proxies `/api` and `/health` to `VITE_API_PROXY_TARGET`
(default `http://localhost:8080`), so the browser always talks to the same origin.

## Scripts

| Script                   | Purpose                                         |
| ------------------------ | ----------------------------------------------- |
| `npm run dev`            | Vite dev server with HMR and API proxy          |
| `npm run build`          | Type-check (`tsc -b`) and production build      |
| `npm run preview`        | Serve the production build locally (with proxy) |
| `npm run lint`           | ESLint (type-aware, zero warnings allowed)      |
| `npm run typecheck`      | TypeScript project build without emit           |
| `npm test`               | Vitest + Testing Library (jsdom), single run    |
| `npm run test:watch`     | Vitest in watch mode                            |
| `npm run format[:check]` | Prettier                                        |

## Docker

```bash
docker build -t crawler-frontend .
docker run --rm -p 3000:8080 -e API_UPSTREAM=http://api:8080 crawler-frontend
```

The image serves the static build with unprivileged nginx on port **8080** and reverse-proxies
`/api/` to `API_UPSTREAM` (default `http://api:8080`, the docker-compose service). The upstream is
resolved per request via `NGINX_RESOLVER` (default `127.0.0.11`, Docker's embedded DNS), so the
container starts even before the API is up. `/healthz` is a liveness endpoint for the container.

nginx adds long-lived immutable caching for `/assets/*`, `no-cache` for `index.html`, gzip, and
security headers (CSP, `X-Frame-Options: DENY`, `X-Content-Type-Options`, `Referrer-Policy`, …).

## Project layout

```
src/
  api/          fetch client, zod schemas, endpoint functions, ApiError (RFC 9457), query keys/options
  app/          router, layout, query client, error boundary, 404
  components/   shared UI (StatusBadge, ProgressBar, ErrorState, Spinner, Skeleton, …)
  features/
    start-crawl/   form + validation + mutation
    job-details/   polling job view, cancel, page tree (lazy links)
    history/       paginated job table (infinite query)
  lib/          formatting and URL helpers
  styles/       global stylesheet (CSS variables, light/dark)
  test/         test setup, helpers and fixtures
```
