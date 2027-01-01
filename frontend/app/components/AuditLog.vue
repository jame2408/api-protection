<script setup lang="ts">
import type { AuditEntry, Paged } from '~/utils/models'

/** 省略時是目前選擇的租戶。 */
const props = defineProps<{ tenant?: string }>()

const { path } = useTenant()
const api = useApi()

const filter = reactive({ timeFrom: '', timeTo: '', actor: '', action: ALL, resourceType: ALL, resourceId: '' })
const chosen = (value: string) => (value === ALL ? undefined : value)

const logs = usePaged(cursor => api<Paged<AuditEntry>>(path('/audit-logs', props.tenant), {
  query: {
    timeFrom: toIso(filter.timeFrom),
    timeTo: toIso(filter.timeTo),
    actor: filter.actor.trim() || undefined,
    action: chosen(filter.action),
    resourceType: chosen(filter.resourceType),
    resourceId: filter.resourceId.trim() || undefined,
    cursor,
  },
}))
onMounted(logs.reload)

const json = (value: unknown) => JSON.stringify(value, null, 2)
</script>

<template>
  <form
    class="grid grid-cols-1 items-end gap-2 sm:grid-cols-3"
    @submit.prevent="logs.search()"
  >
    <UFormField label="起始時間">
      <UInput
        v-model="filter.timeFrom"
        type="datetime-local"
        class="w-full"
      />
    </UFormField>
    <UFormField label="結束時間">
      <UInput
        v-model="filter.timeTo"
        type="datetime-local"
        class="w-full"
      />
    </UFormField>
    <UFormField label="執行者 ID">
      <UInput
        v-model="filter.actor"
        class="w-full"
      />
    </UFormField>
    <UFormField label="操作類型">
      <USelect
        v-model="filter.action"
        :items="[{ label: '全部', value: ALL }, ...options(AUDIT_ACTIONS)]"
        class="w-full"
      />
    </UFormField>
    <UFormField label="資源類型">
      <USelect
        v-model="filter.resourceType"
        :items="[{ label: '全部', value: ALL }, ...options(RESOURCE_TYPES)]"
        class="w-full"
      />
    </UFormField>
    <UFormField label="資源 ID">
      <UInput
        v-model="filter.resourceId"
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

  <ListState
    :loading="logs.loading.value"
    :error="logs.error.value"
    :empty="logs.items.value.length === 0"
    empty-text="沒有符合條件的稽核紀錄。"
    @retry="logs.reload()"
  >
    <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
      <li
        v-for="entry in logs.items.value"
        :key="entry.eventId"
        class="space-y-1 p-3"
      >
        <p class="font-medium">
          {{ AUDIT_ACTIONS[entry.action] ?? entry.action }}
          <span class="text-sm font-normal text-neutral-600">{{ formatTime(entry.occurredAt) }}</span>
        </p>
        <p class="break-all text-sm text-neutral-600">
          執行者 {{ entry.actor.name }}（{{ entry.actor.id }}）<template v-if="entry.actor.agent">，由 AI 代理人 {{ entry.actor.agent }} 代為操作</template>，{{ RESOURCE_TYPES[entry.resourceType] ?? entry.resourceType }} {{ entry.resourceId }}
        </p>
        <p
          v-if="entry.reason"
          class="break-all text-sm"
        >
          原因：{{ entry.reason }}
        </p>
        <details class="text-sm">
          <summary class="cursor-pointer text-neutral-700">
            變更內容與來源
          </summary>
          <pre class="mt-1 overflow-x-auto rounded-md bg-neutral-100 p-2 text-xs">{{ json({ before: entry.snapshotBefore, after: entry.snapshotAfter, context: entry.context, correlationId: entry.correlationId }) }}</pre>
        </details>
      </li>
    </ul>
  </ListState>
  <PagerBar
    :page="logs.page.value"
    :total="logs.total.value"
    :has-more="logs.hasMore.value"
    :loading="logs.loading.value"
    @previous="logs.previous()"
    @next="logs.next()"
  />

  <AuditExports :tenant="tenant" />
</template>
