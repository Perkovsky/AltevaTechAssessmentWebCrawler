import { useInfiniteQuery } from '@tanstack/react-query'
import { jobListInfiniteQueryOptions } from '../../api/queries'
import { isTerminalStatus } from '../../api/schemas'

export const HISTORY_REFRESH_INTERVAL_MS = 5_000

/** Paginated job history; auto-refreshes only while a listed job is still in progress. */
export function useJobsHistory() {
  return useInfiniteQuery({
    ...jobListInfiniteQueryOptions(),
    refetchInterval: (query) => {
      const pages = query.state.data?.pages ?? []
      const hasActiveJob = pages.some((page) =>
        page.items.some((job) => !isTerminalStatus(job.status)),
      )
      return hasActiveJob ? HISTORY_REFRESH_INTERVAL_MS : false
    },
  })
}
