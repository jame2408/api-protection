<script setup lang="ts">
definePageMeta({ permission: 'viewTeams' })
</script>

<template>
  <TenantGate>
    <TeamDetail :team-id="String($route.params.id)" />
  </TenantGate>
</template>
