/**
 * 依慣例把 socket 對端接在 X-Forwarded-For 最後面。BFF 不採信既有值，由 API 依受信任代理判定。
 * 取不到對端位址時回 undefined（整個不帶）。
 */
export function forwardedFor(existing: string | undefined, peer: string | undefined): string | undefined {
  if (!peer) return undefined
  const address = peer.replace(/^::ffff:(?=\d+\.\d+\.\d+\.\d+$)/i, '')
  return existing ? `${existing}, ${address}` : address
}
