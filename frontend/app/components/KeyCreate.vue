<script setup lang="ts">
import type { Consumer, CredentialType, IssuedKey, PlatformSettings, ScopeOption } from '~/utils/models'
import { usableGrants } from '~~/shared/utils/grant'
import { checkPublicKey, parsePublicKey } from '~~/shared/utils/signing-key'
import { MAX_VALIDITY_DAYS, checkExpiresAt, checkName, checkScopes } from '~~/shared/utils/validation'

defineProps<{ consumers: Consumer[] }>()
const emit = defineEmits<{ close: [], refresh: [], created: [key: IssuedKey] }>()

const { user, allows } = useAuth()
const { path } = useTenant()
const api = useApi()
const form = useSubmit()

const needsConsumer = allows('manageConsumers')

// datetime-local 要本地時間，不帶時區。
function localValue(date: Date): string {
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
}
const daysAhead = (days: number) => localValue(new Date(Date.now() + days * 86_400_000))

const DEFAULT_VALIDITY_DAYS = 90
let suggested = daysAhead(DEFAULT_VALIDITY_DAYS)

const draft = reactive({
  consumerId: needsConsumer ? '' : (user.value?.consumerId ?? ''),
  name: '',
  environment: 'Sandbox',
  scopes: [] as string[],
  grantId: 'none',
  credentialType: 'Signature' as CredentialType,
  publicKey: '',
  expiresAt: suggested,
})

// 只有平台角色讀得到設定；其他角色超過上限由 API 回錯誤碼。
const settings = useResource(async () => (allows('viewSettings') ? api<PlatformSettings>('/admin/settings') : null))
onMounted(settings.reload)
const limit = computed(() => (draft.environment === 'Production'
  ? settings.data.value?.maxKeyValidityDaysProduction
  : settings.data.value?.maxKeyValidityDaysSandbox))
const expiresHelp = computed(() => limit.value
  ? `最長 ${limit.value} 天（平台設定）。`
  : `最長 ${MAX_VALIDITY_DAYS} 天；平台可能設定更短的上限。`)
// 沒改過的預設值跟著上限走；使用者填的值不動。
watch(limit, (days) => {
  if (draft.expiresAt !== suggested) return
  suggested = daysAhead(Math.min(DEFAULT_VALIDITY_DAYS, days ?? DEFAULT_VALIDITY_DAYS))
  draft.expiresAt = suggested
})

const scopes = useResource(() => api<{ data: ScopeOption[] }>('/scopes'))
onMounted(scopes.reload)

const grants = useKeyGrants()
onMounted(grants.reload)

const usable = computed(() => usableGrants(grants.data.value ?? [], draft.consumerId))
const grant = computed(() => usable.value.find(g => g.grantId === draft.grantId))
const available = computed(() => grant.value?.scopes ?? scopes.data.value?.data.map(s => s.name) ?? [])

const signed = computed(() => scopes.data.value?.data.filter(s => s.requiresSignature).map(s => s.name) ?? [])
const forcing = computed(() => draft.scopes.filter(s => signed.value.includes(s)))
// 含需簽章的 scope 時固定為簽章；拿掉後回到使用者原本的選擇。
const credentialType = computed<CredentialType>({
  get: () => (forcing.value.length > 0 ? 'Signature' : draft.credentialType),
  set: value => (draft.credentialType = value),
})
const credentialTypes = computed(() => [
  { label: CREDENTIAL_TYPE.Signature, value: 'Signature' },
  { label: CREDENTIAL_TYPE.Bearer, value: 'Bearer', disabled: forcing.value.length > 0 },
])
const credentialReason = computed(() => {
  if (forcing.value.length > 0) return `${forcing.value.join('、')} 需要簽章，只能建立簽章金鑰。`
  return credentialType.value === 'Signature'
    ? '建議使用：私鑰不隨請求傳送，內容竄改與重送都會被拒絕。使用方需要實作簽章。'
    : '完整金鑰隨每個請求送出，外洩即可被冒用。只適合低敏感且無法實作簽章的情境。'
})

