import { useQuery } from '@tanstack/react-query'
import { pageLinksQueryOptions } from '../../../api/queries'
import { ErrorState } from '../../../components/ErrorState'
import { ExternalLink } from '../../../components/ExternalLink'
import { Spinner } from '../../../components/Spinner'

interface PageLinksListProps {
  id: string
  jobId: string
  pageId: number
}

/** Lazily fetched list of outgoing links for one page. */
export function PageLinksList({ id, jobId, pageId }: PageLinksListProps) {
  const query = useQuery(pageLinksQueryOptions(jobId, pageId))

  if (query.isPending) {
    return (
      <div id={id} className="page-links">
        <Spinner size="sm" label="Loading links…" />
      </div>
    )
  }

  if (query.isError) {
    return (
      <div id={id} className="page-links">
        <ErrorState
          title="Could not load links"
          error={query.error}
          onRetry={() => void query.refetch()}
          isRetrying={query.isFetching}
        />
      </div>
    )
  }

  const { links } = query.data
  if (links.length === 0) {
    return (
      <p id={id} className="page-links muted">
        This page has no outgoing links.
      </p>
    )
  }

  const internalCount = links.filter((link) => link.isInternal).length
  return (
    <div id={id} className="page-links">
      <p className="small muted">
        {internalCount} internal · {links.length - internalCount} external
      </p>
      {/* Scrollable region must be focusable for keyboard users. */}
      <ul className="page-links__list" tabIndex={0} aria-label="Outgoing links">
        {links.map((link, index) => (
          <li key={`${index}-${link.url}`} className="page-links__item">
            <span className={`tag ${link.isInternal ? 'tag--internal' : 'tag--external'}`}>
              {link.isInternal ? 'Internal' : 'External'}
            </span>
            <ExternalLink href={link.url} className="break" />
          </li>
        ))}
      </ul>
    </div>
  )
}
