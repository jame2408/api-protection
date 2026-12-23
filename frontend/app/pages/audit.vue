<script setup lang="ts">
definePageMeta({ permission: 'viewAudit' })
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      稽核紀錄
    </h1>
    <TenantGate>
      <AuditLog />
    </TenantGate>
  </div>
</template>
