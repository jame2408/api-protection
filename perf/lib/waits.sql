-- 每 0.5 秒記一次資料庫在等什麼：變慢時才分得出是鎖、磁碟還是 CPU。輸出端關閉時 psql 自行結束。
SELECT to_char(clock_timestamp(), 'HH24:MI:SS.MS') AS at,
       coalesce(wait_event_type || ':' || wait_event, 'CPU') AS waiting_on,
       count(*) AS sessions,
       left(regexp_replace(min(query), '\s+', ' ', 'g'), 60) AS example
FROM pg_stat_activity
WHERE state = 'active' AND pid <> pg_backend_pid()
GROUP BY 2
\watch 0.5
