<script setup lang="ts">
definePageMeta({ permission: 'manageRules' })
</script>

<template>
  <div class="space-y-4">
    <h1 class="text-xl font-semibold">
      偵測規則
    </h1>
    <RuleList />
  </div>
</template>
