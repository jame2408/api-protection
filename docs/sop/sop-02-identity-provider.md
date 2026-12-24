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
- [ ] API 與管理介面的 Pod 能以 https 連到 IdP。
- [ ] 管理介面的網域已決定。
- [ ] 既有環境切換時：已和所有系統呼叫者約好維護時段。**切換當下舊權杖立即失效**，Gateway 換成新權杖前所有 API 請求都會被拒。

## 步驟

1. **把下面的申請單交給 IdP 管理員**，填好 `<...>` 再送出。

   > **申請：API 金鑰管理系統接入**
   >
   > **A. API（資源端）**
   > - 註冊 audience：`apikeymgmt-api`。
   > - access token 為 JWT，簽章演算法是 RS、PS 或 ES 系列（不可用 HS）。
   > - 有效期 15 到 30 分鐘（上限 8 小時；這也是管理介面的登入時間，不使用 refresh token）。
   > - 單一權杖不超過約 4,900 字元；不要放入大量群組清單。
   >
   > **B. 管理介面（人員登入用）**
   > - confidential client，授權碼流程加 PKCE（S256）。client id 不可與 audience 同名。
   > - redirect URI：`https://<管理介面網域>/api/auth/oidc/callback`
   > - post-logout redirect URI：`https://<管理介面網域>/login`
   > - 這個 client 發的 access token 要帶 audience `apikeymgmt-api`。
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
   > **D. access token 內容**
   >
   > | claim | 內容 | 誰需要 |
   > |:------|:-----|:-------|
   > | `sub` | 使用者或 client 的固定識別碼，1 到 200 字元 | 全部 |
   > | `role` | 下列角色之一，可為陣列 | 全部 |
   > | `tenantId` | 單一字串 | 租戶管理員、API 消費者 |
   > | `consumerId` | 單一字串 | API 消費者 |
   > | `exp` | 到期時間 | 全部 |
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
   > **請回覆**：issuer 網址、各 client 的 id 與 secret（以機密管理工具傳遞，不要用聊天或 email）、claim 的實際名稱（若不是上表名稱）、是否要求特定 scope 參數。

   成功：收到上述回覆。`tenantId` 與 `consumerId` 是本系統產生的 ID；首次部署時先只指派平台與安全管理員，租戶建立後再補。

2. **取一張系統帳號權杖並檢查內容。**

   ```bash
   curl -sS <issuer>/.well-known/openid-configuration | python3 -c 'import sys,json;d=json.load(sys.stdin);print(d["issuer"]);print(d["token_endpoint"])'
   read -rs CLIENT_SECRET      # 貼上 KeyValidator client 的 secret
   TOKEN=$(curl -sS <token 端點> -d grant_type=client_credentials -d client_id=<KeyValidator client id> \
     --data-urlencode "client_secret=$CLIENT_SECRET" \
     | python3 -c 'import sys,json;print(json.load(sys.stdin)["access_token"])')
   printf '%s' "$TOKEN" | python3 -c 'import sys,json,base64;p=sys.stdin.read().split(".")[1];c=json.loads(base64.urlsafe_b64decode(p+"=="));print(json.dumps({k:c.get(k) for k in ("iss","aud","sub","role","exp","iat")},indent=1))'
   ```

   成功：`iss` 與第一行印出的 issuer 完全相同；`aud` 含 `apikeymgmt-api`；`sub` 有值；`role` 裡本系統的角色只有 `KeyValidator`；`exp` 減 `iat` 不超過 1800。任一不符，把輸出（不含權杖本身）回給 IdP 管理員。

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

6. **在維護時段開始時更新 Secret。**

   ```bash
   kubectl -n apikeymgmt patch secret apikeymgmt-api --type json -p '[{"op":"remove","path":"/data/Jwt__SigningKey"}]'
   read -rs VALUE      # 貼上管理介面的 client secret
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

   成功：兩個 `successfully rolled out`。API 連不到 IdP 時新 Pod 不會就緒，舊 Pod 繼續服務；日誌有 Warning。先查 `Jwt__Authority` 與網路。滾動更新期間新舊 Pod 並存，兩種權杖都可能偶爾回 401。

8. **請所有系統呼叫者改用 IdP 權杖。** Gateway 依 [SOP-04](sop-04-gateway-integration.md)。成功：各呼叫者回報呼叫結果不再是 401。

9. **驗證人員登入。** 四種角色各請一人登入 `https://<管理介面網域>`。成功：右上角顯示對應的角色名稱，看不到超出權限的選單。

10. **更新團隊管理者。** 團隊管理者以 `sub` 記錄，換 IdP 後 `sub` 通常不同。請每位管理者登入後按「複製我的識別碼」交給平台管理員，到「團隊」頁更新管理者名單。成功：管理者能在自己的團隊操作。

11. **刪除舊金鑰。** 全部驗收通過後，把機密管理工具裡的舊 `Jwt__SigningKey` 標記停用。

## 驗收

- [ ] `/health/ready` 回 `200`。
- [ ] 四種人員角色都能登入，顯示名稱正確。
- [ ] 沒有角色的帳號登入時顯示「這個帳號沒有可使用管理介面的角色」。
- [ ] `KeyValidator` 權杖呼叫 validate-key 回 `200`。
- [ ] 用舊的對稱金鑰簽的權杖呼叫任一 API 回 `401`。
- [ ] 登入畫面只有「以公司帳號登入」，沒有貼 JWT 的欄位。
- [ ] `apikeymgmt-api` Secret 沒有 `Jwt__SigningKey`。

## 出問題時

- **停下來**：步驟 6 之前停止不影響服務。步驟 7 卡住時舊 Pod 仍在服務，但不要讓它長時間停在這個狀態（舊 Pod 一旦重啟就會讀到新的 Secret 而起不來）。
- **退回原狀**：把 overlay 的 `Jwt__Authority`、`Jwt__Audience`、`NUXT_OIDC_*`、`NUXT_APP_ORIGIN` 移除，放回舊金鑰，並**移除管理介面的 client secret**（沒有 issuer 卻留著 secret，管理介面會拒絕啟動）：

  ```bash
  read -rs VALUE      # 貼上舊的簽章金鑰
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
| 結果（完成／退回，原因） | |
