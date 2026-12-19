import { createBrowserRouter, type RouteObject } from 'react-router'
import { PageLoader } from '../components/Spinner'
import { NotFoundPage } from './NotFoundPage'
import { RootLayout } from './RootLayout'
import { RouteErrorBoundary } from './RouteErrorBoundary'

export const routes: RouteObject[] = [
  {
    path: '/',
    Component: RootLayout,
    ErrorBoundary: RouteErrorBoundary,
    HydrateFallback: PageLoader,
    children: [
      {
        // Pathless route so page-level errors render inside the layout (header stays usable).
        ErrorBoundary: RouteErrorBoundary,
        children: [
          {
            index: true,
            lazy: async () => ({
              Component: (await import('../features/start-crawl/StartCrawlPage')).StartCrawlPage,
            }),
          },
          {
            path: 'jobs/:jobId',
            lazy: async () => ({
              Component: (await import('../features/job-details/JobDetailsPage')).JobDetailsPage,
            }),
          },
          {
            path: 'history',
            lazy: async () => ({
              Component: (await import('../features/history/HistoryPage')).HistoryPage,
            }),
          },
          { path: '*', Component: NotFoundPage },
        ],
      },
    ],
  },
]

export function createAppRouter() {
  return createBrowserRouter(routes)
}
