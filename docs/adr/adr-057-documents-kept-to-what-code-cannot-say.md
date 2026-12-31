# 文件只寫程式碼說不出來的事

> Lead-in：開發前的分析文件約 5,400 行，多數與系統不符，還描述了沒有做的功能，讀的人與 AI 會被誤導。本 ADR 定出每種資訊唯一的存放處，刪除這些文件，並保存只寫在裡面的設計理由。

---

## Status

Accepted (2027-01-01)

- 裁決依據：使用者 2027-01-01 指示刪除冗餘文件、精簡重要文件。
- 刪除：`docs/bdd/`、`docs/detailed-design/`、`docs/design/design-doc.md`、`docs/design/context-integration-spec.md`、`docs/design/validation-slice-adr-topics.md`、`docs/design/discovery/`、`docs/design-methodology.md`。
- 同步項目：`docs/design/prd.md`、`docs/design/api-spec.md`、`docs/operations.md`、`docs/README.md`、`docs/adr/README.md`、`README.md`、程式與測試註解、`.claude/skills/backlog-decomposition/SKILL.md`、`tasks/` 內的引用。

---

## Context

2026-12-31 逐份對照程式碼，結果如下：

| 文件 | 與系統的差距 |
|---|---|
| `docs/bdd/`（121 個場景） | 全部已在 `.feature`，其中 1 個內容已不同；`.feature` 現有 260 個 |
| `docs/detailed-design/`（6 份） | 除 `team-access.md` 外，抽查約 15% 到三分之一不符 |
| `design-doc.md` | 9 張循序圖有 8 張不符 |
| `context-integration-spec.md` | 約 8 處不符，`I7` 事件投影整節沒有實作 |

```text
design-doc.md：CSPRNG 產生金鑰明文（256-bit）、計算 KeyHash（加鹽雜湊）
ApiKey.cs：    RandomNumberGenerator.GetBytes(20)，HMAC-SHA256 加 pepper
```

**本系統沒有做的功能**，舊文件卻寫得像已存在：Sidecar 與 SDK 驗證模式、系統內的驗證快取與失效廣播、熔斷器、租戶間的公平佇列、鎖定後自動解鎖、fail-open 選項、推送到 SIEM。

---

## Decision

### 1. 每種資訊只有一個存放處

| 資訊 | 存放處 |
|---|---|
| 系統怎麼運作 | 程式碼 |
| 業務行為 | `backend/tests/FunctionalTests/Features/` 的 `.feature` |
| API 的欄位、狀態碼、錯誤碼 | 由程式碼產生的 OpenAPI；完成前暫時是 `docs/design/api-spec.md` |
| API 表達不了的規則 | `docs/design/api-spec.md` |
| 為什麼這樣做 | `docs/adr/` |
| 需求編號與現況 | `docs/design/prd.md` |
| 怎麼操作 | `docs/sop/`；背景與設定在 `docs/operations.md` |
| 法規與稽核對照 | `docs/standards/` |

```text
before：同一份還原程序寫在 operations.md 與 SOP-06，前者少了「停機滿 6 分鐘才恢復流量」
after： 步驟只在 SOP-06，operations.md 連過去
```

### 2. 不寫進度、分析過程與未做的功能

開發前的分析在功能完成後刪除，需要時查 git 歷史。未做的事只寫在 `tasks/todo.md`。

### 3. 已刪除的文件去哪裡找

既有 ADR 是歷史紀錄，裡面對已刪除文件的引用不修改。內容用 `git show e39d45c:<路徑>` 查看。

### 4. 保存下來的設計理由

以下決定原本只寫在被刪除的文件，現況仍然成立：

| 決定 | 理由 |
|---|---|
| scope 屬於金鑰，不屬於存取政策 | scope 說明金鑰能做什麼；政策只管怎麼被使用（IP、限流） |
| 每把金鑰有自己的存取政策，不共用 | 改一把金鑰的政策不會影響其他金鑰 |
| `Locked` 與 `Suspended` 分成兩個狀態 | 前者是機器判斷，後者是人的決定（閒置自動暫停例外，見 ADR-044）；合併後稽核分不出來 |
| `Locked` 到期時轉為 `Revoked`，其他轉為 `Expired` | 從狀態就看得出這把金鑰曾涉及資安事件 |
| 偵測到異常時同步鎖定，不走事件 | 事件會延遲，這段時間被盜的金鑰仍可使用 |
| 每個 Consumer 每個環境的啟用上限只擋新建，不擋恢復與解鎖 | 這兩者是人確認過的復原，擋下會中斷服務 |
| 已到期或撤銷的金鑰不能改政策 | 改了沒有效果，只會讓人誤解 |
| 租戶暫停不逐把改金鑰狀態，驗證時直接讀租戶狀態 | 下一個請求就生效，恢復時也不必還原每把金鑰（平台設定可關閉停用，見 ADR-039） |
| 稽核查詢用游標分頁 | 資料持續增加，用頁碼查後面的頁會越來越慢 |
| 授權不設到期日；收回時撤銷其下金鑰 | 實務上收回幾乎只因資安事件 |
| 改授權範圍不回寫既有金鑰 | 金鑰的權限在建立時固定，輪替也沿用；要變更就建立新金鑰 |

不在範圍：ADR、SOP、規範清冊的內容增刪；OpenAPI 的產生方式。

---

## Rationale

### 為什麼刪除而不是更新

更新一次之後仍會再過期。這些文件和程式碼、測試重複，沒有機制檢查它們是否一致。

### 為什麼不全部只留程式碼

程式碼說不出理由、操作步驟與法規對照。維運與稽核人員也不讀程式碼。

### 為什麼不加自動檢查

文件是否過時無法可靠地用腳本判斷。減少重複才是有效的做法；OpenAPI 由程式產生，才適合在 CI 比對。

---

## Consequences

### Positive

- 讀的人與 AI 不會再看到不存在的功能。
- 改程式時要同步的文件變少。

### Negative / Trade-offs

- 新人少了一份總覽。
  - Mitigation: `README.md` 與 `docs/README.md` 說明從哪裡開始；串接流程另寫串接指南。
- 既有 ADR 的部分引用指向不存在的檔案。
  - Mitigation: Decision §3 寫明查閱方式。

---

## Alternatives Considered

### Alternative A: 全部更新到與系統一致

Rejected. 工作量大，而且會再次過期。

### Alternative B: 移到 archive 資料夾並標示過時

Rejected. 搜尋與 AI 仍會讀到，誤導沒有解決；git 歷史已經是封存。

### Alternative C: 只留程式碼，刪除所有文件

Rejected. 理由見 Rationale。

---

## Implementation Rules

1. 新增文件前先查 Decision §1；已有存放處的資訊不另寫一份。
2. 數字、欄位與步驟只寫在一處，其他地方用連結。
3. 功能完成的同一個 PR 刪除它的分析文件，理由寫進 ADR。
4. **驗收**：

   ```bash
   git --no-pager grep -nE 'design-doc|detailed-design|docs/bdd|context-integration-spec|validation-slice|design/discovery|design-methodology' -- . ':!docs/adr' ':!tasks/archive' ':!tasks/lessons' ':!.claude/skills/requirements-analysis-design' ':!.claude/skills/domain-discovery'
   # 預期 0 命中
   ```

5. 任何提案修改 1–4，必須先開新 ADR。
