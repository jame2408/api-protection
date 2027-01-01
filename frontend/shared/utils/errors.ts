// errorCode 對照中文訊息（api-spec.md §2.2、§2.7 與 docs/api/）。
const MESSAGES: Record<string, string> = {
  'VALIDATION_ERROR': '輸入內容不符合規定。',
  'VALIDATION_ERROR:action_invalid': '動作只能是鎖定或通知。',
  'VALIDATION_ERROR:cidr_invalid': 'IP 白名單含有不合法的 CIDR。',
  'VALIDATION_ERROR:condition_invalid': '偵測條件不合法。',
  'VALIDATION_ERROR:cooldown_not_positive': '冷卻時間必須大於 0。',
  'VALIDATION_ERROR:cursor_invalid': '分頁游標已失效，請重新查詢。',
  'VALIDATION_ERROR:description_required': '請填寫說明。',
  'VALIDATION_ERROR:description_too_long': '說明最多 1000 字元。',
  'VALIDATION_ERROR:environment_invalid': '環境只能是 Sandbox 或 Production。',
  'VALIDATION_ERROR:expires_at_past': '到期時間必須晚於現在。',
  'VALIDATION_ERROR:format_unsupported': '匯出格式只支援 JSON 或 CSV。',
  'VALIDATION_ERROR:grace_period_invalid': '寬限期格式不正確，或超過平台設定的上限。',
  'VALIDATION_ERROR:ip_allowlist_required': '請提供 IP 白名單。',
  'VALIDATION_ERROR:ip_allowlist_too_many': 'IP 白名單最多 500 筆。',
  'VALIDATION_ERROR:is_active_required': '請指定啟用或停用。',
  'VALIDATION_ERROR:name_empty': '名稱不可空白。',
  'VALIDATION_ERROR:name_invalid': '名稱不可空白，且最多 200 字元。',
  'VALIDATION_ERROR:name_too_long': '名稱太長。',
  'VALIDATION_ERROR:no_update_fields': '沒有可更新的欄位。',
  'VALIDATION_ERROR:nul_character': '輸入含有不允許的控制字元。',
  'VALIDATION_ERROR:page_size_too_large': '每頁筆數最多 100。',
  'VALIDATION_ERROR:page_size_too_small': '每頁筆數至少 1。',
  'VALIDATION_ERROR:quota_limit_not_positive': '配額必須大於 0。',
  'VALIDATION_ERROR:quota_period_invalid': '配額週期不在允許的選項內。',
  'VALIDATION_ERROR:public_key_invalid': '公鑰必須是 P-384 的 SPKI PEM，最長 1,024 字元。',
  'VALIDATION_ERROR:rate_limit_not_positive': '速率上限必須大於 0。',
  'VALIDATION_ERROR:reason_empty': '請填寫原因。',
  'VALIDATION_ERROR:reason_too_long': '原因最多 1000 字元。',
  'VALIDATION_ERROR:required_field_missing': '缺少必填欄位。',
  'VALIDATION_ERROR:settings_invalid': '設定缺少欄位或超出允許範圍。',
  'VALIDATION_ERROR:resolution_required': '請填寫解決說明。',
  'VALIDATION_ERROR:resolution_too_long': '解決說明最多 1000 字元。',
  'VALIDATION_ERROR:scopes_empty': '至少選擇一個 scope。',
  'VALIDATION_ERROR:scopes_too_many': 'scope 最多 100 個。',
  'VALIDATION_ERROR:time_range_invalid': '起始時間不可晚於結束時間。',
  'VALIDATION_ERROR:time_range_required': '請指定起訖時間。',
  'VALIDATION_ERROR:unknown_action': '未知的操作類型。',
  'UNAUTHORIZED': '登入已失效，請重新登入。',
  'TOKEN_REVOKED': '這個權杖已經登出，請取得新的權杖。',
  'FORBIDDEN': '沒有權限執行這個操作：角色不符，或你不在團隊的管理者名單。',
  'AGENT_NOT_ALLOWED': 'AI 代理人不能執行這個操作，請自己操作。',
  'AGENT_SANDBOX_ONLY': 'AI 代理人只能變更 Sandbox 金鑰。',
  'AGENT_SIGNATURE_KEY_ONLY': 'AI 代理人不能建立或輪替 Bearer 金鑰。',
  'NOT_FOUND': '找不到這筆資料。',
  'CONFLICT': '資料已被其他人變更，請重新整理後再試一次。',
  'PAYLOAD_TOO_LARGE': '送出的內容太大。',
  'RATE_LIMITED': '請求太頻繁，請稍後再試。',
  'INTERNAL_ERROR': '伺服器發生內部錯誤。',
  'TENANT_NAME_DUPLICATE': '已經有同名的租戶。',
  'CONSUMER_NAME_DUPLICATE': '這個租戶已經有同名的 Consumer。',
  'KEY_NAME_DUPLICATE': '同一個 Consumer 與環境下已經有同名的金鑰。',
  'RULE_NAME_DUPLICATE': '已經有同名的偵測規則。',
  'TENANT_NOT_FOUND': '找不到這個租戶。',
  'CONSUMER_NOT_FOUND': '找不到這個 Consumer。',
  'TENANT_SUSPENDED': '租戶已暫停，無法執行這個操作。',
  'INVALID_STATE_TRANSITION': '目前的狀態不允許這個操作，請重新整理後確認。',
  'KEY_LIMIT_EXCEEDED': '啟用中的金鑰數量已達上限。',
  'RESUME_REQUIRES_SECURITY_ADMIN': '這把金鑰由安全管理員暫停，需由安全管理員恢復。',
  'PUBLIC_KEY_ALREADY_REGISTERED': '這把公鑰已經登記過。請產生新的金鑰對；輪替也必須使用新的公鑰。',
  'SIGNATURE_REQUIRED_BY_SCOPE': '選取的 scope 需要簽章，Bearer 金鑰不能使用。請改建立簽章金鑰。',
  'SCOPE_NOT_FOUND': '選取的 scope 不存在於登錄表。',
  'EXPIRES_AT_EXCEEDS_MAX': '到期時間超過允許的最長有效期。',
  'ROTATION_IN_PROGRESS': '同一個 Consumer 與環境下已有金鑰正在輪替。',
  'KEY_ALREADY_EXPIRED': '金鑰已到期，無法輪替。',
  'KEY_IN_TERMINAL_STATE': '金鑰已過期或撤銷，無法變更。',
  'HUMAN_ACTOR_REQUIRED': '這個操作僅限人員執行。',
  'WILDCARD_CIDR_FORBIDDEN': '不可使用 0.0.0.0/0 或 ::/0。',
  'BURST_LIMIT_INVALID': '突發容忍量不可小於速率上限。',
  'EXPORT_LIMIT_EXCEEDED': '同時進行中的匯出最多 3 個，請等現有匯出完成。',
  'TEAM_NAME_DUPLICATE': '這個租戶已經有同名的團隊。',
  'TEAM_CONSUMER_ALREADY_LINKED': '這個 Consumer 已經屬於某個團隊。',
  'SCOPE_NAME_DUPLICATE': '這個 scope 名稱已經被使用。',
  'SCOPE_ALREADY_OWNED': '這個 scope 已經有擁有團隊。',
  'SCOPE_IN_USE': '有金鑰正在使用這個 scope。',
  'SCOPE_PENDING_LIMIT_EXCEEDED': '待核可的 scope 已達上限，請等平台管理員處理後再註冊。',
  'SCOPE_IN_ACTIVE_GRANT': '生效中的授權包含這個 scope。請使用方先修改或收回授權（「存取授權」頁），再轉移或收回擁有權。',
  'SCOPE_NOT_OWNED_BY_PROVIDER': '申請的 scope 不屬於提供方團隊。',
  'ACCESS_GRANT_ALREADY_EXISTS': '這兩個團隊之間已經有待審或生效中的授權。',
  'GRANT_NOT_FOUND': '找不到這筆授權，或它不屬於這個 Consumer。',
  'GRANT_NOT_ACTIVE': '授權尚未生效或已被收回。',
  'SCOPE_NOT_GRANTED': '選取的 scope 需要另一個團隊的授權，或超出授權範圍。',
  'VALIDATION_ERROR:scopes_unchanged': '新的 scope 與目前的授權相同。',
  'VALIDATION_ERROR:justification_empty': '請填寫申請理由。',
  'VALIDATION_ERROR:justification_too_long': '申請理由最多 1000 字元。',
  'VALIDATION_ERROR:self_request': '不能向自己的團隊申請。',
  'VALIDATION_ERROR:admins_empty': '至少要有一位管理者。',
  'VALIDATION_ERROR:admins_too_many': '管理者最多 50 人。',
  'VALIDATION_ERROR:admin_invalid': '管理者識別碼不可空白，且最多 200 字元。',
  'VALIDATION_ERROR:scope_name_invalid': 'scope 名稱必須是 resource:action，只能用小寫英數、-、_、.，最多 200 字元。',
  'UPSTREAM_UNAVAILABLE': '暫時連不上 API 服務，請稍後再試。',
  'INVALID_TOKEN': '這個 token 無法使用：格式不正確、已到期，或 API 不接受。',
  'UNSUPPORTED_ROLE': '這個角色不能使用管理介面。',
  'SESSION_TOO_LARGE': '登入資訊太大，無法建立工作階段。',
  'AUDIT_RETENTION_SHORTENED': '縮短稽核紀錄保留天數需要再次確認。',
  'ORIGIN_REJECTED': '請求來源不符，已拒絕。請重新整理頁面。',
}

