# SOP-03 系統帳號拆分

做完後，每個系統帳號只能呼叫自己用途的那一個端點，舊的全能角色 `System` 被拒絕。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運 |
| 何時做 | 升到含角色拆分的版本之後，環境裡還有帶 `System` 角色的權杖時 |
| 需要的權限 | `apikeymgmt` namespace 管理權限；查日誌與指標 |
| 需要誰配合 | IdP 管理員（或自簽權杖的簽發者）、Gateway 團隊、資安、其他系統呼叫者 |

| 新角色 | 唯一能呼叫的端點 | 給誰 |
|:-------|:-----------------|:-----|
| `KeyValidator` | `POST /api/internal/v1/validate-key` | Gateway |
| `LeakReporter` | `POST /internal/security/leaked-keys` | 洩漏掃描工具 |
| `KeyLocker` | `POST /internal/keys/{keyId}/lock` | 外部偵測系統（內建偵測引擎不經這個端點） |

三個新角色呼叫其他任何端點都得到 `403`。舊角色 `System` 等於三者相加。

**不能把新角色加到原本的 client 上。** 接 IdP 時，一個權杖只能有一個本系統認得的角色，同時有 `System` 與新角色（或兩個新角色）時整個權杖回 `401`，服務會中斷。一律另建 client，讓呼叫端換用。用對稱金鑰自簽權杖的環境不會擋下多個角色，由簽發者負責每張只簽一個。

## 開始前確認

- [ ] 部署中的版本支援三個新角色與設定 `Jwt__AcceptLegacySystemRole`。
- [ ] 指標已匯出到監控系統（[SOP-07](sop-07-monitoring-and-notification.md)），或 API 日誌有集中保存且能查詢。
- [ ] 已決定觀察期長度（步驟 7），由平台維運與資安共同決定。

## 步驟

1. **查舊角色是否還在用。** 監控系統查詢：

   ```promql
   sum(increase(apikeymgmt_auth_legacy_system_role_total[24h]))
   ```

   大於 0 代表有呼叫者還在用。查不到任何序列代表指標沒匯出，不能當成 0。

2. **列出是誰。** 每個呼叫者（權杖的 `sub`）在每個 API 副本第一次出現時記一筆 Warning，日誌含 `sub`，每個副本最多記 100 個。從集中日誌系統查含 `legacy System role` 的 Warning；沒有集中日誌時：

   ```bash
   kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --prefix --tail=-1 | grep 'legacy System role'
   ```

   啟動時那筆「仍接受舊角色」的警告不含呼叫者，不算。日誌只留現存 Pod 的；要重新列一次，先 `kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api`，等步驟 7 的期間後再查。

3. **做成盤點表。** 每個 `sub` 對到一個系統、負責團隊、它呼叫的端點。向 IdP 管理員要所有被指派 `System` 的 client 清單，和日誌的結果互相比對（很少執行的排程可能還沒出現在日誌裡）。成功：每個 `sub` 都有負責人。對不到人的 `sub` 交資安判斷是否為未授權使用（[SOP-09](sop-09-credential-leak.md)）。一個呼叫者用到兩種端點時，要為它建兩個 client，依端點使用不同權杖。

4. **另建 client。** 請 IdP 管理員依用途各建一個 client credentials client，audience `apikeymgmt-api`，各指派**一個**新角色（申請單格式見 [SOP-02](sop-02-identity-provider.md) 步驟 1 的 C 段）。用對稱金鑰自簽權杖的環境：請簽發者改簽 `role` 為新角色的權杖，`sub` 換成可辨識的新名稱。成功：依 SOP-02 步驟 2 解開權杖，`role` 只有該用途的新角色。

