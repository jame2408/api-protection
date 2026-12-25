-- maintenance 情境：複製現有稽核並把時間往前推四年，讓背景清理有大量到期資料可刪；
-- 另讓約兩成金鑰進入到期通知範圍。
-- 欄位由系統目錄列出，稽核表加欄位時不必改這裡。
DO $$
DECLARE
    names text;
    exprs text;
BEGIN
    SELECT string_agg(quote_ident(column_name), ', ' ORDER BY ordinal_position),
           string_agg(CASE column_name
               WHEN 'EventId' THEN 'gen_random_uuid()'
               WHEN 'OccurredAt' THEN '"OccurredAt" - interval ''1460 days'''
               ELSE quote_ident(column_name) END, ', ' ORDER BY ordinal_position)
    INTO names, exprs
    FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = 'AuditEntries' AND is_identity = 'NO';

    EXECUTE format('INSERT INTO "AuditEntries" (%s) SELECT %s FROM "AuditEntries" WHERE "Action" <> ''AUDIT_PURGED''',
        names, exprs);
END;
$$;
SELECT count(*) AS expired FROM "AuditEntries" WHERE "OccurredAt" < now() - interval '1095 days';
UPDATE "ApiKeys" SET "ExpiresAt" = now() + interval '20 days'
WHERE "Status" = 'Active' AND "ExpiresAt" > now() + interval '200 days' AND hashtext("Id"::text) % 5 = 0;
