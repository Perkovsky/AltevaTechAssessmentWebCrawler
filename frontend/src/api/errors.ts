import { problemDetailsSchema, type ProblemDetails } from './schemas'

export type ApiErrorKind = 'http' | 'network' | 'invalid-response'

export type FieldErrors = Readonly<Record<string, readonly string[]>>

interface ApiErrorInit {
  kind: ApiErrorKind
  status: number
  title: string
  detail?: string | undefined
  fieldErrors?: FieldErrors | undefined
  traceId?: string | undefined
  retryAfterSeconds?: number | undefined
  cause?: unknown
}

/** Single error type thrown by the API client for every failure mode. */
export class ApiError extends Error {
  readonly kind: ApiErrorKind
  /** HTTP status code, or 0 for network / invalid-response failures. */
  readonly status: number
  readonly title: string
  readonly detail: string | undefined
  /** Validation errors keyed by camelCase field name (e.g. `url`, `maxDepth`). */
  readonly fieldErrors: FieldErrors
  readonly traceId: string | undefined
  readonly retryAfterSeconds: number | undefined

  constructor(init: ApiErrorInit) {
    super(init.detail ?? init.title, { cause: init.cause })
    this.name = 'ApiError'
    this.kind = init.kind
    this.status = init.status
    this.title = init.title
    this.detail = init.detail
    this.fieldErrors = init.fieldErrors ?? {}
    this.traceId = init.traceId
    this.retryAfterSeconds = init.retryAfterSeconds
  }

  get isNotFound(): boolean {
    return this.kind === 'http' && this.status === 404
  }

  get isConflict(): boolean {
    return this.kind === 'http' && this.status === 409
  }

  get isRateLimited(): boolean {
    return this.kind === 'http' && this.status === 429
  }

  get isValidation(): boolean {
    return this.kind === 'http' && this.status === 400 && Object.keys(this.fieldErrors).length > 0
  }

  /** Whether retrying the same request might succeed (used by the query client). */
  get isRetryable(): boolean {
    if (this.kind === 'network') return true
    if (this.kind === 'invalid-response') return false
    return this.status >= 500 || this.status === 408
  }
}

export function isApiError(error: unknown): error is ApiError {
  return error instanceof ApiError
}

const DEFAULT_TITLES: Readonly<Record<number, string>> = {
  400: 'The request was invalid',
  401: 'Authentication required',
  403: 'Access denied',
  404: 'Not found',
  409: 'Conflict',
  429: 'Too many requests',
  500: 'Server error',
  502: 'Bad gateway',
  503: 'Service unavailable',
  504: 'Gateway timeout',
}

/**
 * Normalizes a validation error key to the camelCase field name used by the UI.
 * Handles ASP.NET variants such as `Url`, `$.maxDepth` or `request.MaxPages`.
 */
export function normalizeFieldKey(key: string): string {
  const withoutPrefix = key.replace(/^\$\.?/, '')
  const lastSegment = withoutPrefix.split('.').pop() ?? withoutPrefix
  if (lastSegment.length === 0) return ''
  return lastSegment.charAt(0).toLowerCase() + lastSegment.slice(1)
}

function normalizeFieldErrors(errors: ProblemDetails['errors']): FieldErrors {
  if (!errors) return {}
  const result: Record<string, string[]> = {}
  for (const [key, messages] of Object.entries(errors)) {
    const field = normalizeFieldKey(key)
    const bucket = (result[field] ??= [])
    bucket.push(...messages)
  }
  return result
}

function parseRetryAfter(headerValue: string | null): number | undefined {
  if (!headerValue) return undefined
  const seconds = Number(headerValue)
  if (Number.isFinite(seconds) && seconds >= 0) return Math.ceil(seconds)
  const date = Date.parse(headerValue)
  if (Number.isNaN(date)) return undefined
  return Math.max(0, Math.ceil((date - Date.now()) / 1000))
}

/** Builds an {@link ApiError} from a non-2xx response, parsing RFC 9457 Problem Details when present. */
export async function apiErrorFromResponse(response: Response): Promise<ApiError> {
  const retryAfterSeconds = parseRetryAfter(response.headers.get('Retry-After'))
  const fallbackTitle =
    DEFAULT_TITLES[response.status] ??
    (response.statusText || `Request failed (${response.status})`)

  let body: unknown
  const text = await response.text().catch(() => '')
  if (text.length > 0) {
    try {
      body = JSON.parse(text)
    } catch {
      body = undefined
    }
  }

  const parsed = problemDetailsSchema.safeParse(body)
  if (!parsed.success) {
    return new ApiError({
      kind: 'http',
      status: response.status,
      title: fallbackTitle,
      retryAfterSeconds,
    })
  }

  const problem = parsed.data
  return new ApiError({
    kind: 'http',
    status: response.status,
    title: problem.title ?? fallbackTitle,
    detail: problem.detail,
    fieldErrors: normalizeFieldErrors(problem.errors),
    traceId: problem.traceId,
    retryAfterSeconds,
  })
}

/** Human-readable message for any error, suitable for display. */
export function getErrorMessage(error: unknown): string {
  if (isApiError(error)) {
    if (error.isRateLimited && error.retryAfterSeconds !== undefined) {
      return `${error.detail ?? error.title}. Try again in ${error.retryAfterSeconds}s.`
    }
    return error.detail ?? error.title
  }
  if (error instanceof Error && error.message) return error.message
  return 'Something went wrong.'
}
