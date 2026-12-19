import type { ReactNode } from 'react'
import type { Job } from '../../../api/schemas'
import { isTerminalStatus } from '../../../api/schemas'
import { EmptyState } from '../../../components/EmptyState'
import { ErrorState } from '../../../components/ErrorState'
import { Skeleton } from '../../../components/Skeleton'
import { useJobTree } from '../useJob'
import { CrawlTree } from './CrawlTree'
import { TreeSummary } from './TreeSummary'

export function JobTreeSection({ job }: { job: Job }) {
  const terminal = isTerminalStatus(job.status)
  const tree = useJobTree(job.jobId, terminal)

  let content: ReactNode
  if (!terminal) {
    content = <p className="muted">The page tree will be shown here once the crawl has finished.</p>
  } else if (tree.isPending) {
    content = <Skeleton lines={6} label="Loading page tree…" />
  } else if (tree.isError) {
    content = (
      <ErrorState
        title="Could not load the page tree"
        error={tree.error}
        onRetry={() => void tree.refetch()}
        isRetrying={tree.isFetching}
      />
    )
  } else if (!tree.data.root) {
    content = (
      <EmptyState title="No pages crawled">
        <p className="muted">
          {job.status === 'Completed'
            ? 'The crawl finished without fetching any pages.'
            : 'The crawl stopped before any page was fetched.'}
        </p>
      </EmptyState>
    )
  } else {
    content = (
      <>
        {job.status !== 'Completed' && (
          <p className="alert alert--warning">
            The crawl did not complete — this is a partial tree.
          </p>
        )}
        <TreeSummary root={tree.data.root} />
        <CrawlTree jobId={job.jobId} root={tree.data.root} />
      </>
    )
  }

  return (
    <section className="card stack" aria-labelledby="tree-heading">
      <h2 id="tree-heading">Page tree</h2>
      {content}
    </section>
  )
}
