<script setup lang="ts">
import type { PlatformSettings } from '~/utils/models'
import { checkSettings, RATE_LIMIT_RANGES } from '~~/shared/utils/validation'

definePageMeta({ permission: 'viewSettings' })

const api = useApi()
const { allows } = useAuth()
const form = useSubmit()

const settings = useResource(() => api<PlatformSettings>('/admin/settings'))
const draft = reactive({
  maxGracePeriodDays: 7, suspendedTenantBlocksKeys: true, securityEventRetentionDays: 185, auditRetentionDays: 1095,
  maxKeyValidityDaysProduction: 365, maxKeyValidityDaysSandbox: 365,
  keyExpiryNoticeDays: 30, unusedKeyNoticeDays: 90, suspendUnusedKeys: false,
  managementRequestsPerMinute: 300, heavyOperationsPerMinute: 30, anonymousRequestsPerMinute: 60,
})
const RATE_LIMIT_HELP = {
  managementRequestsPerMinute: '一位登入者每分鐘最多能呼叫管理 API 幾次，超過要等一下才能再操作。',
  heavyOperationsPerMinute: '建立與輪替金鑰、稽核匯出與下載、註冊 Consumer 與團隊、登錄 scope、申請存取授權另外算這一項，同時也計入上面的總數。',
  anonymousRequestsPerMinute: '沒有登入權杖或權杖無效的請求，依來源 IP 計算。',
}
const rateLimitFields = Object.keys(RATE_LIMIT_RANGES) as (keyof typeof RATE_LIMIT_RANGES)[]
const invalid = ref<string | null>(null)
const confirming = ref(false)
const saved = ref(false)
// API 回報縮短稽核保留天數會刪掉多少；有值代表下一次送出就是確認刪除。
const deletion = ref<{ entries: number, capped: boolean } | null>(null)

watch(() => settings.data.value, (value) => {
  if (!value) return
  for (const field of Object.keys(draft) as (keyof typeof draft)[]) Object.assign(draft, { [field]: value[field] })
})
onMounted(settings.reload)

const LABELS = {
  maxGracePeriodDays: '輪替寬限期上限（天）',
  suspendedTenantBlocksKeys: '暫停租戶即停用金鑰',
  securityEventRetentionDays: '安全事件保留天數',
  auditRetentionDays: '稽核紀錄保留天數',
  maxKeyValidityDaysProduction: 'Production 金鑰最長效期（天）',
  maxKeyValidityDaysSandbox: 'Sandbox 金鑰最長效期（天）',
  keyExpiryNoticeDays: '到期前幾天通知',
  unusedKeyNoticeDays: '閒置幾天通知',
  suspendUnusedKeys: '通知後仍未使用就自動暫停',
  managementRequestsPerMinute: `${RATE_LIMIT_RANGES.managementRequestsPerMinute.name}（每分鐘）`,
  heavyOperationsPerMinute: `${RATE_LIMIT_RANGES.heavyOperationsPerMinute.name}（每分鐘）`,
  anonymousRequestsPerMinute: `${RATE_LIMIT_RANGES.anonymousRequestsPerMinute.name}（每分鐘）`,
}

const show = (value: number | boolean) => (typeof value === 'boolean' ? (value ? '開啟' : '關閉') : String(value))
const changes = computed(() => {
  const current = settings.data.value
  if (!current) return []
  return (Object.keys(LABELS) as (keyof typeof LABELS)[])
    .filter(name => draft[name] !== current[name])
    .map(name => `${LABELS[name]}：${show(current[name])} → ${show(draft[name])}`)
})

const warnings = computed(() => {
  const current = settings.data.value
  if (!current) return []
  const list: string[] = []
  if (current.suspendedTenantBlocksKeys && !draft.suspendedTenantBlocksKeys) {
    list.push('關閉後，已暫停租戶的金鑰仍會通過驗證，包括目前已經暫停的租戶。')
  }
  if (draft.securityEventRetentionDays < current.securityEventRetentionDays) {
    list.push('超過新保留天數的安全事件會被刪除，無法復原。')
  }
  if (draft.auditRetentionDays < current.auditRetentionDays) {
    list.push('超過新保留天數的稽核紀錄會永久刪除，無法復原。請先確認法規與合約要求的保存年限。')
  }
  // 開啟，或在開啟時縮短天數，都會讓更多金鑰被暫停。
  if (draft.suspendUnusedKeys && draft.unusedKeyNoticeDays > 0
    && (!current.suspendUnusedKeys || current.unusedKeyNoticeDays === 0
      || draft.unusedKeyNoticeDays < current.unusedKeyNoticeDays)) {
    list.push('通知後 14 天仍未使用的金鑰會自動暫停，使用它的服務會中斷，需由管理員恢復。')
  }
  if (rateLimitFields.some(field => draft[field] < current[field])) {
    list.push('調低限速後，正在執行的自動化程式可能被擋下，約 10 秒後生效。')
  }
  return list
})

function review() {
  saved.value = false
  form.reset()
  deletion.value = null
  invalid.value = checkSettings(draft) ?? (changes.value.length === 0 ? '沒有任何變更。' : null)
  confirming.value = invalid.value === null
}

