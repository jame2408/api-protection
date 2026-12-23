<script setup lang="ts">
import type { Consumer, Paged } from '~/utils/models'
import { checkDescription, checkName } from '~~/shared/utils/validation'

const { path } = useTenant()
const api = useApi()
const { allows } = useAuth()
const form = useSubmit()

const consumers = usePaged(cursor => api<Paged<Consumer>>(path('/consumers'), { query: { cursor } }))
onMounted(consumers.reload)

const editing = ref(false)
const target = ref<Consumer | null>(null)
const draft = reactive({ name: '', description: '' })

function open(consumer: Consumer | null) {
  form.reset()
  target.value = consumer
  draft.name = consumer?.name ?? ''
  draft.description = consumer?.description ?? ''
  editing.value = true
}

async function save() {
  const check = checkName(draft.name) ?? checkDescription(draft.description)
  const saved = await form.submit(check, async () => {
    const body = { name: draft.name.trim(), description: draft.description.trim() }
    await (target.value
      ? api(path(`/consumers/${encodeURIComponent(target.value.consumerId)}`), { method: 'PUT', body })
      : api(path('/consumers'), { method: 'POST', body }))
  })
  if (!saved) return

  editing.value = false
  await (target.value ? consumers.reload() : consumers.search())
}
</script>

<template>
  <div
    v-if="allows('manageConsumers')"
    class="flex justify-end"
  >
    <UButton
      color="neutral"
      icon="i-lucide-plus"
      @click="open(null)"
    >
      註冊 Consumer
    </UButton>
  </div>
  <ListState
    :loading="consumers.loading.value"
    :error="consumers.error.value"
    :empty="consumers.items.value.length === 0"
    empty-text="這個租戶還沒有 Consumer。"
    @retry="consumers.reload()"
  >
    <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
      <li
        v-for="consumer in consumers.items.value"
        :key="consumer.consumerId"
        class="flex flex-wrap items-center justify-between gap-2 p-3"
      >
        <div class="min-w-0">
          <p class="break-all font-medium">
            {{ consumer.name }}
          </p>
          <p class="break-all text-sm text-neutral-600">
            {{ consumer.description || '（沒有說明）' }}
          </p>
          <p class="break-all text-xs text-neutral-600">
            {{ consumer.consumerId }}
          </p>
        </div>
        <div class="flex gap-2">
          <UButton
            color="neutral"
            variant="outline"
            size="sm"
            :to="`/keys?consumerId=${encodeURIComponent(consumer.consumerId)}`"
          >
            金鑰
          </UButton>
          <UButton
            v-if="allows('manageConsumers')"
            color="neutral"
            variant="outline"
            size="sm"
            @click="open(consumer)"
          >
            編輯
          </UButton>
        </div>
      </li>
    </ul>
  </ListState>
  <PagerBar
    :page="consumers.page.value"
    :total="consumers.total.value"
    :has-more="consumers.hasMore.value"
    :loading="consumers.loading.value"
    @previous="consumers.previous()"
    @next="consumers.next()"
  />

  <FormModal
    v-model:open="editing"
    :title="target ? '編輯 Consumer' : '註冊 Consumer'"
    confirm-label="儲存"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @submit="save"
    @refresh="consumers.reload()"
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
    <UFormField label="說明">
      <UTextarea
        v-model="draft.description"
        class="w-full"
        :maxlength="1000"
      />
    </UFormField>
  </FormModal>
</template>
