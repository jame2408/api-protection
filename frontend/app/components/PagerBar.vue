<script setup lang="ts">
defineProps<{ page: number, total: number | null, hasMore: boolean, loading: boolean }>()
defineEmits<{ previous: [], next: [] }>()
</script>

<template>
  <div class="flex flex-wrap items-center justify-between gap-2 text-sm text-neutral-600">
    <span>{{ total === null ? `第 ${page} 頁` : `共 ${total} 筆，第 ${page} 頁` }}</span>
    <div class="flex gap-2">
      <UButton
        color="neutral"
        variant="outline"
        size="sm"
        :disabled="page === 1 || loading"
        @click="$emit('previous')"
      >
        上一頁
      </UButton>
      <UButton
        color="neutral"
        variant="outline"
        size="sm"
        :disabled="!hasMore || loading"
        @click="$emit('next')"
      >
        下一頁
      </UButton>
    </div>
  </div>
</template>
