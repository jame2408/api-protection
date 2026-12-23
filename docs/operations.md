# 維運手冊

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

發佈失敗 5 次的事件設有 `DeadLetteredAt`。背景工作每小時逐筆重試，成功即填 `ProcessedAt`；
進死信滿 7 天後停止，記一筆 Error，並在 `LastError` 前加上 `[abandoned] `。
payload 超過 8 MiB 的事件一開始就是這個狀態。

查詢尚未送出的死信：

```sql
SELECT "Sequence", "EventId", "EventType", "DeadLetteredAt", "Attempts", "LastError"
FROM "OutboxMessages"
WHERE "ProcessedAt" IS NULL AND "DeadLetteredAt" IS NOT NULL
ORDER BY "Sequence";
```

排除原因後，讓已放棄的事件重新進入每小時重試（payload 超限者重送不會成功，不要套用）：

```sql
UPDATE "OutboxMessages"
SET "DeadLetteredAt" = now(), "LastError" = NULL
WHERE "EventId" = '<event id>' AND "ProcessedAt" IS NULL;
```
