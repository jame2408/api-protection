<script setup lang="ts">
import type { ApiError } from '~~/shared/utils/errors'

defineProps<{ loading: boolean, error: ApiError | null, empty: boolean, emptyText?: string }>()
defineEmits<{ retry: [] }>()
</script>

<template>
  <ErrorAlert
    v-if="error"
    :error="error"
    @retry="$emit('retry')"
  />
  <p
    v-else-if="loading"
    role="status"
    class="py-8 text-center text-neutral-600"
  >
    載入中…
  </p>
  <p
    v-else-if="empty"
    class="rounded-lg border border-dashed border-neutral-300 bg-white py-8 text-center text-neutral-600"
  >
    {{ emptyText ?? '目前沒有資料。' }}
  </p>
  <slot v-else />
</template>
