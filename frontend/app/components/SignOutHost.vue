<script setup lang="ts">
import type { SignedOutUser } from '~/utils/models'

/** 對話框與完成訊息；頁面用 ref 呼叫 open。 */
const target = ref<{ subject: string | null } | null>(null)
const result = ref<SignedOutUser | null>(null)

function open(subject: string | null) {
  result.value = null
  target.value = { subject }
}

function done(signedOut: SignedOutUser) {
  target.value = null
  result.value = signedOut
}

defineExpose({ open })
</script>

<template>
  <div>
    <UAlert
      v-if="result"
      role="status"
      color="success"
      variant="subtle"
      :title="`已強制登出 ${result.subject}`"
      :description="`${formatTime(result.revokedBefore)} 之前簽發的權杖已失效。`"
    />
    <SignOutUser
      v-if="target"
      :subject="target.subject"
      @close="target = null"
      @done="done"
    />
  </div>
</template>
