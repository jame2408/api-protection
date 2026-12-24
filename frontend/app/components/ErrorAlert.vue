<script setup lang="ts">
import { errorMessage, type ApiError } from '~~/shared/utils/errors'

// 表單只在 409 提供重新整理，其他錯誤要留住使用者已填的內容。
defineProps<{ error: ApiError | null, message?: string | null, conflictOnly?: boolean }>()
defineEmits<{ retry: [] }>()
</script>

<template>
  <UAlert
    v-if="error || message"
    role="alert"
    color="error"
    variant="subtle"
    icon="i-lucide-circle-alert"
    :title="message ?? errorMessage(error!.errorCode, error!.status, error!.retryAfter)"
  >
    <template
      v-if="error"
      #description
    >
      <span class="break-all">錯誤碼 {{ error.errorCode }}<template v-if="error.traceId">，traceId {{ error.traceId }}</template></span>
      <UButton
        v-if="conflictOnly ? error.status === 409 : error.status !== 403"
        class="ml-2"
        size="xs"
        color="neutral"
        variant="outline"
        @click="$emit('retry')"
      >
        重新整理
      </UButton>
    </template>
  </UAlert>
</template>
