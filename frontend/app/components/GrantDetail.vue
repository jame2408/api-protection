<script setup lang="ts">
import type { AccessGrant, TeamScope } from '~/utils/models'
import { diffScopes, grantActions, type GrantAction } from '~~/shared/utils/grant'
import { checkReason, checkScopes } from '~~/shared/utils/validation'

const props = defineProps<{ grantId: string }>()

const { path } = useTenant()
const api = useApi()
const { user } = useAuth()
const form = useSubmit()

const base = () => path(`/access-grants/${encodeURIComponent(props.grantId)}`)
const grant = useResource(() => api<AccessGrant>(base()))
const offered = useResource(async () => approvedNames((await api<{ data: TeamScope[] }>(
  path(`/teams/${encodeURIComponent(grant.data.value!.providerTeamId)}/scopes`))).data))
onMounted(grant.reload)

interface Meta {
  endpoint: string
  label: string
  confirm: string
  description: string
  needsReason?: boolean
  danger?: boolean
}

const META: Record<GrantAction, Meta> = {
  approve: { endpoint: 'approve', label: '核准', confirm: '確認核准', description: '核准後，使用方可以在這筆授權下建立金鑰。' },
  reject: { endpoint: 'reject', label: '拒絕', confirm: '確認拒絕', description: '拒絕後使用方可以重新申請。', needsReason: true, danger: true },
  amend: { endpoint: 'amend', label: '申請修改', confirm: '送出修改', description: '勾選修改後的完整 scope 清單，由提供方審核；核准前維持現況。' },
  approveAmendment: { endpoint: 'approve-amendment', label: '核准修改', confirm: '確認核准修改', description: '授權的 scope 換成新清單。既有金鑰不變，下次輪替時依新清單檢查。' },
  rejectAmendment: { endpoint: 'reject-amendment', label: '拒絕修改', confirm: '確認拒絕修改', description: '授權維持現況。', needsReason: true, danger: true },
  revoke: {
    endpoint: 'revoke',
    label: '收回授權',
    confirm: '確認收回',
    description: '會立即撤銷這筆授權下的所有金鑰，使用它們的服務會立即失效。沒有掛授權的舊金鑰不會被撤銷。收回與撤銷都無法復原。',
    needsReason: true,
    danger: true,
  },
}

const actions = computed(() => (grant.data.value ? grantActions(user.value?.role, grant.data.value) : []))
const diff = computed(() => {
  const value = grant.data.value
  return value?.pendingScopes ? diffScopes(value.scopes, value.pendingScopes) : null
})
const diffRows = computed(() => (diff.value
  ? [
      ...diff.value.added.map(scope => ({ scope, text: '新增', style: 'text-success' })),
      ...diff.value.removed.map(scope => ({ scope, text: '移除', style: 'text-error' })),
      ...diff.value.kept.map(scope => ({ scope, text: '保留', style: 'text-neutral-600' })),
    ]
  : []))

const active = ref<GrantAction | null>(null)
const reason = ref('')
const confirmed = ref(false)
const scopes = ref<string[]>([])
const open = computed({
  get: () => active.value !== null,
  set: (value) => { if (!value) active.value = null },
})

function start(action: GrantAction) {
  form.reset()
  reason.value = ''
  confirmed.value = false
  scopes.value = [...grant.data.value!.scopes]
  active.value = action
  if (action === 'amend') offered.reload()
}

function checkInput(action: GrantAction): string | null {
  if (META[action].needsReason) return checkReason(reason.value)
  return action === 'amend' ? checkScopes(scopes.value) : null
}

function requestBody(action: GrantAction) {
  if (META[action].needsReason) return { reason: reason.value.trim() }
  return action === 'amend' ? { scopes: scopes.value } : undefined
}

async function run() {
  const action = active.value!
  const done = await form.submit(checkInput(action), async () => {
    await api(`${base()}/${META[action].endpoint}`, { method: 'POST', body: requestBody(action) })
  })
  if (!done) return

  active.value = null
  await grant.reload()
}
</script>

<template>
  <NuxtLink
    to="/access-grants"
    class="text-sm text-neutral-700 underline"
  >
    回授權列表
  </NuxtLink>

  <ListState
    :loading="grant.loading.value && !grant.data.value"
    :error="grant.error.value"
    :empty="!grant.data.value"
    empty-text="找不到這筆授權。"
    @retry="grant.reload()"
  >
    <div
      v-if="grant.data.value"
      class="space-y-4"
    >
      <div class="flex flex-wrap items-center justify-between gap-2">
        <h1 class="flex flex-wrap items-center gap-2 text-xl font-semibold">
          <span class="break-all">{{ grant.data.value.consumerTeamName }} 使用 {{ grant.data.value.providerTeamName }} 的授權</span>
          <span data-testid="grant-status">
            <StatusBadge
              :label="GRANT_STATUS[grant.data.value.status]"
              :fallback="grant.data.value.status"
            />
          </span>
        </h1>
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
        </div>
      </div>

      <DetailGrid
        :rows="[
          ['授權 ID', grant.data.value.grantId],
          ['提供方團隊', grant.data.value.providerTeamName, `/teams/${grant.data.value.providerTeamId}`],
          ['使用方團隊', grant.data.value.consumerTeamName, `/teams/${grant.data.value.consumerTeamId}`],
          ['申請理由', grant.data.value.justification],
          ['決定理由', grant.data.value.decisionReason ?? '—'],
          ['申請時間', formatTime(grant.data.value.createdAt)],
          ['最後更新', formatTime(grant.data.value.updatedAt)],
        ]"
      />

      <section class="space-y-2">
        <h2 class="font-semibold">
          授權範圍
        </h2>
        <ul
          class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white"
          data-testid="grant-scopes"
        >
          <li
            v-for="scope in grant.data.value.scopes"
            :key="scope"
            class="break-all p-3 font-mono text-sm"
          >
            {{ scope }}
          </li>
        </ul>
      </section>

      <section
        v-if="diff"
        class="space-y-2"
        data-testid="pending-diff"
      >
        <h2 class="font-semibold">
          待審修改
        </h2>
        <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
          <li
            v-for="row in diffRows"
            :key="row.scope"
            class="break-all p-3 text-sm"
            :class="row.style"
          >
            {{ row.text }} <span class="font-mono">{{ row.scope }}</span>
          </li>
        </ul>
      </section>
    </div>
  </ListState>

  <FormModal
    v-if="active"
    v-model:open="open"
    :title="META[active].label"
    :description="META[active].description"
    :confirm-label="META[active].confirm"
    :danger="META[active].danger"
    :disabled="active === 'revoke' && !confirmed"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @submit="run"
    @refresh="grant.reload()"
  >
    <fieldset
      v-if="active === 'amend'"
      class="space-y-2"
    >
      <legend class="text-sm font-medium">
        修改後的 scope
      </legend>
      <ListState
        :loading="offered.loading.value"
        :error="offered.error.value"
        :empty="(offered.data.value?.length ?? 0) === 0"
        @retry="offered.reload()"
      >
        <ScopeChecklist
          v-model="scopes"
          :options="offered.data.value!"
        />
      </ListState>
    </fieldset>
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
    <UCheckbox
      v-if="active === 'revoke'"
      v-model="confirmed"
      label="我了解底下的金鑰會立即失效"
    />
  </FormModal>
</template>
