import type { ApiError } from '~~/shared/utils/errors'
import type { CursorPage } from '~/utils/models'

/** 載入一份資料；較晚發出的請求勝出，避免切換篩選或租戶時舊回應蓋掉新的。 */
export function useResource<T>(loader: () => Promise<T>) {
  const data = shallowRef<T | null>(null)
  const error = shallowRef<ApiError | null>(null)
  const loading = ref(false)
  let latest = 0

  async function reload() {
    const current = ++latest
    loading.value = true
    error.value = null
    try {
      const result = await loader()
      if (current === latest) data.value = result
    }
    catch (failure) {
      if (current === latest) {
        data.value = null
        error.value = failure as ApiError
      }
    }
    finally {
      if (current === latest) loading.value = false
    }
  }

  return { data, error, loading, reload }
}

/** 游標分頁：保留走過的游標以支援上一頁。 */
export function usePaged<T>(loader: (cursor: string | undefined) => Promise<CursorPage<T>>) {
  const trail = ref<(string | undefined)[]>([undefined])
  const resource = useResource(() => loader(trail.value.at(-1)))

  const items = computed(() => resource.data.value?.data ?? [])
  // 有些列表不算總數（null），尚未載入時顯示 0。
  const total = computed(() => (resource.data.value ? (resource.data.value.pagination.totalCount ?? null) : 0))
  const page = computed(() => trail.value.length)
  const hasMore = computed(() => resource.data.value?.pagination.hasMore ?? false)

  async function next() {
    const cursor = resource.data.value?.pagination.nextCursor
    if (!cursor) return
    trail.value = [...trail.value, cursor]
    await resource.reload()
  }

  async function previous() {
    if (trail.value.length === 1) return
    trail.value = trail.value.slice(0, -1)
    await resource.reload()
  }

  async function search() {
    trail.value = [undefined]
    await resource.reload()
  }

  return { ...resource, items, total, page, hasMore, next, previous, search }
}
