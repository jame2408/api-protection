<script setup lang="ts">
import type { IssuedKey } from '~/utils/models'

// 建立與輪替的結果：Bearer 顯示一次性明文，簽章金鑰顯示簽章要用的識別資料。
defineProps<{ issued: IssuedKey | null }>()
const emit = defineEmits<{ close: [] }>()
</script>

<template>
  <SecretModal
    :raw-key="issued?.rawKey ?? null"
    @close="emit('close')"
  />
  <SignatureKeyModal
    :issued="issued && !issued.rawKey ? issued : null"
    @close="emit('close')"
  />
</template>
