<script setup lang="ts">
definePageMeta({ permission: 'viewTeams' })
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      存取授權
    </h1>
    <TenantGate>
      <GrantList />
    </TenantGate>
  </div>
</template>
