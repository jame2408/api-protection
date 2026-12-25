# 測試斷言套件改用 AwesomeAssertions

> Lead-in：FluentAssertions 8.0.0 起改為商業授權，本專案因此停在 7.2.0。本 ADR 改用它的 Apache-2.0 分支 AwesomeAssertions，讓斷言套件可以繼續升版。

---

## Status

Accepted (2026-12-25)

- 修改：ADR-016 Decision §3 指定的斷言套件（連帶影響 Implementation Rule 3 的 `BannedSymbols.txt` 說明文字與 Rule 4 的驗證矩陣），由 FluentAssertions 改為 AwesomeAssertions。禁用 `Xunit.Assert` 的機制與其餘規則不變。
- 同步項目：`backend/Directory.Packages.props`、三個測試專案的 `.csproj` 與 `packages.lock.json`、`backend/tests/BannedSymbols.txt`、`samples/request-signing/csharp/Tests/Tests.csproj`、`CLAUDE.md` §4、`.claude/references/dotnet/testing.guide.md`、`docs/verification-matrix.md`、`.github/dependabot.yml`、`docs/sop/sop-12-routine-maintenance.md`、`docs/adr/README.md`、`docs/adr/adr-016-roslyn-analyzer-gate.md`（Status 註記）。

---

## Context

`testing.guide.md` 原本寫「FluentAssertions 版本請使用 < 8.0.0」，`Directory.Packages.props` 釘在 7.2.0。7.x 的授權沒有問題，但升版路線在 8.0.0 就斷了：之後的功能只出現在需要付費的版本，Dependabot 也必須擋掉 8.0.0 以上，修補若只出現在新版就拿不到。

---

## Decision

### 1. 測試斷言一律用 AwesomeAssertions

```csharp
// before
using FluentAssertions;
// after
using AwesomeAssertions;
```

斷言寫法（`x.Should().Be(y)`）不變。範圍包含 `backend/tests/` 與 `samples/` 的測試。

### 1.1 可能為空的集合要另外斷言數量

從 8.0.0 起，`OnlyContain` 與 `AllSatisfy` 對空集合由失敗改為**通過**。集合可能為空時，先斷言數量：

```csharp
// before：7.x 對空集合會失敗
rows.Should().OnlyContain(m => m.ProcessedAt != null);
// after
rows.Should().HaveCount(2).And.OnlyContain(m => m.ProcessedAt != null);
```

升級時盤點了全部 45 處用法，9 處沒有其他非空保證，已補上。

### 2. 不再引用 FluentAssertions

任何版本都不引用。兩套並存時擴充方法會衝突，也容易誤升到商業授權的版本。

---

## Rationale

AwesomeAssertions 由社群從 FluentAssertions 分支而來，維持 Apache-2.0，API 幾乎相同，9.0.0 起命名空間改為 `AwesomeAssertions`。改動集中在套件名稱與 `using`，除了 §1.1 之外不必改寫斷言。

---

## Consequences

### Positive

- 斷言套件可以照一般流程升版，不需要在 Dependabot 排除。
- 測試專案少了 FluentAssertions 7.x 帶進來的 `System.Configuration.ConfigurationManager` 等間接套件。

### Negative / Trade-offs

- 維護者是較新的社群團隊，長期維護沒有保證。
  - Mitigation: 只有測試使用，不進正式產物；停止維護時可以停在當時的版本，再評估替代方案。
- 從 7.x 跨到 9.x，斷言可能變寬鬆，而整套測試通過看不出來。
  - Mitigation: 逐項比對兩版原始碼與 release notes 中本專案用到的斷言，變寬鬆的只有 §1.1 兩個，已處理；規則寫入 `testing.guide.md`。

---

## Alternatives Considered

### Alternative A: 停在 FluentAssertions 7.2.0

Rejected. 授權可接受，但不再有升版路線，還要長期維護排除規則。

### Alternative B: 購買 FluentAssertions 8 以上的授權

Rejected. 為測試斷言付費沒有對應的好處。

### Alternative C: 改用 Shouldly

Rejected. 寫法不同（`x.ShouldBe(y)`），一百多個測試檔的斷言都要改寫。

---

## Implementation Rules

1. `backend/tests/` 與 `samples/` 的測試斷言使用 AwesomeAssertions；backend 的版本由 `backend/Directory.Packages.props` 管理。
2. 版本庫的專案檔與程式碼不得引用 FluentAssertions。驗收：

   ```bash
   git grep -nE 'using FluentAssertions|"FluentAssertions' -- '*.cs' '*.csproj' '*.props' '*packages.lock.json'
   # 預期：無輸出
   ```

3. 任何提案修改 1–2，必須先開新 ADR。
