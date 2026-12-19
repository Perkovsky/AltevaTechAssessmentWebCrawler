import { useMutation, useQueryClient } from '@tanstack/react-query'
import { startCrawl } from '../../api/jobs'
import { jobKeys } from '../../api/queries'

export function useStartCrawl() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: startCrawl,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: jobKeys.lists() }),
  })
}
