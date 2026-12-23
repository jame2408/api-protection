<script setup lang="ts">
import { canGenerateSigningKey, generateSigningKey, looksLikePrivateKey } from '~~/shared/utils/signing-key'

defineProps<{ label: string }>()
/** 只放公鑰：產生模式在私鑰下載並確認已保存後才填入，貼上模式遇到私鑰一律清掉。 */
const publicKey = defineModel<string>({ required: true })

const supported = canGenerateSigningKey()
const method = ref<'generate' | 'paste'>(supported ? 'generate' : 'paste')
const methods = [
  { label: '在瀏覽器產生', value: 'generate' },
  { label: '貼上公鑰', value: 'paste' },
]

const MESSAGES = {
  idle: '',
  generating: '',
  generated: '已產生，請下載私鑰後再送出。',
  downloaded: '私鑰已下載。確認檔案存妥後勾選下方選項；送出前可重新下載。',
  failed: '這個瀏覽器無法產生金鑰，請改用貼上公鑰。',
}
const state = ref<keyof typeof MESSAGES>('idle')
// 私鑰只留在這個區域變數：不進響應式狀態、DOM、儲存或任何請求。
let pair: { publicKey: string, privateKey: string } | null = null
// 切換方式或關閉後，還在產生中的結果作廢。
let round = 0

// 立刻釋放 URL 會讓較慢的瀏覽器下載失敗。
const REVOKE_DELAY = 60_000
const urls = new Map<string, ReturnType<typeof setTimeout>>()
function revoke(url: string) {
  clearTimeout(urls.get(url))
  urls.delete(url)
  URL.revokeObjectURL(url)
}

const blocked = ref(false)
// 換 key 重建輸入框，確保畫面上的私鑰一定被清掉。
const boxKey = ref(0)

function reset() {
  round++
  pair = null
  state.value = 'idle'
  blocked.value = false
  publicKey.value = ''
}
watch(method, reset)
// 送出成功與關閉對話框都會卸載本元件。
onBeforeUnmount(() => {
  round++
  pair = null
  for (const url of [...urls.keys()]) revoke(url)
})

async function generate() {
  reset()
  const current = round
  state.value = 'generating'
  try {
    const generated = await generateSigningKey()
    if (current !== round) return
    pair = generated
    state.value = 'generated'
  }
  catch {
    if (current === round) state.value = 'failed'
  }
}

function download() {
  if (!pair) return
  const url = URL.createObjectURL(new Blob([pair.privateKey], { type: 'application/x-pem-file' }))
  Object.assign(document.createElement('a'), { href: url, download: 'api-signing-private-key.pem' }).click()
  urls.set(url, setTimeout(() => revoke(url), REVOKE_DELAY))
  state.value = 'downloaded'
}

/** 公鑰到這一步才交給表單：沒確認保存就送出，弄丟檔案的金鑰無法使用。 */
function confirmSaved(value: boolean) {
  publicKey.value = value && pair ? pair.publicKey : ''
}

function paste(value: string) {
  blocked.value = looksLikePrivateKey(value)
  publicKey.value = blocked.value ? '' : value
  if (blocked.value) boxKey.value++
}
</script>

<template>
  <fieldset class="space-y-3">
    <legend class="text-sm font-medium">
      {{ label }}
    </legend>
    <URadioGroup
      v-if="supported"
      v-model="method"
      :items="methods"
      orientation="horizontal"
      aria-label="公鑰來源"
    />
    <p
      v-else
      class="text-sm text-neutral-600"
    >
      瀏覽器只在 https 或 localhost 提供金鑰產生功能。請自行產生 P-256 金鑰對，只貼上公鑰。
    </p>

    <div
      v-if="method === 'generate'"
      class="space-y-2"
    >
      <p class="text-sm text-neutral-600">
        金鑰對在這個瀏覽器內產生，只有公鑰會送出。私鑰只在送出或關閉前可以下載，系統沒有副本。
      </p>
      <div class="flex flex-wrap gap-2">
        <UButton
          color="neutral"
          variant="outline"
          icon="i-lucide-key-round"
          :loading="state === 'generating'"
          @click="generate"
        >
          {{ state === 'idle' || state === 'generating' ? '產生金鑰對' : '重新產生' }}
        </UButton>
        <UButton
          v-if="state === 'generated' || state === 'downloaded'"
          color="neutral"
          :variant="state === 'downloaded' ? 'outline' : 'solid'"
          icon="i-lucide-download"
          @click="download"
        >
          {{ state === 'downloaded' ? '重新下載' : '下載私鑰' }}
        </UButton>
      </div>
      <p
        role="status"
        class="text-sm text-neutral-700"
      >
        {{ MESSAGES[state] }}
      </p>
      <UCheckbox
        v-if="state === 'downloaded'"
        :model-value="publicKey !== ''"
        label="我已妥善保存私鑰檔"
        @update:model-value="confirmSaved($event === true)"
      />
    </div>

    <div
      v-else
      class="space-y-2"
    >
      <UAlert
        v-if="blocked"
        role="alert"
        color="error"
        variant="subtle"
        icon="i-lucide-shield-alert"
        data-testid="private-key-blocked"
        title="貼上的是私鑰，已清除且沒有送出"
        description="只貼公鑰（-----BEGIN PUBLIC KEY-----）。若這把私鑰曾外流或貼到別處，請改用新的金鑰對。"
      />
      <UFormField
        label="公鑰 PEM"
        help="P-256 的 SPKI 公鑰。可用 openssl pkey -in private.pem -pubout 取得。"
      >
        <UTextarea
          :key="boxKey"
          :model-value="publicKey"
          class="w-full font-mono"
          :rows="5"
          :spellcheck="false"
          autocomplete="off"
          @update:model-value="paste(String($event))"
        />
      </UFormField>
    </div>
  </fieldset>
</template>
