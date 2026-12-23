<script setup lang="ts">
import type { Label } from '~/utils/labels'

defineProps<{ label: Label | undefined, fallback: string }>()
</script>

<template>
  <UBadge
    :color="label?.color ?? 'neutral'"
    variant="outline"
    class="whitespace-nowrap"
  >
    {{ label?.text ?? fallback }}
  </UBadge>
</template>
