import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { JOB_ID, makeJob, makeTree } from '../../test/fixtures'
import { jsonResponse, problemResponse, renderRoutes } from '../../test/utils'
import { JobDetailsPage } from './JobDetailsPage'

const routes = [{ path: '/jobs/:jobId', Component: JobDetailsPage }]

function mockApi(handler: (url: string) => Response) {
  const fetchMock = vi.fn((input: RequestInfo | URL) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
    return Promise.resolve(handler(url))
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

describe('JobDetailsPage', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('shows a friendly message when the job does not exist', async () => {
    mockApi(() => problemResponse(404, { title: 'Not Found' }))
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    expect(await screen.findByRole('heading', { name: 'Job not found' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'View history' })).toHaveAttribute('href', '/history')
  })

  it('renders a completed job with progress and the page tree', async () => {
    const fetchMock = mockApi((url) =>
      url.endsWith('/tree')
        ? jsonResponse({ jobId: JOB_ID, status: 'Completed', root: makeTree() })
        : jsonResponse(makeJob()),
    )
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    expect(await screen.findByRole('heading', { name: 'Crawl of example.com' })).toBeInTheDocument()
    expect(screen.getByRole('progressbar', { name: 'Crawl progress' })).toHaveAttribute(
      'aria-valuenow',
      '100',
    )
    expect(screen.getByText('Processed 4 of 4 discovered pages (1 failed)')).toBeInTheDocument()
    expect(screen.getByText(/took 12s/)).toBeInTheDocument()
    expect(await screen.findByText('Example home')).toBeInTheDocument()
    expect(screen.getByText('Average domain link ratio')).toBeInTheDocument()
    // Terminal job: no cancel button.
    expect(screen.queryByRole('button', { name: 'Cancel crawl' })).not.toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it('shows the render mode and a note when JS rendering was detected', async () => {
    mockApi((url) =>
      url.endsWith('/tree')
        ? jsonResponse({ jobId: JOB_ID, status: 'Completed', root: makeTree() })
        : jsonResponse(makeJob({ renderMode: 'Auto', jsRenderingDetected: true })),
    )
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    expect(await screen.findByRole('note')).toHaveTextContent(
      'Client-side rendered site detected — pages are rendered in a headless browser.',
    )
    expect(screen.getByText('JS rendering').nextElementSibling).toHaveTextContent('Auto · in use')
  })

  it('explains missing links when a JavaScript site was not rendered (no Renderer)', async () => {
    mockApi((url) => {
      if (url.endsWith('/tree')) {
        return jsonResponse({ jobId: JOB_ID, status: 'Completed', root: makeTree() })
      }
      if (url.endsWith('/api/capabilities')) return jsonResponse({ jsRendering: false })
      return jsonResponse(makeJob({ renderMode: 'Never', jsRenderingDetected: true }))
    })
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    const hint = await screen.findByRole('note')
    expect(hint).toHaveTextContent('This site builds its pages with JavaScript.')
    expect(
      await within(hint).findByText(
        'docker compose -f docker-compose.yml -f compose.rendering.yaml up -d',
      ),
    ).toBeInTheDocument()
    expect(screen.getByText('JS rendering').nextElementSibling).toHaveTextContent(/^Never$/)
  })

  it('suggests Auto when the server can render but the job was run with Never', async () => {
    mockApi((url) => {
      if (url.endsWith('/tree')) {
        return jsonResponse({ jobId: JOB_ID, status: 'Completed', root: makeTree() })
      }
      if (url.endsWith('/api/capabilities')) return jsonResponse({ jsRendering: true })
      return jsonResponse(makeJob({ renderMode: 'Never', jsRenderingDetected: true }))
    })
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    expect(await screen.findByText(/set to Auto/)).toBeInTheDocument()
  })

  it('shows the host the start URL redirected to', async () => {
    mockApi((url) =>
      url.endsWith('/tree')
        ? jsonResponse({ jobId: JOB_ID, status: 'Completed', root: makeTree() })
        : jsonResponse(makeJob({ rootHost: 'example.com', canonicalHost: 'www.example.com' })),
    )
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    expect((await screen.findByText('Starting domain')).nextElementSibling).toHaveTextContent(
      'example.com → www.example.com · the start URL redirected here; both count as internal',
    )
  })

  it('does not show the JS rendering note for static sites', async () => {
    mockApi((url) =>
      url.endsWith('/tree')
        ? jsonResponse({ jobId: JOB_ID, status: 'Completed', root: makeTree() })
        : jsonResponse(makeJob({ renderMode: 'Never' })),
    )
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    expect(await screen.findByText('JS rendering')).toBeInTheDocument()
    expect(screen.getByText('JS rendering').nextElementSibling).toHaveTextContent(/^Never$/)
    expect(screen.queryByRole('note')).not.toBeInTheDocument()
  })

  it('offers cancel and hides the tree while the job is running', async () => {
    mockApi(() =>
      jsonResponse(
        makeJob({
          status: 'Running',
          completedAt: null,
          progress: { pagesTotal: 10, pagesProcessed: 3, pagesFailed: 0, percent: 30 },
        }),
      ),
    )
    renderRoutes(routes, `/jobs/${JOB_ID}`)

    expect(await screen.findByRole('button', { name: 'Cancel crawl' })).toBeInTheDocument()
    expect(screen.getByRole('progressbar', { name: 'Crawl progress' })).toHaveAttribute(
      'aria-valuenow',
      '30',
    )
    expect(screen.getByText(/page tree will be shown here/)).toBeInTheDocument()
  })
})
