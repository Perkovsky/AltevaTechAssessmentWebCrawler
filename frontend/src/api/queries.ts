import { infiniteQueryOptions, queryOptions } from '@tanstack/react-query'
import { getCapabilities, getJob, getJobTree, getPageLinks, listJobs } from './jobs'

export const HISTORY_PAGE_SIZE = 20

/** Centralized, hierarchical query keys: invalidating a prefix invalidates everything below it. */
export const jobKeys = {
  all: ['jobs'] as const,
  lists: () => [...jobKeys.all, 'list'] as const,
  list: (limit: number) => [...jobKeys.lists(), { limit }] as const,
  details: () => [...jobKeys.all, 'detail'] as const,
  detail: (jobId: string) => [...jobKeys.details(), jobId] as const,
  tree: (jobId: string) => [...jobKeys.detail(jobId), 'tree'] as const,
  pageLinks: (jobId: string, pageId: number) =>
    [...jobKeys.detail(jobId), 'pages', pageId, 'links'] as const,
}

export const capabilitiesQueryOptions = () =>
  queryOptions({
    queryKey: ['capabilities'] as const,
    queryFn: ({ signal }) => getCapabilities(signal),
    // A deployment's features do not change while the page is open.
    staleTime: Infinity,
  })

export const jobQueryOptions = (jobId: string) =>
  queryOptions({
    queryKey: jobKeys.detail(jobId),
    queryFn: ({ signal }) => getJob(jobId, signal),
  })

export const jobTreeQueryOptions = (jobId: string) =>
  queryOptions({
    queryKey: jobKeys.tree(jobId),
    queryFn: ({ signal }) => getJobTree(jobId, signal),
  })

export const pageLinksQueryOptions = (jobId: string, pageId: number) =>
  queryOptions({
    queryKey: jobKeys.pageLinks(jobId, pageId),
    queryFn: ({ signal }) => getPageLinks(jobId, pageId, signal),
    // Links of a crawled page never change.
    staleTime: Infinity,
  })

export const jobListInfiniteQueryOptions = (limit: number = HISTORY_PAGE_SIZE) =>
  infiniteQueryOptions({
    queryKey: jobKeys.list(limit),
    queryFn: ({ pageParam, signal }) => listJobs({ limit, cursor: pageParam }, signal),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (lastPage) => lastPage.nextCursor ?? undefined,
  })
