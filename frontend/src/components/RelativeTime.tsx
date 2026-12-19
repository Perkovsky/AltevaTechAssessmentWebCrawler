import { formatDateTime, formatRelativeTime } from '../lib/format'

interface RelativeTimeProps {
  value: string | null
  /** Show the relative time ("5 minutes ago") after the absolute time. */
  showRelative?: boolean
}

/** Semantic <time> element with local absolute time and an optional relative hint. */
export function RelativeTime({ value, showRelative = true }: RelativeTimeProps) {
  if (!value) return <span className="muted">—</span>
  const relative = showRelative ? formatRelativeTime(value) : ''
  return (
    <time dateTime={value} title={value}>
      {formatDateTime(value)}
      {relative && <span className="muted"> ({relative})</span>}
    </time>
  )
}
