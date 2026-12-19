import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../../api/errors'
import { StartCrawlForm } from './StartCrawlForm'

function setup(props: Partial<Parameters<typeof StartCrawlForm>[0]> = {}) {
  const onSubmit = vi.fn()
  const user = userEvent.setup()
  render(<StartCrawlForm onSubmit={onSubmit} isPending={false} submitError={null} {...props} />)
  return { onSubmit, user, urlInput: screen.getByLabelText('Website URL') }
}

describe('StartCrawlForm', () => {
  it('requires a URL and focuses the invalid field', async () => {
    const { onSubmit, user, urlInput } = setup()
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))

    expect(onSubmit).not.toHaveBeenCalled()
    expect(urlInput).toHaveAttribute('aria-invalid', 'true')
    expect(urlInput).toHaveAccessibleDescription(/Enter a URL to crawl\./)
    expect(urlInput).toHaveFocus()
  })

  it('rejects non-http(s) URLs', async () => {
    const { onSubmit, user, urlInput } = setup()
    await user.type(urlInput, 'ftp://example.com')
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))

    expect(onSubmit).not.toHaveBeenCalled()
    expect(screen.getByText(/Enter a valid http\(s\) URL/)).toBeInTheDocument()
  })

  it('validates max depth range', async () => {
    const { onSubmit, user, urlInput } = setup()
    await user.type(urlInput, 'example.com')
    const depth = screen.getByLabelText('Max depth')
    await user.clear(depth)
    await user.type(depth, '9')
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))

    expect(onSubmit).not.toHaveBeenCalled()
    expect(depth).toHaveAccessibleDescription(/Max depth must be between 0 and 5\./)
  })

  it('opens "Advanced" and focuses max pages when it is invalid', async () => {
    const { onSubmit, user, urlInput } = setup()
    await user.type(urlInput, 'example.com')
    await user.click(screen.getByText('Advanced'))
    const maxPages = screen.getByLabelText('Max pages')
    await user.clear(maxPages)
    await user.type(maxPages, '5000')
    await user.click(screen.getByText('Advanced')) // collapse again
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))

    expect(onSubmit).not.toHaveBeenCalled()
    expect(maxPages).toBeVisible()
    expect(maxPages).toHaveFocus()
    expect(screen.getByText('Max pages must be between 1 and 1000.')).toBeInTheDocument()
  })

  it('normalizes the URL and submits defaults', async () => {
    const { onSubmit, user, urlInput } = setup()
    await user.type(urlInput, '  example.com/docs ')
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))

    expect(onSubmit).toHaveBeenCalledWith({
      url: 'https://example.com/docs',
      maxDepth: 2,
      maxPages: 200,
      renderMode: 'Auto',
    })
    expect(urlInput).toHaveValue('https://example.com/docs')
  })

  it('omits optional limits that were cleared', async () => {
    const { onSubmit, user, urlInput } = setup()
    await user.type(urlInput, 'https://example.com')
    await user.clear(screen.getByLabelText('Max depth'))
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))

    expect(onSubmit).toHaveBeenCalledWith({
      url: 'https://example.com',
      maxPages: 200,
      renderMode: 'Auto',
    })
  })

  it('sends the selected JavaScript rendering mode', async () => {
    const { onSubmit, user, urlInput } = setup()
    await user.type(urlInput, 'https://spa.example.com')
    await user.click(screen.getByText('Advanced'))

    const group = screen.getByRole('group', { name: 'JavaScript rendering' })
    expect(within(group).getByRole('radio', { name: /Auto/ })).toBeChecked()
    const always = within(group).getByRole('radio', { name: /Always/ })
    expect(always).toHaveAccessibleDescription(/headless browser/)
    await user.click(always)
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))

    expect(onSubmit).toHaveBeenCalledWith({
      url: 'https://spa.example.com',
      maxDepth: 2,
      maxPages: 200,
      renderMode: 'Always',
    })
  })

  it('shows a server renderMode error under the rendering options', () => {
    const submitError = new ApiError({
      kind: 'http',
      status: 400,
      title: 'One or more validation errors occurred.',
      fieldErrors: { renderMode: ['JavaScript rendering is disabled on this server.'] },
    })
    setup({ submitError })

    // "Advanced" is opened automatically so the error is visible.
    const group = screen.getByRole('group', { name: 'JavaScript rendering' })
    expect(group).toBeVisible()
    expect(group).toHaveAccessibleDescription('JavaScript rendering is disabled on this server.')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('replaces the rendering options with a note and sends Never when the server cannot render', async () => {
    const { onSubmit, user, urlInput } = setup({ jsRenderingAvailable: false })
    await user.click(screen.getByText('Advanced'))

    expect(screen.queryByRole('radio')).not.toBeInTheDocument()
    expect(screen.getByRole('note')).toHaveTextContent('the Renderer service is not running')

    await user.type(urlInput, 'example.com')
    await user.click(screen.getByRole('button', { name: 'Start crawl' }))
    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ renderMode: 'Never' }))
  })

  it('disables the submit button while pending', () => {
    setup({ isPending: true })
    expect(screen.getByRole('button', { name: 'Starting…' })).toBeDisabled()
  })

  it('shows server validation errors next to their fields', () => {
    const submitError = new ApiError({
      kind: 'http',
      status: 400,
      title: 'One or more validation errors occurred.',
      fieldErrors: { url: ['Host could not be resolved.'], somethingElse: ['Unmapped problem.'] },
    })
    const { urlInput } = setup({ submitError })

    expect(urlInput).toHaveAccessibleDescription(/Host could not be resolved\./)
    expect(screen.getByRole('alert')).toHaveTextContent('Unmapped problem.')
  })

  it('shows generic errors in an alert', () => {
    const submitError = new ApiError({
      kind: 'http',
      status: 429,
      title: 'Too many requests',
      retryAfterSeconds: 10,
    })
    setup({ submitError })
    expect(screen.getByRole('alert')).toHaveTextContent('Too many requests. Try again in 10s.')
  })
})
