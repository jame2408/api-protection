<script setup lang="ts">
import type { PepperUsage, Tenant } from '~/utils/models'

const api = useApi()
const usage = useResource(() => api<PepperUsage>('/admin/pepper-usage'))
// 名稱只是輔助，讀不到就顯示識別碼。
const tenants = useResource(() => fetchAll<Tenant>(api, '/admin/tenants'))
const tenantName = (id: string) => tenants.data.value?.find(t => t.tenantId === id)?.name ?? id

onMounted(() => {
  usage.reload()
  tenants.reload()
})
</script>

<template>
  <section
    aria-label="Pepper 更換進度"
    class="space-y-4"
  >
    <h2 class="text-lg font-semibold">
      Pepper 更換進度
    </h2>
    <ListState
      :loading="usage.loading.value"
      :error="usage.error.value"
      :empty="!usage.data.value"
      @retry="usage.reload()"
    >
      <div
        v-if="usage.data.value"
        class="space-y-2 rounded-lg border border-neutral-200 bg-white p-4 text-sm"
      >
        <template v-if="usage.data.value.keysNotOnCurrentPepper === 0">
          <p v-if="usage.data.value.previousPepperConfigured">
            沒有金鑰停在舊的 pepper，可以移除 PreviousPepper 並重啟。
          </p>
          <p v-else>
            目前沒有在更換。
          </p>
        </template>
        <template v-else>
          <template v-if="usage.data.value.previousPepperConfigured">
            <p class="font-medium">
              更換中，還有 {{ usage.data.value.keysNotOnCurrentPepper }} 把金鑰停在舊的 pepper。
            </p>
            <p>請各租戶重建或輪替金鑰；歸零後移除 PreviousPepper 並重啟。</p>
          </template>
          <UAlert
            v-else
            color="error"
            variant="subtle"
            icon="i-lucide-triangle-alert"
            :title="`這 ${usage.data.value.keysNotOnCurrentPepper} 把金鑰現在驗證不過`"
            description="它們停在舊的 pepper 而系統沒有設定 PreviousPepper，或是加長格式之前建立的金鑰，需要重新建立。前者也可以把舊值設回 PreviousPepper 並重啟。"
          />
          <ul class="list-disc pl-5">
            <li
              v-for="tenant in usage.data.value.tenants"
              :key="tenant.tenantId"
              class="break-all"
            >
              {{ tenantName(tenant.tenantId) }}：{{ tenant.keys }} 把
            </li>
          </ul>
        </template>
      </div>
    </ListState>
  </section>
</template>
