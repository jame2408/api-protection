# 維運手冊

## 部署形態（ADR-034）

API、管理介面、migration 各是一個 image；PostgreSQL、RabbitMQ、Redis 視為外部服務。

- migration 以獨立的 Job 用資料表擁有者帳號執行，API 啟動時不遷移，執行期帳號不需要 DDL 權限。
- 機密只以 Secret 名稱引用，清單與 image 不含任何值。
- `/api/internal/*` 與 `/internal/*` 只供叢集內部呼叫（Gateway、內部自動化），**不得經由 Ingress 對外**。
  對外開放 API 時，Ingress 只放行 `/api/v1/`。
- `/health/live` 只代表行程存活；`/health/ready` 只檢查資料庫。RabbitMQ 或 Redis 故障時驗證仍能服務，
  所以不影響 ready。兩者匿名，回應只有狀態字樣。

## 可信代理與反向代理

管理介面的請求由它的伺服器轉送，API 看到的連線端是代理，稽核紀錄的 `sourceIp` 會是代理位址。

- `ForwardedHeaders:KnownNetworks`（CIDR 陣列，環境變數 `ForwardedHeaders__KnownNetworks__0`、`__1`…）未設定時不讀任何
  轉送標頭。
- 設定後只處理 `X-Forwarded-For`，且只在直接連線來自這些網段時採用，最多回推兩跳（Ingress → 管理介面 → API），每一跳
  都須在網段內。兩跳的位址（管理介面 Pod 網段與 Ingress 網段）都要列入。
- 網段只列代理實際所在的範圍。範圍內的任何呼叫端都能自行指定來源位址；特別是直接呼叫 API 的內部服務若落在網段內，
  它送的 `X-Forwarded-For` 會被採信。
- 寫法須是網路位址加前綴長度（`10.1.0.0/16`，單一位址寫 `/32`），不合法時啟動失敗。
- validate-key 的 IP 白名單比對請求 body 的 `sourceIp`，與此設定無關。
- 放在管理介面前面的反向代理或 Ingress 必須保留原始 `Host` 標頭，否則狀態變更請求的 `Origin` 檢查會失敗。

## 啟動必要設定

下列任一缺漏或格式錯誤，服務拒絕啟動，錯誤訊息只列鍵名、不含值。環境變數以 `__` 取代 `:`。

| 鍵 | 格式 |
|:---|:-----|
| `ConnectionStrings:Default` | PostgreSQL 連線字串（需含 Host） |
| `Redis:ConnectionString` | Redis 連線設定字串 |
| `RabbitMq:Host` | amqp URI |
| `ApiKeyHashing:Pepper` | Base64，解碼後至少 32 bytes |
| `Jwt:SigningKey` | Base64，解碼後至少 32 bytes |

`Notifications:WebhookUrl` 為選填；有值時須是絕對 http(s) URL，否則啟動失敗。未設定時啟動記一筆 Warning，通知只寫日誌，其中 Critical 以 Error 等級記錄。webhook 送出失敗時：鎖定相關的 Critical 通知每 30 秒再試；金鑰洩漏通知走 consumer 重試，耗盡後進 `_error` 佇列；其餘只記一筆 Error。

## Scope 登錄

`ScopeRegistry:Scopes`（字串陣列，環境變數 `ScopeRegistry__Scopes__0`、`__1`…）列出可指派給金鑰的 scope，依 PRD R-GOV-03。服務啟動時在接請求前寫入尚未存在的項目，多個實例同時啟動不會衝突。

- 每項去空白後須為 1 至 200 字元，否則拒絕啟動，訊息指出索引。寫成單一字串（漏寫索引）同樣拒絕啟動。
- 有設定項目時，資料庫須可連線且已套用 migration，否則啟動失敗。
- 只新增不刪除：從設定移除不會影響資料表與既有金鑰。要停用某個 scope 需直接處理 `ScopeRegistry` 資料表，之後新金鑰才無法選用它。
- 未設定且資料表為空時，啟動記一筆 Warning，此時無法建立任何金鑰。

## 死信

系統有兩處死信，處理方式不同。

### 消費端：RabbitMQ 的 `_error` 佇列

consumer 連同首次投遞共試 5 次（間隔約 2s／10s／30s／60s），仍失敗就把訊息移到
`audit-domain-event_error` 或 `monitoring-domain-event_error`。系統不會自動重送。

1. 從應用程式 Error 日誌找出失敗原因並修復。
2. 啟用 shovel 外掛（每個 broker 一次）：`rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management`。
3. 開 management UI，進入 Queues → `<name>_error` → Move messages，Destination queue 填去掉 `_error` 的佇列名。
4. 確認 `_error` 佇列清空、原佇列沒有訊息再次進入 `_error`。

consumer 以 eventId 去重，重送已處理過的訊息不會重複生效。

### 發佈端：`OutboxMessages` 資料表

發佈失敗 5 次的事件設有 `DeadLetteredAt`。背景工作每小時逐筆重試（broker 連不上時每分鐘再看一次），成功即填 `ProcessedAt`；
進死信滿 7 天後停止，記一筆 Error，並在 `LastError` 前加上 `[abandoned] `。
payload 超過 8 MiB 的事件一開始就是這個狀態。

清理工作每日執行：已送出（含從死信補送成功）的事件保留 `Retention:Days`（預設 30 天）；標記
`[abandoned]` 的事件自進死信起保留 `Retention:AbandonedDays`（預設 90 天），到期刪除。要處理的須在此之前處理。

查詢尚未送出的死信：

```sql
SELECT "Sequence", "EventId", "EventType", "DeadLetteredAt", "Attempts", "LastError"
FROM "OutboxMessages"
WHERE "ProcessedAt" IS NULL AND "DeadLetteredAt" IS NOT NULL
ORDER BY "Sequence";
```

排除原因後，讓已放棄的事件重新進入每小時重試。payload 超限者重送不會成功；升級時因推不出 `TenantId` 而放棄的
舊事件，消費端同樣收不下。這兩種都不要套用：

```sql
UPDATE "OutboxMessages"
SET "DeadLetteredAt" = now(), "LastError" = NULL
WHERE "EventId" = '<event id>' AND "ProcessedAt" IS NULL;
```

## 套用 migration

`dotnet ef` 只需要 `ConnectionStrings:Default`，不需要 Redis、RabbitMQ、金鑰等執行期設定。以擁有者帳號執行：

```bash
ConnectionStrings__Default="<擁有者連線字串>" \
  dotnet ef database update --project backend/src/Infrastructure --startup-project backend/src/Host
```

來源與 Host 相同：`appsettings.json`、`appsettings.<環境>.json`、user-secrets（僅 Development）、環境變數。
注意 `dotnet ef` 在未設 `ASPNETCORE_ENVIRONMENT` 時視為 Development；正式環境請明確設定，或如上直接給環境變數。

## 資料庫帳號

審計記錄的不可竄改靠 `AuditEntries` 上的 trigger（擋 `UPDATE`、`DELETE`、`TRUNCATE`）。資料表擁有者可以停用或
移除 trigger，所以執行期帳號：

- 不應是任何資料表的擁有者。migration 用另一個擁有者帳號執行。
- 不應具有 `TRUNCATE`、`TRIGGER` 權限，也不應是 superuser（superuser 可用 `session_replication_role` 繞過 trigger）。
