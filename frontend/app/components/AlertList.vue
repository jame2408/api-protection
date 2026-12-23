<script setup lang="ts">
import type { Alert, Paged } from '~/utils/models'
import { checkReason } from '~~/shared/utils/validation'

const route = useRoute()
const { allows } = useAuth()
const { path } = useTenant()
const api = useApi()
const form = useSubmit()

const filter = reactive({
  status: typeof route.query.status === 'string' ? route.query.status : ALL,
  severity: ALL,
  keyId: '',
})
const chosen = (value: string) => (value === ALL ? undefined : value)

const alerts = usePaged(cursor => api<Paged<Alert>>(path('/alerts'), {
  query: {
    status: chosen(filter.status),
    severity: chosen(filter.severity),
    keyId: filter.keyId.trim() || undefined,
    cursor,
  },
}))
onMounted(alerts.reload)

const target = ref<{ alert: Alert, action: 'acknowledge' | 'resolve' } | null>(null)
const resolution = ref('')

function open(alert: Alert, action: 'acknowledge' | 'resolve') {
  form.reset()
  resolution.value = ''
  target.value = { alert, action }
}

async function run() {
  const { alert, action } = target.value!
  const check = action === 'resolve' && checkReason(resolution.value) ? '請填寫解決說明（最多 1000 字元）。' : null
  if (await form.submit(check, async () => {
    await api(path(`/alerts/${encodeURIComponent(alert.alertId)}/${action}`), {
      method: 'POST',
      body: action === 'resolve' ? { resolution: resolution.value.trim() } : undefined,
    })
  })) {
    target.value = null
    await alerts.reload()
  }
}
</script>

<template>
  <form
    class="flex flex-wrap items-end gap-2"
    @submit.prevent="alerts.search()"
  >
    <UFormField label="狀態">
      <USelect
        v-model="filter.status"
        :items="[{ label: '全部', value: ALL }, ...options(ALERT_STATUS)]"
        class="w-32"
      />
    </UFormField>
    <UFormField label="嚴重度">
      <USelect
        v-model="filter.severity"
        :items="[{ label: '全部', value: ALL }, ...options(SEVERITY)]"
        class="w-32"
      />
    </UFormField>
    <UFormField label="金鑰 ID">
      <UInput v-model="filter.keyId" />
    </UFormField>
    <UButton
      type="submit"
      color="neutral"
      variant="outline"
    >
      查詢
    </UButton>
  </form>

  <ListState
    :loading="alerts.loading.value"
    :error="alerts.error.value"
    :empty="alerts.items.value.length === 0"
    empty-text="沒有符合條件的警報。"
    @retry="alerts.reload()"
  >
    <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
      <li
        v-for="alert in alerts.items.value"
        :key="alert.alertId"
        class="flex flex-col gap-2 p-3 sm:flex-row sm:items-center sm:justify-between"
      >
        <div class="min-w-0 space-y-1">
          <p class="flex flex-wrap items-center gap-2 font-medium">
            <span class="break-all">{{ alert.ruleName }}</span>
            <StatusBadge
              :label="SEVERITY[alert.severity]"
              :fallback="alert.severity"
            />
            <StatusBadge
              :label="ALERT_STATUS[alert.status]"
              :fallback="alert.status"
            />
          </p>
          <p class="text-sm text-neutral-600">
            {{ METRICS[alert.details.metric] ?? alert.details.metric }}：實際 {{ alert.details.actual }}，門檻 {{ alert.details.threshold }}（{{ alert.details.window }}）
          </p>
          <p class="break-all text-sm text-neutral-600">
            偵測於 {{ formatTime(alert.detectedAt) }}，金鑰 {{ alert.keyId }}
          </p>
        </div>
        <div
          v-if="allows('handleAlerts') && alert.status !== 'Resolved'"
          class="flex gap-2"
        >
          <UButton
            v-if="alert.status === 'Open'"
            color="neutral"
            variant="outline"
            size="sm"
            @click="open(alert, 'acknowledge')"
          >
            確認
          </UButton>
          <UButton
            color="neutral"
            size="sm"
            @click="open(alert, 'resolve')"
          >
            解決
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

  <FormModal
    v-if="target"
    :open="true"
    :title="target.action === 'resolve' ? '解決警報' : '確認警報'"
    :confirm-label="target.action === 'resolve' ? '標記為已解決' : '標記為已確認'"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @update:open="target = null"
    @submit="run"
    @refresh="alerts.reload()"
  >
    <p class="break-all text-sm">
      {{ target.alert.ruleName }}（金鑰 {{ target.alert.keyId }}）
    </p>
    <UFormField
      v-if="target.action === 'resolve'"
      label="解決說明"
      required
    >
      <UTextarea
        v-model="resolution"
        class="w-full"
        :maxlength="1000"
      />
    </UFormField>
  </FormModal>
</template>
