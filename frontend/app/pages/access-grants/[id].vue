<script setup lang="ts">
definePageMeta({ permission: 'viewTeams' })
</script>

<template>
  <TenantGate>
    <GrantDetail :grant-id="String($route.params.id)" />
  </TenantGate>
</template>
