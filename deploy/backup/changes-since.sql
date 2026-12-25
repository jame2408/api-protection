-- 列出某時間之後的管理操作，用來在還原後補做（docs/operations.md「備份與還原」）。
-- 對「還讀得到的舊資料庫」執行，時間用 restore.sh 印出的 data ends at：
--   psql -X -v since='2026-01-01T00:00:00Z' --csv -f changes-since.sql > changes.csv
-- 舊資料庫讀不到時，改查定期匯出到外部的稽核檔。
SELECT "OccurredAt",
       CASE
           WHEN "Action" IN ('KEY_REVOKED', 'KEY_SUSPENDED', 'KEY_LOCKED', 'TENANT_SUSPENDED', 'SCOPE_DISABLED',
                             'ACCESS_GRANT_REVOKED', 'USER_SIGNED_OUT') THEN '1 開放流量前必須補做'
           WHEN "Action" IN ('POLICY_UPDATED', 'PLATFORM_SETTINGS_CHANGED', 'SECURITY_ALERT_SETTINGS_CHANGED',
                             'SCOPE_OWNER_CHANGED', 'SCOPE_SIGNATURE_REQUIREMENT_CHANGED', 'TEAM_ADMINS_CHANGED',
                             'DETECTION_RULE_CREATED', 'DETECTION_RULE_UPDATED', 'DETECTION_RULE_TOGGLED')
               THEN '2 盡快補做'
           WHEN "Action" IN ('KEY_CREATED', 'KEY_ROTATION_INITIATED') THEN '3 新金鑰已不存在，通知使用方重新申請'
           ELSE '4 視需要'
       END AS "Priority",
       "Action", "TenantId", "ResourceType", "ResourceId", "ActorId", "Reason", "SnapshotAfter"
FROM "AuditEntries"
WHERE "OccurredAt" > :'since'::timestamptz
ORDER BY "Priority", "OccurredAt";
