import { QueryClient } from '@tanstack/react-query'
import { isApiError } from '../api/errors'

const MAX_RETRIES = 3

export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 5_000,
        retry: (failureCount, error) => {
          // Never retry 4xx or malformed responses — they will not fix themselves.
          if (isApiError(error)) return error.isRetryable && failureCount < MAX_RETRIES
          return failureCount < MAX_RETRIES
        },
        retryDelay: (attempt) => Math.min(1_000 * 2 ** attempt, 10_000),
      },
      mutations: {
        retry: false,
      },
    },
  })
}
