# SOP-04 Gateway 串接金鑰驗證

做完會得到一個通過驗收的 Gateway：每個請求先經金鑰驗證才轉給後端服務，金鑰被撤銷時立即擋下。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | Gateway 團隊 |
| 何時做 | 新的 Gateway 上線前；Gateway 的驗證或快取邏輯改版時 |
| 需要的權限 | Gateway 自己的部署權限 |
| 需要誰配合 | IdP 管理員（建立 `KeyValidator` client）、平台維運（網路、RabbitMQ 帳號、測試用金鑰）、資安（快取時間核可） |

Gateway 是放在後端服務前面、負責轉發請求的元件。本文件中的「驗證端點」指 `POST /api/internal/v1/validate-key`。整體流程見[串接指南](../api/README.md#3-gateway-驗證每個請求)的循序圖，欄位與錯誤碼見 [OpenAPI](../api/integration.openapi.json) 的 `ValidateKey`，檢查順序與簽章規則見 [API 規格 §4](../design/api-spec.md#41-post-apiinternalv1validate-key--金鑰驗證)。

## 開始前確認

- [ ] IdP 管理員已依 [SOP-02](sop-02-identity-provider.md) 建立 `KeyValidator`（金鑰驗證服務）的 client，你拿到 token 端點網址、client id，並說好用哪種方式證明身分：**IdP 支援時優先用 `private_key_jwt` 或 mTLS**，做不到才用 client secret。
- [ ] 這個 client 只指派 `KeyValidator` 一個角色。
- [ ] Gateway 跑在同一個 Kubernetes 叢集。驗證端點不經 Ingress 對外。
- [ ] Gateway 能取得使用方的真實來源 IP。
- [ ] 確定這個 Gateway 服務哪個環境：`Sandbox` 或 `Production`。寫成 Gateway 的部署設定，沒設定就不啟動，不給預設值。一個 Gateway 只服務一個環境。
- [ ] Gateway 對外只收 HTTPS，版本與套件依[傳輸加密](../operations.md#傳輸加密)；**http 直接拒絕，不轉址**。
- [ ] Gateway 到 API 的連線會加密，因為**使用方的完整金鑰會經過這一段**。向平台維運確認是哪一種：API 內建 HTTPS（取得 `ca.crt`），或 service mesh（Gateway 也要加入）。
- [ ] 要接收撤銷通知（要做快取時必備）：平台維運已同意建立 RabbitMQ 帳號。

## 步驟

以下 `<...>` 換成實際值。`<API 位址>` 是 `https://apikeymgmt-api.apikeymgmt.svc:8080`；由 service mesh 加密時是 `http://` 開頭（namespace 不同時以部署設定為準）。**要用這個名稱，不要用 IP**，憑證上只有名稱。

1. **開通網路並信任 API 的憑證。** 在 Gateway 的 Deployment 的 Pod template 加 label，重新部署：

   ```yaml
   spec:
     template:
       metadata:
         labels:
           apikeymgmt/api-client: "true"
   ```

   使用內建 HTTPS 時，把 `ca.crt` 掛進 Gateway 的 Pod，並設定 Gateway 呼叫 API 時信任它。**不要用「略過憑證檢查」代替**，那樣假冒的 API 也會被接受。

   成功：從 Gateway 的 Pod 執行 `curl -sS --cacert <ca.crt 路徑> <API 位址>/health/ready` 回 `Healthy`。
   - 連線逾時：label 沒生效，或 Gateway 自己的對外網路規則擋住 8080。
   - `certificate` 相關錯誤：CA 檔不對，或位址用了憑證上沒有的名稱。
   - `wrong version number`：API 沒有啟用 HTTPS；反過來用 `http://` 連到已啟用的 API 會得到空的回應。

   CA 會更換（[更換 CA](../operations.md#api-內建-https)）。先確認 Gateway 換這個檔案之後要不要重啟，寫進紀錄。

2. **取得權杖。** 用 `private_key_jwt`（ES384 或 PS256）或 mTLS 時，使用 IdP 提供的 SDK 或標準 OAuth 函式庫，私鑰由 Gateway 自己產生與保管，只把公鑰或憑證交給 IdP。

   用 client secret 時照下面做。secret 存在機密管理工具，不寫進映像檔或版本庫。下面指令中 `<secret 檔>` 是只含 secret、權限 `600` 的檔案。

   ```bash
   curl -sS -X POST <token 端點> \
     -d grant_type=client_credentials \
     -d client_id=<client id> \
     --data-urlencode client_secret@<secret 檔>
   ```

   成功：回應含 `access_token` 與 `expires_in`（秒）。IdP 要求 `scope` 參數時加 `-d scope=<值>`。失敗時把回應的 `error` 欄位交給 IdP 管理員。

3. **讓 Gateway 重複使用權杖。** 不要每個請求都向 IdP 取權杖。在 `expires_in` 過了 80% 時換新的。成功：壓測時 IdP 的取權杖次數不隨請求數增加。

4. **呼叫驗證端點（Bearer 金鑰）。** 使用方以 `Authorization: Bearer <金鑰>` 帶金鑰。Gateway 取出金鑰後呼叫：

   ```bash
   curl -sS --cacert <ca.crt 路徑> -X POST <API 位址>/api/internal/v1/validate-key \
     -H "Authorization: Bearer <access_token>" \
     -H 'Content-Type: application/json' \
     --data '{"apiKey":"<使用方的金鑰>","sourceIp":"<使用方 IP>","requestedScope":"<這個路徑需要的 scope>","environment":"<Sandbox 或 Production>","requestId":"<追蹤編號>"}'
   ```

   | 欄位 | 必填 | 規則 |
   |:-----|:-----|:-----|
   | `apiKey` | 與 `signature` 二擇一 | 原樣傳入 |
   | `sourceIp` | 是 | 單一 IP，不帶埠號。不可直接轉送整串 `X-Forwarded-For`；只採用自己信任的前端代理給的值 |
   | `requestedScope` | 是 | 由 Gateway 的路由設定決定，不可取自使用方的輸入 |
   | `environment` | 是 | `Sandbox` 或 `Production`（區分大小寫），取自 Gateway 自己的部署設定，不可取自使用方的輸入 |
   | `requestId` | 否 | Gateway 的追蹤編號 |

   成功：HTTP 200，例如：

   ```json
   {"valid":true,"keyId":"…","tenantId":"…","consumerId":"…","environment":"Production",
    "scopes":["orders:read"],
    "rateLimitConfig":{"quotaLimit":10000,"quotaPeriod":"PT1H","rateLimit":100,"burstLimit":150},
    "cacheable":true}
   ```

5. **照下表決定放行或拒絕。只有「HTTP 200 且 `valid` 是 `true`」才放行。**

   | 驗證端點的結果 | Gateway 回給使用方 | Gateway 另外要做 |
   |:---------------|:-------------------|:-----------------|
   | 200，`valid: true` | 轉發到後端 | 步驟 8、9 |
   | 200，`valid: false` | 狀態碼用回應的 `httpStatusHint`（401 或 403） | 記 `errorCode` |
   | 400 | 503 | Gateway 送的欄位有錯，修程式 |
   | 401、403 | 503 | 是 Gateway 自己的權杖或角色有問題。**不要把 401 轉給使用方**。發告警 |
   | 503 | 503 | 可依 `Retry-After` 秒數重送一次 |
   | 其他狀態、逾時、連不上 | 503 | 發告警 |

   回 401 給使用方時帶上 `WWW-Authenticate` 標頭，Bearer 金鑰用 `Bearer realm="<對外主機名稱>"`，簽章請求用 `Signature realm="<對外主機名稱>"`，不要寫出拒絕的細節。

   呼叫逾時上限由 Gateway 團隊設定並寫進紀錄（參考實作是 10 秒）。任何情況都不可以「驗不了就放行」。

   `valid: false` 的 `errorCode`：

   | errorCode | httpStatusHint | 意思 |
   |:----------|:---------------|:-----|
   | `KEY_FORMAT_INVALID`、`KEY_NOT_FOUND` | 401 | 金鑰不正確 |
   | `KEY_INACTIVE` | 401 | 金鑰已暫停或鎖定 |
   | `KEY_EXPIRED`、`KEY_REVOKED` | 401 | 金鑰已到期或已撤銷 |
   | `ENVIRONMENT_MISMATCH` | 403 | 金鑰的環境與 Gateway 的環境不同 |
   | `IP_NOT_ALLOWED` | 403 | 來源 IP 不在白名單 |
   | `SCOPE_INSUFFICIENT` | 403 | 金鑰沒有這個 scope |
   | `TENANT_SUSPENDED` | 403 | 租戶已暫停 |
   | `SIGNATURE_REQUIRED` | 401 | 這個 scope 只接受簽章金鑰 |
   | `SIGNATURE_INVALID`、`SIGNATURE_REPLAYED`、`CONTENT_DIGEST_MISMATCH` | 401 | 請求簽章未通過 |

   未列在表上的 `errorCode` 一樣照 `httpStatusHint` 拒絕。

6. **不記錄機密。** 存取日誌、錯誤日誌、追蹤系統都不可出現 `Authorization` 標頭、`apiKey`、完整的驗證請求內容。要辨認金鑰用回應的 `keyId`。成功：用測試金鑰送一個請求後，在日誌搜尋該金鑰字串，找不到。

7. **處理簽章請求。** 有任何 scope 需要簽章時必做。請求帶 `Signature-Input` 與 `Signature` 標頭時，改送 `signature` 物件（不送 `apiKey`）：

   ```json
   {"signature":{"method":"POST","authority":"<對外主機名稱>","path":"/orders","query":"?a=1",
     "contentType":"application/json","contentDigest":"sha-256=:…:","bodySha256":"<Base64>",
     "signatureInput":"<Signature-Input 原值>","signature":"<Signature 原值>"},
    "sourceIp":"<使用方 IP>","requestedScope":"<scope>","environment":"<Sandbox 或 Production>"}
   ```

   逐項做到：

   - `authority` 是使用方看到的對外主機名稱（小寫，非 443 才帶埠號），由 Gateway 自己的設定決定，不取自請求的 `Host` 或 `X-Forwarded-Host`。它必須在 API 的 `SignatureValidation__AllowedAuthorities` 清單內（[SOP-01](sop-01-first-deployment.md) 步驟 7），否則一律回 `SIGNATURE_INVALID`；新增或更換主機名稱前，先請維運更新清單。
   - `path`、`query` 用收到的原始字串，不解碼、不重新編碼。`query` 含開頭的 `?`。
   - `bodySha256` 由 Gateway 對實際收到的內容計算（沒有內容就對空字串計算）。**不可抄 `Content-Digest` 標頭。**
   - 帶 `Content-Encoding` 的請求回 415，不呼叫驗證。
   - 路徑含可省略的百分比編碼（英數與 `-._~` 被編碼）、`;`、`.` 或 `..` 段、`//`、`%2F`、`%5C` 者直接回 400。
   - 簽章請求的結果（`cacheable: false`）不可快取。重送會得到 `SIGNATURE_REPLAYED`。
   - 簽章通過驗證後，轉給後端的只帶簽到的內容與白名單標頭。

   照[參考實作](../../samples/request-signing/README.md#gateway-的義務)寫。成功：`bash samples/request-signing/verify.sh`（需要 Docker、.NET SDK、Node 20 以上）最後印出 `[verify] all checks passed`。它驗的是參考實作；自己的 Gateway 用「驗收」清單逐項測。

8. **覆寫身分標頭。** 轉發到後端前，先移除使用方自帶的身分標頭，再用驗證回應的 `tenantId`、`consumerId`、`keyId` 填入（參考實作用 `X-Tenant-Id`、`X-Consumer-Id`、`X-Api-Key-Id`）。成功：使用方自帶假的 `X-Tenant-Id` 時，後端收到的仍是正確值。

9. **執行限流。** 本系統只回傳限制值，不替你限流。依 `rateLimitConfig`，以 `keyId` 為單位：

   | 欄位 | 意思 |
   |:-----|:-----|
   | `quotaLimit` | 每個週期的請求總數上限 |
   | `quotaPeriod` | 週期：`PT1M`（分）、`PT1H`（時）、`P1D`（天）、`P1M`（月） |
   | `rateLimit` | 每秒請求上限 |
   | `burstLimit` | 短時間可超出的上限，不小於 `rateLimit` |

   成功：超過限制時 Gateway 回 429。

10. **決定要不要快取。** 不快取：跳到「驗收」。要快取時，以下條件全部成立才能做：

    - 只快取 `valid: true` 且 `cacheable: true` 的結果。
    - 快取的索引同時包含金鑰的雜湊（不存金鑰原文）、`sourceIp`、`requestedScope`、`environment`。
    - 建議不快取。確有效能需要時，建議上限 60 秒，由 Gateway 團隊提出、資安負責人核可；沒有核可之前不快取。**本系統無法得知也無法阻止 Gateway 快取**：快取期間已撤銷的金鑰可能還能用，這個風險由核可的人承擔。驗證回應不含到期時間，也沒有「金鑰到期」的必清事件，所以**到期的金鑰最長還能用一個快取時間**。
    - 步驟 11 至 13 完成。

11. **建立接收事件的 RabbitMQ 帳號。** 由平台維運執行。帳號只能管自己的佇列，不能寫入事件 exchange（能寫入的人可以偽造事件與稽核紀錄）。

    ```bash
    rabbitmqctl add_user <gateway 帳號> '<密碼>'
    rabbitmqctl set_permissions -p / <gateway 帳號> '^gw-.*' '^gw-.*' '^(gw-.*|ApiKeyManagement\.SharedKernel\.Contracts\.Events:DomainEventEnvelope)$'
    ```

    成功：`rabbitmqctl list_permissions -p /` 列出這個帳號與上面三個樣式。RabbitMQ 不在預設 vhost 時把 `/` 換掉。

12. **訂閱事件。** 每個 Gateway 實例建一個自己的佇列（名稱 `gw-<實例名>`，設為 exclusive 與 auto-delete），綁到 exchange `ApiKeyManagement.SharedKernel.Contracts.Events:DomainEventEnvelope`。多個實例共用一份快取時，可以改成一個共用佇列。

    事件內容是 JSON，實際資料在 `message` 欄位：

    ```json
    {"message":{"eventId":"…","eventType":"KeyRevoked","tenantId":"…","payload":{"keyId":"…"}}}
    ```

13. **收到下列事件就清除快取。**

    | `eventType` | 清除哪些 |
    |:------------|:---------|
    | `KeyRevoked`、`KeyLocked`、`KeySuspended`、`KeyGracePeriodExpired` | `payload.keyId` 的所有結果 |
    | `PolicyUpdated`（IP 白名單或限流變更） | `payload.keyId` 的所有結果 |
    | `ScopeSignatureRequirementChanged` 且 `payload.required` 為 `true` | 回應的 `scopes` 含 `payload.scope` 的所有結果。**不要**用 `tenantId` 過濾：它只是稽核歸屬，受影響的金鑰可能屬於任何租戶 |
    | `TenantSuspended` | `tenantId` 的所有結果 |
    | `PlatformSettingsChanged` 且 `payload.before.suspendedTenantBlocksKeys` 為 `false`、`payload.after.suspendedTenantBlocksKeys` 為 `true` | 全部 |

    事件的 `actor.type` 是整數（0 = 人員，1 = 系統）。

    另外兩條規則：佇列斷線或重新連上時，清除全部快取；斷線期間不使用快取。事件可能重複送達，重複清除沒有壞處。

    成功：「驗收」的撤銷項目通過。

## 驗收

向平台維運要一個測試租戶和三把測試金鑰（一般一把、限定 IP 白名單一把，環境都選 Gateway 服務的那一個；另一個環境的一把。建立方式見 [SOP-13](sop-13-api-consumer-onboarding.md)）。全部在上線前的環境做。

- [ ] 正確金鑰、正確 scope：後端收到請求。
- [ ] 亂打的金鑰回 401；沒有該 scope 回 403；白名單外的 IP 回 403。後端都沒收到。
- [ ] 不帶金鑰回 401，後端沒收到。
- [ ] 用另一個環境的金鑰呼叫：回 403，後端沒收到。回 200 代表 Gateway 的環境設反了。
- [ ] 擋掉 Gateway 到 API 的網路（或把驗證端點位址改成錯的）：回 503，後端沒收到。
- [ ] 使用錯誤的 client secret 或私鑰：回 503，不是 401，有告警。
- [ ] （內建 HTTPS）把 Gateway 信任的 CA 暫時換成別的：回 503，後端沒收到。這證明它真的有檢查憑證。
- [ ] 快取後撤銷金鑰（管理介面「金鑰」→「撤銷」）：下一個請求被拒。
- [ ] 暫停測試租戶（平台管理員在「租戶」→「暫停」）：下一個請求回 403。
- [ ] 重啟 RabbitMQ 連線後，快取是空的。
- [ ] 使用方自帶 `X-Tenant-Id` 時被覆寫。
- [ ] 日誌裡搜不到測試金鑰原文。
- [ ] 超過限流值回 429。
- [ ] 用 `http://` 呼叫對外網域：連不上或回 4xx，沒有轉址。
- [ ] （有簽章需求）竄改內容、重送同一簽章都回 401。

## 出問題時

- 停止上線：把流量切回原本的路由。驗證端點不改任何資料，除了簽章請求的一次性編號，退回不需清理。
- 大量 503：先看平台是否有 `apikeymgmt.validation.shed` 增加（超載，找平台維運加副本），再看網路與權杖。
- 突然全部 503，Gateway 日誌是憑證錯誤：API 的憑證過期，或剛換了 CA。找平台維運。
- 大量 `KEY_NOT_FOUND`：通知資安，可能有人在猜金鑰，也可能環境接錯。原本正常的金鑰同時全部變成這樣時，先問平台維運是不是剛換過 pepper。
- 大量 `ENVIRONMENT_MISMATCH`：Gateway 的環境設定錯了（例如把 `Sandbox` 的設定部署到正式環境），改正後重新部署。這類拒絕不會鎖定金鑰。只有個別使用方發生時，是他拿錯環境的金鑰。
- 大量 `KEY_FORMAT_INVALID`：多半是帶了加長格式之前發出的舊金鑰，請使用方重新建立。
- 懷疑 Gateway 的權杖、client secret 或私鑰外洩：照 [SOP-09](sop-09-credential-leak.md)。
- 找誰：IdP 管理員（權杖）、平台維運（API、網路、RabbitMQ）、資安（快取時間、外洩）。

## 紀錄

| 欄位 | 值 |
|:-----|:---|
| 日期 | |
| 執行人 | |
| Gateway 版本 | |
| Gateway 的環境（`Sandbox`／`Production`） | |
| 呼叫逾時（秒） | |
| 到 API 的加密方式；換 CA 檔後是否要重啟 | |
| 是否快取、快取秒數、核可人 | |
| 驗收結果（未通過項目） | |
