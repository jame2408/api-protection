<script setup lang="ts">
definePageMeta({ permission: 'viewTeams' })
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      團隊
    </h1>
    <TenantGate>
      <TeamList />
    </TenantGate>
  </div>
</template>
