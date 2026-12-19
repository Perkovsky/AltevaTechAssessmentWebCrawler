import { Link } from 'react-router'
import { getErrorMessage } from '../../api/errors'
import { EmptyState } from '../../components/EmptyState'
import { ErrorState } from '../../components/ErrorState'
import { Skeleton } from '../../components/Skeleton'
import { JobsTable } from './JobsTable'
import { useJobsHistory } from './useJobsHistory'

export function HistoryPage() {
  const history = useJobsHistory()

  let content
  if (history.isPending) {
    content = (
      <div className="card">
        <Skeleton lines={6} label="Loading crawl history…" />
      </div>
    )
  } else if (!history.data) {
    // Error with nothing cached. (Errors while data exists — e.g. "load more" failing — keep the table.)
    content = (
      <ErrorState
        title="Could not load crawl history"
        error={history.error}
        onRetry={() => void history.refetch()}
        isRetrying={history.isFetching}
      />
    )
  } else {
    const jobs = history.data.pages.flatMap((page) => page.items)
    content =
      jobs.length === 0 ? (
        <EmptyState title="No crawls yet">
          <p className="muted">Start your first crawl to see it here.</p>
          <p>
            <Link to="/" className="button button--primary">
              Start a crawl
            </Link>
          </p>
        </EmptyState>
      ) : (
        <>
          <JobsTable jobs={jobs} />
          <div className="list-footer">
            <span className="muted small" aria-live="polite">
              Showing {jobs.length} {jobs.length === 1 ? 'job' : 'jobs'}
            </span>
            {history.hasNextPage && (
              <button
                type="button"
                className="button"
                onClick={() => void history.fetchNextPage()}
                disabled={history.isFetchingNextPage}
              >
                {history.isFetchingNextPage ? 'Loading…' : 'Load more'}
              </button>
            )}
          </div>
          {history.isFetchNextPageError && (
            <p className="alert alert--danger" role="alert">
              Could not load more jobs: {getErrorMessage(history.error)}
            </p>
          )}
          {history.isRefetchError && (
            <p className="alert alert--warning" role="status">
              Could not refresh the list — showing the last loaded data.
            </p>
          )}
        </>
      )
  }

  return (
    <section className="stack" aria-labelledby="history-heading">
      <title>History · Web Crawler</title>
      <header className="page-header page-header--row">
        <div>
          <h1 id="history-heading">Crawl history</h1>
          <p className="muted">Most recent crawls first. Select a row to see its details.</p>
        </div>
        {history.isFetching && !history.isPending && !history.isFetchingNextPage && (
          // Visual-only hint: background refreshes should not be announced every few seconds.
          <span className="muted small inline-actions" aria-hidden="true">
            <span className="spinner spinner--sm" /> Updating…
          </span>
        )}
      </header>
      {content}
    </section>
  )
}
