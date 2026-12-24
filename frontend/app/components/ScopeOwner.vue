<script setup lang="ts">
import type { AdminScope, Team, Tenant } from '~/utils/models'
import type { ApiError } from '~~/shared/utils/errors'

export type OwnerAction = 'assign' | 'transfer' | 'release' | 'disable'

const props = defineProps<{ scope: AdminScope, action: OwnerAction }>()
const emit = defineEmits<{ close: [], done: [] }>()

const api = useApi()
const form = useSubmit()

const META: Record<OwnerAction, { title: string, confirm: string, description: string }> = {
  assign: { title: '指派擁有團隊', confirm: '確認指派', description: '指派後只有該團隊與取得授權的團隊能使用。已發出的金鑰不會被撤銷。' },
  transfer: { title: '轉移擁有團隊', confirm: '確認轉移', description: '擁有權改到另一個團隊。已發出的金鑰不會被撤銷。' },
  release: { title: '收回擁有權', confirm: '確認收回', description: '收回後這個 scope 停用：不能再用它建立或輪替金鑰，也不出現在可選清單；既有金鑰仍有效。之後可以指派給團隊，或開放給所有租戶。' },
  disable: { title: '停用 scope', confirm: '確認停用', description: '停用後不能再用它建立或輪替金鑰，也不出現在可選清單；既有金鑰仍有效。之後可以重新開放。' },
}
// 兩者對 API 是同一件事：不指定擁有團隊。
const closing = computed(() => props.action === 'release' || props.action === 'disable')

const draft = reactive({ tenantId: '', teamId: '' })
const tenants = useResource(() => fetchAll<Tenant>(api, '/admin/tenants'))
const teams = useResource(async () => (draft.tenantId
  ? fetchAll<Team>(api, `/tenants/${encodeURIComponent(draft.tenantId)}/teams`)
  : []))

/** 有值代表 API 要求再次確認；確認後帶 force 重送。 */
const inUse = shallowRef<ApiError | null>(null)
const confirmed = ref(false)

onMounted(() => {
  if (!closing.value) tenants.reload()
})
watch(() => draft.tenantId, () => {
  draft.teamId = ''
  teams.reload()
})
// 換了目標，先前看到的影響範圍就不算數。
watch(() => draft.teamId, () => { inUse.value = null })

async function save() {
  const check = closing.value || draft.teamId ? null : '請選擇團隊。'
  const done = await form.submit(check, async () => {
    await api(`/admin/scopes/${encodeURIComponent(props.scope.name)}/owner`, {
      method: 'PUT',
      body: {
        teamId: closing.value ? null : draft.teamId,
        ...(inUse.value && { force: true }),
      },
    })
  })
  if (done) return emit('done')

  confirmed.value = false
  inUse.value = form.error.value?.errorCode === 'SCOPE_IN_USE' ? form.error.value : null
}
</script>

<template>
  <FormModal
    :open="true"
    :title="`${META[action].title}：${scope.name}`"
    :description="META[action].description"
    :confirm-label="inUse ? '仍要執行' : META[action].confirm"
    :danger="closing || !!inUse"
    :disabled="!!inUse && !confirmed"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="inUse ? null : (form.error.value ?? tenants.error.value ?? teams.error.value)"
    @update:open="emit('close')"
    @submit="save"
    @refresh="emit('done')"
  >
    <template v-if="!closing">
      <UFormField
        label="租戶"
        required
      >
        <USelect
          v-model="draft.tenantId"
          :items="(tenants.data.value ?? []).map(t => ({ label: t.name, value: t.tenantId }))"
          placeholder="選擇租戶"
          class="w-full"
          :loading="tenants.loading.value"
        />
      </UFormField>
      <UFormField
        label="團隊"
        required
      >
        <USelect
          v-model="draft.teamId"
          :items="(teams.data.value ?? []).filter(t => t.teamId !== scope.ownerTeamId).map(t => ({ label: t.name, value: t.teamId }))"
          placeholder="選擇團隊"
          class="w-full"
          :loading="teams.loading.value"
          :disabled="!draft.tenantId"
        />
      </UFormField>
    </template>

    <template v-if="inUse">
      <UAlert
        role="alert"
        color="warning"
        variant="subtle"
        icon="i-lucide-triangle-alert"
        data-testid="scope-in-use"
        :title="errorMessage(inUse.errorCode)"
        :description="inUse.affected
          ? `受影響：${inUse.affected.keys} 把金鑰，分屬 ${inUse.affected.tenants} 個租戶。這些金鑰仍可驗證，但之後無法照原樣輪替。`
          : '有金鑰之後無法照原樣輪替。'"
      />
      <UCheckbox
        v-model="confirmed"
        :label="closing ? '我了解停用後這些金鑰仍有效，但無法照原樣輪替' : '我了解這些金鑰之後無法照原樣輪替'"
      />
    </template>
  </FormModal>
</template>
