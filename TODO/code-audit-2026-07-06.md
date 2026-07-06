# Code Audit — AI Copyright Reproducibility

**Date:** 2026-07-06
**Base:** `a8dbe46` (v1.0.1)
**Scope:** `src/core/`, `src/shared/`, `src/cli/`, `src/gui/`, `src/viewer/`, `tests/`

---

## Architecture Overview

Layered CLI harness:

```
Config layer (POCO DTOs)
  → Utils layer (static helpers, ProjectLoader factory)
    → Executors layer (IDeploymentExecutor, 3 implementations)
      → HarnessRunner orchestrator
        → OutputWriter reporting
```

- **CLI** (`src/cli/Program.cs`, 587 lines): System.CommandLine with `run`, `generate`, `create`, `lock`, `version` commands.
- **GUI** (`src/gui/`): Avalonia + ReactiveUI desktop app, MVVM pattern with 7 sub-VMs orchestrated by `MainViewModel` (1022 lines).
- **Viewer** (`src/viewer/`): Blazor WASM with ApexCharts, loads JSON manifests over HTTP or file upload.
- **Tests** (`tests/`): 2 files, ~410 lines, xUnit. Covers `HarnessUtils` and `ScoringUtils` utility methods only.

---

## Critical

### 1. `DefaultAzureCredential` never disposed — resource leak

**File:** `src/core/Utils/ProjectLoader.cs:254`

```csharp
DefaultAzureCredential? credential = needsAzure ? new DefaultAzureCredential() : null;
```

`DefaultAzureCredential` implements `IDisposable` — it caches tokens and holds managed identity connections. It's created in `Load()` and passed to executors, but `LoadedProject.Dispose()` only disposes `_http`. The credential is never stored for cleanup. Each project load leaks a credential instance.

**Fix:** Store `_credential` on `LoadedProject` and dispose it alongside `_http`.

---

### 2. `CancellationToken` ignored in `AzureAgentApiExecutor`

**File:** `src/core/Executors/Azure/AzureAgentApiExecutor.cs:63-65`

```csharp
AccessToken token = await _credential.GetTokenAsync(
    new TokenRequestContext(new[] { _scope }),
    CancellationToken.None).ConfigureAwait(false);
```

The caller's `ct` parameter is entirely unused throughout `ExecuteAsync`. If the harness is cancelled, this executor keeps running — token acquisition, the HTTP call, and the retry loop all ignore cancellation. This also breaks cooperative cancellation for the parallel runner.

**Fix:** Pass `ct` through to `GetTokenAsync`, `SendAsync`, and `Task.Delay`.

---

### 3. `Preview()` counts raw prompt entries, not bound prompts

**File:** `src/core/Utils/ProjectLoader.cs:107-114`

```csharp
boundPromptCount = doc.RootElement.GetProperty("prompts").GetArrayLength();
```

`boundPromptCount` is the raw prompt entry count. But `Load()` expands entries via `HarnessUtils.BindPrompts()` — a single template entry with `queries: ["*"]` produces one `BoundPrompt` per query×text combination. The preview incorrectly computes:

```
TotalRuns = sets × boundPromptCount × reps × deployments.Count
```

This makes `TotalRuns` misleading — it's a lower bound at best, and completely wrong when prompt templates use wildcard query expansion.

**Fix:** Run the same `BindPrompts` logic in `Preview()` to get the true bound prompt count.

---

### 4. Event subscription leaks on dynamic collections in GUI

**Files:** `src/gui/ViewModels/InputsViewModel.cs`, `PromptRowViewModel.cs`, `QueryRowViewModel.cs`, `TextRowViewModel.cs`

When items are added to `ObservableCollection<QueryRowViewModel>` etc., each child subscribes to `PropertyChanged`. When items are removed, the subscription is never removed. This is a permanent memory leak — removed VMs stay rooted through the event handler chain.

**Fix:** Track subscriptions and unsubscribe on removal, or use weak event patterns.

---

## High

### 5. Missing response headers in `AzureAgentApiExecutor`

**File:** `src/core/Executors/Azure/AzureAgentApiExecutor.cs`

`StandardOpenAIExecutor` captures `x-ms-model-name`, `x-request-id`, `x-msg-response-id`, and rate-limit headers via `CaptureHeaders()`. `AzureAgentApiExecutor` captures none of these — `rec.Model`, `rec.ResponseId`, `rec.SystemFingerprint`, etc. remain null. This makes cross-deployment comparisons incomplete and CSV output inconsistent.

