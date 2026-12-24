<script setup lang="ts">
import { toApiError } from '~~/shared/utils/errors'
import type { AuditExport } from '~/utils/models'

const props = defineProps<{ tenant?: string }>()

const { path } = useTenant()
const api = useApi()
const { forget } = useAuth()
const form = useSubmit()

const range = reactive({ timeFrom: '', timeTo: '', format: 'CSV' })
const jobs = ref<AuditExport[]>([])
const lookupId = ref('')

const STATUS: Record<string, string> = { Processing: '處理中', Completed: '已完成', Failed: '失敗', Expired: '已過期' }

const href = (id: string) => `/api/bff${path(`/audit-logs/exports/${encodeURIComponent(id)}`, props.tenant)}`

async function request() {
  const timeFrom = toIso(range.timeFrom)
  const timeTo = toIso(range.timeTo)
  let check: string | null = null
  if (!timeFrom || !timeTo) check = '請指定起訖時間。'
  else if (timeFrom > timeTo) check = '起始時間不可晚於結束時間。'

  await form.submit(check, async () => {
    const job = await api<AuditExport>(path('/audit-logs/export', props.tenant), {
      method: 'POST', body: { timeFrom, timeTo, format: range.format },
    })
    jobs.value = [job, ...jobs.value]
  })
}

/** 完成的匯出直接回檔案，只看標頭判斷，內容留給下載連結。 */
async function check(id: string) {
  await form.submit(/^[\w-]+$/.test(id) ? null : '匯出編號格式不正確。', async () => {
    const response = await fetch(href(id))
    let job: AuditExport
    if (!response.ok) {
      const failure = toApiError({ status: response.status, data: await response.json().catch(() => null), response })
      if (failure.status === 401) {
        forget()
        await navigateTo('/login?expired=1')
      }
      throw failure
    }
    if (response.headers.get('content-disposition')) {
      await response.body?.cancel()
      job = { exportId: id, status: 'Completed' }
    }
    else {
      job = await response.json() as AuditExport
    }
    jobs.value = jobs.value.some(j => j.exportId === id)
      ? jobs.value.map(j => (j.exportId === id ? job : j))
      : [job, ...jobs.value]
  })
}
</script>

<template>
  <section class="space-y-3 rounded-lg border border-neutral-200 bg-white p-4">
    <h2 class="font-semibold">
      匯出
    </h2>
    <form
      class="grid grid-cols-1 items-end gap-2 sm:grid-cols-4"
      novalidate
      @submit.prevent="request"
    >
      <UFormField label="匯出起始時間">
        <UInput
          v-model="range.timeFrom"
          type="datetime-local"
          class="w-full"
        />
      </UFormField>
      <UFormField label="匯出結束時間">
        <UInput
          v-model="range.timeTo"
          type="datetime-local"
          class="w-full"
        />
      </UFormField>
      <UFormField label="格式">
        <USelect
          v-model="range.format"
          :items="['CSV', 'JSON']"
          class="w-full"
        />
      </UFormField>
      <UButton
        type="submit"
        color="neutral"
        class="justify-center"
        :loading="form.pending.value"
      >
        要求匯出
      </UButton>
    </form>
    <form
      class="flex flex-wrap items-end gap-2"
      @submit.prevent="check(lookupId.trim())"
    >
      <UFormField
        label="以匯出編號查詢"
        class="grow sm:grow-0"
      >
        <UInput
          v-model="lookupId"
          class="w-full sm:w-80"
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
    <ErrorAlert
      :error="form.error.value"
      :message="form.invalid.value"
      conflict-only
      @retry="form.reset()"
    />
    <ul
      v-if="jobs.length"
      class="divide-y divide-neutral-200"
    >
      <li
        v-for="job in jobs"
        :key="job.exportId"
        class="flex flex-wrap items-center justify-between gap-2 py-2"
      >
        <div class="min-w-0">
          <p class="break-all font-mono text-xs">
            {{ job.exportId }}
          </p>
          <p class="text-sm text-neutral-600">
            {{ STATUS[job.status] ?? job.status }}
            <template v-if="job.failureReason">
              ：{{ job.failureReason }}
            </template>
          </p>
        </div>
        <div class="flex gap-2">
          <UButton
            color="neutral"
            variant="outline"
            size="sm"
            @click="check(job.exportId)"
          >
            查狀態
          </UButton>
          <UButton
            v-if="job.status === 'Completed'"
            color="neutral"
            size="sm"
            :to="href(job.exportId)"
            external
            download
          >
            下載
          </UButton>
        </div>
      </li>
    </ul>
  </section>
</template>
