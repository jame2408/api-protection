<script setup lang="ts">
import type { ApiError } from '~~/shared/utils/errors'

export interface Stat { label: string, value: number, to: string }
export interface Overview { statuses: Stat[], expiring: Stat[], attention: Stat[] }

defineProps<{ overview: Overview | null, loading: boolean, error: ApiError | null }>()
defineEmits<{ retry: [] }>()
</script>

<template>
  <ListState
    :loading="loading"
    :error="error"
    :empty="!overview"
    @retry="$emit('retry')"
  >
    <div
      v-if="overview"
      class="space-y-6"
    >
      <StatGrid
        title="各狀態金鑰數"
        :stats="overview.statuses"
      />
      <StatGrid
        title="即將到期（啟用中）"
        :stats="overview.expiring"
      />
      <StatGrid
        title="需要注意"
        :stats="overview.attention"
      />
    </div>
  </ListState>
</template>
