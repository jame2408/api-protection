<script setup lang="ts">
import type { Paged, SecurityAlert, SecurityAlertAction } from '~/utils/models'

/** status、type 省略代表不篩選；revision 變動時留在原頁重新讀取。 */
const props = defineProps<{ title: string, status?: string, type?: string, revision: number }>()
defineEmits<{ act: [alert: SecurityAlert, action: SecurityAlertAction], signOut: [subject: string] }>()

const api = useApi()
const { allows } = useAuth()
const { select } = useTenant()

const alerts = usePaged(cursor => api<Paged<SecurityAlert>>('/admin/security-alerts', {
  query: { status: props.status, type: props.type, cursor },
}))
onMounted(alerts.reload)
watch(() => props.revision, () => alerts.reload())

const EVENT_FILTERS = { SourceIp: 'sourceIp', Subject: 'subject' } as const

function eventsLink({ type, targetKind, target }: SecurityAlert) {
  if (targetKind === 'Key' || target === null) return null
  return { path: '/security-events', query: { type: SECURITY_ALERT_TYPES[type]?.eventType, [EVENT_FILTERS[targetKind]]: target } }
}

async function showKey(alert: SecurityAlert) {
  select(alert.tenantId!)
  await navigateTo(`/keys/${encodeURIComponent(alert.target!)}`)
}

function handled(alert: SecurityAlert) {
  return [
    alert.acknowledgedAt && `確認：${formatTime(alert.acknowledgedAt)}，${alert.acknowledgedBy}`,
    alert.resolvedAt && `結案：${formatTime(alert.resolvedAt)}，${alert.resolvedBy}`,
  ].filter(Boolean) as string[]
}
</script>

<template>
  <section
    :aria-label="title"
    class="space-y-2"
  >
    <h2 class="font-semibold">
      {{ title }}
    </h2>
    <ListState
      :loading="alerts.loading.value"
      :error="alerts.error.value"
      :empty="alerts.items.value.length === 0"
      empty-text="沒有符合條件的安全告警。"
      @retry="alerts.reload()"
    >
      <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
        <li
          v-for="alert in alerts.items.value"
          :key="alert.alertId"
          class="flex flex-col gap-2 p-3 sm:flex-row sm:items-center sm:justify-between"
          data-testid="security-alert"
        >
          <div class="min-w-0 space-y-1">
            <p class="flex flex-wrap items-center gap-2 font-medium">
              <span>{{ SECURITY_ALERT_TYPES[alert.type]?.name ?? alert.type }}</span>
              <StatusBadge
                :label="SEVERITY[alert.severity]"
                :fallback="alert.severity"
              />
              <StatusBadge
                :label="SECURITY_ALERT_STATUS[alert.status]"
                :fallback="alert.status"
              />
            </p>
            <p class="break-all text-sm">
              {{ alert.target === null ? '來源分散或不明' : `${SECURITY_ALERT_TARGETS[alert.targetKind]} ${alert.target}` }}，累計 {{ alert.count }} 次
            </p>
            <p class="text-sm text-neutral-600">
              首次 {{ formatTime(alert.firstSeenAt) }}，最近 {{ formatTime(alert.lastSeenAt) }}，最近通知 {{ formatTime(alert.lastNotifiedAt) }}
            </p>
            <p
              v-for="line in handled(alert)"
              :key="line"
              class="break-all text-sm text-neutral-600"
            >
              {{ line }}
            </p>
            <p
              v-if="alert.resolution"
              class="break-all text-sm"
            >
              結案說明：{{ alert.resolution }}
            </p>
            <ULink
              v-if="eventsLink(alert)"
              :to="eventsLink(alert)!"
              class="text-sm text-neutral-700 underline"
            >
              查看安全事件
            </ULink>
            <UButton
              v-else-if="alert.targetKind === 'Key' && alert.target && alert.tenantId"
              variant="link"
              color="neutral"
              class="p-0 underline"
              @click="showKey(alert)"
            >
              查看金鑰
            </UButton>
          </div>
          <div class="flex shrink-0 gap-2">
            <UButton
              v-if="alert.targetKind === 'Subject' && alert.target && allows('signOutUsers')"
              color="neutral"
              variant="outline"
              size="sm"
              @click="$emit('signOut', alert.target)"
            >
              強制登出
            </UButton>
            <UButton
              v-if="alert.status === 'Open'"
              color="neutral"
              variant="outline"
              size="sm"
              @click="$emit('act', alert, 'acknowledge')"
            >
              確認
            </UButton>
            <UButton
              v-if="alert.status !== 'Resolved'"
              color="neutral"
              size="sm"
              @click="$emit('act', alert, 'resolve')"
            >
              結案
            </UButton>
          </div>
        </li>
      </ul>
    </ListState>
    <PagerBar
      :page="alerts.page.value"
      :total="alerts.total.value"
      :has-more="alerts.hasMore.value"
      :loading="alerts.loading.value"
      @previous="alerts.previous()"
      @next="alerts.next()"
    />
  </section>
</template>
