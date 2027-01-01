<script setup lang="ts">
import type { CursorPage, SecurityEvent, Tenant } from '~/utils/models'
import { MACHINE_ROLES } from '~~/shared/utils/roles'

definePageMeta({ permission: 'viewSecurityEvents' })

const api = useApi()
const route = useRoute()
const { allows } = useAuth()
const signOut = useTemplateRef('signOut')
// 系統帳號不受強制登出影響，不給入口。
const canSignOut = (event: SecurityEvent) => allows('signOutUsers') && Boolean(event.subject)
  && !(MACHINE_ROLES as readonly string[]).includes(event.role ?? '')

// 安全告警頁的連結用網址帶篩選條件。
const queryText = (name: string) => (typeof route.query[name] === 'string' ? (route.query[name] as string) : '')
const type = queryText('type')

const filter = reactive({
  type: Object.hasOwn(SECURITY_EVENT_TYPES, type) ? type : ALL,
  subject: queryText('subject'),
  sourceIp: queryText('sourceIp'),
  tenantId: ALL,
  from: '',
  to: '',
})
const chosen = (value: string) => (value === ALL ? undefined : value)

const events = usePaged(cursor => api<CursorPage<SecurityEvent>>('/admin/security-events', {
  query: {
    type: chosen(filter.type),
    subject: filter.subject.trim() || undefined,
    sourceIp: filter.sourceIp.trim() || undefined,
    tenantId: chosen(filter.tenantId),
    from: toIso(filter.from),
    to: toIso(filter.to),
    cursor,
  },
}))
const tenants = useResource(() => fetchAll<Tenant>(api, '/admin/tenants'))
const tenantName = (id: string) => tenants.data.value?.find(t => t.tenantId === id)?.name ?? id

onMounted(() => {
  events.reload()
  tenants.reload()
})

// 在這裡組字串：分成多段樣板時，全形逗號前會多出空格。
function actor(event: SecurityEvent): string {
  return [
    event.sourceIp && `來源 ${event.sourceIp}`,
    event.subject && `使用者 ${event.subject}${event.role ? `（${EVENT_ROLE_NAMES[event.role] ?? event.role}）` : ''}`,
    event.agent && `由 AI 代理人 ${event.agent} 代為操作`,
    event.tenantId && `租戶 ${tenantName(event.tenantId)}`,
    event.targetTenantId && `目標租戶 ${tenantName(event.targetTenantId)}`,
    event.keyId && `金鑰 ${event.keyId}`,
  ].filter(Boolean).join('，')
}
</script>

<template>
  <div class="space-y-4">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <h1 class="text-xl font-semibold">
        安全事件
      </h1>
      <UButton
        v-if="allows('signOutUsers')"
        color="neutral"
        variant="outline"
        @click="signOut?.open(null)"
      >
        強制登出使用者
      </UButton>
    </div>
    <SignOutHost ref="signOut" />
    <p class="text-sm text-neutral-600">
      同一分鐘內相同來源與原因的事件合併成一筆並累計次數，寫入約有數秒延遲。
    </p>

    <form
      class="grid grid-cols-1 items-end gap-2 sm:grid-cols-3"
      @submit.prevent="events.search()"
    >
      <UFormField label="類型">
        <USelect
          v-model="filter.type"
          :items="[{ label: '全部', value: ALL }, ...options(SECURITY_EVENT_TYPES)]"
          class="w-full"
        />
      </UFormField>
      <UFormField label="使用者">
        <UInput
          v-model="filter.subject"
          class="w-full"
        />
      </UFormField>
      <UFormField label="來源 IP">
        <UInput
          v-model="filter.sourceIp"
          class="w-full"
        />
      </UFormField>
      <UFormField label="租戶">
        <USelect
          v-model="filter.tenantId"
          :items="[{ label: '全部', value: ALL }, ...(tenants.data.value ?? []).map(t => ({ label: t.name, value: t.tenantId }))]"
          class="w-full"
        />
      </UFormField>
      <UFormField label="起始時間">
        <UInput
          v-model="filter.from"
          type="datetime-local"
          class="w-full"
        />
      </UFormField>
      <UFormField label="結束時間">
        <UInput
          v-model="filter.to"
          type="datetime-local"
          class="w-full"
        />
      </UFormField>
      <UButton
        type="submit"
        color="neutral"
        variant="outline"
        class="justify-center sm:w-24"
      >
        查詢
      </UButton>
    </form>

    <ErrorAlert
      :error="tenants.error.value"
      @retry="tenants.reload()"
    />
    <ListState
      :loading="events.loading.value"
      :error="events.error.value"
      :empty="events.items.value.length === 0"
      empty-text="沒有符合條件的安全事件。"
      @retry="events.reload()"
    >
      <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
        <li
          v-for="event in events.items.value"
          :key="event.eventId"
          class="space-y-1 p-3"
          data-testid="security-event"
        >
          <p class="flex flex-wrap items-center gap-2 font-medium">
            <span>{{ SECURITY_EVENT_TYPES[event.type] ?? event.type }}</span>
            <span
              v-if="event.reason"
              class="break-all text-sm font-normal"
            >{{ SECURITY_EVENT_REASONS[event.reason] ?? event.reason }}</span>
            <UBadge
              color="neutral"
              variant="subtle"
            >
              {{ event.count }} 次
            </UBadge>
          </p>
          <p class="text-sm text-neutral-600">
            首次 {{ formatTime(event.firstSeenAt) }}，最近 {{ formatTime(event.lastSeenAt) }}
          </p>
          <p
            v-if="actor(event)"
            class="break-all text-sm text-neutral-600"
          >
            {{ actor(event) }}
          </p>
          <p
            v-if="event.route"
            class="break-all font-mono text-xs text-neutral-600"
          >
            {{ event.method }} {{ event.route }}
          </p>
          <p
            v-if="event.userAgent"
            class="break-all text-xs text-neutral-500"
          >
            {{ event.userAgent }}
          </p>
          <UButton
            v-if="canSignOut(event)"
            color="neutral"
            variant="outline"
            size="sm"
            @click="signOut?.open(event.subject)"
          >
            強制登出
          </UButton>
        </li>
      </ul>
    </ListState>
    <PagerBar
      :page="events.page.value"
      :total="events.total.value"
      :has-more="events.hasMore.value"
      :loading="events.loading.value"
      @previous="events.previous()"
      @next="events.next()"
    />
  </div>
</template>
