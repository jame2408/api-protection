<script setup lang="ts">
import type { OwnerAction } from '~/components/ScopeOwner.vue'
import type { AdminScope, Paged, Tenant } from '~/utils/models'
import { checkReason } from '~~/shared/utils/validation'

definePageMeta({ permission: 'viewScopes' })

const api = useApi()
const { allows } = useAuth()
const form = useSubmit()

const views = [
  { label: '待核可', value: 'pending' },
  { label: '無主', value: 'unowned' },
  { label: '已指派', value: 'owned' },
  { label: '已停用', value: 'disabled' },
]
const QUERIES: Record<string, Record<string, unknown>> = {
  pending: { status: 'Pending' },
  unowned: { status: 'Approved', owned: false },
  owned: { status: 'Approved', owned: true },
  disabled: { status: 'Disabled' },
}
const filter = reactive({ view: 'pending', name: '' })

const scopes = usePaged(cursor => api<Paged<AdminScope>>('/admin/scopes', {
  query: { ...QUERIES[filter.view], name: filter.name.trim() || undefined, cursor },
}))
// 列表只給租戶 ID。
const tenants = useResource(() => fetchAll<Tenant>(api, '/admin/tenants'))
const tenantName = (id: string | null) => tenants.data.value?.find(t => t.tenantId === id)?.name ?? id

// 在這裡組字串：分成多段樣板時，全形逗號前會多出空格。
function detail(scope: AdminScope): string {
  const owner = scope.ownerTeamId
    ? `團隊 ${scope.ownerTeamName}，租戶 ${tenantName(scope.ownerTenantId)}`
    : '無擁有團隊'
  return scope.createdAt ? `${owner}，登錄於 ${formatTime(scope.createdAt)}` : owner
}

onMounted(() => {
  scopes.reload()
  tenants.reload()
})
watch(() => filter.view, () => scopes.search())

const deciding = ref<{ scope: AdminScope, approve: boolean } | null>(null)
const reason = ref('')
const decision = computed(() => {
  if (!deciding.value?.approve) return { verb: '拒絕', description: '這筆註冊會刪除，名稱之後可以再被註冊。' }
  return deciding.value.scope.status === 'Disabled'
    ? { verb: '開放', description: '開放後不屬於任何團隊，所有租戶都能使用它建立金鑰。' }
    : { verb: '核可', description: '核可後擁有團隊可以用它建立金鑰，其他團隊可以申請授權。' }
})
const owning = ref<{ scope: AdminScope, action: OwnerAction } | null>(null)
const signing = ref<AdminScope | null>(null)
const requiresSignature = ref(true)

function decide(scope: AdminScope, approve: boolean) {
  form.reset()
  reason.value = ''
  // 重新開放停用的 scope 時沿用它原本的簽章要求。
  requiresSignature.value = scope.status === 'Disabled' ? scope.requiresSignature : true
  deciding.value = { scope, approve }
}

async function save() {
  const { scope, approve } = deciding.value!
  const url = `/admin/scopes/${encodeURIComponent(scope.name)}/${approve ? 'approve' : 'reject'}`
  const done = await form.submit(approve ? null : checkReason(reason.value), async () => {
    await api(url, { method: 'POST', body: approve ? { requiresSignature: requiresSignature.value } : { reason: reason.value.trim() } })
  })
  if (!done) return

  deciding.value = null
  // 目前這頁可能空了，回第一頁。
  await scopes.search()
}

