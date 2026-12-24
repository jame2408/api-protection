<script setup lang="ts">
definePageMeta({ permission: 'viewAudit' })

// 平台設定、偵測規則等不屬於任何租戶的變更，API 記在保留的租戶代號下。
const PLATFORM = 'platform'

const { allows } = useAuth()
const range = ref('tenant')
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      稽核紀錄
    </h1>
    <UFormField
      v-if="allows('switchTenant')"
      label="紀錄範圍"
      class="w-full sm:w-72"
    >
      <USelect
        v-model="range"
        :items="[{ label: '租戶', value: 'tenant' }, { label: '平台（設定、偵測規則等）', value: PLATFORM }]"
        class="w-full"
      />
    </UFormField>
    <AuditLog
      v-if="range === PLATFORM"
      :tenant="PLATFORM"
    />
    <TenantGate v-else>
      <AuditLog />
    </TenantGate>
  </div>
</template>