// 換 Consumer 或授權後，先前勾的 scope 不一定還能用。
watch(() => draft.consumerId, () => (draft.grantId = 'none'))
watch(() => [draft.consumerId, draft.grantId], () => (draft.scopes = []))

async function create() {
  const check = (draft.consumerId ? null : '請選擇 Consumer。')
    ?? checkName(draft.name)
    ?? checkScopes(draft.scopes)
    ?? checkExpiresAt(draft.expiresAt, new Date(), limit.value)
    ?? (credentialType.value === 'Signature' ? checkPublicKey(draft.publicKey) : null)

  let issued: IssuedKey | undefined
  const done = await form.submit(check, async () => {
    issued = await api<IssuedKey>(path(`/consumers/${encodeURIComponent(draft.consumerId)}/keys`), {
      method: 'POST',
      body: {
        name: draft.name.trim(),
        environment: draft.environment,
        scopes: draft.scopes,
        expiresAt: toIso(draft.expiresAt),
        ...(grant.value ? { grantId: grant.value.grantId } : {}),
        credentialType: credentialType.value,
        ...(credentialType.value === 'Signature' && { publicKey: parsePublicKey(draft.publicKey) }),
      },
    })
  })
  if (!done || !issued) return

  emit('close')
  emit('created', issued)
}
</script>

<template>
  <FormModal
    :open="true"
    title="建立金鑰"
    confirm-label="建立"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @update:open="emit('close')"
    @submit="create"
    @refresh="emit('refresh')"
  >
    <UFormField
      v-if="needsConsumer"
      label="Consumer"
      required
    >
      <USelect
        v-model="draft.consumerId"
        :items="consumers.map(c => ({ label: c.name, value: c.consumerId }))"
        placeholder="選擇 Consumer"
        class="w-full"
      />
    </UFormField>
    <UFormField
      label="名稱"
      required
      help="同一 Consumer 與環境下不可重複。"
    >
      <UInput
        v-model="draft.name"
        class="w-full"
        :maxlength="200"
      />
    </UFormField>
    <UFormField
      label="環境"
      required
    >
      <USelect
        v-model="draft.environment"
        :items="['Sandbox', 'Production']"
        class="w-full"
      />
    </UFormField>
    <ErrorAlert
      :error="grants.error.value"
      @retry="grants.reload()"
    />
    <UFormField
      v-if="usable.length > 0"
      label="授權"
      help="要用別的團隊的 scope 時選擇授權；選了之後只能挑授權內的 scope。"
    >
      <USelect
        v-model="draft.grantId"
        :items="[{ label: '不使用授權', value: 'none' }, ...usable.map(grantItem)]"
        class="w-full"
      />
    </UFormField>
    <fieldset class="space-y-2">
      <legend class="text-sm font-medium">
        scope（至少一個）
      </legend>
      <p class="text-sm text-neutral-600">
        只勾選這把金鑰實際需要的權限。權限越多，外洩時的影響越大。
      </p>
      <ListState
        :loading="scopes.loading.value"
        :error="scopes.error.value"
        :empty="available.length === 0"
        empty-text="沒有可用的 scope，請聯絡平台管理員。"
        @retry="scopes.reload()"
      >
        <ScopeChecklist
          v-model="draft.scopes"
          :options="available"
          :signed="signed"
        />
      </ListState>
    </fieldset>
    <div class="space-y-1">
      <URadioGroup
        v-model="credentialType"
        legend="憑證類型"
        :items="credentialTypes"
        orientation="horizontal"
      />
      <p class="text-sm text-neutral-600">
        {{ credentialReason }}
      </p>
    </div>
    <!-- v-show：切換類型時保留已下載私鑰所對應的公鑰；關閉對話框才清除。 -->
    <PublicKeyField
      v-show="credentialType === 'Signature'"
      v-model="draft.publicKey"
      label="公鑰"
    />
    <UFormField
      label="到期時間"
      required
      :help="expiresHelp"
    >
      <UInput
        v-model="draft.expiresAt"
        type="datetime-local"
        :max="daysAhead(limit ?? MAX_VALIDITY_DAYS)"
        class="w-full"
      />
    </UFormField>
  </FormModal>
</template>
