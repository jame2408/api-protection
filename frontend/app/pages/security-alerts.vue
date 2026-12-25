<script setup lang="ts">
import type { SecurityAlert, SecurityAlertAction } from '~/utils/models'

definePageMeta({ permission: 'viewSecurityAlerts' })

const api = useApi()
const signOut = useTemplateRef('signOut')
const form = useSubmit()

const UNRESOLVED = 'unresolved'
const filter = reactive({ status: UNRESOLVED, type: ALL })
// 按「查詢」才套用；每次查詢重建清單，回到第一頁。
const applied = shallowRef({ ...filter })
const searches = ref(0)

function search() {
  applied.value = { ...filter }
  searches.value++
}

const chosen = (value: string) => (value === ALL ? undefined : value)

// API 一次只能篩一種狀態，「未結案」分成兩份各自分頁的清單。
const lists = computed(() => {
  const { status } = applied.value
  const statuses = status === UNRESOLVED ? ['Open', 'Acknowledged'] : [status]
  return statuses.map(value => ({
    status: chosen(value),
    title: SECURITY_ALERT_STATUS[value]?.text ?? '全部',
  }))
})

const target = ref<{ alert: SecurityAlert, action: SecurityAlertAction } | null>(null)
const resolution = ref('')
const revision = ref(0)

const ACTIONS = {
  acknowledge: { title: '確認告警', confirm: '標記為已確認', description: '確認之後不再通知，仍會累計次數。處理完請結案，否則之後的攻擊也不會通知。' },
  resolve: { title: '結案', confirm: '結案', description: '結案後，之後再發生會開新的告警。' },
}

function open(alert: SecurityAlert, action: SecurityAlertAction) {
  form.reset()
  resolution.value = ''
  target.value = { alert, action }
}

async function run() {
  const { alert, action } = target.value!
  const check = action === 'resolve' && checkReason(resolution.value) ? '請填寫結案說明（最多 1000 字元）。' : null
  if (await form.submit(check, async () => {
    await api(`/admin/security-alerts/${encodeURIComponent(alert.alertId)}/${action}`, {
      method: 'POST',
      body: action === 'resolve' ? { resolution: resolution.value.trim() } : undefined,
    })
  })) {
    target.value = null
    revision.value++
  }
}
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      安全告警
    </h1>
    <p class="text-sm text-neutral-600">
      安全事件短時間內達到門檻時開立並通知安全管理員；門檻在「平台設定」調整。
    </p>

    <form
      class="flex flex-wrap items-end gap-2"
      @submit.prevent="search"
    >
      <UFormField label="狀態">
        <USelect
          v-model="filter.status"
          :items="[{ label: '未結案', value: UNRESOLVED }, ...options(SECURITY_ALERT_STATUS), { label: '全部', value: ALL }]"
          class="w-32"
        />
      </UFormField>
      <UFormField label="類型">
        <USelect
          v-model="filter.type"
          :items="[{ label: '全部', value: ALL }, ...Object.entries(SECURITY_ALERT_TYPES).map(([value, t]) => ({ value, label: t.name }))]"
          class="w-48"
        />
      </UFormField>
      <UButton
        type="submit"
        color="neutral"
        variant="outline"
      >
        查詢
      </UButton>
    </form>

    <SignOutHost ref="signOut" />

    <SecurityAlertList
      v-for="list in lists"
      :key="`${searches}-${list.title}`"
      :title="list.title"
      :status="list.status"
      :type="chosen(applied.type)"
      :revision="revision"
      @act="open"
      @sign-out="signOut?.open($event)"
    />

    <FormModal
      v-if="target"
      :open="true"
      :title="ACTIONS[target.action].title"
      :description="ACTIONS[target.action].description"
      :confirm-label="ACTIONS[target.action].confirm"
      :pending="form.pending.value"
      :invalid="form.invalid.value"
      :error="form.error.value"
      @update:open="target = null"
      @submit="run"
      @refresh="revision++"
    >
      <p class="break-all text-sm">
        {{ SECURITY_ALERT_TYPES[target.alert.type]?.name ?? target.alert.type }}（{{ target.alert.target ?? '來源分散或不明' }}）
      </p>
      <UFormField
        v-if="target.action === 'resolve'"
        label="結案說明"
        required
      >
        <UTextarea
          v-model="resolution"
          class="w-full"
          :maxlength="1000"
        />
      </UFormField>
    </FormModal>
  </div>
</template>
