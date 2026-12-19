import type { MouseEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import type { JobSummary } from '../../api/schemas'
import { RelativeTime } from '../../components/RelativeTime'
import { StatusBadge } from '../../components/StatusBadge'
import { formatDurationBetween, formatInteger } from '../../lib/format'
import { displayUrl } from '../../lib/url'

interface JobsTableProps {
  jobs: readonly JobSummary[]
}

const jobPath = (jobId: string) => `/jobs/${encodeURIComponent(jobId)}`

export function JobsTable({ jobs }: JobsTableProps) {
  const navigate = useNavigate()

  // Whole-row click is a mouse convenience; the URL link is the keyboard/screen-reader target.
  const onRowClick = (event: MouseEvent<HTMLTableRowElement>, jobId: string) => {
    if (event.defaultPrevented || event.button !== 0) return
    if ((event.target as HTMLElement).closest('a, button')) return
    if (window.getSelection()?.toString()) return
    void navigate(jobPath(jobId))
  }

  return (
    <div className="table-wrap">
      <table className="table">
        <caption className="visually-hidden">Crawl jobs, most recent first</caption>
        <thead>
          <tr>
            <th scope="col">Status</th>
            <th scope="col" className="table__url">
              URL
            </th>
            <th scope="col">Created</th>
            <th scope="col">Started</th>
            <th scope="col">Completed</th>
            <th scope="col" className="num">
              Pages
            </th>
          </tr>
        </thead>
        <tbody>
          {jobs.map((job) => {
            const duration = job.completedAt
              ? formatDurationBetween(job.startedAt, job.completedAt)
              : null
            return (
              <tr
                key={job.jobId}
                className="table__row--clickable"
                onClick={(event) => {
                  onRowClick(event, job.jobId)
                }}
              >
                <td>
                  <StatusBadge status={job.status} />
                </td>
                <td className="table__url break">
                  <Link to={jobPath(job.jobId)} title={job.url}>
                    {displayUrl(job.url)}
                  </Link>
                  {job.failureReason && (
                    <div className="small text-danger">{job.failureReason}</div>
                  )}
                </td>
                <td>
                  <RelativeTime value={job.createdAt} />
                </td>
                <td>
                  <RelativeTime value={job.startedAt} showRelative={false} />
                </td>
                <td>
                  <RelativeTime value={job.completedAt} showRelative={false} />
                  {duration && <div className="small muted">took {duration}</div>}
                </td>
                <td className="num">
                  {formatInteger(job.pagesProcessed)} / {formatInteger(job.pagesTotal)}
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
