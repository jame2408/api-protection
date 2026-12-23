import type { Paged } from '~/utils/models'

/** 走完游標取回全部；給下拉選單與需要在前端比對的清單用。 */
export async function fetchAll<T>(
  api: ReturnType<typeof useApi>, path: string, query: Record<string, unknown> = {},
): Promise<T[]> {
  const all: T[] = []
  let cursor: string | undefined
  do {
    const page: Paged<T> = await api<Paged<T>>(path, { query: { ...query, pageSize: 100, cursor } })
    all.push(...page.data)
    cursor = page.pagination.hasMore ? (page.pagination.nextCursor ?? undefined) : undefined
  } while (cursor)
  return all
}
