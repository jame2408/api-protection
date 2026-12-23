<script setup lang="ts">
import type { Consumer, IssuedKey, KeySummary, Paged } from '~/utils/models'

const route = useRoute()
const { user, allows } = useAuth()
const { path } = useTenant()
const api = useApi()

// Consumer 只能看自己的清單，也不能列 Consumer。
const searchable = allows('searchTenantKeys')
const withConsumers = allows('viewConsumers')
const ownConsumer = encodeURIComponent(user.value?.consumerId ?? '')

const queryText = (name: string) => (typeof route.query[name] === 'string' ? (route.query[name] as string) : '')
const filter = reactive({
  name: '',
  status: queryText('status') || ALL,
  environment: ALL,
  consumerId: queryText('consumerId') || ALL,
  expiresWithin: queryText('expiresWithin'),
  unusedDays: queryText('unusedDays'),
})

const chosen = (value: string) => (value === ALL ? undefined : value)

const keys = usePaged(cursor => searchable
  ? api<Paged<KeySummary>>(path('/keys'), {
      query: {
        name: filter.name || undefined,
        status: chosen(filter.status),
        environment: chosen(filter.environment),
        consumerId: chosen(filter.consumerId),
        expiresBefore: Number(filter.expiresWithin) > 0 ? daysFromNow(Number(filter.expiresWithin)) : undefined,
        unusedSince: Number(filter.unusedDays) > 0 ? daysFromNow(-Number(filter.unusedDays)) : undefined,
        cursor,
      },
    })
  : api<Paged<KeySummary>>(path(`/consumers/${ownConsumer}/keys`), {
      query: { status: chosen(filter.status), environment: chosen(filter.environment), cursor },
    }))

const consumers = useResource(() => api<Paged<Consumer>>(path('/consumers'), { query: { pageSize: 100 } }))
const consumerList = computed(() => consumers.data.value?.data ?? [])
const consumerName = (id: string | undefined) => consumerList.value.find(c => c.consumerId === id)?.name ?? id

function usage(key: KeySummary) {
  const parts = [`到期 ${formatTime(key.expiresAt)}`, `最後使用 ${formatTime(key.lastUsedAt)}`]
  if (searchable && key.consumerId) parts.push(`Consumer ${consumerName(key.consumerId)}`)
  return parts.join('，')
}

onMounted(() => {
  keys.reload()
  if (withConsumers) consumers.reload()
})

const creating = ref(false)
const rawKey = ref<string | null>(null)

function show(issued: IssuedKey) {
  rawKey.value = issued.rawKey
  keys.reload()
}

async function created(issued: IssuedKey) {
  rawKey.value = issued.rawKey
  await keys.search()
}

const environments = [
  { label: '全部', value: ALL },
  { label: 'Sandbox', value: 'Sandbox' },
  { label: 'Production', value: 'Production' },
]
</script>

<template>
  <div
    v-if="allows('createKey')"
    class="flex justify-end"
  >
    <UButton
      color="neutral"
      icon="i-lucide-plus"
      @click="creating = true"
    >
      建立金鑰
    </UButton>
  </div>

  <form
    class="grid grid-cols-2 items-end gap-2 sm:flex sm:flex-wrap"
    @submit.prevent="keys.search()"
  >
    <UFormField
      v-if="searchable"
      label="名稱"
    >
      <UInput v-model="filter.name" />
    </UFormField>
    <UFormField label="狀態">
      <USelect
        v-model="filter.status"
        :items="[{ label: '全部', value: ALL }, ...options(KEY_STATUS)]"
        class="w-full sm:w-32"
      />
    </UFormField>
    <UFormField label="環境">
      <USelect
        v-model="filter.environment"
        :items="environments"
        class="w-full sm:w-36"
      />
    </UFormField>
    <UFormField
      v-if="withConsumers"
      label="Consumer"
    >
      <USelect
        v-model="filter.consumerId"
        :items="[{ label: '全部', value: ALL }, ...consumerList.map(c => ({ label: c.name, value: c.consumerId }))]"
        class="w-full sm:w-44"
      />
    </UFormField>
    <template v-if="searchable">
      <UFormField label="幾天內到期">
        <UInput
          v-model="filter.expiresWithin"
          type="number"
          :min="1"
          class="w-full sm:w-28"
        />
      </UFormField>
      <UFormField label="未使用天數">
        <UInput
          v-model="filter.unusedDays"
          type="number"
          :min="1"
          class="w-full sm:w-28"
        />
      </UFormField>
    </template>
    <UButton
      type="submit"
      color="neutral"
      variant="outline"
      class="justify-center"
    >
      查詢
    </UButton>
  </form>

  <ListState
    :loading="keys.loading.value"
    :error="keys.error.value"
    :empty="keys.items.value.length === 0"
    empty-text="沒有符合條件的金鑰。"
    @retry="keys.reload()"
  >
    <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
      <li
        v-for="key in keys.items.value"
        :key="key.keyId"
        class="flex flex-col gap-2 p-3 lg:flex-row lg:items-center lg:justify-between"
        data-testid="key-row"
      >
        <div class="min-w-0 space-y-1">
          <p class="flex flex-wrap items-center gap-2 font-medium">
            <span class="break-all">{{ key.name }}</span>
            <StatusBadge
              :label="KEY_STATUS[key.lifecycleStatus]"
              :fallback="key.lifecycleStatus"
            />
            <UBadge
              color="neutral"
              variant="subtle"
            >
              {{ key.environment }}
            </UBadge>
          </p>
          <p class="break-all font-mono text-xs text-neutral-600">
            {{ key.keyPrefix }} {{ key.truncatedKey }}
          </p>
          <p class="break-words text-sm text-neutral-600">
            {{ usage(key) }}
          </p>
          <p class="break-all text-sm text-neutral-600">
            scope：{{ key.scopes.join('、') }}
          </p>
        </div>
        <div class="flex flex-wrap gap-2">
          <UButton
            v-if="allows('viewKey')"
            color="neutral"
            variant="outline"
            size="sm"
            :to="`/keys/${encodeURIComponent(key.keyId)}`"
          >
            詳情
          </UButton>
          <KeyActions
            :key-id="key.keyId"
            :name="key.name"
            :status="key.lifecycleStatus"
            :consumer-id="key.consumerId ?? user?.consumerId ?? ''"
            :scopes="key.scopes"
            :grant-id="key.grantId"
            @changed="keys.reload()"
            @rotated="show"
          />
        </div>
      </li>
    </ul>
  </ListState>
  <PagerBar
    :page="keys.page.value"
    :total="keys.total.value"
    :has-more="keys.hasMore.value"
    :loading="keys.loading.value"
    @previous="keys.previous()"
    @next="keys.next()"
  />

  <KeyCreate
    v-if="creating"
    :consumers="consumerList"
    @close="creating = false"
    @created="created"
    @refresh="keys.reload()"
  />
  <SecretModal
    :raw-key="rawKey"
    @close="rawKey = null"
  />
</template>
