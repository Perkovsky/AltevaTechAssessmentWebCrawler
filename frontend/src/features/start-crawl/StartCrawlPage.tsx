import { useQuery } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { capabilitiesQueryOptions } from '../../api/queries'
import { StartCrawlForm } from './StartCrawlForm'
import { useStartCrawl } from './useStartCrawl'

export function StartCrawlPage() {
  const navigate = useNavigate()
  const startCrawl = useStartCrawl()
  // Until it is known (or if it cannot be loaded), offer every option; the server still validates.
  const jsRenderingAvailable = useQuery(capabilitiesQueryOptions()).data?.jsRendering ?? true

  return (
    <section aria-labelledby="start-crawl-heading" className="stack">
      <title>Start crawl · Web Crawler</title>
      <header className="page-header">
        <h1 id="start-crawl-heading">Start a crawl</h1>
        <p className="muted">
          Enter a website URL. The crawler follows links on the same domain and builds a tree of
          pages with their internal/external link ratio.
        </p>
      </header>
      <StartCrawlForm
        jsRenderingAvailable={jsRenderingAvailable}
        isPending={startCrawl.isPending}
        submitError={startCrawl.error}
        onSubmit={(request) => {
          startCrawl.mutate(request, {
            onSuccess: ({ jobId }) => {
              void navigate(`/jobs/${encodeURIComponent(jobId)}`)
            },
          })
        }}
      />
    </section>
  )
}
