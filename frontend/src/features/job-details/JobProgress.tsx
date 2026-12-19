import type { Job, JobStatus } from '../../api/schemas'
import { ProgressBar } from '../../components/ProgressBar'
import { formatInteger } from '../../lib/format'

const TONES: Readonly<Record<JobStatus, 'default' | 'success' | 'danger' | 'warning'>> = {
  Pending: 'default',
  Running: 'default',
  Completed: 'success',
  Failed: 'danger',
  Canceled: 'warning',
}

export function JobProgress({ job }: { job: Job }) {
  const { pagesTotal, pagesProcessed, pagesFailed, percent } = job.progress
  const indeterminate = job.status === 'Pending' || (job.status === 'Running' && pagesTotal === 0)
  const summary = `Processed ${formatInteger(pagesProcessed)} of ${formatInteger(pagesTotal)} discovered pages (${formatInteger(pagesFailed)} failed)`

  return (
    <div className="job-progress">
      <ProgressBar
        label="Crawl progress"
        value={indeterminate ? null : percent}
        valueText={indeterminate ? 'Starting…' : `${Math.round(percent)}% — ${summary}`}
        tone={TONES[job.status]}
      />
      <p className="job-progress__text">
        <span>{summary}</span>
        {!indeterminate && <strong>{Math.round(percent)}%</strong>}
      </p>
      {job.status === 'Running' && (
        <p className="muted small">More pages may be discovered while the crawl is running.</p>
      )}
    </div>
  )
}
