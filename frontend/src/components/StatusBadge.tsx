import type { JobStatus, PageStatus } from '../api/schemas'

type Tone = 'neutral' | 'info' | 'success' | 'danger' | 'warning' | 'muted'

const TONES: Readonly<Record<JobStatus | PageStatus, Tone>> = {
  Pending: 'neutral',
  Running: 'info',
  Completed: 'success',
  Failed: 'danger',
  Canceled: 'warning',
  Skipped: 'muted',
}

interface StatusBadgeProps {
  status: JobStatus | PageStatus
  /** Optional prefix for screen readers, e.g. "Job status". */
  label?: string
}

export function StatusBadge({ status, label }: StatusBadgeProps) {
  const tone = TONES[status]
  return (
    <span className={`badge badge--${tone}`} data-status={status}>
      {status === 'Running' && <span className="badge__pulse" aria-hidden="true" />}
      {label && <span className="visually-hidden">{label}: </span>}
      {status}
    </span>
  )
}
