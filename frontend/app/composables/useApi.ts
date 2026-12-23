import { toApiError } from '~~/shared/utils/errors'

interface Options {
  method?: 'GET' | 'POST' | 'PUT'
  query?: Record<string, unknown>
  body?: Record<string, unknown>
}

/** 經 BFF 呼叫 API。回應不進 useState 或 payload，金鑰明文只留在呼叫端的區域狀態。 */
export function useApi() {
  const { forget } = useAuth()

  return async function api<T>(path: string, options: Options = {}): Promise<T> {
    try {
      return await $fetch<T>(`/api/bff${path}`, { ...options, retry: 0 }) as T
    }
    catch (error) {
      const failure = toApiError(error)
      if (failure.status === 401) {
        forget()
        await navigateTo('/login?expired=1')
      }
      throw failure
    }
  }
}
