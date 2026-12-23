import type { AccessGrant } from '~/utils/models'

/** 金鑰表單用的生效中授權；呼叫端再依 Consumer 與 scope 篩選。 */
export function useKeyGrants() {
  const { path } = useTenant()
  const api = useApi()

  return useResource(() => fetchAll<AccessGrant>(api, path('/access-grants'), { status: 'Active' }))
}

export const grantItem = (grant: AccessGrant) => ({
  label: `${grant.providerTeamName}：${grant.scopes.join('、')}`,
  value: grant.grantId,
})
