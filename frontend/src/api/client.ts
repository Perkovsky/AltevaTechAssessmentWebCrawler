import type { z } from 'zod'
import { ApiError, apiErrorFromResponse } from './errors'

const BASE_URL = (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, '')

type HttpMethod = 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'

interface RequestOptions {
  method?: HttpMethod
  body?: unknown
  signal?: AbortSignal | undefined
}

async function send(
  path: string,
  { method = 'GET', body, signal }: RequestOptions,
): Promise<Response> {
  const headers = new Headers({ Accept: 'application/json, application/problem+json' })
  const init: RequestInit = { method, headers, signal: signal ?? null, credentials: 'same-origin' }
  if (body !== undefined) {
    headers.set('Content-Type', 'application/json')
    init.body = JSON.stringify(body)
  }

  let response: Response
  try {
    response = await fetch(`${BASE_URL}${path}`, init)
  } catch (error) {
    // Let aborts propagate untouched so TanStack Query can recognise cancellation.
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError({
      kind: 'network',
      status: 0,
      title: 'Network error',
      detail: 'Could not reach the server. Check your connection and try again.',
      cause: error,
    })
  }

  if (!response.ok) throw await apiErrorFromResponse(response)
  return response
}

/** Performs a request and validates the JSON response body against `schema`. */
export async function requestJson<TSchema extends z.ZodType>(
  path: string,
  schema: TSchema,
  options: RequestOptions = {},
): Promise<z.infer<TSchema>> {
  const response = await send(path, options)

  let json: unknown
  try {
    json = await response.json()
  } catch (error) {
    throw new ApiError({
      kind: 'invalid-response',
      status: 0,
      title: 'Unexpected server response',
      detail: 'The server returned a response that is not valid JSON.',
      cause: error,
    })
  }

  const parsed = schema.safeParse(json)
  if (!parsed.success) {
    if (import.meta.env.DEV) console.error(`Response validation failed for ${path}`, parsed.error)
    throw new ApiError({
      kind: 'invalid-response',
      status: 0,
      title: 'Unexpected server response',
      detail: 'The server returned data in an unexpected format.',
      cause: parsed.error,
    })
  }
  return parsed.data
}

/** Performs a request whose response body is ignored (e.g. 204 No Content). */
export async function requestVoid(path: string, options: RequestOptions = {}): Promise<void> {
  const response = await send(path, options)
  // Drain the body so the connection can be reused.
  await response.body?.cancel().catch(() => undefined)
}
