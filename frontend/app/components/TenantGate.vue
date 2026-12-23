<script setup lang="ts">
import type { Paged, Tenant } from '~/utils/models'

// 平台角色在此選租戶；租戶角色固定，不顯示選單。
const { allows } = useAuth()
const { tenantId, select } = useTenant()
const api = useApi()

const name = ref('')
const tenants = useResource(() =>
  api<Paged<Tenant>>('/admin/tenants', { query: { pageSize: 100, name: name.value || undefined } }))

onMounted(() => {
  if (allows('switchTenant')) tenants.reload()
})

const items = computed(() => (tenants.data.value?.data ?? []).map(t => ({
  value: t.tenantId,
  label: t.status === 'Suspended' ? `${t.name}（已暫停）` : t.name,
})))
</script>

<template>
  <div class="space-y-4">
    <div
      v-if="allows('switchTenant')"
      class="flex flex-wrap items-end gap-2 rounded-lg border border-neutral-200 bg-white p-3"
    >
      <UFormField
        label="租戶"
        class="w-full sm:w-72"
      >
        <USelect
          :model-value="tenantId ?? undefined"
          :items="items"
          placeholder="選擇租戶"
          class="w-full"
          @update:model-value="select($event as string)"
        />
      </UFormField>
      <form
        class="flex w-full gap-2 sm:w-auto"
        @submit.prevent="tenants.reload()"
      >
        <UInput
          v-model="name"
          aria-label="以名稱尋找租戶"
          placeholder="以名稱尋找租戶"
          class="grow"
        />
        <UButton
          type="submit"
          color="neutral"
          variant="outline"
          icon="i-lucide-search"
        >
          尋找
        </UButton>
      </form>
      <ErrorAlert
        :error="tenants.error.value"
        class="w-full"
        @retry="tenants.reload()"
      />
    </div>
    <!-- 換租戶時重建內容，避免殘留前一個租戶的資料。 -->
    <div
      v-if="tenantId"
      :key="tenantId"
      class="space-y-4"
    >
      <slot />
    </div>
    <p
      v-else
      class="rounded-lg border border-dashed border-neutral-300 bg-white py-8 text-center text-neutral-600"
    >
      請先選擇租戶。
    </p>
  </div>
</template>
