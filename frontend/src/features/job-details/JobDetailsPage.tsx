import { Link, useParams } from 'react-router'
import { isTerminalStatus } from '../../api/schemas'
import { ErrorState } from '../../components/ErrorState'
import { Skeleton } from '../../components/Skeleton'
import { isApiError } from '../../api/errors'
import { NotFoundPage } from '../../app/NotFoundPage'
import { CancelJobButton } from './CancelJobButton'
import { JobOverview } from './JobOverview'
import { JobProgress } from './JobProgress'
import { JobTreeSection } from './tree/JobTreeSection'
import { useJob } from './useJob'

export function JobDetailsPage() {
  const { jobId } = useParams<'jobId'>()
  if (!jobId) return <NotFoundPage />
  // Keyed so that navigating between jobs resets all local state.
  return <JobDetails key={jobId} jobId={jobId} />
}

function JobDetails({ jobId }: { jobId: string }) {
  const job = useJob(jobId)

  if (job.isPending) {
    return (
      <section className="stack" aria-labelledby="job-heading">
        <title>Loading job… · Web Crawler</title>
        <h1 id="job-heading">Crawl job</h1>
        <div className="card">
          <Skeleton lines={5} label="Loading job…" />
        </div>
      </section>
    )
  }

  // Only a hard error without cached data replaces the page; a failed background poll keeps it.
  if (!job.data) {
    const notFound = isApiError(job.error) && job.error.isNotFound
    return (
      <section className="stack" aria-labelledby="job-heading">
        <title>{`${notFound ? 'Job not found' : 'Error'} · Web Crawler`}</title>
        <h1 id="job-heading">Crawl job</h1>
        {notFound ? (
          <ErrorState
            title="Job not found"
            message={`There is no crawl job with ID “${jobId}”. It may have been removed, or the link is wrong.`}
          >
            <Link to="/history" className="button">
              View history
            </Link>
            <Link to="/" className="button button--ghost">
              Start a new crawl
            </Link>
          </ErrorState>
        ) : (
          <ErrorState
            title="Could not load the job"
            error={job.error}
            onRetry={() => void job.refetch()}
            isRetrying={job.isFetching}
          />
        )}
      </section>
    )
  }

  const data = job.data
  const terminal = isTerminalStatus(data.status)

  return (
    <section className="stack" aria-labelledby="job-heading">
      <title>{`${data.rootHost} · ${data.status} · Web Crawler`}</title>
      <header className="page-header page-header--row">
        <div>
          <h1 id="job-heading">Crawl of {data.rootHost}</h1>
          <p className="muted">
            <Link to="/history">← Back to history</Link>
          </p>
        </div>
        {!terminal && <CancelJobButton jobId={data.jobId} />}
      </header>

      {job.isRefetchError && (
        <div className="alert alert--warning" role="status">
          Could not refresh the job status — showing the last known data. Retrying automatically.
        </div>
      )}

      <div className="card stack">
        <JobOverview job={data} />
        {data.failureReason && (
          <div className="alert alert--danger">
            <strong>Failure reason:</strong> {data.failureReason}
          </div>
        )}
        <JobProgress job={data} />
      </div>

      <JobTreeSection job={data} />
    </section>
  )
}
