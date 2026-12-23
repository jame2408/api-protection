<script setup lang="ts">
import type { IssuedKey } from '~/utils/models'

// 簽章金鑰沒有要保存的祕密；這裡給使用方簽章時需要的識別資料。
defineProps<{ issued: IssuedKey | null }>()
const emit = defineEmits<{ close: [] }>()
</script>

<template>
  <UModal
    :open="issued !== null"
    title="簽章金鑰已建立"
    description="用金鑰 ID 與你保管的私鑰簽章"
    :dismissible="false"
    :close="false"
  >
    <template #body>
      <div
        v-if="issued"
        class="space-y-4"
        data-testid="signature-dialog"
      >
        <dl class="space-y-2 text-sm">
          <div>
            <dt class="text-neutral-600">
              金鑰 ID（keyid）
            </dt>
            <dd
              class="select-all break-all font-mono"
              data-testid="key-id"
            >
              {{ issued.keyId }}
            </dd>
          </div>
          <div>
            <dt class="text-neutral-600">
              演算法
            </dt>
            <dd>{{ issued.algorithm }}</dd>
          </div>
          <div>
            <dt class="text-neutral-600">
              公鑰指紋
            </dt>
            <dd
              class="break-all font-mono"
              data-testid="thumbprint"
            >
              {{ issued.publicKeyThumbprint }}
            </dd>
          </div>
        </dl>
        <SignatureNotes />
        <div class="flex justify-end">
          <UButton
            color="neutral"
            @click="emit('close')"
          >
            關閉
          </UButton>
        </div>
      </div>
    </template>
  </UModal>
</template>
