<script setup lang="ts">
defineProps<{ required: boolean }>()
</script>

<template>
  <UBadge
    :color="required ? 'info' : 'neutral'"
    variant="subtle"
  >
    {{ required ? '需要簽章' : '不需簽章' }}
  </UBadge>
</template>
