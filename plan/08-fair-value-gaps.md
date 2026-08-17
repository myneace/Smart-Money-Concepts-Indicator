# Phase 3 · Fair Value Gap Improvements

> **Back:** [07 — Liquidity Sweeps](07-liquidity-sweeps.md) · **Next:** [09 — Drawing & Labels](09-drawing-labels.md)

**File:** [`SMC/Indicator3.FairValueGaps.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.FairValueGaps.cs)

---

## 8.1 FVG Volume Void Score

An FVG forms between three consecutive candles where candle[1] leaves a gap. With volume profile access:

- Compute total volume traded **within the gap's price range** across all bars in the surrounding swing.
- **Low volume in the gap** = the market moved through that zone quickly with little acceptance = price will likely return to fill it = high-value FVG.
- **High volume in the gap** = the market accepted that range = less likely to be cleanly filled = lower-value FVG.

Add a `GapVolumeRatio` field to `FairValueGapZone` = `(volume at gap prices) / (total swing volume)`. Use this to:
1. Filter out low-quality FVGs (above a threshold).
2. Grade FVG opacity in `DrawFvgZones`.

---

## 8.2 FVG with VWAP Context

If the FVG's midpoint is **above the swing VWAP** (for a bullish FVG), it's in the "premium" zone — price returning to fill it from above is a better long entry than if it's below VWAP ("discount"). Add a small label `"Premium"` / `"Discount"` to the FVG box.

---

## 8.3 LVN-to-HVN Bridging (FVG Acceleration & Terminal Targets)

**Logic Flow:**
1. When an FVG is detected (gap between `HistoricalData[idx-2]` and `HistoricalData[idx]`), compare its price range `[fvg.Low, fvg.High]` with the parent `SwingProfile`'s KDE topological LVN:
   - If the swing profile has a detected LVN zone (`!double.IsNaN(profile.LVN)`):
     - Check if the FVG overlaps the LVN zone: `(fvg.Low <= profile.LvnZoneHigh && fvg.High >= profile.LvnZoneLow)`.
   - Alternatively, check micro-structure on the gap candle `HistoricalData[idx-1]`:
     - The bar crossed the entire gap in a single candle.
     - Footprint `PriceLevels` inside `[fvg.Low, fvg.High]` have non-zero volume on `< 2` ticks or total volume `< 1%` of that candle's volume.
2. If either condition is met:
   - Set `fvg.IsVacuumFvg = true`.
   - Set `fvg.GapLvnMidpoint = profile.LVN`.
   - Search the parent `SwingProfile` for the nearest major High Volume Node (HVN) (`profile.Poc` or a price level with smoothed volume in the top 10% of `SmoothedLevels`) located in the direction of the gap fill.
   - Store this price in `fvg.TargetHvnPrice`.

**Why:** Because FVGs naturally lack volume, combining the Gaussian KDE topological LVN zone with gap-candle speed-of-passage provides rigorous confirmation of a structural vacuum. True vacuum FVGs act as high-velocity slingshots directly to the next major HVN/POC magnet.


---

## 8.4 Volume-Weighted FVG Mitigation (Advanced Horizon)

Traditional FVG mitigation is binary: any touch of the boundary by a wick marks it as mitigated. However, in low-liquidity hours (e.g., overnight/session changes), price can slice through an FVG with minimal volume. The inefficiency (liquidity void) remains practically unfilled.

**Volume-Weighted Mitigation:** Track the actual accumulated volume transacted *inside* the FVG price range since its creation.
- The FVG is only marked "Mitigated" once the volume traded within its boundaries reaches a minimum threshold (e.g., 20% of the volume of the swing that created it).

**Trading Intuition:** True mitigation requires two-sided trade facilitation. If price sweeps through an FVG on thin volume, the imbalance is still active and can be re-tested for entry.
