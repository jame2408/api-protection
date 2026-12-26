<script setup lang="ts">
import { errorMessage, parseRetryAfter, toApiError } from '~~/shared/utils/errors'

definePageMeta({ layout: 'plain' })

const route = useRoute()
const { login, loginMode } = useAuth()

// 固定的訊息：網址上的值只用來挑選，不顯示。
const OIDC_ERRORS: Record<string, string> = {
  failed: '登入未完成，請再試一次。',
  expired: '登入流程逾時或已使用過，請重新開始。',
  role: '這個帳號沒有可使用管理介面的角色。',
  size: '登入資訊太大，無法建立工作階段。請管理員減少 token 內的宣告（例如群組清單）後再登入。',
  unavailable: '身分提供者或 API 暫時無法使用，請稍後再試。',
  auth_time: '身分提供者沒有回報你的登入時間（auth_time），無法登入。請管理員調整身分提供者的設定。',
  revoked: '這個帳號剛被強制登出。請等一分鐘再登入；仍無法登入時請聯絡管理員。',
  stale: '身分提供者沒有要求你重新驗證身分。請先登出身分提供者，再登入一次。',
  idp_session: '已登出管理介面，但無法登出身分提供者，別人可能不必輸入密碼就能再登入。使用共用電腦時，請到身分提供者登出，或關閉整個瀏覽器。',
}
const oidcError = computed(() => route.query.error === 'busy'
  ? errorMessage('RATE_LIMITED', 429, parseRetryAfter(route.query.retryAfter))
  : OIDC_ERRORS[String(route.query.error ?? '')])
const oidcLogin = computed(() => {
  const returnTo = typeof route.query.returnTo === 'string' ? route.query.returnTo : '/'
  return `/api/auth/oidc/login?${new URLSearchParams({ returnTo })}`
})
const form = useSubmit()
const token = ref('')
const unconfirmedLogout = ref(false)
onMounted(() => {
  unconfirmedLogout.value = takeUnconfirmedLogout()
})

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
    <UAlert
      v-if="unconfirmedLogout"
      role="alert"
      color="warning"
      variant="subtle"
      title="這個瀏覽器已登出，但伺服器沒有確認。"
      description="若懷疑登入狀態被人複製，請通知資安人員。"
    />
    <template v-if="loginMode === 'oidc'">
      <UAlert
        v-if="oidcError"
        color="error"
        variant="subtle"
        :title="oidcError"
      />
      <UAlert
        v-else-if="route.query.expired"
        color="warning"
        variant="subtle"
        title="登入已失效，請重新登入。"
      />
      <UButton
        :to="oidcLogin"
        external
        color="neutral"
        block
      >
        以公司帳號登入
      </UButton>
      <UButton
        v-if="['role', 'size', 'auth_time', 'stale'].includes(String(route.query.error))"
        to="/api/auth/oidc/logout"
        external
        color="neutral"
        variant="outline"
        block
      >
        登出身分提供者，改用其他帳號
      </UButton>
    </template>
    <p
      v-if="loginMode === 'token'"
      class="text-sm text-neutral-600"
    >
      貼上身分提供者（IdP）簽發給你的 JWT。它只會加密保存在瀏覽器無法讀取的 cookie，到期即失效。
    </p>
    <UAlert
      v-if="loginMode === 'token' && route.query.expired && !form.error.value"
      color="warning"
      variant="subtle"
      title="登入已失效，請重新登入。"
    />
    <form
      v-if="loginMode === 'token'"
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
