# tasks/ — 開發過程紀錄

**這裡不是產品文件，也不是公開的 roadmap。** 想了解系統，從 [README](../README.md) 與 [docs/](../docs/README.md) 開始；已定案的決策在 [docs/adr/](../docs/adr/README.md)。

這個 repo 同時記錄一套由人與多個 AI 模型協作開發的流程。這個目錄是該流程的工作狀態：做到哪裡、還有什麼沒做、學到什麼。它進版本控制，是因為 CI 與 git hook 會檢查其中部分檔案，接手的人或模型也從這裡續接。內容可能未完成或已過時，與 ADR 不一致時以 ADR 為準。

| 路徑 | 內容 |
|:--|:--|
| `checkpoint.md` | 目前進度、待裁決事項與下一步 |
| `todo.md` | 開放項登記 |
| `bdd-backlog.md`、`bdd-progress.md` | BDD 場景的佇列與完成紀錄；`scripts/bdd-lint.sh` 檢查與 `.feature` 一致 |
| `lessons/` | 開發中學到的教訓，一檔一則 |
| `specs/`、`_templates/` | 派工規格與範本 |
| `upstream-map.md` | 需求探索到場景的流程盤點 |
| `archive/` | 已結案的紀錄，只進不改 |
