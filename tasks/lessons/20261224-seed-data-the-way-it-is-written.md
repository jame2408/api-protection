---
date: 2026-12-24
type: correction
status: active
---
# 測試資料要照正式寫入的方式產生

**Context:** 安全事件由寫入端把同一分鐘的事件合併成一列並累加。告警的測試每次插入新的一列，全部通過；獨立審查才發現結案後同分鐘的事件漏計、1 分鐘窗口跨分鐘時整批漏掉。同一輪的指標測試也因為聽到其他測試的計數器而誤綠，單獨執行才失敗。
**Rule:** 讀取端的測試若自行插入資料，先看寫入端會不會合併、覆寫或延後，並至少有一條測試走同樣的更新方式。會監聽全行程狀態（MeterListener、靜態事件）的測試，要單獨執行也通過。
**落地:** `backend/tests/FunctionalTests/Messaging/SecurityAlertEvaluationTests.cs`；本條 lesson
