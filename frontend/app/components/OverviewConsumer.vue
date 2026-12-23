<script setup lang="ts">
import type { KeySummary, Paged } from '~/utils/models'

// Consumer 不能查租戶層級端點，只能從自己的金鑰清單統計。
const { user } = useAuth()
const { path } = useTenant()
const api = useApi()

const list = (query: Record<string, unknown>) =>
  api<Paged<KeySummary>>(path(`/consumers/${encodeURIComponent(user.value?.consumerId ?? '')}/keys`), { query })

const overview = useResource(async () => {
  const statuses = await Promise.all(Object.entries(KEY_STATUS).map(async ([status, label]) => ({
    label: label.text,
    value: (await list({ status, pageSize: 1 })).pagination.totalCount,
    to: `/keys?status=${status}`,
  })))

  // 啟用中金鑰每個環境有數量上限，一頁即可涵蓋。
  const active = (await list({ status: 'Active', pageSize: 100 })).data
  const expiring = [30, 7, 1].map(days => ({
    label: `${days} 天內到期`,
    value: active.filter(k => Date.parse(k.expiresAt) <= Date.parse(daysFromNow(days))).length,
    to: '/keys?status=Active',
  }))
  const idleBefore = daysFromNow(-90)
  const attention = [{
    label: '90 天未使用',
    value: active.filter(k => Date.parse(k.lastUsedAt ?? k.createdAt) < Date.parse(idleBefore)).length,
    to: '/keys?status=Active',
  }]

  return { statuses, expiring, attention }
})

onMounted(overview.reload)
</script>

<template>
  <OverviewSections
    :overview="overview.data.value"
    :loading="overview.loading.value"
    :error="overview.error.value"
    @retry="overview.reload()"
  />
</template>
