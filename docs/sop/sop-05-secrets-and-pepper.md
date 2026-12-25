# SOP-05 機密與 pepper 保管

做完會得到：pepper 有兩份可用且核對過的副本，其他機密知道怎麼換、換了影響誰。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 資安（保管）、平台維運（執行） |
| 何時做 | 首次部署；每季核對；機密疑似外洩；有權讀取機密的人員離職或調職；依[密碼學與金鑰清冊](../standards/cryptography.md#金鑰與機密)的週期更換 |
| 需要的權限 | 機密管理工具；`apikeymgmt` namespace 的 Secret 讀寫；要換的服務（資料庫、Redis、RabbitMQ、IdP）的管理權限 |
| 需要誰配合 | IdP 管理員、資料庫管理者 |

**pepper**（`ApiKeyHashing__Pepper`）是系統保存金鑰雜湊時混入的秘密值。它遺失或改變，**所有已發出的 API 金鑰立刻全部驗證失敗，無法補救**。背景見[機密](../operations.md#機密)。

## 開始前確認

- [ ] 已指定兩位保管人（不同的人），姓名記在內部的權限清冊，不寫進版本庫。
- [ ] 有一個機密管理工具，存取有紀錄。
- [ ] 離線副本的存放處已決定，且和資料庫備份**不在同一個地方、不由同一組權限開啟**。

## 步驟

只做需要的那一節。

### 產生 pepper（只在首次部署做一次）

1. 在一台可信任的工作機執行 `openssl rand -base64 32`。成功：一行 44 字元的文字。
2. 立刻存進機密管理工具（名稱註明環境與「不可更換」）。
3. 做一份離線副本（紙本密封或加密的離線媒體），交兩位保管人存放。
4. 依下一節核對兩份副本與叢集內的值。三個指紋相同才算完成。

### 核對副本（每季一次，不顯示內容）

**指紋**是機密經 SHA-256 運算後的結果：可以比對是否相同，不能反推內容，可以寫進紀錄。

1. 叢集內正在使用的值：

   ```bash
   kubectl -n apikeymgmt get secret apikeymgmt-api -o jsonpath='{.data.ApiKeyHashing__Pepper}' | base64 -d | openssl dgst -sha256
   ```

2. 機密管理工具的值與離線副本，各做一次：

   ```bash
   read -rs PEPPER        # 貼上或鍵入後按 Enter，畫面不顯示
   printf '%s' "$PEPPER" | openssl dgst -sha256
   unset PEPPER
   ```

3. 成功：三個指紋完全相同，並與上次紀錄相同。不同時：叢集的值與紀錄相符，就重做壞掉的副本；叢集的值變了，**停止任何重啟與部署**，依「出問題時」處理。

### 絕對不要做

- 不要重新產生或「輪換」pepper。沒有換 pepper 而保留金鑰的方法。
- 不要把 pepper 放進版本庫、聊天、工單、日誌、資料庫備份的同一個儲存位置。
- 不要對 `apikeymgmt-api` Secret 用「整份重建」的方式更新。改單一鍵用下面的方法。

### 更新單一 Secret 鍵（其他機密共用的做法）

```bash
read -rs VALUE        # 貼上新值，畫面不顯示
printf '{"stringData":{"<鍵名>":"%s"}}' "$VALUE" > patch.json
kubectl -n apikeymgmt patch secret <Secret 名稱> --type merge --patch-file patch.json
rm patch.json; unset VALUE
kubectl -n apikeymgmt rollout restart deployment/<apikeymgmt-api 或 apikeymgmt-web>
kubectl -n apikeymgmt rollout status deployment/<同上>
```

成功：`patched` 與 `successfully rolled out`。新值在重啟後才生效。值含 `"` 或 `\` 時要先跳脫。做之前先把舊值留在機密管理工具（舊版本），直到驗證完成。

### 其他機密的輪換

每次只換一項，換完驗證 canary 金鑰（[SOP-01](sop-01-first-deployment.md) 步驟 18）與管理介面登入，再換下一項。安排在低流量時段。

| 機密（Secret／鍵） | 順序 | 影響 |
|:-------------------|:-----|:-----|
| 執行期資料庫密碼（`apikeymgmt-api`／`ConnectionStrings__Default`） | 資料庫 `\password apikeymgmt_app` → 立刻更新 Secret 並重啟 API | 改密碼到重啟完成之間，新建連線會失敗，部分請求回 503 |
| 擁有者資料庫密碼（`apikeymgmt-migration`／`ConnectionStrings__Default`） | 資料庫改密碼 → 更新 Secret（不必重啟）→ 更新備份排程使用的密碼 | 沒更新備份排程，備份會失敗 |
| Redis 密碼（`apikeymgmt-api`／`Redis__ConnectionString`） | 服務支援兩組密碼時：加新的 → 更新並重啟 → 刪舊的；不支援時改完立刻重啟 | 不支援兩組密碼時，重啟前用量統計中斷 |
| RabbitMQ（`apikeymgmt-api`／`RabbitMq__Host`） | 建第二個帳號（相同權限）→ 更新並重啟 → 刪舊帳號 | 無中斷。密碼錯誤時事件堆在資料庫等待重送 |
| 通知 webhook（`apikeymgmt-api`／`Notifications__WebhookUrl`） | 接收端建新網址 → 更新並重啟 → 停舊網址 | 依 [SOP-07](sop-07-monitoring-and-notification.md) 實際觸發一次通知驗收 |
| 管理介面 session 密碼（`apikeymgmt-web`／`NUXT_SESSION_PASSWORD`，至少 32 字元） | `openssl rand -base64 48` → 更新並重啟管理介面 | **所有使用者要重新登入** |
| 管理介面 OIDC secret（`apikeymgmt-web`／`NUXT_OIDC_CLIENT_SECRET`） | IdP 產生新 secret → 更新並重啟管理介面 | IdP 不支援新舊並存時，重啟完成前無法登入 |
| 系統帳號的 client secret（由各呼叫者保管） | IdP 產生新 secret → 呼叫者換用 → IdP 刪舊的 | 不支援並存時，該系統換好前呼叫失敗；Gateway 失敗代表所有 API 請求被拒 |
| 對稱簽章金鑰（`apikeymgmt-api`／`Jwt__SigningKey`，未接 IdP 的環境） | 約好維護時段 → `openssl rand -base64 32` → 更新並重啟 → 簽發端同時換 | **所有舊權杖立即失效**。建議改接 IdP（[SOP-02](sop-02-identity-provider.md)） |

機密已外洩時，除了換值還要依 [SOP-09](sop-09-credential-leak.md) 清查。

### pepper 疑似外洩

1. 通知資安負責人。
2. 確認資料庫與備份檔沒有一起外洩。只有 pepper 外洩時，攻擊者仍無法使用任何金鑰。
3. 收回外洩途徑的存取權，查資料庫與備份的存取紀錄。
4. 資料庫內容也外洩時，由資安負責人決定是否換 pepper 並重發所有金鑰。**換 pepper 會讓全部金鑰失效**，要先安排每個使用團隊重新建立金鑰。

### 人員離職或調職時

1. 列出此人能讀取的機密與權限（IdP 角色、叢集、機密管理工具、資料庫、備份儲存）。
2. 請 IdP 管理員停用帳號或移除角色，接著在「安全事件」頁對他的識別碼（`sub`）按「強制登出」。只停用帳號時，已發出的權杖在到期前仍有效。
3. 收回叢集、機密管理工具、資料庫、備份儲存的權限。
4. 依上表換掉此人**實際讀過**的密碼與 secret。pepper 不換；確認此人不再能取得資料庫內容。
5. 此人是團隊管理者時，平台管理員到「團隊」頁更新管理者名單。
6. 此人經手過完整 API 金鑰時，請負責團隊在管理介面「輪替」那些金鑰。
7. 在「稽核」頁以「執行者 ID」查此人最近的操作。
8. 此人是 pepper 保管人時，指定新保管人並重做「核對副本」。

## 驗收

- [ ] 核對副本：三個指紋相同。
- [ ] 換過的機密：API 與管理介面就緒，canary 金鑰驗證 `"valid":true`，管理介面可登入。
- [ ] 舊值已在來源端（資料庫、IdP、RabbitMQ）作廢。
- [ ] 工作機沒有留下含機密的檔案。

## 出問題時

- **停下來**：換值但還沒重啟時，服務仍用舊值；此時把 Secret 改回舊值即可。
- **退回原狀**：用「更新單一 Secret 鍵」寫回舊值並重啟；來源端若已作廢舊值，改回舊密碼。
- **pepper 指紋不符或遺失**：不要重啟任何 API Pod（執行中的 Pod 還持有原本的值）。立刻用任一份正確副本寫回 Secret，核對指紋後才重啟。所有副本與執行中的值都沒有時，金鑰全部要重發，通報資安負責人。
- **找誰**：資安負責人。

## 紀錄

| 欄位 | 內容 |
|:-----|:-----|
| 日期 | |
| 執行人、覆核人 | |
| 做了什麼（產生／核對／輪換哪一項／離職處理） | |
| pepper 指紋（核對時） | |
| 離線副本存放位置代號 | |
| 結果 | |
