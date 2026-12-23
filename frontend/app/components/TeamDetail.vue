<script setup lang="ts">
import type { Consumer, Team } from '~/utils/models'
import { checkScopeName, checkSubjects, parseSubjects } from '~~/shared/utils/validation'

const props = defineProps<{ teamId: string }>()

const { path } = useTenant()
const api = useApi()
const { allows } = useAuth()
const form = useSubmit()

const base = () => path(`/teams/${encodeURIComponent(props.teamId)}`)
const team = useResource(() => api<Team>(base()))
const scopes = useResource(() => api<{ data: string[] }>(`${base()}/scopes`))
const consumers = useResource(() => fetchAll<Consumer>(api, path('/consumers')))
const registry = useResource(() => api<{ data: string[] }>('/scopes'))

function load() {
  team.reload()
  scopes.reload()
  if (allows('viewConsumers')) consumers.reload()
}
onMounted(load)

const consumerLabel = computed(() => {
  const id = team.data.value?.consumerId
  if (!id) return '—'
  return consumers.data.value?.find(c => c.consumerId === id)?.name ?? id
})

const canRegister = computed(() => team.data.value?.isAdmin === true && allows('actForTeam'))

type Action = 'admins' | 'register' | 'assign'
const active = ref<Action | null>(null)
const draft = reactive({ admins: '', name: '', scope: '' })
const open = computed({
  get: () => active.value !== null,
  set: (value) => { if (!value) active.value = null },
})

function start(action: Action) {
  form.reset()
  Object.assign(draft, { admins: team.data.value?.adminSubjects?.join('\n') ?? '', name: '', scope: '' })
  active.value = action
  if (action === 'assign') registry.reload()
}

// API 沒有提供 scope 的擁有者清單；已被別隊擁有的由 API 拒絕。
const assignable = computed(() =>
  (registry.data.value?.data ?? []).filter(s => !scopes.data.value?.data.includes(s)))

const META: Record<Action, { title: string, confirm: string, description?: string }> = {
  admins: { title: '編輯管理者', confirm: '儲存' },
  register: { title: '登錄 scope', confirm: '登錄', description: '登錄後歸這個團隊所有，其他團隊要經授權才能使用；名稱全域唯一，無法移除。' },
  assign: { title: '指派無主 scope', confirm: '指派', description: '指派後無法變更。已發出的金鑰不受影響，下次輪替時需要授權。' },
}

function request(action: Action): [string | null, () => Promise<unknown>] {
  if (action === 'admins') {
    const adminSubjects = parseSubjects(draft.admins)
    return [checkSubjects(adminSubjects), () => api(`${base()}/admins`, { method: 'PUT', body: { adminSubjects } })]
  }
  if (action === 'register') {
    const name = draft.name.trim()
    return [checkScopeName(name), () => api(`${base()}/scopes`, { method: 'POST', body: { name } })]
  }
  return [draft.scope ? null : '請選擇 scope。', () => api(
    `/admin/scopes/${encodeURIComponent(draft.scope)}/owner`, { method: 'PUT', body: { teamId: props.teamId } })]
}

async function save() {
  const [check, send] = request(active.value!)
  if (!await form.submit(check, async () => { await send() })) return

  active.value = null
  load()
}
</script>

<template>
  <NuxtLink
    to="/teams"
    class="text-sm text-neutral-700 underline"
  >
    回團隊列表
  </NuxtLink>

  <ListState
    :loading="team.loading.value && !team.data.value"
    :error="team.error.value"
    :empty="!team.data.value"
    empty-text="找不到這個團隊。"
    @retry="load"
  >
    <div
      v-if="team.data.value"
      class="space-y-4"
    >
      <h1 class="break-all text-xl font-semibold">
        團隊 {{ team.data.value.name }}
      </h1>
      <DetailGrid
        :rows="[
          ['團隊 ID', team.data.value.teamId],
          ['Consumer', consumerLabel],
          ['建立時間', formatTime(team.data.value.createdAt)],
        ]"
      />

      <section class="space-y-2">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <h2 class="font-semibold">
            管理者
          </h2>
          <UButton
            v-if="allows('manageTeams')"
            color="neutral"
            variant="outline"
            size="sm"
            @click="start('admins')"
          >
            編輯管理者
          </UButton>
        </div>
        <ul
          v-if="team.data.value.adminSubjects"
          class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white"
          data-testid="team-admins"
        >
          <li
            v-for="subject in team.data.value.adminSubjects"
            :key="subject"
            class="break-all p-3 font-mono text-sm"
          >
            {{ subject }}
          </li>
        </ul>
        <p
          v-else
          class="text-sm text-neutral-600"
        >
          只有本團隊管理者與管理員看得到名單。
        </p>
      </section>

      <section class="space-y-2">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <h2 class="font-semibold">
            擁有的 scope
          </h2>
          <div class="flex flex-wrap gap-2">
            <UButton
              v-if="allows('assignScopeOwner')"
              color="neutral"
              variant="outline"
              size="sm"
              @click="start('assign')"
            >
              指派無主 scope
            </UButton>
            <UButton
              v-if="canRegister"
              color="neutral"
              size="sm"
              icon="i-lucide-plus"
              @click="start('register')"
            >
              登錄 scope
            </UButton>
          </div>
        </div>
        <ListState
          :loading="scopes.loading.value && !scopes.data.value"
          :error="scopes.error.value"
          :empty="(scopes.data.value?.data.length ?? 0) === 0"
          empty-text="這個團隊還沒有 scope。"
          @retry="scopes.reload()"
        >
          <ul
            class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white"
            data-testid="team-scopes"
          >
            <li
              v-for="scope in scopes.data.value!.data"
              :key="scope"
              class="break-all p-3 font-mono text-sm"
            >
              {{ scope }}
            </li>
          </ul>
        </ListState>
      </section>
    </div>
  </ListState>

  <FormModal
    v-if="active"
    v-model:open="open"
    :title="META[active].title"
    :description="META[active].description"
    :confirm-label="META[active].confirm"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @submit="save"
    @refresh="load"
  >
    <SubjectsField
      v-if="active === 'admins'"
      v-model="draft.admins"
    />
    <UFormField
      v-else-if="active === 'register'"
      label="scope 名稱"
      required
      help="格式 resource:action，例如 orders:read。"
    >
      <UInput
        v-model="draft.name"
        class="w-full font-mono"
        :maxlength="200"
      />
    </UFormField>
    <template v-else>
      <ErrorAlert
        :error="registry.error.value"
        @retry="registry.reload()"
      />
      <UFormField
        label="scope"
        required
      >
        <USelect
          v-model="draft.scope"
          :items="assignable"
          placeholder="選擇 scope"
          class="w-full"
          :loading="registry.loading.value"
        />
      </UFormField>
    </template>
  </FormModal>
</template>
