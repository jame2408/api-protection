<script setup lang="ts">
defineProps<{ title: string, stats: { label: string, value: number, to: string }[] }>()
</script>

<template>
  <section class="space-y-2">
    <h2 class="font-semibold">
      {{ title }}
    </h2>
    <ul class="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
      <li
        v-for="stat in stats"
        :key="stat.label"
      >
        <NuxtLink
          :to="stat.to"
          class="block h-full rounded-lg border border-neutral-200 bg-white p-3 hover:border-neutral-400"
        >
          <span class="block text-sm text-neutral-600">{{ stat.label }}</span>
          <span class="block text-2xl font-semibold tabular-nums">{{ stat.value }}</span>
        </NuxtLink>
      </li>
    </ul>
  </section>
</template>