export interface ApiError {
  status: number
  errorCode: string
  traceId: string | null
  /** 只有 SCOPE_IN_USE 帶：受影響的數量。 */
  affected?: { keys: number, tenants: number }
  /** 只有 AUDIT_RETENTION_SHORTENED 帶：會刪除的稽核筆數；capped 代表超過這個數。 */
  auditDeletion?: { entries: number, capped: boolean }
  /** 只有 429 帶：幾秒後可以再試。 */
  retryAfter?: number
}

/** 只收正整數秒；其他寫法（含日期）一律當作沒給。 */
export function parseRetryAfter(value: unknown): number | undefined {
  return typeof value === 'string' && /^\d{1,6}$/.test(value) && Number(value) > 0 ? Number(value) : undefined
}

export function errorMessage(errorCode: string, status = 0, retryAfter?: number): string {
  if (errorCode === 'RATE_LIMITED' && retryAfter) return `請求太頻繁，請在 ${retryAfter} 秒後再試。`
  const known = MESSAGES[errorCode]
  if (known) return known
  if (errorCode.startsWith('VALIDATION_ERROR')) return MESSAGES.VALIDATION_ERROR!
  if (status === 409) return MESSAGES.CONFLICT!
  return `操作失敗（${errorCode}）。`
}

const FALLBACK_CODES: Record<number, string> = {
  400: 'VALIDATION_ERROR',
  401: 'UNAUTHORIZED',
  403: 'FORBIDDEN',
  404: 'NOT_FOUND',
  409: 'CONFLICT',
  413: 'PAYLOAD_TOO_LARGE',
  429: 'RATE_LIMITED',
  502: 'UPSTREAM_UNAVAILABLE',
}