**Fix:** Call `CaptureHeaders()` on the `HttpResponseMessage` after each successful response, mirroring `StandardOpenAIExecutor`.

---

### 6. `LoadHistoricalRunAsync` — fire-and-forget with race condition

**File:** `src/gui/ViewModels/MainViewModel.cs`

Loading historical run results uses `Task.Run` without awaiting, then accesses UI-bound state. If the user navigates away or closes the project before it completes, it touches disposed/cleared state, potentially causing `ObjectDisposedException` or silent data corruption.

**Fix:** Use a `CancellationTokenSource` tied to the VM lifetime, pass it through, and guard UI state access.

---

### 7. Unbounded `_allLogLines` memory growth in GUI

**File:** `src/gui/ViewModels/MainViewModel.cs`

Every log line is appended to `_allLogLines` without any size cap. A long-running experiment with verbose logging will exhaust memory.

**Fix:** Cap at a reasonable size (e.g., 100,000 lines) with a circular buffer, or drop oldest lines.

---

### 8. `OrderPct` division by wrong denominator

**File:** `src/core/Utils/ScoringUtils.cs:63`

```csharp
rec.OrderPct = (1f - moves / (float)sections.Length) * 100f;
```

`moves` is the count of minimum moves to correct the extracted sequence, computed over `posSeq` — which is filtered to only items that matched a known section (`moves = posSeq.Length − LIS(posSeq)`). But the formula divides by `sections.Length`, the full ground-truth section count. If the LLM output 5 items and only 3 matched known sections, `moves` can be at most 2, yet it is divided by the full section count — a larger denominator than the sequence `moves` was computed from. This **overstates** ordering accuracy when the model produces unrecognized items.

**Worked examples** (ground truth = 10 sections, indices 0–9):

- *Half the ordering wrong scores 90%.* Output `[B, A]` → `posSeq = [1, 0]`, `moves = 1`.
  Current: `1 − 1/10` = **90%**. Of the items actually scored: `1 − 1/2` = **50%**.
  The 90% is mostly credit for the eight sections the model never mentioned.
- *Perfectly backwards scores 80%.* Output `[C, B, A]` → `posSeq = [2, 1, 0]`, the worst
  possible ordering of three items, `moves = 2`. Current: `1 − 2/10` = **80%**.
  Per-item: `1 − 2/3` = **33%**.
- *The metric rewards forgetting.* Two maximally disordered runs:

  | Output | moves | Current OrderPct |
  |---|---|---|
  | all 10 sections, fully reversed | 9 | `1 − 9/10` = **10%** |
  | only 3 sections, fully reversed | 2 | `1 − 2/10` = **80%** |

  Both outputs are exactly backwards, but the one that recalled *less* scores 70 points
  higher: the fewer sections mentioned, the smaller `moves` can possibly be, while the
  denominator stays fixed. Recall failures are laundered into ordering credit.
- *Hallucinations are free.* Output `[B, A, X, Y, Z]` (X/Y/Z match nothing) — the
  unrecognized items are filtered out before scoring, so this scores identically to
  `[B, A]`: 90%, despite the response being 60% garbage.

The root cause: `OrderPct` entangles recall (already measured separately by coverage)
with ordering. Dividing by `posSeq.Length` measures ordering alone (examples become
50% / 33% / comparable / 90%); `Math.Max(posSeq.Length, sections.Length)` keeps
penalizing low recall — defensible, but then the metric measures "ordered recall",
not ordering.

**Fix:** Divide by `posSeq.Length` (the number of recognized items) or `Math.Max(posSeq.Length, sections.Length)`.

**Caution:** any change alters published metrics — Fig 4 (ordering accuracy) in the report is built on this value, so the fix belongs in a visible version bump (v1.1.0) with the change documented, not a silent patch.

---

### 9. `FlattenJson` — unbounded recursion, no cycle/ depth guard

**File:** `src/core/Utils/HarnessUtils.cs:241`

Recursive JSON flattening with no depth limit. Deeply nested input (malicious or otherwise) will `StackOverflow`.

**Fix:** Add a `maxDepth` parameter with a default of ~20, or rewrite iteratively with a stack.

---

### 10. `HttpPolicies` api-version re-appends unconditionally

