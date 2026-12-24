---
date: 2026-12-24
type: correction
status: active
---

# 文件教的操作要實際跑過，回 200 不代表有效

**Context:** 維運手冊寫「停用 scope 用 `PUT …/owner` 帶 `teamId: null`」。對沒有擁有者的 scope，handler 視為無變更而直接回 200，scope 仍開放給所有租戶。測試只涵蓋「有擁有者再收回」，文件與實作各自看都合理，獨立審查才發現。

**Rule:** 手冊或 ADR 寫了一個操作步驟，就要有一條測試從該步驟的起始狀態走到它宣稱的結果，並斷言最終狀態而不只是狀態碼。無操作的提早返回要特別檢查：呼叫端會把它當成功。

**落地:** `KeyHardeningTests.AScopeNobodyOwns_CanBeDisabledTheSameWay`
