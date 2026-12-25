import { jsonConsole } from '../utils/json-console'

// 檔名排在 required-config 之前，啟動檢查的訊息才會是同一種格式。
export default defineNitroPlugin(() => {
  if (!import.meta.dev) jsonConsole(console)
})
