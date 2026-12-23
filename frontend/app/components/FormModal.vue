<script setup lang="ts">
import type { ApiError } from '~~/shared/utils/errors'

defineProps<{
  title: string
  description?: string
  confirmLabel: string
  pending: boolean
  invalid: string | null
  error: ApiError | null
  danger?: boolean
  disabled?: boolean
}>()

const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ submit: [], refresh: [] }>()

function refresh() {
  open.value = false
  emit('refresh')
}
</script>

<template>
  <UModal
    v-model:open="open"
    :title="title"
    :description="description ?? title"
    :ui="description ? {} : { description: 'sr-only' }"
    :dismissible="!pending"
    :close="!pending"
  >
    <template #body>
      <form
        class="space-y-4"
        novalidate
        @submit.prevent="emit('submit')"
      >
        <slot />
        <ErrorAlert
          :error="error"
          :message="invalid"
          conflict-only
          @retry="refresh"
        />
        <div class="flex flex-wrap justify-end gap-2">
          <UButton
            color="neutral"
            variant="outline"
            :disabled="pending"
            @click="open = false"
          >
            取消
          </UButton>
          <UButton
            type="submit"
            :color="danger ? 'error' : 'neutral'"
            :loading="pending"
            :disabled="disabled"
          >
            {{ confirmLabel }}
          </UButton>
        </div>
      </form>
    </template>
  </UModal>
</template>
