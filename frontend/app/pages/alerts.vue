<script setup lang="ts">
definePageMeta({ permission: 'viewAlerts' })
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      安全警報
    </h1>
    <TenantGate>
      <AlertList />
    </TenantGate>
  </div>
</template>