/** 把 $fetch 丟出的錯誤收斂成固定外形。 */
export function toApiError(error: unknown): ApiError {
  const source = (error ?? {}) as { status?: number, statusCode?: number, data?: unknown, response?: Response }
  const status = source.status ?? source.statusCode ?? 0
  // API 的錯誤直接在本文；BFF 自己產生的錯誤包在 data 內。
  const body = (source.data ?? {}) as Record<string, unknown>
  const data = (typeof body.errorCode === 'string' ? body : (body.data ?? {})) as typeof body

  const { affectedKeys: keys, affectedTenants: tenants } = data
  const { affectedAuditEntries: entries, affectedAuditEntriesCapped: capped } = data
  const retryAfter = status === 429 ? parseRetryAfter(source.response?.headers.get('retry-after')) : undefined

  return {
    status,
    errorCode: typeof data.errorCode === 'string' ? data.errorCode : (FALLBACK_CODES[status] ?? 'INTERNAL_ERROR'),
    traceId: typeof data.traceId === 'string' ? data.traceId : null,
    ...(typeof keys === 'number' && typeof tenants === 'number' && { affected: { keys, tenants } }),
    ...(typeof entries === 'number' && { auditDeletion: { entries, capped: capped === true } }),
    ...(retryAfter && { retryAfter }),
  }
}
