import type { ReactNode } from 'react'
import { getErrorMessage, isApiError } from '../api/errors'

interface ErrorStateProps {
  title?: string
  error?: unknown
  /** Overrides the message derived from `error`. */
  message?: string
  onRetry?: () => void
  isRetrying?: boolean
  /** Extra actions (e.g. navigation links). */
  children?: ReactNode
}

export function ErrorState({
  title = 'Something went wrong',
  error,
  message,
  onRetry,
  isRetrying = false,
  children,
}: ErrorStateProps) {
  const text = message ?? (error === undefined ? undefined : getErrorMessage(error))
  const traceId = isApiError(error) ? error.traceId : undefined
  return (
    <div className="state state--error" role="alert">
      <h2 className="state__title">{title}</h2>
      {text && <p className="state__message">{text}</p>}
      {traceId && (
        <p className="state__meta">
          Trace ID: <code>{traceId}</code>
        </p>
      )}
      {(onRetry ?? children) && (
        <div className="state__actions">
          {onRetry && (
            <button type="button" className="button" onClick={onRetry} disabled={isRetrying}>
              {isRetrying ? 'Retrying…' : 'Retry'}
            </button>
          )}
          {children}
        </div>
      )}
    </div>
  )
}
