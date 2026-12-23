<script setup lang="ts">
import type { Consumer, Team, TeamScope } from '~/utils/models'
import { checkScopeName, checkSubjects, parseSubjects } from '~~/shared/utils/validation'

const props = defineProps<{ teamId: string }>()

const { path } = useTenant()
const api = useApi()
const { allows } = useAuth()
const form = useSubmit()

const base = () => path(`/teams/${encodeURIComponent(props.teamId)}`)
const team = useResource(() => api<Team>(base()))
const scopes = useResource(() => api<{ data: TeamScope[] }>(`${base()}/scopes`))
const consumers = useResource(() => fetchAll<Consumer>(api, path('/consumers')))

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

type Action = 'admins' | 'register'
const active = ref<Action | null>(null)
const draft = reactive({ admins: '', name: '' })
const open = computed({
  get: () => active.value !== null,
  set: (value) => { if (!value) active.value = null },
})

function start(action: Action) {
  form.reset()
  Object.assign(draft, { admins: team.data.value?.adminSubjects?.join('\n') ?? '', name: '' })
  active.value = action
}

const META: Record<Action, { title: string, confirm: string, description?: string }> = {
  admins: { title: '編輯管理者', confirm: '儲存' },
  register: { title: '登錄 scope', confirm: '登錄', description: '名稱全域唯一。平台管理員核可後才能使用；之後歸這個團隊所有，其他團隊要經授權。' },
}

function request(action: Action): [string | null, () => Promise<unknown>] {
  if (action === 'admins') {
    const adminSubjects = parseSubjects(draft.admins)
    return [checkSubjects(adminSubjects), () => api(`${base()}/admins`, { method: 'PUT', body: { adminSubjects } })]
  }
  const name = draft.name.trim()
  return [checkScopeName(name), () => api(`${base()}/scopes`, { method: 'POST', body: { name } })]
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
              v-if="allows('viewScopes')"
              color="neutral"
              variant="outline"
              size="sm"
              to="/scopes"
            >
              Scope 管理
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
              :key="scope.name"
              class="flex flex-wrap items-center justify-between gap-2 p-3 text-sm"
            >
              <span class="min-w-0 break-all font-mono">{{ scope.name }}</span>
              <span class="flex flex-wrap gap-2">
                <SignatureBadge :required="scope.requiresSignature" />
                <StatusBadge
                  :label="SCOPE_STATUS[scope.status]"
                  :fallback="scope.status"
                />
              </span>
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
      v-else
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
  </FormModal>
</template>
