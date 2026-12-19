import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cancelJob } from '../../api/jobs'
import { jobKeys, jobQueryOptions, jobTreeQueryOptions } from '../../api/queries'
import { isTerminalStatus } from '../../api/schemas'

export const JOB_POLL_INTERVAL_MS = 1_500

/** Job details, polled while the job is still Pending/Running. */
export function useJob(jobId: string) {
  return useQuery({
    ...jobQueryOptions(jobId),
    refetchInterval: (query) => {
      const { data, status } = query.state
      // Stop on hard errors with no data (e.g. 404); transient errors keep polling.
      if (!data) return status === 'error' ? false : JOB_POLL_INTERVAL_MS
      return isTerminalStatus(data.status) ? false : JOB_POLL_INTERVAL_MS
    },
  })
}

/** Page tree; only fetched once the job reached a terminal state (it no longer changes then). */
export function useJobTree(jobId: string, enabled: boolean) {
  return useQuery({
    ...jobTreeQueryOptions(jobId),
    enabled,
    staleTime: Infinity,
  })
}

export function useCancelJob(jobId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => cancelJob(jobId),
    onSettled: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: jobKeys.detail(jobId) }),
        queryClient.invalidateQueries({ queryKey: jobKeys.lists() }),
      ]),
  })
}
