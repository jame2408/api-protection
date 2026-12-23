<script setup lang="ts">
defineProps<{ options: string[], signed?: string[] }>()
const selected = defineModel<string[]>({ required: true })

function toggle(scope: string, on: boolean) {
  selected.value = on ? [...selected.value, scope] : selected.value.filter(s => s !== scope)
}
</script>

<template>
  <div class="space-y-1">
    <UCheckbox
      v-for="scope in options"
      :key="scope"
      :label="scope"
      :description="signed?.includes(scope) ? '需要簽章' : undefined"
      :model-value="selected.includes(scope)"
      :ui="{ label: 'break-all' }"
      @update:model-value="toggle(scope, $event === true)"
    />
  </div>
</template>
