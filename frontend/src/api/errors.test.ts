import { afterEach, describe, expect, it, vi } from 'vitest'
import { problemResponse, jsonResponse } from '../test/utils'
import { requestJson } from './client'
import { ApiError, apiErrorFromResponse, getErrorMessage, normalizeFieldKey } from './errors'
import { jobSchema } from './schemas'
import { makeJob } from '../test/fixtures'

describe('normalizeFieldKey', () => {
  it.each([
    ['url', 'url'],
    ['Url', 'url'],
    ['MaxDepth', 'maxDepth'],
    ['$.maxPages', 'maxPages'],
    ['request.MaxPages', 'maxPages'],
  ])('%s → %s', (input, expected) => {
    expect(normalizeFieldKey(input)).toBe(expected)
  })
})

describe('apiErrorFromResponse', () => {
  it('parses RFC 9457 validation problem details', async () => {
    const error = await apiErrorFromResponse(
      problemResponse(400, {
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
        title: 'One or more validation errors occurred.',
        errors: { url: ['URL must be absolute.'], MaxDepth: ['Must be between 0 and 5.'] },
        traceId: '00-abc-01',
      }),
    )
    expect(error).toBeInstanceOf(ApiError)
    expect(error.kind).toBe('http')
    expect(error.status).toBe(400)
    expect(error.isValidation).toBe(true)
    expect(error.title).toBe('One or more validation errors occurred.')
    expect(error.fieldErrors).toEqual({
      url: ['URL must be absolute.'],
      maxDepth: ['Must be between 0 and 5.'],
    })
    expect(error.traceId).toBe('00-abc-01')
  })

  it('recognises 404 and uses detail as the message', async () => {
    const error = await apiErrorFromResponse(
      problemResponse(404, { title: 'Not Found', detail: 'Job abc was not found.' }),
    )
    expect(error.isNotFound).toBe(true)
    expect(error.isRetryable).toBe(false)
    expect(getErrorMessage(error)).toBe('Job abc was not found.')
  })

  it('reads Retry-After for 429 responses', async () => {
    const error = await apiErrorFromResponse(
      problemResponse(429, { title: 'Too Many Requests' }, { 'Retry-After': '30' }),
    )
    expect(error.isRateLimited).toBe(true)
    expect(error.retryAfterSeconds).toBe(30)
    expect(getErrorMessage(error)).toBe('Too Many Requests. Try again in 30s.')
  })

  it('falls back to a generic title for non-JSON bodies', async () => {
    const error = await apiErrorFromResponse(
      new Response('<html>Bad gateway</html>', {
        status: 502,
        headers: { 'Content-Type': 'text/html' },
      }),
    )
    expect(error.status).toBe(502)
    expect(error.title).toBe('Bad gateway')
    expect(error.isRetryable).toBe(true)
    expect(error.fieldErrors).toEqual({})
  })
})

describe('requestJson', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('returns validated data on success', async () => {
    const job = makeJob()
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(jsonResponse(job)))
    await expect(requestJson('/api/jobs/1', jobSchema)).resolves.toEqual(job)
  })

  it('throws an invalid-response ApiError when the payload does not match the schema', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(jsonResponse({ jobId: 1 })))
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    await expect(requestJson('/api/jobs/1', jobSchema)).rejects.toMatchObject({
      name: 'ApiError',
      kind: 'invalid-response',
    })
  })

  it('wraps fetch failures in a network ApiError', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')))
    await expect(requestJson('/api/jobs/1', jobSchema)).rejects.toMatchObject({
      kind: 'network',
      status: 0,
      isRetryable: true,
    })
  })

  it('throws a parsed ApiError for problem responses', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(problemResponse(404, { title: 'Not Found' })))
    await expect(requestJson('/api/jobs/1', jobSchema)).rejects.toMatchObject({
      status: 404,
      isNotFound: true,
    })
  })
})