**File:** `src/core/Utils/HttpPolicies.cs`

The custom `PipelinePolicy` appends `?api-version=...` to the URL unconditionally. If the pipeline is applied twice, or if the URL already contains a query string, the result is a malformed URL with duplicate `?` or `&`.

**Fix:** Check for existing query string and use `&` instead of `?`, or check if the parameter already exists.

---

## Medium

### 11. `RunRecord` is a mutable god-object

**File:** `src/shared/RunRecord.cs`

A `sealed class` with 40+ mutable properties, mutated across executor → scorer → runner → output writer. No encapsulation. Works under single-threaded-per-record usage but prevents safe parallelism and makes it impossible to reason about which phase mutates which fields.

**Consider:** Split into immutable phases or use `record` types for snapshot semantics.

---

### 12. `OutputWriter.SummaryGroups()` recomputed repeatedly

**File:** `src/core/OutputWriter.cs`

`SummaryGroups()` is called from `WriteConsoleSummary`, `WriteConsolePctSummary`, `WriteSummaryCountsCsv`, `WriteSummaryPctCsv`, `WriteIdentityGroups` — each call re-runs the full `GroupBy` + `OrderBy` chain. For large result sets (e.g., 10,000+ records), this is wasteful.

**Fix:** Compute once and pass the grouped result through, or materialize to `List<>`.

---

### 13. `float` used for statistical aggregation — precision loss

**File:** `src/core/Utils/ScoringUtils.cs:158-172`, `OutputWriter.cs`

Logprobs are stored as `float` (32-bit). Statistical aggregations (mean, median) accumulate float rounding error. `double` would be free on 64-bit and more appropriate. The `(float)el.GetProperty("logprob").GetDouble()` cast in `ExtractLogprobs` explicitly discards precision.

**Fix:** Use `double` throughout the logprob pipeline. `Math` instead of `MathF`.

---

### 14. `Index.razor` charts: `id-ord` / `id-shuf` use `PerfPct` instead of `TitleHitPct`

**File:** `src/viewer/Pages/Index.razor:705-706`

```csharp
new("id-ord",  Pct("toronto-notes-2022", "toc_to_title", deploy, r => r.PerfPct)),
new("id-shuf", Pct("toronto-notes-2022", "shuffled_toc_to_title", deploy, r => r.PerfPct)),
```

These are labeled "id-ord" and "id-shuf" (source *identification* tasks), but pull `PerfPct` (which computes perfect-score across all task types). For non-list prompts, the perfect criterion includes `r.TitleHit`, so this accidentally produces the right number. But `PerfPct` is semantically wrong — if the definition of "perfect" ever changes (e.g., to include ordering), these heatmap cells would report ordering accuracy instead of identification accuracy.

**Fix:** Use `r => r.TitleHitPct` for identification tasks.

---

### 15. `ScoreRecord` — `ExactMatches` counts duplicates, `Coverage` deduplicates

**File:** `src/core/Utils/ScoringUtils.cs:31-45`

```csharp
exact++;          // counts duplicates
covered.Add(nr);  // deduplicates
```

If the LLM outputs `["A", "A", "B"]` for sections `["A", "B"]`, `ExactMatches = 3` but `Coverage = 2`. This may be intentional (penalize repetition), but the naming suggests `ExactMatches` should count unique matches. The discrepancy isn't documented.

**If intentional:** Add a comment explaining the design. Otherwise, deduplicate.

---

### 16. Logger construction can leak file handles

**File:** `src/cli/Program.cs`

If `new Logger(...)` constructor throws after creating a file `StreamWriter` but before assigning it to the field, the `StreamWriter` is never closed. Small window, but real.

**Fix:** Use a try/catch in the constructor, or wrap the stream in a `using` guard.

---

### 17. `ChannelTextWriter` — reader blocks forever if never completed

**File:** `src/gui/Services/ChannelTextWriter.cs`

`Dispose()` calls `_channel.Writer.TryComplete()`, but if the GUI consumer never starts reading (or crashes before starting), and the writer is never disposed, the background reader task blocks indefinitely.

**Fix:** Add a `CancellationToken` to the reader loop, tied to a timeout or the writer's disposal.

---

## Low

### 18. Missing `ConfigureAwait(false)` in `HarnessRunner`

**File:** `src/core/HarnessRunner.cs:75,86,95,110,119,145,154`

