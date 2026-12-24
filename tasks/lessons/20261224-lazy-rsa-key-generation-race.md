---
date: 2026-12-24
type: correction
status: archived
---

# macOS 的 `RSA.Create` 第一次使用才產生金鑰，並行首次使用會得到兩把

**Context:** `ASystemToken_ReachesValidateKey` 偶發 401，單跑約 940 次都不重現，一度只能記為原因未明。讓失敗訊息帶出 `WWW-Authenticate` 後得到 `The signature is invalid`：測試用 IdP 公布公鑰與測試簽發權杖同時首次使用同一個 `RSA`，各觸發一次產生。只有這條測試先啟動 host 再簽權杖，所以每次都是它。

**Rule:** 要跨執行緒共用的金鑰物件，建立後先強制產生（例如 `ExportParameters`）再交出去。遇到不能重現的失敗，先讓失敗訊息帶出系統自己知道的原因，再以完整套件加負載重跑；單獨重跑那一條會把競態條件拿掉。

**落地:** `FakeIdentityProvider.StartAsync`。正式程式只匯入公鑰，不受影響。
