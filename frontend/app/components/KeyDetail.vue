<script setup lang="ts">
import type { IssuedKey, KeyDetail, Policy } from '~/utils/models'
import { checkCidrList, checkRateLimit, parseCidrList } from '~~/shared/utils/validation'

const props = defineProps<{ keyId: string }>()

const { path } = useTenant()
const api = useApi()
const { allows } = useAuth()
const base = () => path(`/keys/${encodeURIComponent(props.keyId)}`)

const detail = useResource(() => api<KeyDetail>(base()))
const policy = useResource(() => api<Policy>(`${base()}/policy`))

const issued = ref<IssuedKey | null>(null)
const saved = ref<string | null>(null)

const allowlist = ref('')
const limits = reactive({ quotaLimit: 0, quotaPeriod: 'PT1H', rateLimit: 0, burstLimit: 0 })
const ipForm = useSubmit()
const rateForm = useSubmit()

const periods = [
  { label: '每分鐘', value: 'PT1M' },
  { label: '每小時', value: 'PT1H' },
  { label: '每天', value: 'P1D' },
  { label: '每月', value: 'P1M' },
]

const periodLabel = (value: string) => periods.find(p => p.value === value)?.label ?? value

watch(() => policy.data.value, (value) => {
  if (!value) return
  allowlist.value = value.ipAllowlist.join('\n')
  Object.assign(limits, value.rateLimitConfig)
})

function load() {
  detail.reload()
  policy.reload()
}
onMounted(load)

function rotated(key: IssuedKey) {
  issued.value = key
  detail.reload()
}

const signatureKey = computed(() => detail.data.value?.credentialType === 'Signature')
const credentialRows = computed<[string, string][]>(() => {
  const key = detail.data.value!
  return key.credentialType === 'Signature'
    ? [['憑證類型', CREDENTIAL_TYPE.Signature], ['演算法', key.algorithm ?? '—'], ['公鑰指紋', key.publicKeyThumbprint ?? '—']]
    : [['憑證類型', CREDENTIAL_TYPE.Bearer], ['識別', `${key.keyPrefix} ${key.truncatedKey ?? ''}`]]
})

const editable = computed(() => !['Expired', 'Revoked'].includes(detail.data.value?.lifecycleStatus ?? ''))

async function saveAllowlist() {
  saved.value = null
  const entries = parseCidrList(allowlist.value)
  if (await ipForm.submit(checkCidrList(entries), async () => {
    await api(`${base()}/policy/ip-allowlist`, { method: 'PUT', body: { ipAllowlist: entries } })
  })) {
    saved.value = 'IP 白名單已更新。'
    await policy.reload()
  }
}

async function saveLimits() {
  saved.value = null
  if (await rateForm.submit(checkRateLimit(limits), async () => {
    await api(`${base()}/policy/rate-limit`, { method: 'PUT', body: { ...limits } })
  })) {
    saved.value = '限流設定已更新。'
    await policy.reload()
  }
}
</script>

