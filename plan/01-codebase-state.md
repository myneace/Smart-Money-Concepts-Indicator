# Phase 1 · Codebase State Audit

> **Back:** [Plan Index](00-index.md) · **Next:** [02 — Data Sources](02-data-sources.md)

---

## Current File Structure

| File | Role |
|---|---|
| [`Indicator3.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/Indicator3.cs) | All `[InputParameter]` declarations (user-facing settings) |
| [`SMC/Indicator3.Core.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.Core.cs) | State fields, `OnInit`, `OnUpdate`, `OnTryGetMinMax` |
| [`SMC/Indicator3.MarketStructure.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.MarketStructure.cs) | BOS/CHoCH state machine, swing detection, trend engine |
| [`SMC/Indicator3.OrderBlocks.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.OrderBlocks.cs) | OB creation, delta-peak refinement, mitigation, overlap, activity shading |
| [`SMC/Indicator3.FairValueGaps.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.FairValueGaps.cs) | FVG creation, mitigation, overlap pruning |
| [`SMC/Indicator3.PsarZigZag.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.PsarZigZag.cs) | Embedded PSAR ZigZag pivot engine (swing pivot detection) |
| [`SMC/Indicator3.Helpers.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.Helpers.cs) | ATR series, pivot checks, extreme search, `GetPeakDeltaPrice`, `FindBarIndexByTime` |
| [`SMC/Indicator3.Drawing.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.Drawing.cs) | `OnPaintChart`, zone/segment rendering, label formatting |
| [`SMC/Models.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Models.cs) | `OrderBlockZone`, `FairValueGapZone`, `StructureSegment`, enums |

---

## What the Indicator Already Does Well

- **Swing Detection:** PSAR ZigZag engine (`_zzNewPivotThisTick`, `_zzLastConfirmedHighPrice/LowPrice`) produces high-quality, noise-filtered swing pivots.
- **Single-Candle Delta:** `GetPeakDeltaPrice()` already queries `PriceLevels` from Quantower's footprint feed for the **origin candle** of each OB. It finds the price level with the strongest positive (for bullish OBs) or negative (for bearish OBs) delta.
- **OB Zone Sizing:** The zone is currently sized using the origin candle's OHLC height, centered on the single-candle delta peak.
- **IVolumeAnalysisIndicator:** The indicator already implements this interface (`IsRequirePriceLevelsCalculation => true`), so per-price footprint data is already being requested from Quantower for every bar.

## What Is Currently Missing

Everything is currently anchored to **a single candle**. There is no concept of aggregating volume, delta, or computing VWAP across a **full swing leg** (all candles from one pivot to the next).

This is the root problem driving all planned enhancements.

---

## Reference Architecture: `Indicator1.VolumeProfile.cs`

A production-tested reference implementation of the complete swing profile calculation engine exists in [`Indicator1.VolumeProfile.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator1/Indicator1/ZigZag/Indicator1.VolumeProfile.cs).

This reference architecture solves:
1. **Asynchronous Load Synchronization:** Monitors `HistoricalData.VolumeAnalysisCalculationProgress.State == VolumeAnalysisCalculationState.Finished` via the `VolumeAnalysisData_Loaded` event to prevent premature/invalid profile calculations.
2. **Rebuilding Flow:** Systematically recalculates profiles when confirmed pivots change or on data load events.
3. **Continuous Anchored VWAP + StdDev Series:** Calculates chronological `VwapPoint(Time, Vwap, StdDev)` series across each swing leg.
4. **Gaussian KDE + Topological LVN Detection:** Implements a 3-layer pipeline (adaptive Gaussian kernel with mirror boundary padding + peak prominence valley scanning) to pinpoint structural Low Volume Nodes (LVNs).
5. **Greedy 2-Way Value Area & Delta Profiles:** Extracts POC, VAH, VAL, and per-tick delta histograms (`DeltaLevels`).

---

## Known Issues with Current Delta Logic

See [13-delta-logic-replacement.md](13-delta-logic-replacement.md) for the full critique of `GetPeakDeltaPrice` and `RefineOrderBlockWithDelta`.

**Summary of critical flaws:**

| # | Issue |
|---|---|
| 1 | Single-tick anchor is fragile (outlier prints anchor the entire zone) |
| 2 | No density awareness (ignores distribution, only tracks the extreme) |
| 3 | OHLC-height centring is arbitrary (no relationship to volume clustering) |
| 4 | No POC / weighted average concept (extreme ≠ mode) |
| 5 | Centring can self-negate (clamp silently reverts to OHLC positioning) |
| 6 | O(n) scan on every live tick with no caching |
| 7 | Refinement freezes on bar close (back-filled data ignored) |
| 8 | Single-candle scope misses swing context |