async function save() {
  if (!await form.submit(null, async () => {
    await api('/admin/settings', {
      method: 'PUT',
      body: {
        ...draft,
        version: settings.data.value!.version,
        ...(deletion.value && { confirmAuditDeletion: true }),
      },
    })
  })) {
    if (form.error.value?.auditDeletion) {
      deletion.value = form.error.value.auditDeletion
      form.reset()
    }
    return
  }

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
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      平台設定
    </h1>
    <UAlert
      v-if="saved"
      role="status"
      color="success"
      variant="subtle"
      title="平台設定已更新。"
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
          :label="LABELS.maxGracePeriodDays"
          help="輪替時舊金鑰最多還能使用幾天；調整不影響已經在輪替中的金鑰。"
        >
          <UInput
            v-model.number="draft.maxGracePeriodDays"
            type="number"
            :min="1"
            :max="365"
            :disabled="!allows('manageSettings')"
            class="w-40"
          />
        </UFormField>
        <UCheckbox
          v-model="draft.suspendedTenantBlocksKeys"
          :label="LABELS.suspendedTenantBlocksKeys"
          description="開啟時，租戶暫停期間它的金鑰一律驗證失敗；重新啟用租戶後立即可用。"
          :disabled="!allows('manageSettings')"
        />
        <UFormField
          :label="LABELS.securityEventRetentionDays"
          help="超過天數的安全事件、已結案的告警與稽核匯出紀錄會被刪除，之後查不到；稽核紀錄另外設定。"
        >
          <UInput
            v-model.number="draft.securityEventRetentionDays"
            type="number"
            :min="7"
            :max="365"
            :disabled="!allows('manageSettings')"
            class="w-40"
          />
        </UFormField>
        <UFormField
          :label="LABELS.auditRetentionDays"
          help="超過天數的稽核紀錄每天自動永久刪除，並留下一筆清除紀錄；可設 365 到 3650。"
        >
          <UInput
            v-model.number="draft.auditRetentionDays"
            type="number"
            :min="365"
            :max="3650"
            :disabled="!allows('manageSettings')"
            class="w-40"
          />
        </UFormField>
        <fieldset class="space-y-4 border-t border-neutral-200 pt-3">
          <legend class="font-medium">
            金鑰效期
          </legend>
          <UFormField
            v-for="field in (['maxKeyValidityDaysProduction', 'maxKeyValidityDaysSandbox'] as const)"
            :key="field"
            :label="LABELS[field]"
            help="只限制新建立的金鑰；現有金鑰與輪替出的新金鑰沿用原到期日。"
          >
            <UInput
              v-model.number="draft[field]"
              type="number"
              :min="1"
              :max="365"
              :disabled="!allows('manageSettings')"
              class="w-40"
            />
          </UFormField>
          <UFormField
            :label="LABELS.keyExpiryNoticeDays"
            help="尚未建立接替金鑰時通知租戶，到期前 7 天再通知一次；0 代表關閉。"
          >
            <UInput
              v-model.number="draft.keyExpiryNoticeDays"
              type="number"
              :min="0"
              :max="90"
              :disabled="!allows('manageSettings')"
              class="w-40"
            />
          </UFormField>
        </fieldset>
        <fieldset class="space-y-4 border-t border-neutral-200 pt-3">
          <legend class="font-medium">
            閒置金鑰
          </legend>
          <UFormField
            :label="LABELS.unusedKeyNoticeDays"
            help="這麼久沒有使用就通知租戶；可設 7 到 365，0 代表關閉。"
          >
            <UInput
              v-model.number="draft.unusedKeyNoticeDays"
              type="number"
              :min="0"
              :max="365"
              :disabled="!allows('manageSettings')"
              class="w-40"
            />
          </UFormField>
          <UCheckbox
            v-model="draft.suspendUnusedKeys"
            :label="LABELS.suspendUnusedKeys"
            description="通知後 14 天仍未使用就暫停。注意：每月或每季才執行一次的工作可能因此中斷；閒置通知關閉時不會暫停。"
            :disabled="!allows('manageSettings')"
          />
        </fieldset>
        <fieldset class="space-y-4 border-t border-neutral-200 pt-3">
          <legend class="font-medium">
            管理 API 限速
          </legend>
          <p class="text-sm text-neutral-600">
            限制的是本管理介面與管理 API 的呼叫次數，不是 API 金鑰的限流（那個在金鑰詳情頁設定，由 Gateway 執行）。每個 API 副本各自計算，多個副本時實際可用次數會更高；閒置後的第一分鐘最多可到兩倍。
          </p>
          <UFormField
            v-for="field in rateLimitFields"
            :key="field"
            :label="LABELS[field]"
            :help="RATE_LIMIT_HELP[field]"
          >
            <UInput
              v-model.number="draft[field]"
              type="number"
              :min="RATE_LIMIT_RANGES[field].min"
              :max="RATE_LIMIT_RANGES[field].max"
              :disabled="!allows('manageSettings')"
              class="w-40"
            />
          </UFormField>
        </fieldset>
        <p
          v-if="settings.data.value?.updatedAt"
          class="break-all text-sm text-neutral-600"
        >
          最後修改：{{ formatTime(settings.data.value.updatedAt) }}，{{ settings.data.value.updatedBy }}
        </p>
        <ErrorAlert :message="invalid" :error="null" />
        <UButton
          v-if="allows('manageSettings')"
          type="submit"
          color="neutral"
        >
          儲存
        </UButton>
      </form>
    </ListState>

    <FormModal
      v-if="confirming"
      :open="true"
      title="儲存平台設定"
      description="設定套用到整個平台。"
      :confirm-label="deletion ? '永久刪除並儲存' : '確認儲存'"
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
      <UAlert
        v-if="deletion"
        role="alert"
        color="error"
        variant="subtle"
        icon="i-lucide-triangle-alert"
        :title="`${deletion.capped ? '超過' : '約'} ${deletion.entries.toLocaleString('en-US')} 筆稽核紀錄早於新的保留期限，儲存後會永久刪除。`"
      />
    </FormModal>

    <SecurityAlertSettings />

    <PepperUsage />
  </div>
</template>
