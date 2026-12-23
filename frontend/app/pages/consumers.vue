<script setup lang="ts">
definePageMeta({ permission: 'manageConsumers' })
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      Consumer
    </h1>
    <TenantGate>
      <ConsumerList />
    </TenantGate>
  </div>
</template>
