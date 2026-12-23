<script setup lang="ts">
import type { AdminScope } from '~/utils/models'
import type { ApiError } from '~~/shared/utils/errors'

const props = defineProps<{ scope: AdminScope }>()
const emit = defineEmits<{ close: [], done: [] }>()

const api = useApi()
const form = useSubmit()

// 開窗當下決定方向，送出期間不因清單更新而改變。
const required = !props.scope.requiresSignature
const confirmLabel = required ? '確認開啟' : '確認取消'

/** 有值代表 API 要求再次確認；確認後帶 force 重送。 */
const inUse = shallowRef<ApiError | null>(null)
const confirmed = ref(false)

async function save() {
  const done = await form.submit(null, async () => {
    await api(`/admin/scopes/${encodeURIComponent(props.scope.name)}/signature-requirement`, {
      method: 'PUT',
      body: { required, ...(inUse.value && { force: true }) },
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
    :title="`${required ? '要求簽章' : '取消簽章要求'}：${scope.name}`"
    :description="required
      ? '開啟後立即生效：含這個 scope 的 Bearer 金鑰，所有請求都會被拒，不只這個 scope。Gateway 若快取了先前的驗證結果，可能到收到失效事件或快取到期後才開始拒絕。'
      : '取消後 Bearer 金鑰也能使用這個 scope，請求內容與重送不再受保護。'"
    :confirm-label="inUse ? '仍要執行' : confirmLabel"
    :danger="!required || !!inUse"
    :disabled="!!inUse && !confirmed"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="inUse ? null : form.error.value"
    @update:open="emit('close')"
    @submit="save"
    @refresh="emit('done')"
  >
    <template v-if="inUse">
      <UAlert
        role="alert"
        color="warning"
        variant="subtle"
        icon="i-lucide-triangle-alert"
        data-testid="scope-in-use"
        :title="errorMessage(inUse.errorCode)"
        :description="inUse.affected
          ? `受影響：${inUse.affected.keys} 把 Bearer 金鑰，分屬 ${inUse.affected.tenants} 個租戶。`
          : '有 Bearer 金鑰正在使用這個 scope。'"
      />
      <UCheckbox
        v-model="confirmed"
        label="我了解這些金鑰的所有請求都會被拒，不只這個 scope"
      />
    </template>
  </FormModal>
</template>
