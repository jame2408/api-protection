<script setup lang="ts">
import type { AlertSettings } from '~/utils/models'

const api = useApi()
const { allows } = useAuth()
const form = useSubmit()

const settings = useResource(() => api<AlertSettings>('/admin/security-alert-settings'))
const draft = ref<Pick<AlertSettings, 'cooldownMinutes' | 'rules'>>({ cooldownMinutes: 60, rules: [] })
const invalid = ref<string | null>(null)
const confirming = ref(false)
const saved = ref(false)

watch(() => settings.data.value, (value) => {
  if (!value) return
  draft.value = { cooldownMinutes: value.cooldownMinutes, rules: value.rules.map(rule => ({ ...rule })) }
})
onMounted(settings.reload)

const typeName = (type: string) => SECURITY_ALERT_TYPES[type]?.name ?? type
const toggle = (on: boolean) => (on ? '開啟' : '關閉')

const changes = computed(() => {
  const current = settings.data.value
  if (!current) return []
  const list: string[] = []
  const compare = (label: string, before: number | string, after: number | string) => {
    if (before !== after) list.push(`${label}：${before} → ${after}`)
  }
  compare('冷卻時間（分鐘）', current.cooldownMinutes, draft.value.cooldownMinutes)
  for (const rule of draft.value.rules) {
    const before = current.rules.find(r => r.type === rule.type)!
    compare(`${typeName(rule.type)}啟用`, toggle(before.enabled), toggle(rule.enabled))
    compare(`${typeName(rule.type)}門檻（次）`, before.threshold, rule.threshold)
    compare(`${typeName(rule.type)}時間範圍（分鐘）`, before.windowMinutes, rule.windowMinutes)
  }
  return list
})

const warnings = computed(() => draft.value.rules
  .filter(rule => !rule.enabled && settings.data.value?.rules.find(r => r.type === rule.type)?.enabled)
  .map(rule => `${typeName(rule.type)}：停用後，這類攻擊不會通知任何人。`))

function review() {
  saved.value = false
  form.reset()
  invalid.value = checkAlertSettings(draft.value) ?? (changes.value.length === 0 ? '沒有任何變更。' : null)
  confirming.value = invalid.value === null
}

async function save() {
  if (!await form.submit(null, async () => {
    await api('/admin/security-alert-settings', {
      method: 'PUT',
      body: { ...draft.value, version: settings.data.value!.version },
    })
  })) return

  confirming.value = false
  saved.value = true
  await settings.reload()
}

async function refresh() {
  invalid.value = null
  await settings.reload()
}
</script>

<template>
  <section
    aria-label="安全事件告警"
    class="space-y-4"
  >
    <h2 class="text-lg font-semibold">
      安全事件告警
    </h2>
    <UAlert
      v-if="saved"
      role="status"
      color="success"
      variant="subtle"
      title="安全事件告警設定已更新。"
    />
    <ListState
      :loading="settings.loading.value && !settings.data.value"
      :error="settings.error.value"
      :empty="!settings.data.value"
      @retry="settings.reload()"
    >
      <form
        class="space-y-4 rounded-lg border border-neutral-200 bg-white p-4"
        novalidate
        @submit.prevent="review"
      >
        <UFormField
          label="冷卻時間（分鐘）"
          help="同一個告警通知過後，至少隔這麼久才會再通知。"
        >
          <UInput
            v-model.number="draft.cooldownMinutes"
            type="number"
            :min="5"
            :max="1440"
            :disabled="!allows('manageSettings')"
            class="w-40"
          />
        </UFormField>
        <fieldset
          v-for="rule in draft.rules"
          :key="rule.type"
          class="space-y-2 border-t border-neutral-200 pt-3"
        >
          <legend class="font-medium">
            {{ typeName(rule.type) }}
          </legend>
          <p class="text-sm text-neutral-600">
            {{ SECURITY_ALERT_TYPES[rule.type]?.description }}在時間範圍內達到門檻就告警。
          </p>
          <UCheckbox
            v-model="rule.enabled"
            label="啟用"
            :disabled="!allows('manageSettings')"
          />
          <div class="flex flex-wrap gap-3">
            <UFormField label="門檻（次）">
              <UInput
                v-model.number="rule.threshold"
                type="number"
                :min="1"
                :max="100000"
                :disabled="!allows('manageSettings')"
                class="w-40"
              />
            </UFormField>
            <UFormField label="時間範圍（分鐘）">
              <UInput
                v-model.number="rule.windowMinutes"
                type="number"
                :min="1"
                :max="1440"
                :disabled="!allows('manageSettings')"
                class="w-40"
              />
            </UFormField>
          </div>
        </fieldset>
        <p
          v-if="settings.data.value?.updatedAt"
          class="break-all text-sm text-neutral-600"
        >
          最後修改：{{ formatTime(settings.data.value.updatedAt) }}，{{ settings.data.value.updatedBy }}
        </p>
        <ErrorAlert
          :message="invalid"
          :error="null"
        />
        <UButton
          v-if="allows('manageSettings')"
          type="submit"
          color="neutral"
        >
          儲存告警設定
        </UButton>
      </form>
    </ListState>

    <FormModal
      v-if="confirming"
      :open="true"
      title="儲存安全事件告警設定"
      description="設定套用到整個平台。"
      confirm-label="確認儲存"
      :danger="warnings.length > 0"
      :pending="form.pending.value"
      :invalid="null"
      :error="form.error.value"
      @update:open="confirming = false"
      @submit="save"
      @refresh="refresh"
    >
      <ul class="list-disc pl-5 text-sm">
        <li
          v-for="change in changes"
          :key="change"
        >
          {{ change }}
        </li>
      </ul>
      <UAlert
        v-for="warning in warnings"
        :key="warning"
        color="warning"
        variant="subtle"
        icon="i-lucide-triangle-alert"
        :title="warning"
      />
    </FormModal>
  </section>
</template>
