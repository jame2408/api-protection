<script setup lang="ts">
import type { SignedOutUser } from '~/utils/models'

/** subject 為 null 時由操作者自己輸入識別碼。 */
const props = defineProps<{ subject: string | null }>()
const emit = defineEmits<{ close: [], done: [result: SignedOutUser] }>()

const api = useApi()
const form = useSubmit()
const typed = ref('')
const reason = ref('')

async function run() {
  const subject = props.subject ?? typed.value.trim()
  let result: SignedOutUser | undefined
  const done = await form.submit(checkSubject(subject) ?? checkReason(reason.value), async () => {
    result = await api<SignedOutUser>('/admin/users/sign-out', {
      method: 'POST', body: { subject, reason: reason.value.trim() },
    })
  })
  if (done && result) emit('done', result)
}
</script>

<template>
  <FormModal
    :open="true"
    title="強制登出使用者"
    description="這個人在此刻之前取得的登入權杖全部立即失效。"
    confirm-label="確認強制登出"
    danger
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @update:open="emit('close')"
    @submit="run"
    @refresh="emit('close')"
  >
    <ul class="list-disc pl-5 text-sm text-neutral-600">
      <li>強制登出後 60 秒內重新登入仍會被拒絕，請稍候再登入。</li>
      <li>對系統帳號無效。</li>
      <li>這不會停用帳號，對方仍能重新登入；帳號有疑慮時，也要到身分提供者停用帳號。</li>
    </ul>
    <p
      v-if="subject !== null"
      class="break-all text-sm"
    >
      使用者：{{ subject }}
    </p>
    <UFormField
      v-else
      label="使用者識別碼"
      required
      help="權杖的 sub，也就是安全事件與稽核紀錄顯示的使用者。"
    >
      <UInput
        v-model="typed"
        class="w-full"
        :maxlength="200"
      />
    </UFormField>
    <UFormField
      label="原因"
      required
      help="會寫入稽核紀錄，最多 1000 字元。"
    >
      <UTextarea
        v-model="reason"
        class="w-full"
        :maxlength="1000"
      />
    </UFormField>
  </FormModal>
</template>
