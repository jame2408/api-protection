# SOP-07 監控與通知

做完會得到：資安告警會送到人手上，服務異常會由監控系統告警，而且兩條路都實際觸發驗證過。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運（資安決定收件人） |
| 何時做 | 首次部署後、流量進來前；更換通知接收端或監控系統時；每季重做步驟 8 至 10 |
| 需要的權限 | `apikeymgmt` namespace 管理權限、監控系統（Prometheus、Alertmanager）設定權限、管理介面的 `SecurityAdmin`（安全管理員） |
| 需要誰配合 | 資安、監控系統管理者 |

有兩條通知路徑：API 直接送 **webhook**（收到 HTTP POST 就代表有事件）；Prometheus 依**指標**告警。背景見[安全事件告警](../operations.md#安全事件告警)與[指標](../operations.md#指標)。

## 開始前確認

- [ ] 有一個能收 HTTPS POST 的接收端（聊天工具或值班系統的轉接服務）。
- [ ] 有 Prometheus（啟動參數含 `--web.enable-otlp-receiver`）或 OpenTelemetry Collector。
- [ ] 資安負責人在場或已書面指定收件人與代理人。
- [ ] 知道 overlay（部署設定目錄）的路徑。

## 步驟

1. **指定收件人與代理人。** 由資安負責人決定，填下表。每一類都要有收件人和代理人，不可填「大家」。收到後怎麼處理見 [SOP-08](sop-08-security-alert-handling.md)；標 ⚠ 的要能在 15 分鐘內有人處理。

   | 通知（`subject`） | `data.recipientRole` | 收件人 | 代理人 |
   |:------------------|:---------------------|:-------|:-------|
   | `安全事件告警：…`（五種） | `SecurityAdmin` | | |
   | `API key leaked` | `SecurityAdmin` 與 `Consumer` 各一則 | | |
   | ⚠ `Leaked key needs manual handling` | `SecurityAdmin` | | |
   | ⚠ `Rotating key was not locked`、`Automatic key lock failed` | `SecurityAdmin` | | |
   | `Lock target not found` | `SecurityAdmin` | | |
   | `Anomaly detected: <規則名稱>` | `SecurityAdmin` | | |
   | ⚠ `稽核紀錄被清除到超過保留期限`（`AUDIT_PURGE_OUTSIDE_RETENTION`） | `SecurityAdmin`，`tenantId` 是 `platform` | | |
   | `稽核保存期限已縮短`（`AUDIT_RETENTION_SHORTENED`） | 同上。要在下一次清理前確認，一小時內要有人看 | | |
   | `Audit log export completed` | 無（看 `data.requestedBy`） | | |
   | `API 金鑰即將到期：…`、`API 金鑰久未使用：…`（`data.type` 是 `KEY_EXPIRING`、`KEY_UNUSED`） | `TenantAdmin`，依 `tenantId` 分給該租戶 | | |
   | `API 金鑰已因久未使用暫停：…`（`KEY_SUSPENDED_UNUSED`） | 同上。服務可能已中斷，要能當天處理 | | |
   | Prometheus 告警（下述步驟 6） | 不適用 | | |

2. **準備接收端。** 通知是固定格式的 JSON，不是任何聊天工具的原生格式，需要時由轉接服務改寫：

   ```json
   {"tenantId":"platform","subject":"安全事件告警：猜測金鑰","message":"…",
    "data":{"type":"KEY_GUESSING","severity":"High","alertCount":"1","recipientRole":"SecurityAdmin",
            "alertId":"…","count":"55","target":"203.0.113.77"}}
   ```

   接收端要做到：5 秒內直接回 2xx（**回 3xx 轉址算失敗**）；能存放來源 IP 與使用者識別碼；容許重複收到；依 `data.recipientRole`（給 `Consumer` 的再依 `data.consumerId`）分派給步驟 1 的人。成功：用 `curl` 送一則上面的範例，指定的人收到。

3. **設定 webhook 網址。** 網址常含權杖，放在 Secret：鍵名 `Notifications__WebhookUrl`，Secret `apikeymgmt-api`。改單一鍵的指令見 [SOP-05](sop-05-secrets-and-pepper.md)，之後執行：

   ```bash
   kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
   kubectl -n apikeymgmt logs deployment/apikeymgmt-api | grep 'WebhookUrl'
   ```

   成功：`successfully rolled out`，最後一行指令沒有輸出。有 `is not set` 代表沒吃到設定，這時金鑰到期通知與自動暫停也都不會執行；有 `does not use TLS` 代表網址是 http，請改用 https。網址不是完整的 http(s) 時 API 啟動失敗。

4. **開啟指標匯出。** 在 overlay 的 `api-configmap-patch.yaml` 的 `data` 加（二擇一）：

   ```yaml
   # 直接送 Prometheus
   OTEL_EXPORTER_OTLP_ENDPOINT: "http://<prometheus 主機>:9090/api/v1/otlp"
   OTEL_EXPORTER_OTLP_PROTOCOL: "http/protobuf"
   # 或送 Collector（不必設 PROTOCOL）
   # OTEL_EXPORTER_OTLP_ENDPOINT: "http://<collector 主機>:4317"
   ```

   ```bash
   kubectl apply -k <overlay>
   kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
   ```

5. **確認指標進來了。** 等 2 分鐘（每 60 秒推送一次），在 Prometheus 查：

   ```bash
   curl -sG <prometheus 網址>/api/v1/query --data-urlencode 'query=apikeymgmt_validation_shed_total'
   ```

   成功：`result` 不是空陣列，且 `job` 是 `apikeymgmt-api`。空的：看 API 日誌與 Prometheus 是否收得到；接收端連不上不影響服務，所以不會有其他徵兆。

6. **匯入告警規則。** 規則檔是 `deploy/monitoring/prometheus-rules.yaml`。其中 `ApiKeyMgmtDeadLetterQueueNotEmpty` 需要 RabbitMQ 自己的指標：每台 broker 執行 `rabbitmq-plugins enable rabbitmq_prometheus`，並讓 Prometheus 抓取 `<RabbitMQ 主機>:15692/metrics/per-object`。在 Prometheus 查 `rabbitmq_queue_messages{queue=~"audit-.*"}` 有結果才算完成；沒有時這條規則永遠不會觸發，佇列要改為每天人工檢查（[SOP-12](sop-12-routine-maintenance.md) 第 3 項）。

   ```bash
   promtool check rules deploy/monitoring/prometheus-rules.yaml
   ```

   成功：`SUCCESS: <數量> rules found`。把檔案加入 Prometheus 的 `rule_files` 並重新載入。成功：Prometheus 的 Alerts 頁列出同樣數量的 `ApiKeyMgmt…`，狀態 `inactive`。`ApiKeyMgmtMetricsMissing` 是 `firing` 代表步驟 4、5 沒完成。

   **有 Grafana 時一併匯入儀表板**：Dashboards → New → Import → 上傳 `deploy/monitoring/grafana-dashboard.json`。Grafana 要先設好收指標的那個 Prometheus 資料來源，匯入後在儀表板上方的「資料來源」選它。成功：最上排「回報中的副本」等於部署的副本數（剛重啟或升版後約 5 分鐘內會把舊的也算進來，數字偏高是正常的），「最舊的未送出事件」有數字。全部空白時，先確認步驟 5，再看上方的「服務」是不是 `apikeymgmt-api`。

7. **設定 Alertmanager 路由。** 由監控系統管理者把 `severity="critical"` 與 `severity="warning"` 送到步驟 1 的收件人，然後送一則測試告警：

   ```bash
   amtool alert add alertname=ApiKeyMgmtTest severity=critical --alertmanager.url=<alertmanager 網址>
   ```

   成功：收件人收到 `ApiKeyMgmtTest`。沒收到就查路由，不要往下做。

8. **實際觸發一次資安通知。** 送 20 次假權杖，觸發「偽造登入權杖」告警。先依[從工作機呼叫 API](../operations.md#從工作機呼叫-api) 開 port-forward 並定義 `api` 指令（只打到一個 Pod，不影響使用者）：

   ```bash
   for i in $(seq 1 20); do api /api/v1/scopes -sS -o /dev/null -w '%{http_code} ' -H 'Authorization: Bearer sop07-test'; done; echo
   ```

   成功：印出 20 個 `401`；約 1 分鐘內收件人收到 `安全事件告警：偽造登入權杖`。通知內的來源 IP 是 port-forward 的位址。沒收到時：
   - 管理介面「安全告警」有沒有這筆：沒有，檢查「平台設定」→「安全事件告警」是否停用或門檻改過。
   - 有告警但沒通知：同一種告警兩則通知至少隔 5 分鐘，同一來源 60 分鐘內只通知一次。仍沒有就查 `kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep 'Webhook notification'`。訊息結尾的 `HTTP 302` 之類是接收端的回應；`SecureConnectionError` 是不信任接收端的憑證（私有 CA 見 [SOP-01](sop-01-first-deployment.md) 步驟 5）；`NameResolutionError` 是網域解析不到；`ConnectionError` 是連不上。

9. **結案測試告警。** 管理介面「安全告警」→ 該筆「結案」→ 結案說明填「SOP-07 通知測試」→「結案」。成功：它不再出現在「未結案」。停掉 port-forward。

10. **確認「通知送不出去」也有人知道。** 在非正式環境把 webhook 改成打不通的網址，重做步驟 8。成功：`apikeymgmt_notifications_failed_total` 大於 0，`ApiKeyMgmtNotificationsFailed` 變 `firing`，收件人透過 Alertmanager 收到。改回正確網址。沒有非正式環境時，由資安負責人決定是否在低流量時段做。

## 驗收

- [ ] 步驟 1 的表每列都有收件人與代理人。
- [ ] 資安通知實際收到。
- [ ] Alertmanager 測試告警實際收到。
- [ ] 規則檔的每一條都已載入，`ApiKeyMgmtMetricsMissing` 不是 `firing`。
- [ ] 通知失敗的告警測過（或資安負責人簽核不測）。
- [ ] 測試告警已結案。

## 出問題時

- webhook 或指標設定造成 API 起不來：把該鍵移除（或改回），重新 `rollout restart`。舊 Pod 在新 Pod 就緒前持續服務。
- 通知太多：不要停用規則，由 `PlatformAdmin`（平台管理員）在「平台設定」調高門檻或冷卻時間，並記錄原因。
- webhook 長時間不通：值班人員每天至少看兩次管理介面「安全告警」，直到修好。
- 找誰：監控系統管理者（Prometheus、Alertmanager）、接收端管理者、資安。

## 紀錄

| 欄位 | 值 |
|:-----|:---|
| 日期、執行人 | |
| 接收端（不寫權杖） | |
| 指標接收端 | |
| 資安通知測試：送出時間、收到時間、收到的人 | |
| Alertmanager 測試：收到的人 | |
| 未通過項目與追蹤單號 | |
