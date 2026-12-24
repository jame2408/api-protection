<script setup lang="ts">
import { MAX_GRACE_DAYS, checkGraceHours, checkReason, toHourDuration } from '~~/shared/utils/validation'
import { keyActions, type KeyAction, type KeyStatus } from '~~/shared/utils/roles'
import { usableGrants } from '~~/shared/utils/grant'
import { checkPublicKey, parsePublicKey } from '~~/shared/utils/signing-key'
import type { CredentialType, IssuedKey, PlatformSettings } from '~/utils/models'

const props = defineProps<{
  keyId: string
  name: string
  status: KeyStatus
  suspendedBySecurity: boolean
  consumerId: string
  scopes: string[]
  grantId: string | null
  credentialType: CredentialType
}>()
const emit = defineEmits<{ changed: [], rotated: [key: IssuedKey] }>()

const META: Record<KeyAction, { label: string, description: string, needsReason?: boolean, danger?: boolean }> = {
  rotate: { label: '輪替', description: '產生新金鑰，沿用原金鑰的 IP 白名單與限流；寬限期內新舊金鑰同時有效，期滿舊金鑰自動撤銷。' },
  suspend: { label: '暫停', description: '暫停是可逆的，適合調查期間使用。', needsReason: true },
  resume: { label: '恢復', description: '恢復到暫停前的狀態後立即可通過驗證。' },
  unlock: { label: '解鎖', description: '請先確認異常已排除，再解除系統鎖定。' },
  revoke: { label: '撤銷', description: '撤銷是永久的，使用這把金鑰的服務會立即失效。', needsReason: true, danger: true },
}

const { user, allows } = useAuth()
const { path } = useTenant()
const api = useApi()
const form = useSubmit()

const actions = computed(() => keyActions(user.value?.role, props.status, props.suspendedBySecurity))
const active = ref<KeyAction | null>(null)
const reason = ref('')
const confirmed = ref(false)
const graceHours = ref(24)
const grant = ref('keep')
const publicKey = ref('')
const needsPublicKey = computed(() => props.credentialType === 'Signature')

// 輪替沿用原 scope，只有全數涵蓋的授權能換上。
const grants = useKeyGrants()
const otherGrants = computed(() =>
  usableGrants(grants.data.value ?? [], props.consumerId, props.scopes).filter(g => g.grantId !== props.grantId))
const grantItems = computed(() => [
  { label: props.grantId ? '沿用目前授權' : '不使用授權', value: 'keep' },
  ...otherGrants.value.map(grantItem),
])

// 只有平台角色讀得到設定；其他角色不預先限制，超過由 API 回錯誤碼。
const settings = useResource(async () => (allows('viewSettings') ? api<PlatformSettings>('/admin/settings') : null))
const maxGraceDays = computed(() => settings.data.value?.maxGracePeriodDays)
const graceHelp = computed(() => maxGraceDays.value
  ? `預設 24 小時；最長 ${maxGraceDays.value} 天（${maxGraceDays.value * 24} 小時）。`
  : '預設 24 小時；7 天為 168 小時。')

const description = computed(() => {
  if (!active.value) return ''
  if (active.value === 'suspend' && props.status === 'Suspended') {
    return '改由資安層級暫停後，租戶管理員不能自行恢復。'
  }
  if (active.value === 'suspend' && props.status === 'Rotating') {
    return '暫停期間這把金鑰無法通過驗證；恢復後回到輪替中，寬限期截止時間不變，期滿仍會撤銷。'
  }
  return META[active.value].description
})

function start(action: KeyAction) {
  form.reset()
  reason.value = ''
  confirmed.value = false
  graceHours.value = 24
  grant.value = 'keep'
  publicKey.value = ''
  if (action === 'rotate') {
    grants.reload()
    settings.reload()
  }
  active.value = action
}

const open = computed({
  get: () => active.value !== null,
  set: (value) => { if (!value) active.value = null },
})

function checkInput(action: KeyAction): string | null {
  if (META[action].needsReason) return checkReason(reason.value)
  if (action !== 'rotate') return null
  return checkGraceHours(graceHours.value, maxGraceDays.value) ?? (needsPublicKey.value ? checkPublicKey(publicKey.value) : null)
}

function requestBody(action: KeyAction) {
  if (META[action].needsReason) return { reason: reason.value.trim() }
  if (action !== 'rotate') return undefined
  return {
    gracePeriod: toHourDuration(graceHours.value),
    ...(grant.value === 'keep' ? {} : { grantId: grant.value }),
    ...(needsPublicKey.value && { publicKey: parsePublicKey(publicKey.value) }),
  }
}

async function run() {
  const action = active.value!

  let issued: IssuedKey | undefined
  const done = await form.submit(checkInput(action), async () => {
    const result = await api<{ newKey?: IssuedKey }>(
      path(`/keys/${encodeURIComponent(props.keyId)}/${action}`), { method: 'POST', body: requestBody(action) })
    issued = result.newKey
  })
  if (!done) return

  active.value = null
  if (issued) emit('rotated', issued)
  else emit('changed')
}
</script>

<template>
  <div class="flex flex-wrap gap-2">
    <UButton
      v-for="action in actions"
      :key="action"
      size="sm"
      :color="META[action].danger ? 'error' : 'neutral'"
      variant="outline"
      @click="start(action)"
    >
      {{ META[action].label }}
    </UButton>
    <FormModal
      v-if="active"
      v-model:open="open"
      :title="`${META[active].label}金鑰「${name}」`"
      :description="description"
      :confirm-label="`確認${META[active].label}`"
      :danger="META[active].danger"
      :disabled="active === 'revoke' && !confirmed"
      :pending="form.pending.value"
      :invalid="form.invalid.value"
      :error="form.error.value"
      @submit="run"
      @refresh="emit('changed')"
    >
      <UFormField
        v-if="META[active].needsReason"
        label="原因"
        required
        help="會寫入稽核紀錄，最多 1000 字元。"
      >
        <UTextarea
          v-model="reason"
          class="w-full"
          :maxlength="1000"
        />
      </UFormField>
      <UFormField
        v-if="active === 'rotate'"
        label="寬限期（小時）"
        :help="graceHelp"
      >
        <UInput
          v-model.number="graceHours"
          type="number"
          :min="1"
          :max="(maxGraceDays ?? MAX_GRACE_DAYS) * 24"
          class="w-full"
        />
      </UFormField>
      <PublicKeyField
        v-if="active === 'rotate' && needsPublicKey"
        v-model="publicKey"
        label="新公鑰（不能沿用目前的）"
      />
      <template v-if="active === 'rotate'">
        <ErrorAlert
          :error="grants.error.value"
          @retry="grants.reload()"
        />
        <UFormField
          v-if="otherGrants.length > 0"
          label="授權"
          help="金鑰的 scope 屬於別的團隊時，新金鑰必須掛在生效中的授權下。"
        >
          <USelect
            v-model="grant"
            :items="grantItems"
            class="w-full"
          />
        </UFormField>
      </template>
      <UCheckbox
        v-if="active === 'revoke'"
        v-model="confirmed"
        label="我了解撤銷無法復原"
      />
    </FormModal>
  </div>
</template>
