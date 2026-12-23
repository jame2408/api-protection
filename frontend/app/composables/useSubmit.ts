import type { ApiError } from '~~/shared/utils/errors'

/** 表單送出的共用狀態：前置檢查訊息、API 錯誤、送出中（避免重複送出）。 */
export function useSubmit() {
  const pending = ref(false)
  const invalid = ref<string | null>(null)
  const error = shallowRef<ApiError | null>(null)

  function reset() {
    invalid.value = null
    error.value = null
  }

  async function submit(check: string | null, action: () => Promise<void>): Promise<boolean> {
    reset()
    if (check) {
      invalid.value = check
      return false
    }
    if (pending.value) return false

    pending.value = true
    try {
      await action()
      return true
    }
    catch (failure) {
      error.value = failure as ApiError
      return false
    }
    finally {
      pending.value = false
    }
  }

  return { pending, invalid, error, reset, submit }
}
