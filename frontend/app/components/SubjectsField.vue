<script setup lang="ts">
import { parseSubjects } from '~~/shared/utils/validation'

const text = defineModel<string>({ required: true })
const { user } = useAuth()

function addSelf() {
  text.value = parseSubjects(`${text.value}\n${user.value?.sub ?? ''}`).join('\n')
}
</script>

<template>
  <div class="space-y-2">
    <UFormField
      label="管理者識別碼"
      required
      help="一行一個。對方可在自己頁面上方複製識別碼給你。"
    >
      <UTextarea
        v-model="text"
        class="w-full font-mono"
        :rows="4"
      />
    </UFormField>
    <UButton
      color="neutral"
      variant="outline"
      size="sm"
      icon="i-lucide-user-plus"
      @click="addSelf"
    >
      加入我自己
    </UButton>
  </div>
</template>
