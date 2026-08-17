# Phase 6 · Open Questions & Decisions

> **Back:** [11 — Input Parameters](11-input-parameters.md) · **Next:** [13 — Delta Logic Replacement](13-delta-logic-replacement.md)

---

## Q1: When to compute the swing profile?

> [!IMPORTANT]
> **DECISION — LOCKED (via `Indicator1.VolumeProfile.cs`):** 
> The computation lifecycle is triggered by two platform events:
> 
> 1. **Quantower Async Data Load Event (`VolumeAnalysisData_Loaded`):**
>    - Quantower streams `VolumeAnalysisData` (footprint data) asynchronously on chart load or timeframe changes.
>    - Hook into `VolumeAnalysisData_Loaded()`. When invoked, verify:
>      ```csharp
>      var progress = this.HistoricalData.VolumeAnalysisCalculationProgress;
>      if (progress != null && progress.State == VolumeAnalysisCalculationState.Finished)
>      {
>          RebuildProfiles();
>      }
>      ```
> 2. **Confirmed ZigZag Pivot Flip (`UpdateZigZag`):**
>    - When a new swing pivot confirms in the PSAR ZigZag state machine, invoke `RebuildProfiles()`.
>    - Each confirmed leg is formed between adjacent confirmed pivots `(confirmedPivots[i], confirmedPivots[i+1])`.
> 3. **Live Developing Leg:**
>    - The open, live swing is computed in real-time via `ComputeDevelopingProfile()` from `zzLastPivotTime` to the live bar (`HistoricalData[0]`).
>    - Developing profiles are updated on incoming ticks and never written to historical caches.

---

## Q2: OB zone sizing — how is the zone positioned from the swing profile?

> [!IMPORTANT]
> **DECISION — LOCKED:** OB zone boundaries are the **±1σ Value Boundaries** of the empirical swing volume profile — the 68% volume core walked outward from the POC. No Gaussian standard-deviation formula is used, and no outer bands (95% / 99.7%) are drawn. The design is intentionally minimal: three elements only.

The three elements of every OB zone are fixed:

| Element | What it is | How it is derived | Visual |
|---|---|---|---|
| **POC** | Single highest-volume price node | Highest `Vol` entry in the profile dictionary | Solid horizontal line (full opacity) |
| **±1σ Value Boundaries** | 68% volume core — the statistical heart of institutional footprint | Walk up + down from POC until `accumulated ≥ 0.68 × totalVol` | OB zone fill (VAH = Top, VAL = Bottom) |
| **Swing VWAP** | Volume-weighted cost basis of the full swing | `Σ(price × vol) / Σ(vol)` across all bars in the leg | Dashed internal line |

> [!NOTE]
> The 68% walk is not a Gaussian formula. It is a profile accumulation on the real empirical distribution. Because real volume distributions are skewed, the VAH boundary above POC may differ in width from the VAL boundary below POC — this asymmetry is correct and analytically meaningful. No outer bands are needed: the 68% core already captures the decisive majority of institutional order flow.

---

## Q3: Fallback behavior when footprint data is unavailable?

> [!IMPORTANT]
> **DECISION — LOCKED:** No silent fallback. Behaviour differs between live and historical bars.

### Asynchronous Loading on Startup
When Quantower first loads a chart or switches timeframes, historical `VolumeAnalysisData` (footprint data) is loaded **asynchronously** by the platform. During the first few execution ticks, `bar.VolumeAnalysisData?.PriceLevels` may return `null` because the download has not completed, rather than the bar being older than the historical limit.

To prevent permanently caching an `Invalid` profile during this initial startup phase:
1. **Startup Loading Guard:** Check if footprint data is still loading globally or if the historical data stream is not fully initialized.
2. **Defer Cache Insertion:** If `BuildSwingProfile` returns `SwingProfile.Invalid` on historical bars *during chart loading/startup*, do **not** add it to `_swingProfileCache`. Allow the system to re-try on subsequent ticks.
3. **Caching Grace Period:** Only commit an `Invalid` profile to the cache (representing a permanent footprint limit boundary) after a minimum confirmation window (e.g. 5–10 ticks or once the connection status verifies historical load completion).

The locked rule separates three scenarios:

| Context | Footprint state | Behaviour |
|---|---|---|
| **Startup / Async Loading** | Data loading in progress | **Defer & Retry:** Do not create the OB, but do not write `Invalid` to the cache. Re-evaluate on subsequent ticks. |
| **Live / real-time bars** | Data expected and requested | **Hard error:** Do NOT create the OB. Render `"⚠ Footprint data unavailable"` on the chart at the origin bar. No OHLC fallback. |
| **Historical bars beyond footprint depth** | Data structurally absent (limit reached) | **Silent skip + one-time banner:** Skip OB creation without errors. Show a single chart banner: `"ℹ Footprint history limit reached — OBs before [date] require live data replay."` |

```csharp
// Class-level flag — prevents repeat banners
private bool _footprintLimitWarningShown = false;
private int _startupTicksCount = 0;

// In CreateOrderBlock — proposed guard (amended):
SwingProfile profile = GetOrBuildSwingProfile(swingStartAbsIdx, originAbsIdx);
if (!profile.IsValid)
{
    // Check if we are still in startup phase (async loading might be active)
    if (_startupTicksCount < 10)
    {
        // Defer calculation, do not cache invalid profile yet
        _swingProfileCache.Remove(swingStartAbsIdx); // ensure it's not permanently cached
        return false;
    }

    bool isLiveBar = (originAbsIdx >= this.Count - 2); // live or forming bar
    if (isLiveBar)
    {
        // Hard error on live bars — visible per-instance message.
        RenderErrorMessage("⚠ Footprint data unavailable", this.Time(originOffset));
    }
    else if (!_footprintLimitWarningShown)
    {
        // One-time informational banner for historical depth limit.
        RenderChartBanner("ℹ Footprint history limit reached — historical OBs unavailable beyond this point.");
        _footprintLimitWarningShown = true;
    }
    return false;
}
```


---

## Q4: Performance — how expensive is BuildSwingProfile?

A typical swing might be 10–100 bars. Each bar's `PriceLevels` might have 50–200 price levels. So we're iterating 500–20,000 key-value pairs per OB creation event.

This is acceptable only if the profile cache (Section 10.1 in [03-swing-profile-core.md](03-swing-profile-core.md)) is in place. Without caching, `OnUpdate` calls `BuildSwingProfile` on every tick for every active swing, multiplying cost by the number of live ticks per second × number of tracked swings. With the cache, each closed swing's profile is computed **exactly once** at pivot confirmation — the hot path on every tick is a single `Dictionary.TryGetValue` lookup, which is O(1).
