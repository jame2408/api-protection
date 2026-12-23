<script setup lang="ts">
// 完整金鑰只顯示這一次。明文由父層持有，關閉時父層必須清成 null。
const props = defineProps<{ rawKey: string | null }>()
const emit = defineEmits<{ close: [] }>()

const copied = ref<'ok' | 'failed' | null>(null)
watch(() => props.rawKey, () => (copied.value = null))

async function copy() {
  try {
    await navigator.clipboard.writeText(props.rawKey ?? '')
    copied.value = 'ok'
  }
  catch {
    copied.value = 'failed'
  }
}

const example = 'curl https://api.example.com/orders \\\n  -H "Authorization: Bearer $API_KEY"'
</script>

<template>
  <UModal
    :open="rawKey !== null"
    title="請立即保存金鑰"
    description="完整金鑰只會顯示這一次"
    :dismissible="false"
    :close="false"
  >
    <template #body>
      <div
        v-if="rawKey !== null"
        class="space-y-4"
        data-testid="secret-dialog"
      >
        <UAlert
          color="warning"
          variant="subtle"
          icon="i-lucide-triangle-alert"
          title="金鑰只會顯示這一次"
          description="關閉後無法再次查看，系統只保存雜湊值，管理員也找不回來。"
        />
        <code
          class="block select-all break-all rounded-md border border-neutral-300 bg-neutral-100 p-3 font-mono text-sm text-neutral-900"
          data-testid="raw-key"
        >{{ rawKey }}</code>
        <div class="flex flex-wrap items-center gap-2">
          <UButton
            color="neutral"
            variant="outline"
            icon="i-lucide-copy"
            @click="copy"
          >
            複製金鑰
          </UButton>
          <span
            role="status"
            class="text-sm text-neutral-600"
          >{{ copied === 'ok' ? '已複製。' : copied === 'failed' ? '無法自動複製，請手動選取。' : '' }}</span>
        </div>
        <div class="space-y-1 text-sm">
          <p>把金鑰放在 <code>Authorization</code> header，不要放在 URL 參數（會被 Proxy 紀錄檔記下）：</p>
          <pre class="overflow-x-auto rounded-md bg-neutral-900 p-3 text-xs text-neutral-50">{{ example }}</pre>
        </div>
        <ul class="list-disc pl-5 text-sm text-neutral-700">
          <li>不要把金鑰提交到 Git。</li>
          <li>建議以環境變數（例如 <code>API_KEY</code>）或機密管理服務保存。</li>
        </ul>
        <div class="flex justify-end">
          <UButton
            color="neutral"
            @click="emit('close')"
          >
            我已保存，關閉
          </UButton>
        </div>
      </div>
    </template>
  </UModal>
</template>
