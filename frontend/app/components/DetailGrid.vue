<script setup lang="ts">
defineProps<{ rows: [label: string, value: string | number][] }>()
</script>

<template>
  <dl class="grid gap-3 rounded-lg border border-neutral-200 bg-white p-4 sm:grid-cols-2">
    <div
      v-for="[label, value] in rows"
      :key="label"
      class="min-w-0"
    >
      <dt class="text-sm text-neutral-600">
        {{ label }}
      </dt>
      <dd class="break-all">
        {{ value }}
      </dd>
    </div>
  </dl>
</template>
