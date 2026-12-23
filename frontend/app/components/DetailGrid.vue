<script setup lang="ts">
defineProps<{ rows: [label: string, value: string | number, to?: string][] }>()
</script>

<template>
  <dl class="grid gap-3 rounded-lg border border-neutral-200 bg-white p-4 sm:grid-cols-2">
    <div
      v-for="[label, value, to] in rows"
      :key="label"
      class="min-w-0"
    >
      <dt class="text-sm text-neutral-600">
        {{ label }}
      </dt>
      <dd class="break-all">
        <NuxtLink
          v-if="to"
          :to="to"
          class="underline"
        >
          {{ value }}
        </NuxtLink>
        <template v-else>
          {{ value }}
        </template>
      </dd>
    </div>
  </dl>
</template>
