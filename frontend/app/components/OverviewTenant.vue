<script setup lang="ts">
import type { Paged } from '~/utils/models'

const { allows } = useAuth()
const { path } = useTenant()
const api = useApi()

// 只取 totalCount，每個指標抓一筆。
const count = async (suffix: string, query: Record<string, unknown>) =>
  (await api<Paged<unknown>>(path(suffix), { query: { ...query, pageSize: 1 } })).pagination.totalCount

const stat = async (label: string, suffix: string, query: Record<string, unknown>, to: string) =>
  ({ label, to, value: await count(suffix, query) })

const overview = useResource(async () => {
  const attentionStats = [stat('90 天未使用', '/keys', { status: 'Active', unusedSince: daysFromNow(-90) },
    '/keys?status=Active&unusedDays=90')]
  if (allows('viewAlerts')) {
    attentionStats.push(stat('未處理警報', '/alerts', { status: 'Open' }, '/alerts?status=Open'))
  }

  const [statuses, expiring, attention] = await Promise.all([
    Promise.all(Object.entries(KEY_STATUS).map(([status, label]) =>
      stat(label.text, '/keys', { status }, `/keys?status=${status}`))),
    Promise.all([30, 7, 1].map(days => stat(`${days} 天內到期`, '/keys',
      { status: 'Active', expiresBefore: daysFromNow(days) }, `/keys?status=Active&expiresWithin=${days}`))),
    Promise.all(attentionStats),
  ])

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