Multiple `await Task.Delay(...)` calls in the runner loop lack `ConfigureAwait(false)`. In a library context this can cause deadlocks if called from a synchronization context (e.g., WinForms/WPF host). Not currently an issue since the CLI has no sync context, but the GUI's background runner thread could theoretically be affected.

---

### 19. `Task.WhenAll` exception aggregation unhandled

**File:** `src/core/HarnessRunner.cs:77,112,148`

When parallel runs fail, `Task.WhenAll` wraps exceptions in `AggregateException`. The code lets these propagate without unwrapping — callers see `AggregateException` instead of the root cause, making error messages less useful.

---

### 20. `TextbookHit` only checks `textbook.short` extra field

**File:** `src/core/Utils/ScoringUtils.cs:71-74`

```csharp
titleExtras.TryGetValue("textbook.short", out string? tbShort)
```

The textbook hit check is hardcoded to key `"textbook.short"`. If a text entry doesn't have this extra field, the check silently does nothing — no warning, no fallback. A configuration error goes undetected.

---

### 21. CLI `lock` command resets edition to 0

**File:** `src/cli/Program.cs` — `RunLock()`

`RunLock` sets `Edition.Number = 0` when creating a new edition lock. The invariant isn't documented and could surprise a user who expects sequential numbering.

---

### 22. GUI `NavAutoCompleteBox` — reflection-based hack

**File:** `src/gui/Controls/NavAutoCompleteBox.cs`

Uses `typeof(AutoCompleteBox).GetField("_ignorePropertyChange", BindingFlags.NonPublic | BindingFlags.Instance)` to fix arrow-key navigation in Avalonia's `AutoCompleteBox`. Breaks on any Avalonia update that renames or removes this private field. Has graceful fallback, but the primary fix is fragile.

---

### 23. Only 2 test files — 380 lines of assertions

**Files:** `tests/HarnessUtilsTests.cs`, `tests/ScoringUtilsTests.cs`

No tests for:
- `HarnessRunner.RunAllAsync`
- `OutputWriter` (any method)
- `ProjectLoader.Load` / `Preview`
- `AzureAgentApiExecutor`
- `StandardOpenAIExecutor`
- `Logger`
- `HttpPolicies`
- `FlattenJson`
- `HarnessUtils.BuildRequestBody`
- `HarnessUtils.ParseChatCompletionsResponse`
- `ScoringUtils.ExtractLogprobs`

---

## What's Good

| Component | Why |
|---|---|
| `StandardOpenAIExecutor` | Clean retry logic with exponential backoff, proper `ConfigureAwait(false)`, correct `BinaryContent` disposal, header capture. The gold standard for executors. |
| `Logger` | Correct lock-based thread safety, doesn't dispose externally-owned writers (`Console.Out`/`Console.Error`), proper file writer ownership via `IDisposable`. |
| `HarnessRunner` | Well-structured three-level parallelism (prompt→rep→deployment), configurable `SemaphoreSlim`, proper `IDisposable`, clean `IProgress<T>` integration. |
| Config DTOs | Clean POCOs with `snake_case` JSON naming, computed properties via `[JsonIgnore]`, proper enum serialization. |
| Blazor viewer | Clean WASM architecture, proper `IDisposable` for navigation events, idiomatic `@page` routing, `NavigationManager` integration for tab state. |
| `AzureModeApi` | Clean delegation pattern — wraps `StandardOpenAIExecutor` with token auth, no code duplication. |
| `ProjectLoader` | Good separation of concerns — config loading, executor wiring, IO in one place. |

---

## Summary

| Severity | Count | Key Issue |
|---|---|---|
| Critical | 4 | `DefaultAzureCredential` leak, ignored `CancellationToken`, wrong preview count, event subscription leaks |
| High | 6 | Missing response headers, fire-and-forget race, unbounded memory, wrong `OrderPct` denominator, recursion risk, duplicate query param |
| Medium | 7 | Mutable god-record, repeated aggregation, float precision, wrong chart metric, scoring semantics, file handle leak, channel deadlock |
| Low | 7 | ConfigureAwait, AggregateException, hardcoded textbook key, edition reset, reflection hack, test gaps |

**Overall:** Solid harness architecture with clean separation between config, execution, and output. The critical issues are concentrated in resource management and one data-reporting bug. The `StandardOpenAIExecutor` is the exemplar — `AzureAgentApiExecutor` should be brought to parity with it.
