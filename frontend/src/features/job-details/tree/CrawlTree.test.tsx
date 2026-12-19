import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { JOB_ID, makeTree } from '../../../test/fixtures'
import { jsonResponse, renderWithQueryClient } from '../../../test/utils'
import { CrawlTree } from './CrawlTree'
import { computeTreeStats } from './treeStats'

/** Accessible name of a page link, e.g. "example.com/about (opens in a new tab)". */
const pageLink = (path: string) =>
  new RegExp(`^example\\.com${path.replaceAll('/', '\\/')}\\s*\\(opens in a new tab\\)$`)

function renderTree() {
  const root = makeTree()
  const user = userEvent.setup()
  renderWithQueryClient(<CrawlTree jobId={JOB_ID} root={root} />)
  return { root, user }
}

describe('CrawlTree', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('renders the first two levels expanded by default', () => {
    renderTree()
    expect(screen.getByRole('link', { name: pageLink('') })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: pageLink('/about') })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: pageLink('/about/team') })).toBeInTheDocument()
    // Level 3 is collapsed.
    expect(
      screen.queryByRole('link', { name: pageLink('/about/team/people') }),
    ).not.toBeInTheDocument()
  })

  it('shows page details: title, status, HTTP code, ratio and errors', () => {
    renderTree()
    expect(screen.getByText('Example home')).toBeInTheDocument()
    expect(screen.getByText('62.5%')).toBeInTheDocument()
    expect(screen.getByText('(5/8 internal)')).toBeInTheDocument()
    expect(screen.getByText('HTTP 500')).toBeInTheDocument()
    expect(screen.getByText('Server returned 500')).toBeInTheDocument()
  })

  it('marks pages fetched with the headless browser', async () => {
    const { user } = renderTree()
    // The only rendered page sits on level 3, which is collapsed by default.
    expect(screen.queryByText('JS rendered')).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Expand all' }))
    const badges = screen.getAllByText('JS rendered')
    expect(badges).toHaveLength(1)
    expect(badges[0]).toHaveAttribute('title', expect.stringMatching(/headless browser/) as string)
  })

  it('expands and collapses a single node', async () => {
    const { user } = renderTree()
    const toggle = screen.getByRole('button', {
      name: /Expand 1 child pages of example\.com\/about\/team/,
    })
    expect(toggle).toHaveAttribute('aria-expanded', 'false')

    await user.click(toggle)
    expect(toggle).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByText('People')).toBeInTheDocument()

    await user.click(toggle)
    expect(screen.queryByText('People')).not.toBeInTheDocument()
  })

  it('supports expand all and collapse all', async () => {
    const { user } = renderTree()

    await user.click(screen.getByRole('button', { name: 'Expand all' }))
    expect(screen.getByText('People')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Collapse all' }))
    expect(screen.getByText('Example home')).toBeInTheDocument()
    expect(screen.queryByText('About us')).not.toBeInTheDocument()
    expect(
      screen.getByRole('button', { name: /Expand 2 child pages of example\.com/ }),
    ).toHaveAttribute('aria-expanded', 'false')
  })

  it('lazily loads outgoing links for a page', async () => {
    const { root, user } = renderTree()
    const fetchMock = vi.fn().mockResolvedValue(
      jsonResponse({
        pageId: root.pageId,
        url: root.url,
        links: [
          { url: 'https://example.com/about', isInternal: true },
          { url: 'https://other.org/', isInternal: false },
        ],
      }),
    )
    vi.stubGlobal('fetch', fetchMock)

    expect(fetchMock).not.toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: 'Show links (8)' }))

    const list = await screen.findByRole('list', { name: 'Outgoing links' })
    expect(fetchMock).toHaveBeenCalledWith(
      `/api/jobs/${JOB_ID}/pages/${root.pageId}/links`,
      expect.objectContaining({ method: 'GET' }),
    )
    expect(within(list).getByText('Internal')).toBeInTheDocument()
    expect(within(list).getByText('External')).toBeInTheDocument()
    expect(within(list).getByRole('link', { name: /other\.org/ })).toHaveAttribute(
      'rel',
      'noopener noreferrer',
    )

    await user.click(screen.getByRole('button', { name: 'Hide links' }))
    expect(screen.queryByRole('list', { name: 'Outgoing links' })).not.toBeInTheDocument()
  })
})

describe('computeTreeStats', () => {
  it('aggregates page counts and the average ratio of completed pages with links', () => {
    const stats = computeTreeStats(makeTree())
    expect(stats).toMatchObject({
      totalPages: 5,
      completed: 4,
      failed: 1,
      rendered: 1,
      maxDepth: 3,
    })
    // (0.625 + 0.75 + 0.75 + 0.75) / 4
    expect(stats.averageRatio).toBeCloseTo(0.71875)
  })

  it('handles an empty tree', () => {
    expect(computeTreeStats(null)).toMatchObject({ totalPages: 0, averageRatio: null })
  })
})
