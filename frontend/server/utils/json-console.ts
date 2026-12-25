import { format } from 'node:util'

const LEVELS = { log: 'info', info: 'info', warn: 'warn', error: 'error', debug: 'debug' } as const

/**
 * 把 console 換成一行一筆 JSON。包 console 而不是另做 logger，框架自己印的錯誤也一併涵蓋；
 * 內容裡的換行會被跳脫，請求帶來的字串假造不了下一筆紀錄。
 */
export function jsonConsole(target: Record<keyof typeof LEVELS, (...args: unknown[]) => void>): void {
  for (const [method, level] of Object.entries(LEVELS) as [keyof typeof LEVELS, string][]) {
    const write = target[method].bind(target)
    target[method] = (...args) => write(JSON.stringify({ time: new Date().toISOString(), level, message: format(...args) }))
  }
}
