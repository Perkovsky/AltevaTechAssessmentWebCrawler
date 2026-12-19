import { isRouteErrorResponse, Link, useRouteError } from 'react-router'
import { ErrorState } from '../components/ErrorState'
import { NotFoundPage } from './NotFoundPage'

/** Route-level error element: catches render errors, failed lazy chunks and thrown responses. */
export function RouteErrorBoundary() {
  const error = useRouteError()

  if (isRouteErrorResponse(error) && error.status === 404) return <NotFoundPage />

  if (import.meta.env.DEV) console.error(error)

  const message = isRouteErrorResponse(error)
    ? `${error.status} ${error.statusText}`
    : 'An unexpected error occurred while rendering this page. Reloading usually helps — for example after the app was updated.'

  return (
    <div className="container app-main">
      <title>Error · Web Crawler</title>
      <ErrorState
        title="Something went wrong"
        message={message}
        onRetry={() => {
          window.location.reload()
        }}
      >
        <Link to="/" className="button button--ghost">
          Go home
        </Link>
      </ErrorState>
    </div>
  )
}
