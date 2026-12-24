const STORAGE_KEY = 'apikm.tenantId'

/** 目前操作的租戶。租戶角色固定取自登入身分，平台角色自行選擇（只記住租戶 ID）。 */
export function useTenant() {
  const { user, allows } = useAuth()
  const chosen = useState<string | null>('tenant-id', () => null)

  const tenantId = computed(() => {
    if (!user.value) return null
    if (!allows('switchTenant')) return user.value.tenantId
    return chosen.value
  })

  function restore() {
    if (allows('switchTenant')) chosen.value ??= localStorage.getItem(STORAGE_KEY)
  }

  function select(id: string) {
    chosen.value = id
    localStorage.setItem(STORAGE_KEY, id)
  }

  const path = (suffix: string, id = tenantId.value ?? '') => `/tenants/${encodeURIComponent(id)}${suffix}`

  return { tenantId, restore, select, path }
}