async function changed() {
  owning.value = null
  signing.value = null
  await scopes.search()
}
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      Scope 管理
    </h1>

    <form
      class="flex flex-wrap items-end gap-2"
      @submit.prevent="scopes.search()"
    >
      <UFormField label="清單">
        <USelect
          v-model="filter.view"
          :items="views"
          class="w-32"
        />
      </UFormField>
      <UFormField label="名稱">
        <UInput v-model="filter.name" />
      </UFormField>
      <UButton
        type="submit"
        color="neutral"
        variant="outline"
      >
        查詢
      </UButton>
    </form>

    <ErrorAlert
      :error="tenants.error.value"
      @retry="tenants.reload()"
    />
    <ListState
      :loading="scopes.loading.value"
      :error="scopes.error.value"
      :empty="scopes.items.value.length === 0"
      empty-text="沒有符合條件的 scope。"
      @retry="scopes.reload()"
    >
      <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
        <li
          v-for="scope in scopes.items.value"
          :key="scope.name"
          class="flex flex-wrap items-center justify-between gap-2 p-3"
          data-testid="scope-row"
        >
          <div class="min-w-0">
            <p class="flex flex-wrap items-center gap-2 font-medium">
              <span class="break-all font-mono">{{ scope.name }}</span>
              <StatusBadge
                :label="SCOPE_STATUS[scope.status]"
                :fallback="scope.status"
              />
              <SignatureBadge
                v-if="scope.status !== 'Pending'"
                :required="scope.requiresSignature"
              />
            </p>
            <p class="break-all text-sm text-neutral-600">
              {{ detail(scope) }}
            </p>
          </div>
          <div
            v-if="allows('manageScopes')"
            class="flex flex-wrap gap-2"
          >
            <template v-if="scope.status === 'Pending'">
              <UButton
                color="neutral"
                variant="outline"
                size="sm"
                @click="decide(scope, true)"
              >
                核可
              </UButton>
              <UButton
                color="error"
                variant="outline"
                size="sm"
                @click="decide(scope, false)"
              >
                拒絕
              </UButton>
            </template>
            <UButton
              v-if="scope.status === 'Approved'"
              color="neutral"
              variant="outline"
              size="sm"
              @click="signing = scope"
            >
              {{ scope.requiresSignature ? '取消簽章要求' : '要求簽章' }}
            </UButton>
            <UButton
              v-if="scope.status === 'Disabled'"
              color="neutral"
              variant="outline"
              size="sm"
              @click="decide(scope, true)"
            >
              開放給所有租戶
            </UButton>
            <UButton
              v-if="scope.status === 'Disabled' || (scope.status === 'Approved' && !scope.ownerTeamId)"
              color="neutral"
              variant="outline"
              size="sm"
              @click="owning = { scope, action: 'assign' }"
            >
              指派
            </UButton>
            <UButton
              v-if="scope.status === 'Approved' && !scope.ownerTeamId"
              color="error"
              variant="outline"
              size="sm"
              @click="owning = { scope, action: 'disable' }"
            >
              停用
            </UButton>
            <template v-if="scope.status === 'Approved' && scope.ownerTeamId">
              <UButton
                color="neutral"
                variant="outline"
                size="sm"
                @click="owning = { scope, action: 'transfer' }"
              >
                轉移
              </UButton>
              <UButton
                color="error"
                variant="outline"
                size="sm"
                @click="owning = { scope, action: 'release' }"
              >
                收回
              </UButton>
            </template>
          </div>
        </li>
      </ul>
    </ListState>
    <PagerBar
      :page="scopes.page.value"
      :total="scopes.total.value"
      :has-more="scopes.hasMore.value"
      :loading="scopes.loading.value"
      @previous="scopes.previous()"
      @next="scopes.next()"
    />

    <FormModal
      v-if="deciding"
      :open="true"
      :title="`${decision.verb} ${deciding.scope.name}`"
      :description="decision.description"
      :confirm-label="`確認${decision.verb}`"
      :danger="!deciding.approve"
      :pending="form.pending.value"
      :invalid="form.invalid.value"
      :error="form.error.value"
      @update:open="deciding = null"
      @submit="save"
      @refresh="scopes.reload()"
    >
      <UCheckbox
        v-if="deciding.approve"
        v-model="requiresSignature"
        label="需要簽章"
        description="使用這個 scope 的金鑰必須是簽章金鑰。含個資或對外的 API 請保持開啟。"
      />
      <UFormField
        v-else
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
    </FormModal>

    <ScopeSignature
      v-if="signing"
      :scope="signing"
      @close="signing = null"
      @done="changed"
    />
    <ScopeOwner
      v-if="owning"
      :scope="owning.scope"
      :action="owning.action"
      @close="owning = null"
      @done="changed"
    />
  </div>
</template>