<template>
  <NuxtLink
    to="/keys"
    class="text-sm text-neutral-700 underline"
  >
    回金鑰列表
  </NuxtLink>

  <ListState
    :loading="detail.loading.value && !detail.data.value"
    :error="detail.error.value"
    :empty="!detail.data.value"
    empty-text="找不到這把金鑰。"
    @retry="load"
  >
    <div
      v-if="detail.data.value"
      class="space-y-4"
    >
      <div class="flex flex-wrap items-center justify-between gap-2">
        <h1 class="flex flex-wrap items-center gap-2 text-xl font-semibold">
          <span class="break-all">{{ detail.data.value.name }}</span>
          <StatusBadge
            :label="KEY_STATUS[detail.data.value.lifecycleStatus]"
            :fallback="detail.data.value.lifecycleStatus"
          />
        </h1>
        <KeyActions
          :key-id="detail.data.value.keyId"
          :name="detail.data.value.name"
          :status="detail.data.value.lifecycleStatus"
          :suspended-by-security="detail.data.value.suspendedBySecurity"
          :consumer-id="detail.data.value.consumerId"
          :scopes="detail.data.value.scopes"
          :grant-id="detail.data.value.grantId"
          :credential-type="detail.data.value.credentialType"
          @changed="load"
          @rotated="rotated"
        />
      </div>

      <UAlert
        v-if="detail.data.value.suspendedBySecurity"
        color="warning"
        variant="subtle"
        icon="i-lucide-shield-alert"
        title="由資安管理員暫停，需由資安管理員恢復"
      />

      <DetailGrid
        :rows="[
            ['金鑰 ID', detail.data.value.keyId],
            ...credentialRows,
            ['環境', detail.data.value.environment],
            ['scope', detail.data.value.scopes.join('、')],
            ['Consumer', detail.data.value.consumerId],
            ['授權', detail.data.value.grantId ? '查看授權' : '—', detail.data.value.grantId ? `/access-grants/${detail.data.value.grantId}` : undefined],
            ['建立時間', formatTime(detail.data.value.createdAt)],
            ['到期時間', formatTime(detail.data.value.expiresAt)],
            ['最後使用', formatTime(detail.data.value.lastUsedAt)],
            ['寬限期截止', formatTime(detail.data.value.graceDeadline)],
            ['後繼金鑰', detail.data.value.successorKeyId ?? '—'],
            ['前一把金鑰', detail.data.value.predecessorKeyId ?? '—'],
        ]"
      />
    </div>
  </ListState>

  <section
    v-if="signatureKey"
    class="space-y-2 rounded-lg border border-neutral-200 bg-white p-4"
  >
    <h2 class="font-semibold">
      請求簽章
    </h2>
    <SignatureNotes />
  </section>

  <section
    v-if="detail.data.value"
    class="space-y-3"
  >
    <h2 class="font-semibold">
      存取策略
    </h2>
    <UAlert
      v-if="saved"
      role="status"
      color="success"
      variant="subtle"
      :title="saved"
    />
    <ListState
      :loading="policy.loading.value && !policy.data.value"
      :error="policy.error.value"
      :empty="!policy.data.value"
      @retry="policy.reload()"
    >
      <DetailGrid
        v-if="!allows('editPolicy') && policy.data.value"
        data-testid="policy-readonly"
        :rows="[
            ['IP 白名單', policy.data.value.ipAllowlist.join('、') || '不限制來源'],
            ['配額（週期內總請求數）', policy.data.value.rateLimitConfig.quotaLimit],
            ['配額週期', periodLabel(policy.data.value.rateLimitConfig.quotaPeriod)],
            ['速率上限（每秒）', policy.data.value.rateLimitConfig.rateLimit],
            ['突發容忍量', policy.data.value.rateLimitConfig.burstLimit],
        ]"
      />
      <div
        v-else
        class="grid gap-4 md:grid-cols-2"
      >
        <form
          class="space-y-3 rounded-lg border border-neutral-200 bg-white p-4"
          novalidate
          @submit.prevent="saveAllowlist"
        >
          <UFormField
            label="IP 白名單"
            help="一行一個 CIDR；留空代表不限制來源。"
          >
            <UTextarea
              v-model="allowlist"
              class="w-full font-mono"
              :rows="5"
              :disabled="!editable"
            />
          </UFormField>
          <ErrorAlert
            :error="ipForm.error.value"
            :message="ipForm.invalid.value"
            conflict-only
            @retry="load"
          />
          <UButton
            type="submit"
            color="neutral"
            :disabled="!editable"
            :loading="ipForm.pending.value"
          >
            儲存白名單
          </UButton>
        </form>
        <form
          class="space-y-3 rounded-lg border border-neutral-200 bg-white p-4"
          novalidate
          @submit.prevent="saveLimits"
        >
          <UFormField label="配額（週期內總請求數）">
            <UInput
              v-model.number="limits.quotaLimit"
              type="number"
              class="w-full"
              :disabled="!editable"
            />
          </UFormField>
          <UFormField label="配額週期">
            <USelect
              v-model="limits.quotaPeriod"
              :items="periods"
              class="w-full"
              :disabled="!editable"
            />
          </UFormField>
          <UFormField label="速率上限（每秒）">
            <UInput
              v-model.number="limits.rateLimit"
              type="number"
              class="w-full"
              :disabled="!editable"
            />
          </UFormField>
          <UFormField label="突發容忍量">
            <UInput
              v-model.number="limits.burstLimit"
              type="number"
              class="w-full"
              :disabled="!editable"
            />
          </UFormField>
          <ErrorAlert
            :error="rateForm.error.value"
            :message="rateForm.invalid.value"
            conflict-only
            @retry="load"
          />
          <UButton
            type="submit"
            color="neutral"
            :disabled="!editable"
            :loading="rateForm.pending.value"
          >
            儲存限流
          </UButton>
        </form>
      </div>
    </ListState>
  </section>

  <IssuedKeyModal
    :issued="issued"
    @close="issued = null"
  />
</template>
