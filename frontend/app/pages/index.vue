<script setup lang="ts">
const { user, allows } = useAuth()
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      總覽
    </h1>
    <TenantGate v-if="allows('searchTenantKeys')">
      <OverviewTenant />
    </TenantGate>
    <OverviewConsumer v-else-if="user" />
  </div>
</template>
