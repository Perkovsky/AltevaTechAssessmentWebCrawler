import { Link } from 'react-router'
import { EmptyState } from '../components/EmptyState'

export function NotFoundPage() {
  return (
    <>
      <title>Page not found · Web Crawler</title>
      <EmptyState title="Page not found">
        <p>The page you are looking for does not exist.</p>
        <p>
          <Link to="/" className="button">
            Start a crawl
          </Link>
        </p>
      </EmptyState>
    </>
  )
}
