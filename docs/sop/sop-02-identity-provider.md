# SOP-02 接公司身分提供者（IdP）

做完會讓人員用公司帳號登入管理介面，系統帳號向 IdP 取得權杖，API 不再持有能簽發權杖的金鑰。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運 |
| 何時做 | 首次部署前，或既有環境從對稱金鑰（`Jwt__SigningKey`）換成 IdP 時 |
| 需要的權限 | `apikeymgmt` namespace 管理權限 |
| 需要誰配合 | IdP 管理員；Gateway 團隊與其他系統呼叫者 |

背景說明見[身分提供者（OIDC）](../operations.md#身分提供者oidc)。首次部署只做步驟 1 至 3，其餘併入 [SOP-01](sop-01-first-deployment.md)。

## 開始前確認

- [ ] IdP 支援 OIDC discovery（提供 `<issuer>/.well-known/openid-configuration`）。
- [ ] IdP 簽發的 access token 是 JWT（三段以 `.` 分隔），不是無法解讀的 opaque token。
- [ ] API 與管理介面的 Pod 能以 https 連到 IdP，包括 metadata 裡 `token_endpoint` 與 `jwks_uri` 的主機。
- [ ] 管理介面的網域已決定。
- [ ] 既有環境切換時：已和所有系統呼叫者約好維護時段。**切換當下舊權杖立即失效**，Gateway 換成新權杖前所有 API 請求都會被拒。

## 步驟

1. **把下面的申請單交給 IdP 管理員**，填好 `<...>` 再送出。

   > **申請：API 金鑰管理系統接入**
   >
   > **A. API（資源端）**
   > - 註冊 audience：`apikeymgmt-api`。
   > - access token 為 JWT。簽章演算法建議 ES384 或 PS256；也收 RS 系列、其他 PS 系列與 ES512。**不收 ES256**，也不可用 HS。
   > - 有效期 15 到 30 分鐘，**最長 1 小時**。這也是管理介面的登入時間，不使用 refresh token。
   > - 標頭的 `typ` 是 `at+jwt` 或 `JWT`，也可以沒有；其他值會被拒絕。
   > - 單一權杖不超過約 4,900 字元；不要放入大量群組清單。
   >
   > **B. 管理介面（人員登入用）**
   > - confidential client，授權碼流程加 PKCE（S256，設為必要）。client id 不可與 audience 同名。
   > - **關閉 implicit 與 password grant**（有些產品稱為 Direct Access Grants 或 ROPC）。前者會讓權杖出現在網址，後者會繞過 MFA。C 段的 client 也一樣。
   > - redirect URI：`https://<管理介面網域>/api/auth/oidc/callback`
   > - post-logout redirect URI：`https://<管理介面網域>/login`
   > - 這個 client 發的 access token 要帶 audience `apikeymgmt-api`。
   > - ID token 的簽章演算法要求和 access token 相同，**不收 ES256**。
   > - 支援登入請求的 `max_age` 參數，並在 ID token 回 `auth_time`。沒有回的話，人員無法登入。
   >
   > **C. 系統帳號（程式呼叫用）**：三個各自獨立的 client credentials client，audience 都是 `apikeymgmt-api`，每個只指派一個角色。
   >
   > | 用途 | 角色 | 申請單位 |
   > |:-----|:-----|:---------|
   > | Gateway 驗證金鑰 | `KeyValidator` | Gateway 團隊 |
   > | 洩漏掃描工具通報 | `LeakReporter` | 資安 |
   > | 外部偵測系統鎖定金鑰 | `KeyLocker` | 資安 |
   >
   > 沒有該用途時不必建立。
   >
   > **證明 client 身分的方式，建議用非對稱金鑰**（RFC 9700 §2.5），依序選貴方支援的：
   > 1. `private_key_jwt`（ES384 或 PS256），或 mTLS。私鑰留在呼叫端，貴方只登記公鑰或憑證。
   > 2. client secret。每次取權杖都要送出 secret，外洩就能冒用，所以只在前者做不到時使用。
   >
   > B 段的管理介面目前只支援 client secret。
   >
   > **D. access token 內容**
   >
   > | claim | 內容 | 誰需要 |
   > |:------|:-----|:-------|
   > | `sub` | 使用者或 client 的固定識別碼，1 到 200 字元 | 全部 |
   > | `role` | 下列角色之一，可為陣列 | 全部 |
   > | `tenantId` | 單一字串 | 租戶管理員、API 消費者 |
   > | `consumerId` | 單一字串 | API 消費者 |
   > | `exp`、`iat` | 到期時間、簽發時間 | 全部。**人員的權杖沒有 `iat`，或簽發超過 365 天，一律拒絕** |
   > | `name` | 顯示名稱，會寫進稽核紀錄 | 人員，選填 |
   >
   > 角色名稱區分大小寫。本系統認得的角色每個帳號或 client **恰好一個**，兩個以上會被拒絕。其他系統的角色可以並存。`role`、`tenantId`、`consumerId` 只能由管理者指派，**使用者本人不得修改**。
   >
   > **E. 人員角色指派**
   >
   > | 角色 | 管理介面顯示 | 能做什麼 | 要指派給 |
   > |:-----|:-------------|:---------|:---------|
   > | `PlatformAdmin` | 平台管理員 | 全部 | `<名單或群組>` |
   > | `SecurityAdmin` | 安全管理員 | 偵測規則、告警、稽核、暫停與撤銷金鑰 | `<名單或群組>` |
   > | `TenantAdmin` | 租戶管理員 | 自己租戶的一切 | `<名單>`，需附 `tenantId` |
   > | `Consumer` | API 消費者 | 自己的金鑰 | `<名單>`，需附 `tenantId` 與 `consumerId` |
   >
   > **F. 人員登入政策**（所有能登入本系統的人）
   > - **一律使用多因素驗證（MFA）**，沒有例外。平台與安全管理員優先使用安全金鑰或通行金鑰（passkey），避免簡訊驗證碼。
   > - 密碼至少 8 字元、建議 15 字元以上，可以輸入到 64 字元。設定時比對常見與已外洩的密碼清單。
   > - **不強制混合大小寫或符號，也不定期更換。** 有外洩跡象時才更換，而且立刻更換。
   > - 連續登入失敗時，逐次延長等待時間，不要固定次數就鎖住帳號。
   > - 每人一個帳號，不使用共用帳號。90 天沒有登入的帳號停用（依貴單位規定調整），**緊急管理帳號除外**。
   > - IdP 本身的登入時限（SSO）不超過 12 小時。
   > - 登入成功、失敗、MFA 變更與 IdP 管理操作都留紀錄，至少保存 1 年，並能提供給資安查詢。
   > - 另建兩個緊急管理帳號，做法見本文件「緊急管理帳號」。
   >
   > 受法規或合約拘束的單位，改用本文件「密碼與登入的替代填法」。
   >
   > **請回覆**：F 段逐項的設定結果、issuer 網址、各 client 的 id 與證明身分的方式，使用 secret 者附 secret（以機密管理工具傳遞，不要用聊天或 email）、claim 的實際名稱（若不是上表名稱）、是否要求特定 scope 參數。

   成功：收到上述回覆。`tenantId` 與 `consumerId` 是本系統產生的 ID；首次部署時先只指派平台與安全管理員，租戶建立後再補。

2. **取一張系統帳號權杖並檢查內容。** 下面是 client secret 的做法；用 `private_key_jwt` 或 mTLS 時，請呼叫端用自己的程式取一張，再從 `printf` 那行開始檢查。

   ```bash
   curl -sS <issuer>/.well-known/openid-configuration | python3 -c 'import sys,json;d=json.load(sys.stdin);print(d["issuer"]);print(d["token_endpoint"])'
   ```

   貼上 `KeyValidator` client 的 secret（畫面不顯示，貼完按 Enter）：

   ```bash
   read -rs CLIENT_SECRET
   ```

   ```bash
   TOKEN=$(curl -sS <token 端點> -d grant_type=client_credentials -d client_id=<KeyValidator client id> \
     --data-urlencode "client_secret=$CLIENT_SECRET" \
     | python3 -c 'import sys,json;print(json.load(sys.stdin)["access_token"])')
   printf '%s' "$TOKEN" | python3 -c 'import sys,json,base64;p=sys.stdin.read().split(".")[1];c=json.loads(base64.urlsafe_b64decode(p+"=="));print(json.dumps({k:c.get(k) for k in ("iss","aud","sub","role","exp","iat","client_id","azp")},indent=1))'
   ```

   成功：`iss` 與第一行印出的 issuer 完全相同；`aud` 含 `apikeymgmt-api`；`sub` 有值；`role` 裡本系統的角色只有 `KeyValidator`；`exp` 減 `iat` 不超過 1800；`client_id` 與 `azp` 同時有值時必須相同（啟用 AI 代理人時要靠它，見「AI 工具接入」）。再看標頭：

   ```bash
   printf '%s' "$TOKEN" | python3 -c 'import sys,json,base64;h=sys.stdin.read().split(".")[0];print(json.loads(base64.urlsafe_b64decode(h+"==")))'
   ```

   成功：`typ` 是 `JWT`、`at+jwt`、`application/at+jwt`，或沒有這一欄；`alg` 是 RS 或 PS 開頭，或是 `ES384`、`ES512`（`ES256` 不收）。任一不符，把輸出（不含權杖本身）回給 IdP 管理員。

3. **其他 client 照步驟 2 各查一次。** 完成後 `unset CLIENT_SECRET TOKEN`。

4. **記下目前設定（退回用）。**

   ```bash
   kubectl -n apikeymgmt get configmap apikeymgmt-api apikeymgmt-web -o yaml > before-oidc.yaml
   ```

   舊的 `Jwt__SigningKey` 確認在機密管理工具裡有一份。

5. **修改 overlay。** `api-configmap-patch.yaml` 的 `data` 加：

   ```yaml
     Jwt__Authority: "<issuer 網址>"
     Jwt__Audience: "apikeymgmt-api"
     # IdP 的 claim 名稱不同時才設：
     # Jwt__Claims__Role: "<名稱>"
     # Jwt__Claims__TenantId: "<名稱>"
     # Jwt__Claims__ConsumerId: "<名稱>"
   ```

   新增 `web-configmap-patch.yaml` 並列進 `kustomization.yaml` 的 `patches`：

   ```yaml
   apiVersion: v1
   kind: ConfigMap
   metadata:
     name: apikeymgmt-web
   data:
     NUXT_OIDC_ISSUER: "<issuer 網址，與 Jwt__Authority 相同>"
     NUXT_OIDC_CLIENT_ID: "<管理介面的 client id>"
     NUXT_APP_ORIGIN: "https://<管理介面網域>"
     # 視 IdP 回覆：NUXT_OIDC_SCOPE、NUXT_OIDC_ROLE_CLAIM、NUXT_OIDC_TENANT_ID_CLAIM、NUXT_OIDC_CONSUMER_ID_CLAIM
   ```

   claim 名稱改過時，API 與管理介面兩邊要填一樣的值。`kustomization.yaml` 取消 `components` 中 `../../components/oidc` 的註解。只放行 IdP 網段的寫法見[部署順序](../operations.md#部署順序)。

6. **在維護時段開始時更新 Secret。** 執行第一段，停下來時貼上管理介面的 client secret 並按 Enter（畫面不顯示），再執行第二段。

   ```bash
   kubectl -n apikeymgmt patch secret apikeymgmt-api --type json -p '[{"op":"remove","path":"/data/Jwt__SigningKey"}]'
   read -rs VALUE
   ```

   ```bash
   printf '{"stringData":{"NUXT_OIDC_CLIENT_SECRET":"%s"}}' "$VALUE" > web-patch.json
   kubectl -n apikeymgmt patch secret apikeymgmt-web --type merge --patch-file web-patch.json
   rm web-patch.json; unset VALUE
   ```

   成功：兩行 `secret/... patched`。此時還沒生效。

7. **套用並重啟。** ConfigMap 改了不會自動重啟 Pod。

   ```bash
   kubectl apply -k deploy/k8s/overlays/<環境名>
   kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api deployment/apikeymgmt-web
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web
   ```

   成功：兩個 `successfully rolled out`。API 連不到 IdP 時新 Pod 不會就緒，舊 Pod 繼續服務；日誌有 Warning。先查 `Jwt__Authority` 與網路。`kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep 'names another issuer'` 有輸出時不是網路問題：`Jwt__Authority` 要改成步驟 2 第一行印出的 issuer。Microsoft Entra ID 不能用 `common` 或 `organizations` 的網址，見[IdP 端](../operations.md#idp-端)第 7 點。滾動更新期間新舊 Pod 並存，兩種權杖都可能偶爾回 401。

8. **請所有系統呼叫者改用 IdP 權杖。** Gateway 依 [SOP-04](sop-04-gateway-integration.md)。成功：各呼叫者回報呼叫結果不再是 401。

9. **驗證人員登入與 MFA。** 四種角色各請一人，用**新的無痕視窗**登入 `https://<管理介面網域>`。

   成功：IdP 要求第二種驗證；登入後右上角顯示對應的角色名稱，看不到超出權限的選單。再用一個還沒設定 MFA 的測試帳號登入，成功：IdP 要求先設定 MFA，或拒絕登入。

   **本系統不會檢查 IdP 有沒有做 MFA**，所以這一步不能省。只輸入密碼就進得來時，停下來找 IdP 管理員。

10. **更新團隊管理者。** 團隊管理者以 `sub` 記錄，換 IdP 後 `sub` 通常不同。請每位管理者登入後按「複製我的識別碼」交給平台管理員，到「團隊」頁更新管理者名單。成功：管理者能在自己的團隊操作。

11. **刪除舊金鑰。** 全部驗收通過後，把機密管理工具裡的舊 `Jwt__SigningKey` 標記停用。

## 密碼與登入的替代填法

預設值依 NIST SP 800-63B-4。強制複雜度與定期更換會讓人選出好猜、和舊密碼相近的密碼，現行標準已禁止。但法規與合約優先，受下列規範拘束時改填對應欄：

| 項目 | 預設 | 受台灣資通系統防護基準拘束的機關 | 需對應 PCI DSS |
|:-----|:-----|:-----|:-----|
| MFA | 全部人員 | 同左（「高」級必要） | 同左 |
| 密碼長度與組成 | 至少 8 字元，比對外洩清單，不強制組合 | 機關自訂最低複雜度。想定成「長度加外洩清單」時，先由資安長或主管機關書面確認 | 至少 12 字元，含字母與數字 |
| 更換 | 有外洩跡象時 | 依機關自訂的密碼效期；不可與前三次相同 | 使用 MFA 時不要求 90 天更換 |
| 連續失敗 | 逐次延長等待 | 5 次後 15 分鐘不能登入，或「機關自建之失敗驗證機制」（逐次延長等待可寫成這一項） | 最多 10 次，鎖 30 分鐘 |
| access token 效期 | 15 到 30 分鐘，最長 1 小時 | 機關自訂，建議同左 | 15 分鐘 |

防護基準的密碼複雜度、效期與前三次規定，對外部使用者可由機關自行規範。各規範的原文與取捨見[規範符合性對照](../standards/README.md#規範互相衝突時怎麼選)。

## 緊急管理帳號

用在平台管理員全都無法登入時，例如 MFA 裝置遺失，或有人故意輸入錯誤密碼讓管理員被鎖住。

1. 請 IdP 管理員建兩個帳號，角色 `PlatformAdmin`，不給任何人日常使用。
2. 使用各自的安全金鑰做 MFA，並**排除**會鎖住帳號的規則，以及「太久沒登入就停用」的規則。
3. 每個帳號指定一位保管人與一位代理人。密碼與安全金鑰分開封存。
4. 在 IdP 設定：這兩個帳號一登入就通知資安。
5. 使用時先開事件單，兩人在場。用完立刻換密碼，並到「稽核」以「執行者 ID」核對做過的操作。
6. 每季試登入一次（[SOP-12](sop-12-routine-maintenance.md)）。

成功：試登入可以進到「平台設定」，資安收到通知。IdP 整個停擺時，這兩個帳號也無法登入。

## AI 工具接入（選用，ADR-062）

順序不能換：舊版 API 與還沒套用清單的副本分不出 AI，AI 的權杖在那裡就是本人的完整權限。

1. **全部 API 副本升到含 ADR-062 的版本**（[升版與回滾](../operations.md#升版與回滾)）。
2. **檢查現有權杖。** 管理介面（人員）與每個系統帳號各解開一張，看 `client_id` 與 `azp`。管理介面不會顯示人員的權杖，請 IdP 管理員提供一張該 client 的範例 access token（例如 Keycloak 的 Evaluate 功能）：
   - 人員權杖至少要有其中一個，否則啟用後人員全部 401。
   - 任何權杖兩個都有而值不同，啟用後一律 401。系統帳號也一樣：Gateway 會全部驗證失敗。
3. **請 IdP 管理員替每個 AI 工具建立自己的 OAuth client，但先停用**（或不指派任何人）：public client，授權碼＋PKCE（S256），由使用者本人登入授權；redirect URI 依該 AI 工具的文件；audience 同 A 段，`role`、`tenantId`、`consumerId` 等 claim 同 D 段。不要沿用管理介面的 client，也不要用 client credentials。
4. **設定兩份清單並完成滾動更新**：`Jwt__HumanClients__0`（管理介面的 client id）與 `Jwt__AgentClients__0`（AI 的 client id）。有其他人用工具直接呼叫 API 時，它的 client 也要列進 `HumanClients`。確認人員能登入、Gateway 驗證正常，並在**每個** API Pod 的啟動日誌看到 `Telling AI agents apart by OAuth client is on`，後面的兩個數字與你設的筆數相同。是 `off` 代表設定沒有生效（常見原因是鍵名打錯），不要往下做。
5. **最後才在 IdP 開放 AI 的 client，先只給一個測試帳號**（租戶管理員）。取一張 AI 的權杖，照步驟 2 的指令解開：`client_id` 或 `azp` 是清單上的 AI client，`exp` 減 `iat` 不超過 3600。再用它查稽核紀錄（第一段停下來時貼上這張權杖）：

   ```bash
   stty -icanon; read -rs AI_TOKEN; stty icanon
   ```

   ```bash
   curl -sS -w '\n%{http_code}\n' -H "Authorization: Bearer $AI_TOKEN" "https://<API 網域>/api/v1/tenants/<測試帳號的 tenantId>/audit-logs"
   unset AI_TOKEN
   ```

   沒有對外的 API 網域時，改用[從工作機呼叫 API](../operations.md#從工作機呼叫-api) 的 `api` 指令。

   **必須是 `403` 與 `AGENT_NOT_ALLOWED`。** 得到 `200` 代表系統把它當成本人：立刻停用該 client，回到步驟 4。通過後才開放給其他人。
6. 告知使用者：**不可把自己的權杖貼給 AI**。貼過去的權杖來自人用的 client，系統分辨不出來。

**停用某個 AI**：先在 IdP 停用它的 client，再從 `Jwt__AgentClients` 移除並重新部署；移除後它的權杖回 401。要從原本寫它的地方刪掉該項目；用空值覆寫不會移除。

**關閉本功能或退版前**：先在 IdP 停用所有 AI client，等已簽發的權杖到期（最長 1 小時）或強制登出相關人員，再拿掉清單或退版。

## 驗收

- [ ] 四種角色登入時都被要求第二種驗證；沒有 MFA 的帳號登不進來。
- [ ] IdP 管理員已書面回覆申請單 F 段每一項的設定結果。
- [ ] 兩個緊急管理帳號試登入成功，資安收到通知。
- [ ] implicit 與 password grant 已關閉。
- [ ] `/health/ready` 回 `200`。
- [ ] 四種人員角色都能登入，顯示名稱正確。
- [ ] 沒有角色的帳號登入時顯示「這個帳號沒有可使用管理介面的角色」。
- [ ] `KeyValidator` 權杖呼叫 validate-key 回 `200`。
- [ ] 用舊的對稱金鑰簽的權杖呼叫任一 API 回 `401`。
- [ ] 登入畫面只有「以公司帳號登入」，沒有貼 JWT 的欄位。
- [ ] `apikeymgmt-api` Secret 沒有 `Jwt__SigningKey`。
- [ ] （有接 AI 工具時）AI 的權杖查稽核紀錄回 `403` 與 `AGENT_NOT_ALLOWED`。

## 出問題時

| 登入頁的訊息 | 原因與處理 |
|:-----|:-----|
| 「身分提供者沒有回報你的登入時間（auth_time）…」 | IdP 沒有在 ID token 放 `auth_time`。請 IdP 管理員補上（申請單 B 段） |
| 每個人都登不進來，安全事件「登入權杖遭拒」的原因是內容不合（`invalid_claims`） | access token 缺少 `iat`、`sub`、角色或 `aud`。依步驟 2 解開一張人員的權杖，對照申請單 D 段 |
| 每個人都登不進來，同一個安全事件的原因是 `unknown_client` | `Jwt__HumanClients` 沒有列出管理介面的 client，或填錯。對照 `NUXT_OIDC_CLIENT_ID` |
| 「身分提供者沒有要求你重新驗證身分…」 | IdP 沒有遵守 `max_age`，沿用了太久以前的登入。先在 IdP 登出再登入；反覆發生時請 IdP 管理員處理 |
| 「這個帳號剛被強制登出…」 | 資安人員剛做過強制登出，等一分鐘再登入 |
| 「這個帳號沒有可使用管理介面的角色」 | 角色沒有指派，或同時有兩個 |
| 點了別的網站上的連結後停在登入頁 | 正常。按「以公司帳號登入」 |

- **停下來**：步驟 6 之前停止不影響服務。步驟 7 卡住時舊 Pod 仍在服務，但不要讓它長時間停在這個狀態（舊 Pod 一旦重啟就會讀到新的 Secret 而起不來）。
- **退回原狀**：把 overlay 的 `Jwt__Authority`、`Jwt__Audience`、`NUXT_OIDC_*`、`NUXT_APP_ORIGIN` 移除，放回舊金鑰，並**移除管理介面的 client secret**（沒有 issuer 卻留著 secret，管理介面會拒絕啟動）。執行第一段，停下來時貼上舊的簽章金鑰並按 Enter，再執行第二段：

  ```bash
  read -rs VALUE
  ```

  ```bash
  printf '{"stringData":{"Jwt__SigningKey":"%s"}}' "$VALUE" > api-patch.json
  kubectl -n apikeymgmt patch secret apikeymgmt-api --type merge --patch-file api-patch.json
  rm api-patch.json; unset VALUE
  kubectl -n apikeymgmt patch secret apikeymgmt-web --type json -p '[{"op":"remove","path":"/data/NUXT_OIDC_CLIENT_SECRET"}]'
  kubectl apply -k deploy/k8s/overlays/<環境名>
  kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api deployment/apikeymgmt-web
  kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
  kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web
  ```

  成功：兩個 `successfully rolled out`，`kubectl -n apikeymgmt get configmap apikeymgmt-api apikeymgmt-web -o yaml` 不再有上述鍵。呼叫者要換回舊權杖。
- **找誰**：claim、角色、redirect 問題找 IdP 管理員；網路問題找叢集管理者。

## 紀錄

| 欄位 | 內容 |
|:-----|:-----|
| 日期 | |
| 執行人 | |
| 環境 | |
| issuer 網址、audience | |
| 建立的 client id（不記 secret） | |
| 人員角色指派名單的存放位置 | |
| 登入政策（預設／替代填法）與確認人 | |
| 緊急管理帳號的保管人代號 | |
| 結果（完成／退回，原因） | |
