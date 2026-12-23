<script setup lang="ts">
import type { Paged, Tenant } from '~/utils/models'
import { checkName, checkReason } from '~~/shared/utils/validation'

definePageMeta({ permission: 'manageTenants' })

const api = useApi()
const form = useSubmit()
const filter = reactive({ name: '', status: ALL })

const tenants = usePaged(cursor => api<Paged<Tenant>>('/admin/tenants', {
  query: {
    name: filter.name || undefined,
    status: filter.status === ALL ? undefined : filter.status,
    cursor,
  },
}))
onMounted(tenants.reload)

const creating = ref(false)
const newName = ref('')
const suspending = ref<Tenant | null>(null)
const reactivating = ref<Tenant | null>(null)
const reason = ref('')

function openCreate() {
  form.reset()
  newName.value = ''
  creating.value = true
}

function openSuspend(tenant: Tenant) {
  form.reset()
  reason.value = ''
  suspending.value = tenant
}

function openReactivate(tenant: Tenant) {
  form.reset()
  reactivating.value = tenant
}

async function create() {
  if (await form.submit(checkName(newName.value), async () => {
    await api('/admin/tenants', { method: 'POST', body: { name: newName.value.trim() } })
  })) {
    creating.value = false
    await tenants.search()
  }
}

async function suspend() {
  if (await form.submit(checkReason(reason.value), async () => {
    await api(`/admin/tenants/${encodeURIComponent(suspending.value!.tenantId)}/suspend`, {
      method: 'POST', body: { reason: reason.value.trim() },
    })
  })) {
    suspending.value = null
    await tenants.reload()
  }
}

async function reactivate() {
  if (await form.submit(null, async () => {
    await api(`/admin/tenants/${encodeURIComponent(reactivating.value!.tenantId)}/reactivate`, { method: 'POST' })
  })) {
    reactivating.value = null
    await tenants.reload()
  }
}
</script>

<template>
  <div class="space-y-4">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <h1 class="text-xl font-semibold">
        租戶
      </h1>
      <UButton
        color="neutral"
        icon="i-lucide-plus"
        @click="openCreate"
      >
        建立租戶
      </UButton>
    </div>

    <form
      class="flex flex-wrap items-end gap-2"
      @submit.prevent="tenants.search()"
    >
      <UFormField label="名稱">
        <UInput v-model="filter.name" />
      </UFormField>
      <UFormField label="狀態">
        <USelect
          v-model="filter.status"
          :items="[{ label: '全部', value: ALL }, ...options(TENANT_STATUS)]"
          class="w-32"
        />
      </UFormField>
      <UButton
        type="submit"
        color="neutral"
        variant="outline"
      >
        查詢
      </UButton>
    </form>

    <ListState
      :loading="tenants.loading.value"
      :error="tenants.error.value"
      :empty="tenants.items.value.length === 0"
      empty-text="沒有符合條件的租戶。"
      @retry="tenants.reload()"
    >
      <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
        <li
          v-for="tenant in tenants.items.value"
          :key="tenant.tenantId"
          class="flex flex-wrap items-center justify-between gap-2 p-3"
        >
          <div class="min-w-0">
            <p class="flex flex-wrap items-center gap-2 font-medium">
              <span class="break-all">{{ tenant.name }}</span>
              <StatusBadge
                :label="TENANT_STATUS[tenant.status]"
                :fallback="tenant.status"
              />
            </p>
            <p class="break-all text-sm text-neutral-600">
              {{ tenant.tenantId }}，建立於 {{ formatTime(tenant.createdAt) }}
            </p>
          </div>
          <UButton
            v-if="tenant.status === 'Active'"
            color="error"
            variant="outline"
            size="sm"
            @click="openSuspend(tenant)"
          >
            暫停
          </UButton>
          <UButton
            v-else
            color="neutral"
            variant="outline"
            size="sm"
            @click="openReactivate(tenant)"
          >
            重新啟用
          </UButton>
        </li>
      </ul>
    </ListState>
    <PagerBar
      :page="tenants.page.value"
      :total="tenants.total.value"
      :has-more="tenants.hasMore.value"
      :loading="tenants.loading.value"
      @previous="tenants.previous()"
      @next="tenants.next()"
    />

    <FormModal
      v-model:open="creating"
      title="建立租戶"
      confirm-label="建立"
      :pending="form.pending.value"
      :invalid="form.invalid.value"
      :error="form.error.value"
      @submit="create"
      @refresh="tenants.reload()"
    >
      <UFormField
        label="名稱"
        required
      >
        <UInput
          v-model="newName"
          class="w-full"
          :maxlength="200"
        />
      </UFormField>
    </FormModal>

    <FormModal
      v-if="suspending"
      :open="true"
      :title="`暫停租戶「${suspending.name}」`"
      confirm-label="確認暫停"
      danger
      :pending="form.pending.value"
      :invalid="form.invalid.value"
      :error="form.error.value"
      @update:open="suspending = null"
      @submit="suspend"
      @refresh="tenants.reload()"
    >
      <UFormField
        label="原因"
        required
      >
        <UTextarea
          v-model="reason"
          class="w-full"
          :maxlength="1000"
        />
      </UFormField>
    </FormModal>

    <FormModal
      v-if="reactivating"
      :open="true"
      :title="`重新啟用租戶「${reactivating.name}」`"
      confirm-label="確認啟用"
      :pending="form.pending.value"
      :invalid="form.invalid.value"
      :error="form.error.value"
      @update:open="reactivating = null"
      @submit="reactivate"
      @refresh="tenants.reload()"
    >
      <p class="text-sm">
        重新啟用後，租戶可以再次建立 Consumer 與金鑰。
      </p>
    </FormModal>
  </div>
</template>
