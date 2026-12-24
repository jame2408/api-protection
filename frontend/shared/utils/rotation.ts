import type { KeyStatus } from './roles'

export interface RotationKey {
  keyId: string
  lifecycleStatus: KeyStatus
  suspendedBySecurity: boolean
  successorKeyId: string | null
  predecessorKeyId: string | null
}

export interface RotationPartner<T> {
  /** 另一把相對於目前這把是新的還是舊的。 */
  side: 'new' | 'old'
  key: T
}

/**
 * 同一次輪替中仍可暫停的另一把，規則同 api-spec.md §3.2.5 includeRotationPair。
 * 讀取失敗一律往外拋：不能當成沒有另一把。
 */
export async function findRotationPartner<T extends RotationKey>(
  key: T,
  read: (keyId: string) => Promise<T>,
  canSuspend: (other: T) => boolean,
): Promise<RotationPartner<T> | null> {
  if (key.successorKeyId) {
    const successor = await read(key.successorKeyId)
    return canSuspend(successor) ? { side: 'new', key: successor } : null
  }
  if (!key.predecessorKeyId) return null

  // predecessorKeyId 在輪替結束後可能還在。
  const predecessor = await read(key.predecessorKeyId)
  return predecessor.successorKeyId === key.keyId && canSuspend(predecessor) ? { side: 'old', key: predecessor } : null
}
