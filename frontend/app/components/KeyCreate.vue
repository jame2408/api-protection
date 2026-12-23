<script setup lang="ts">
import type { Consumer, IssuedKey } from '~/utils/models'
import { checkExpiresAt, checkName, checkScopes } from '~~/shared/utils/validation'

defineProps<{ consumers: Consumer[] }>()
const emit = defineEmits<{ close: [], refresh: [], created: [key: IssuedKey] }>()

const { user, allows } = useAuth()
const { path } = useTenant()
const api = useApi()
const form = useSubmit()

const needsConsumer = allows('manageConsumers')

// datetime-local 要本地時間，不帶時區。
function localValue(date: Date): string {
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
}

const draft = reactive({
  consumerId: needsConsumer ? '' : (user.value?.consumerId ?? ''),
  name: '',
  environment: 'Sandbox',
  scopes: [] as string[],
  expiresAt: localValue(new Date(Date.now() + 90 * 86_400_000)),
})

const scopes = useResource(() => api<{ data: string[] }>('/scopes'))
onMounted(scopes.reload)

function toggle(scope: string, on: boolean) {
  draft.scopes = on ? [...draft.scopes, scope] : draft.scopes.filter(s => s !== scope)
}

async function create() {
  const check = (draft.consumerId ? null : '請選擇 Consumer。')
    ?? checkName(draft.name)
    ?? checkScopes(draft.scopes)
    ?? checkExpiresAt(draft.expiresAt)

  let issued: IssuedKey | undefined
  const done = await form.submit(check, async () => {
    issued = await api<IssuedKey>(path(`/consumers/${encodeURIComponent(draft.consumerId)}/keys`), {
      method: 'POST',
      body: {
        name: draft.name.trim(),
        environment: draft.environment,
        scopes: draft.scopes,
        expiresAt: toIso(draft.expiresAt),
      },
    })
  })
  if (!done || !issued) return

  emit('close')
  emit('created', issued)
}
</script>

<template>
  <FormModal
    :open="true"
    title="建立金鑰"
    confirm-label="建立"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @update:open="emit('close')"
    @submit="create"
    @refresh="emit('refresh')"
  >
    <UFormField
      v-if="needsConsumer"
      label="Consumer"
      required
    >
      <USelect
        v-model="draft.consumerId"
        :items="consumers.map(c => ({ label: c.name, value: c.consumerId }))"
        placeholder="選擇 Consumer"
        class="w-full"
      />
    </UFormField>
    <UFormField
      label="名稱"
      required
      help="同一 Consumer 與環境下不可重複。"
    >
      <UInput
        v-model="draft.name"
        class="w-full"
        :maxlength="200"
      />
    </UFormField>
    <UFormField
      label="環境"
      required
    >
      <USelect
        v-model="draft.environment"
        :items="['Sandbox', 'Production']"
        class="w-full"
      />
    </UFormField>
    <fieldset class="space-y-2">
      <legend class="text-sm font-medium">
        scope（至少一個）
      </legend>
      <p class="text-sm text-neutral-600">
        只勾選這把金鑰實際需要的權限。權限越多，外洩時的影響越大。
      </p>
      <ListState
        :loading="scopes.loading.value"
        :error="scopes.error.value"
        :empty="(scopes.data.value?.data.length ?? 0) === 0"
        empty-text="沒有可用的 scope，請聯絡平台管理員。"
        @retry="scopes.reload()"
      >
        <div class="space-y-1">
          <UCheckbox
            v-for="scope in scopes.data.value!.data"
            :key="scope"
            :label="scope"
            :model-value="draft.scopes.includes(scope)"
            @update:model-value="toggle(scope, $event === true)"
          />
        </div>
      </ListState>
    </fieldset>
    <UFormField
      label="到期時間"
      required
    >
      <UInput
        v-model="draft.expiresAt"
        type="datetime-local"
        class="w-full"
      />
    </UFormField>
  </FormModal>
</template>
