# 文件導覽

依你的身分看對應的文件。系統行為以程式碼與 `backend/tests/FunctionalTests/Features/` 的場景為準。

| 你是 | 看這些 |
|:--|:--|
| 使用 API 的團隊 | [串接指南](api/README.md)（循序圖）、[SOP-13 使用方團隊接入](sop/sop-13-api-consumer-onboarding.md)、[OpenAPI](api/integration.openapi.json)、[API 規格](design/api-spec.md)、[請求簽章範例](../samples/request-signing/README.md) |
| Gateway 團隊 | [串接指南](api/README.md)（循序圖）、[SOP-04 Gateway 串接](sop/sop-04-gateway-integration.md)、[請求簽章範例](../samples/request-signing/README.md)、[OpenAPI](api/integration.openapi.json)、[API 規格](design/api-spec.md) §4 |
| 平台與資安管理員 | [OpenAPI](api/admin.openapi.json)、[API 規格](design/api-spec.md)、[標準作業程序](sop/README.md) |
| 維運 | [標準作業程序](sop/README.md)、[維運手冊](operations.md)、[壓力與負載測試](performance.md) |
| 資安與稽核 | [規範符合性對照](standards/README.md)（含[個資](standards/personal-data.md)與[密碼學](standards/cryptography.md)清冊）、[需求與現況](design/prd.md)、[SOP-09 憑證外洩](sop/sop-09-credential-leak.md) |
| 改程式的人 | [架構決策紀錄](adr/README.md)、[寫出撐得住流量的程式](performance-patterns.md)、[使用者操作手冊](user-guide.md)（開發流程） |

## 本系統沒有做的功能

Sidecar 與 SDK 驗證模式、系統內的驗證快取與失效廣播、熔斷器、租戶間的公平佇列、鎖定後自動解鎖、fail-open 選項、推送到 SIEM。其他未實作項目見[需求與現況](design/prd.md#4-沒有做的功能)。
