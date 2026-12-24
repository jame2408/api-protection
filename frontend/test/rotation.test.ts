import { describe, expect, it } from 'vitest'
import { findRotationPartner, type RotationKey } from '../shared/utils/rotation'

const key = (keyId: string, extra: Partial<RotationKey> = {}): RotationKey => ({
  keyId, lifecycleStatus: 'Active', suspendedBySecurity: false, successorKeyId: null, predecessorKeyId: null, ...extra,
})
const usable = (k: RotationKey) => k.lifecycleStatus === 'Active' || k.lifecycleStatus === 'Rotating'
const oldKey = key('old', { lifecycleStatus: 'Rotating', successorKeyId: 'new' })
const newKey = key('new', { predecessorKeyId: 'old' })

function find(target: RotationKey, ...others: RotationKey[]) {
  return findRotationPartner(target, async (id) => {
    const found = others.find(k => k.keyId === id)
    if (!found) throw new Error('讀取失敗')
    return found
  }, usable)
}

describe('輪替中的另一把', () => {
  it('舊的找到新的，新的找到舊的', async () => {
    expect(await find(oldKey, newKey)).toEqual({ side: 'new', key: newKey })
    expect(await find(newKey, oldKey)).toEqual({ side: 'old', key: oldKey })
  })

  it('沒有輪替時沒有另一把', async () => {
    expect(await find(key('plain'))).toBeNull()
  })

  it('輪替已結束或另一把不能暫停時沒有另一把', async () => {
    // 舊金鑰到期後，新金鑰仍留著 predecessorKeyId。
    expect(await find(newKey, { ...oldKey, lifecycleStatus: 'Expired' })).toBeNull()
    expect(await find(newKey, { ...oldKey, successorKeyId: 'someone-else' })).toBeNull()
    expect(await find(oldKey, { ...newKey, lifecycleStatus: 'Revoked' })).toBeNull()
  })

  it('讀不到另一把時失敗，不當成沒有', async () => {
    await expect(find(oldKey)).rejects.toThrow('讀取失敗')
    await expect(find(newKey)).rejects.toThrow('讀取失敗')
  })
})