5. **換用前先試新權杖。** 下列呼叫不會改動金鑰；validate-key 那一個會留下一筆「API 金鑰驗證失敗」的安全事件，只試一兩次，不要反覆執行。先另開終端機 `kubectl -n apikeymgmt port-forward service/apikeymgmt-api 18080:8080`，依[從工作機呼叫 API](../operations.md#從工作機呼叫-api) 定義 `api` 指令，把新權杖放進 `TOKEN`，執行自己角色的那一個：

   ```bash
   # KeyValidator：預期 200，"valid":false、KEY_FORMAT_INVALID
   api /api/internal/v1/validate-key -s -w ' %{http_code}\n' -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
     -d '{"apiKey":"probe","sourceIp":"192.0.2.1","requestedScope":"probe:none","environment":"Production"}'
   # LeakReporter：預期 400 VALIDATION_ERROR
   api /internal/security/leaked-keys -s -w ' %{http_code}\n' -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{}'
   # KeyLocker：預期 400 VALIDATION_ERROR
   api /internal/keys/00000000-0000-0000-0000-000000000000/lock -s -w ' %{http_code}\n' -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{}'
   ```

   成功：得到預期結果。`400` 代表角色通過、只是內容空白。`403` 代表角色不對；`401` 代表權杖本身不合（多半是兩個角色並存）。再拿同一張權杖打另外兩個端點，應回 `403`。

6. **逐一換用，一次一個呼叫者。** 依序：洩漏掃描工具、外部偵測系統、Gateway。由負責團隊把 client id 與 secret 換成新的。每換一個，觀察 15 分鐘：該系統的呼叫沒有 `401`、`403`，安全事件頁沒有它的「登入權杖遭拒」或「角色不足」。失敗就請它換回舊 client（舊角色此時仍接受）。

7. **觀察期：確認舊角色歸零。** 觀察期至少要涵蓋呼叫週期最長的那個呼叫者（例如每週一次的掃描就超過 7 天），建議不少於 7 天。期末查：

   ```promql
   sum(increase(apikeymgmt_auth_legacy_system_role_total[7d]))
   ```

   成功：結果是 `0`（範圍換成實際觀察期）。不是 0：回步驟 2 找出是誰，換完後觀察期重新起算。

   **只有日誌、沒有指標時**：每個呼叫者在每個 Pod 只記一次，所以觀察期開始時要先執行 `kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api`，期末再用步驟 2 的方法查。成功：重啟之後的日誌沒有任何 `legacy System role`。沒有重啟過就看到「沒有新紀錄」不算數。日誌保存天數要比觀察期長。

8. **關閉舊角色。** 在 overlay 的 `api-configmap-patch.yaml` 加 `Jwt__AcceptLegacySystemRole: "false"`。值只能是 `true` 或 `false`，其他值 API 拒絕啟動。

   ```bash
   kubectl apply -k deploy/k8s/overlays/<環境名>
   kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
   ```

   成功：`successfully rolled out`。

9. **確認已拒絕。** 向舊 client 取一張仍帶 `System` 的權杖（自簽環境請簽發者簽一張測試用），呼叫步驟 5 的 validate-key。成功：`401`；管理介面「安全事件」頁出現「登入權杖遭拒」，原因「宣告不合規定」。同一來源 5 分鐘內 20 次以上會觸發「偽造登入權杖」告警：關閉後出現這個告警時，先檢查是不是漏換的呼叫者。

10. **停用舊 client。** 請 IdP 管理員停用（先不要刪除）所有指派 `System` 的 client。**從這一步起，不能再退回不認得新角色的舊版本**：舊版會拒絕所有新權杖，金鑰驗證全面中斷。要退版必須先重新啟用舊 client 並讓呼叫者換回去。

11. **刪除舊 client。** 再過一個觀察期沒有問題，且確定不會退回舊版，請 IdP 管理員刪除。

## 驗收

- [ ] 盤點表的每個呼叫者都已換成新 client。
- [ ] 每個新權杖只能呼叫自己的端點，另外兩個回 `403`。
- [ ] 觀察期內 `apikeymgmt_auth_legacy_system_role_total` 增加量為 0。
- [ ] `Jwt__AcceptLegacySystemRole` 為 `false`，帶 `System` 的權杖回 `401`。
- [ ] 啟動日誌沒有「仍接受舊角色」的警告。
- [ ] 舊 client 已停用。

## 出問題時

- **停下來**：步驟 8 之前任何時候都可停；舊角色仍有效，換過的與沒換的可以並存。
- **退回原狀**：步驟 8 之後有呼叫者被拒，把 overlay 改回 `Jwt__AcceptLegacySystemRole: "true"`（或移除該行），執行步驟 8 的三個指令；舊 client 已停用時請 IdP 管理員重新啟用。生效後舊權杖立即可用。
- **找誰**：被拒的系統找它的負責團隊；權杖內容問題找 IdP 管理員；來路不明的呼叫者找資安。

## 紀錄

| 欄位 | 內容 |
|:-----|:-----|
| 日期 | |
| 執行人 | |
| 版本 | |
| 盤點表（`sub`、系統、負責團隊、新 client id） | |
| 觀察期起訖與指標結果 | |
| 關閉舊角色的時間 | |
| 舊 client 停用與刪除日期 | |
