# SOP-05 機密與 pepper 保管

做完會得到：pepper 有兩份可用且核對過的副本，其他機密知道怎麼換、換了影響誰。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 資安（保管）、平台維運（執行） |
| 何時做 | 首次部署；每季核對；機密疑似外洩；有權讀取機密的人員離職或調職；依[密碼學與金鑰清冊](../standards/cryptography.md#金鑰與機密)的週期更換 |
| 需要的權限 | 機密管理工具；`apikeymgmt` namespace 的 Secret 讀寫；要換的服務（資料庫、Redis、RabbitMQ、IdP）的管理權限 |
| 需要誰配合 | IdP 管理員、資料庫管理者 |

**pepper**（`ApiKeyHashing__Pepper`）是系統保存金鑰雜湊時混入的秘密值。它遺失，或沒有照「更換 pepper」就改掉，**所有已發出的 Bearer 金鑰立刻全部驗證失敗**。簽章金鑰不受影響。背景見[機密](../operations.md#機密)。

## 開始前確認

- [ ] 已指定兩位保管人（不同的人），姓名記在內部的權限清冊，不寫進版本庫。
- [ ] 有一個機密管理工具，存取有紀錄。
- [ ] 離線副本的存放處已決定，且和資料庫備份**不在同一個地方、不由同一組權限開啟**。

## 步驟

只做需要的那一節。

### 產生 pepper（首次部署）

1. 在一台可信任的工作機執行 `openssl rand -base64 32`。成功：一行 44 字元的文字。
2. 立刻存進機密管理工具。名稱註明環境與啟用日期，並註明「要更換請照 SOP-05」。
3. 做一份離線副本（紙本密封或加密的離線媒體），交兩位保管人存放。
4. 依下一節步驟 2 核對兩份副本，指紋相同才繼續，並記下指紋。首次部署時叢集裡還沒有 Secret，等 [SOP-01](sop-01-first-deployment.md) 步驟 5 建立後，再做步驟 1 核對叢集內的值。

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

### 更換 pepper（建議每兩年，或疑似外洩時）

系統可以同時接受新舊兩個 pepper：新金鑰用新的，舊金鑰照常可用。舊金鑰**不會自動轉換**，要由使用方各自換過，所以整個過程會持續數週到數月。

開始前：

- [ ] 沒有另一次更換正在進行（`kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep 'PreviousPepper'` 沒有輸出）。系統只能同時接受兩個。
- [ ] 依「核對副本」確認三個指紋相同。
- [ ] 已通知所有租戶管理員，並約定完成期限。

1. **產生新的 pepper** 並完成雙重保存，照「產生 pepper」步驟 1 至 3。**舊的副本留著，不要覆蓋。**
2. **同時設定新舊兩個，再重啟。** 兩個鍵要在同一次更新；只換 `Pepper` 就重啟會讓所有金鑰失效。

   ```bash
   OLD=$(kubectl -n apikeymgmt get secret apikeymgmt-api -o jsonpath='{.data.ApiKeyHashing__Pepper}' | base64 -d)
   read -rs NEW          # 貼上新的 pepper
   printf '%s' "$OLD" | openssl dgst -sha256     # 要等於紀錄裡的舊指紋
   printf '%s' "$NEW" | openssl dgst -sha256     # 要等於新副本的指紋
   printf '{"stringData":{"ApiKeyHashing__Pepper":"%s","ApiKeyHashing__PreviousPepper":"%s"}}' "$NEW" "$OLD" > patch.json
   kubectl -n apikeymgmt patch secret apikeymgmt-api --type merge --patch-file patch.json
   rm patch.json; unset OLD NEW
   kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
   ```

   **重啟完成之前，請大家不要建立或輪替金鑰**：還沒重啟的副本不認得用新 pepper 建立的金鑰。

   成功：`successfully rolled out`，舊的 canary 金鑰仍回 `"valid":true`（[SOP-01](sop-01-first-deployment.md) 步驟 18）。新 Pod 起不來、日誌提到 `PreviousPepper` 時，多半是兩個值相同或格式不對；舊 Pod 仍在服務，修正 Secret 後再重啟。
3. **換掉 canary 金鑰。** 依 SOP-01 步驟 17 第 4、5 項建一把新的（名稱要不同），驗證成功後更新機密管理工具，再撤銷舊的。記下新金鑰的 ID，下一步要用。
4. **請各租戶換掉 Bearer 金鑰。** 離到期還久的用「輪替」，快到期的建立新金鑰，步驟都在 [SOP-13](sop-13-api-consumer-onboarding.md) 步驟 8。查還剩多少，由資料庫管理者執行：

   ```sql
   SELECT t."Name" AS tenant, count(*) AS keys_left
   FROM "ApiKeys" k JOIN "Tenants" t ON t."Id" = k."TenantId"
   WHERE k."CredentialType" = 'Bearer' AND k."Status" NOT IN ('Revoked', 'Expired') AND k."ExpiresAt" > now()
     AND k."PepperVersion" IS DISTINCT FROM (SELECT "PepperVersion" FROM "ApiKeys" WHERE "Id" = '<步驟 3 的新金鑰 ID>')
   GROUP BY t."Name" ORDER BY keys_left DESC;
   ```

   `GET /api/v1/admin/pepper-usage`（平台或安全管理員的權杖）會回同樣的數字，欄位是 `keysNotOnCurrentPepper`。包含暫停與鎖定中的金鑰：不處理它們，之後恢復也不能用。
5. **移除舊的 pepper。** 上面的查詢沒有任何列之後才做。還有剩而且期限已到時，由資安負責人決定；**移除後剩下的金鑰立刻失效**。

   ```bash
   kubectl -n apikeymgmt patch secret apikeymgmt-api --type json -p '[{"op":"remove","path":"/data/ApiKeyHashing__PreviousPepper"}]'
   kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
   ```

   成功：新 Pod 的日誌沒有 `PreviousPepper` 警告，新的 canary 金鑰回 `"valid":true`。
6. **舊 pepper 的副本先不要銷毀。** 還原更換之前或更換期間的備份時還要用（[SOP-06](sop-06-backup-restore-drill.md)）。等那些備份都過了保留期限，再銷毀所有副本並記錄日期。
7. 重做「核對副本」，把新指紋寫進紀錄，並立刻做一次新的備份。

**中途要停下來**：維持兩個都設著就好，金鑰都能用。要換回去時，把兩個值對調再重啟：`Pepper` 放舊的，`PreviousPepper` 放新的。

### 絕對不要做

- 不要只換 `ApiKeyHashing__Pepper` 就重啟。唯一的例外是資安負責人決定讓所有金鑰立即失效（「pepper 疑似外洩」步驟 4）。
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

**Secret 由外部機密管理工具同步時，要改工具裡的值**，直接改叢集會被蓋回去；「更換 pepper」的兩個鍵也一樣，確認兩個都同步到叢集之後才重啟。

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
| API 叢集內憑證（`apikeymgmt-api-tls`）與其 CA | 見[API 內建 HTTPS](../operations.md#api-內建-https) | 更新憑證無中斷；換 CA 要先讓所有呼叫端信任新的 |

機密已外洩時，除了換值還要依 [SOP-09](sop-09-credential-leak.md) 清查。

### pepper 疑似外洩

1. 通知資安負責人，依 [SOP-09](sop-09-credential-leak.md#保全證據) 保全證據。
2. 收回外洩途徑的存取權，查資料庫與備份的存取紀錄，判斷資料庫是否也可能外洩或被改寫。
3. 依結果處理：

   | 情況 | 處理 |
   |:-----|:-----|
   | 只有 pepper 外洩 | 對方仍無法使用任何金鑰。照「更換 pepper」有計畫地換掉，並縮短完成期限 |
   | pepper 與資料庫內容都外洩 | 金鑰是夠長的隨機值，仍然推不回原文，但已沒有第二道保護。照「更換 pepper」盡快完成 |
   | 對方可能**寫得進**資料庫 | 他能自己塞入有效的金鑰。由資安負責人決定是否讓舊 pepper 立即失效（下一步） |

4. **讓舊 pepper 立即失效**：只更新 `ApiKeyHashing__Pepper`，**不設** `PreviousPepper`，然後重啟。**所有 Bearer 金鑰立刻失效**，要先安排每個使用團隊重新建立金鑰，並通知 Gateway 團隊清除快取。對方加進去的簽章金鑰不受 pepper 影響，要另外比對稽核找出沒有「建立金鑰」紀錄的金鑰並撤銷。

### 人員離職或調職時

1. 列出此人能讀取的機密與權限（IdP 角色、叢集、機密管理工具、資料庫、備份儲存）。
2. 請 IdP 管理員停用帳號或移除角色，接著在「安全事件」頁對他的識別碼（`sub`）按「強制登出」。只停用帳號時，已發出的權杖在到期前仍有效。
3. 收回叢集、機密管理工具、資料庫、備份儲存的權限。
4. 依上表換掉此人**實際讀過**的密碼與 secret。讀過 pepper 時，先確認他不再能取得資料庫與備份，再由資安負責人決定要不要排入「更換 pepper」。
5. 此人是團隊管理者時，平台管理員到「團隊」頁更新管理者名單。
6. 此人經手過完整 API 金鑰時，請負責團隊在管理介面「輪替」那些金鑰。
7. 在「稽核」頁以「執行者 ID」查此人最近的操作。
8. 此人是 pepper 保管人時，指定新保管人、收回離線副本，並重做「核對副本」。

## 驗收

- [ ] 核對副本：三個指紋相同。
- [ ] 更換 pepper：查詢沒有剩餘金鑰，`PreviousPepper` 已移除；或已記下完成期限。
- [ ] 換過的機密：API 與管理介面就緒，canary 金鑰驗證 `"valid":true`，管理介面可登入。
- [ ] 舊值已在來源端（資料庫、IdP、RabbitMQ）作廢。
- [ ] 工作機沒有留下含機密的檔案。

## 出問題時

- **停下來**：換值但還沒重啟時，服務仍用舊值；此時把 Secret 改回舊值即可。
- **退回原狀**：用「更新單一 Secret 鍵」寫回舊值並重啟；來源端若已作廢舊值，改回舊密碼。
- **pepper 指紋不符或遺失**：不要重啟任何 API Pod（執行中的 Pod 還持有原本的值）。先確認是不是正在更換 pepper：那時叢集的值本來就和舊紀錄不同。確定不是，就立刻用任一份正確副本寫回 Secret，核對指紋後才重啟。所有副本與執行中的值都沒有時，金鑰全部要重發，通報資安負責人。
- **找誰**：資安負責人。

## 紀錄

| 欄位 | 內容 |
|:-----|:-----|
| 日期 | |
| 執行人、覆核人 | |
| 做了什麼（產生／核對／更換 pepper／輪換哪一項／離職處理） | |
| pepper 指紋（目前；更換期間另記舊的） | |
| 更換 pepper：開始日、移除舊 pepper 日、最早可銷毀舊副本的日期 | |
| 離線副本存放位置代號 | |
| 結果 | |
