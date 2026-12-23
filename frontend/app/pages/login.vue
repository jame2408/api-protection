<script setup lang="ts">
import { toApiError } from '~~/shared/utils/errors'

definePageMeta({ layout: 'plain' })

const route = useRoute()
const { login } = useAuth()
const form = useSubmit()
const token = ref('')

async function run() {
  const done = await form.submit(token.value.trim() ? null : '請貼上 JWT。', async () => {
    try {
      await login(token.value.trim())
    }
    catch (error) {
      throw toApiError(error)
    }
  })
  if (!done) return

  token.value = ''
  await navigateTo('/')
}
</script>

<template>
  <div class="space-y-4 rounded-lg border border-neutral-200 bg-white p-6">
    <h1 class="text-xl font-semibold">
      登入 API 金鑰管理
    </h1>
    <p class="text-sm text-neutral-600">
      貼上身分提供者（IdP）簽發給你的 JWT。它只會加密保存在瀏覽器無法讀取的 cookie，到期即失效。
    </p>
    <UAlert
      v-if="route.query.expired && !form.error.value"
      color="warning"
      variant="subtle"
      title="登入已失效，請重新登入。"
    />
    <form
      class="space-y-4"
      novalidate
      @submit.prevent="run"
    >
      <UFormField
        label="JWT"
        required
      >
        <UTextarea
          v-model="token"
          class="w-full font-mono"
          :rows="6"
          autocomplete="off"
          spellcheck="false"
        />
      </UFormField>
      <ErrorAlert
        :error="form.error.value"
        :message="form.invalid.value"
        conflict-only
        @retry="run"
      />
      <UButton
        type="submit"
        color="neutral"
        block
        :loading="form.pending.value"
      >
        登入
      </UButton>
    </form>
  </div>
</template>
