import type { Job } from '../../api/schemas'
import { CopyButton } from '../../components/CopyButton'
import { ExternalLink } from '../../components/ExternalLink'
import { RelativeTime } from '../../components/RelativeTime'
import { StatusBadge } from '../../components/StatusBadge'
import { formatDurationBetween } from '../../lib/format'
import { ClientRenderingHint } from './ClientRenderingHint'

function durationText(job: Job): string | null {
  if (job.status === 'Pending') return 'Waiting for a worker…'
  const duration = formatDurationBetween(job.startedAt, job.completedAt)
  if (!duration) return null
  return job.completedAt ? `took ${duration}` : `running for ${duration}`
}

export function JobOverview({ job }: { job: Job }) {
  const duration = durationText(job)
  // In Never mode the flag means "needs JavaScript, but was not rendered".
  const rendered = job.jsRenderingDetected && job.renderMode !== 'Never'
  return (
    <>
      <dl className="details-grid">
        <div>
          <dt>Status</dt>
          <dd aria-live="polite">
            <StatusBadge status={job.status} />
            {duration && <span className="muted"> {duration}</span>}
          </dd>
        </div>
        <div>
          <dt>URL</dt>
          <dd className="break">
            <ExternalLink href={job.url} />
          </dd>
        </div>
        <div>
          <dt>Starting domain</dt>
          <dd className="break">
            {job.rootHost}
            {job.canonicalHost && (
              <>
                {' → '}
                {job.canonicalHost}
                <span className="muted">
                  {' '}
                  · the start URL redirected here; both count as internal
                </span>
              </>
            )}
          </dd>
        </div>
        <div>
          <dt>Job ID</dt>
          <dd className="inline-actions">
            <code className="break">{job.jobId}</code>
            <CopyButton value={job.jobId} label="Copy ID" />
          </dd>
        </div>
        <div>
          <dt>Limits</dt>
          <dd>
            Max depth {job.maxDepth} · max {job.maxPages} pages
          </dd>
        </div>
        <div>
          <dt>JS rendering</dt>
          <dd>
            {job.renderMode}
            {rendered && <span className="muted"> · in use</span>}
          </dd>
        </div>
        <div>
          <dt>Created</dt>
          <dd>
            <RelativeTime value={job.createdAt} />
          </dd>
        </div>
        <div>
          <dt>Started</dt>
          <dd>
            <RelativeTime value={job.startedAt} />
          </dd>
        </div>
        <div>
          <dt>Completed</dt>
          <dd>
            <RelativeTime value={job.completedAt} />
          </dd>
        </div>
      </dl>
      {job.jsRenderingDetected && !rendered && <ClientRenderingHint />}
      {rendered && (
        <p className="note" role="note">
          <span aria-hidden="true">ⓘ</span>
          <span>
            Client-side rendered site detected — pages are rendered in a headless browser
            {job.status === 'Running' ? ', so the crawl may progress more slowly.' : '.'}
          </span>
        </p>
      )}
    </>
  )
}
