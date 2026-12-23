<template>
  <TenantGate>
    <KeyDetail :key-id="String($route.params.id)" />
  </TenantGate>
</template>

<script setup lang="ts">
definePageMeta({ permission: 'viewKey' })
</script>
