import { QueryClient } from '@tanstack/react-query';

export function createOpsQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 15_000,
        gcTime: 5 * 60_000,
        refetchOnWindowFocus: true,
        refetchOnReconnect: true,
        refetchIntervalInBackground: false,
        retry: 1
      },
      mutations: {
        retry: false
      }
    }
  });
}
