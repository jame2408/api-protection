<script setup lang="ts">
import type { Consumer, Paged, Team } from '~/utils/models'
import { checkName, checkSubjects, parseSubjects } from '~~/shared/utils/validation'

const { path } = useTenant()
const api = useApi()
const { allows } = useAuth()
const form = useSubmit()

const teams = usePaged(cursor => api<Paged<Team>>(path('/teams'), { query: { cursor } }))
const consumers = useResource(() => fetchAll<Consumer>(api, path('/consumers')))
// 團隊與 Consumer 1:1：已有團隊的不再列出。
const linked = useResource(() => fetchAll<Team>(api, path('/teams')))

onMounted(() => {
  teams.reload()
  if (allows('viewConsumers')) consumers.reload()
})

const consumerName = (id: string) => consumers.data.value?.find(c => c.consumerId === id)?.name ?? id

const creating = ref(false)
const draft = reactive({ name: '', consumerId: '', admins: '' })
const free = computed(() => {
  const taken = new Set(linked.data.value?.map(t => t.consumerId))
  return (consumers.data.value ?? []).filter(c => !taken.has(c.consumerId))
})

function open() {
  form.reset()
  Object.assign(draft, { name: '', consumerId: '', admins: '' })
  creating.value = true
  consumers.reload()
  linked.reload()
}

async function save() {
  const adminSubjects = parseSubjects(draft.admins)
  const check = checkName(draft.name)
    ?? (draft.consumerId ? null : '請選擇 Consumer。')
    ?? checkSubjects(adminSubjects)
  const done = await form.submit(check, async () => {
    await api(path('/teams'), {
      method: 'POST',
      body: { name: draft.name.trim(), consumerId: draft.consumerId, adminSubjects },
    })
  })
  if (!done) return

  creating.value = false
  await teams.search()
}
</script>

<template>
  <div
    v-if="allows('manageTeams')"
    class="flex justify-end"
  >
    <UButton
      color="neutral"
      icon="i-lucide-plus"
      @click="open"
    >
      註冊團隊
    </UButton>
  </div>
  <ListState
    :loading="teams.loading.value"
    :error="teams.error.value"
    :empty="teams.items.value.length === 0"
    empty-text="這個租戶還沒有團隊。"
    @retry="teams.reload()"
  >
    <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
      <li
        v-for="team in teams.items.value"
        :key="team.teamId"
        class="flex flex-wrap items-center justify-between gap-2 p-3"
        data-testid="team-row"
      >
        <div class="min-w-0">
          <p class="flex flex-wrap items-center gap-2 font-medium">
            <span class="break-all">{{ team.name }}</span>
            <UBadge
              v-if="team.isAdmin"
              color="info"
              variant="outline"
            >
              我是管理者
            </UBadge>
          </p>
          <p
            v-if="team.consumerId"
            class="break-all text-sm text-neutral-600"
          >
            Consumer {{ consumerName(team.consumerId) }}
          </p>
        </div>
        <UButton
          color="neutral"
          variant="outline"
          size="sm"
          :to="`/teams/${encodeURIComponent(team.teamId)}`"
        >
          詳情
        </UButton>
      </li>
    </ul>
  </ListState>
  <PagerBar
    :page="teams.page.value"
    :total="teams.total.value"
    :has-more="teams.hasMore.value"
    :loading="teams.loading.value"
    @previous="teams.previous()"
    @next="teams.next()"
  />

  <FormModal
    v-model:open="creating"
    title="註冊團隊"
    confirm-label="儲存"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value ?? consumers.error.value ?? linked.error.value"
    @submit="save"
    @refresh="teams.reload()"
  >
    <UFormField
      label="名稱"
      required
    >
      <UInput
        v-model="draft.name"
        class="w-full"
        :maxlength="200"
      />
    </UFormField>
    <UFormField
      label="Consumer"
      required
      help="一個 Consumer 只能屬於一個團隊。"
    >
      <USelect
        v-model="draft.consumerId"
        :items="free.map(c => ({ label: c.name, value: c.consumerId }))"
        placeholder="選擇 Consumer"
        class="w-full"
        :loading="linked.loading.value"
      />
    </UFormField>
    <SubjectsField v-model="draft.admins" />
  </FormModal>
</template>
