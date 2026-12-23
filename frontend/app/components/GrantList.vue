<script setup lang="ts">
import type { AccessGrant, Paged, Team } from '~/utils/models'

const { path } = useTenant()
const api = useApi()
const { user, allows } = useAuth()

const teams = useResource(() => fetchAll<Team>(api, path('/teams')))
const filter = reactive({ view: ALL, status: ALL })
const views = [
  { label: '全部', value: ALL },
  { label: '我提供的', value: 'provided' },
  { label: '我使用的', value: 'used' },
]

const myTeams = (list: Team[]) => new Set(list
  .filter(t => t.isAdmin || (t.consumerId !== null && t.consumerId === user.value?.consumerId))
  .map(t => t.teamId))

const grants = usePaged<AccessGrant>(async (cursor) => {
  const status = filter.status === ALL ? undefined : filter.status
  if (filter.view === ALL) return api<Paged<AccessGrant>>(path('/access-grants'), { query: { status, cursor } })

  // 「我的」可能橫跨多個團隊，API 一次只能篩一個：取回全部再比對。
  const [all, list] = await Promise.all([
    fetchAll<AccessGrant>(api, path('/access-grants'), { status }),
    fetchAll<Team>(api, path('/teams')),
  ])
  const mine = myTeams(list)
  const data = all.filter(g => mine.has(filter.view === 'provided' ? g.providerTeamId : g.consumerTeamId))
  return { data, pagination: { nextCursor: null, hasMore: false, totalCount: data.length } }
})

onMounted(() => {
  grants.reload()
  teams.reload()
})
watch(filter, () => grants.search())

const canRequest = computed(() => allows('actForTeam') && (teams.data.value?.some(t => t.isAdmin) ?? false))
const requesting = ref(false)

async function created() {
  requesting.value = false
  await grants.search()
}
</script>

<template>
  <div
    v-if="canRequest"
    class="flex justify-end"
  >
    <UButton
      color="neutral"
      icon="i-lucide-plus"
      @click="requesting = true"
    >
      申請存取
    </UButton>
  </div>
  <ErrorAlert
    :error="teams.error.value"
    @retry="teams.reload()"
  />

  <div class="grid grid-cols-2 gap-2 sm:flex">
    <UFormField label="範圍">
      <USelect
        v-model="filter.view"
        :items="views"
        class="w-full sm:w-36"
      />
    </UFormField>
    <UFormField label="狀態">
      <USelect
        v-model="filter.status"
        :items="[{ label: '全部', value: ALL }, ...options(GRANT_STATUS)]"
        class="w-full sm:w-32"
      />
    </UFormField>
  </div>

  <ListState
    :loading="grants.loading.value"
    :error="grants.error.value"
    :empty="grants.items.value.length === 0"
    empty-text="沒有符合條件的授權。"
    @retry="grants.reload()"
  >
    <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
      <li
        v-for="grant in grants.items.value"
        :key="grant.grantId"
        class="flex flex-wrap items-center justify-between gap-2 p-3"
        data-testid="grant-row"
      >
        <div class="min-w-0 space-y-1">
          <p class="flex flex-wrap items-center gap-2 font-medium">
            <span class="break-all">{{ grant.consumerTeamName }} 使用 {{ grant.providerTeamName }}</span>
            <StatusBadge
              :label="GRANT_STATUS[grant.status]"
              :fallback="grant.status"
            />
            <UBadge
              v-if="grant.pendingScopes"
              color="warning"
              variant="subtle"
            >
              有待審修改
            </UBadge>
          </p>
          <p class="break-all text-sm text-neutral-600">
            scope：{{ grant.scopes.join('、') }}
          </p>
          <p class="text-sm text-neutral-600">
            更新 {{ formatTime(grant.updatedAt) }}
          </p>
        </div>
        <UButton
          color="neutral"
          variant="outline"
          size="sm"
          :to="`/access-grants/${encodeURIComponent(grant.grantId)}`"
        >
          詳情
        </UButton>
      </li>
    </ul>
  </ListState>
  <PagerBar
    :page="grants.page.value"
    :total="grants.total.value"
    :has-more="grants.hasMore.value"
    :loading="grants.loading.value"
    @previous="grants.previous()"
    @next="grants.next()"
  />

  <GrantRequest
    v-if="requesting"
    :teams="teams.data.value ?? []"
    @close="requesting = false"
    @created="created"
  />
</template>
