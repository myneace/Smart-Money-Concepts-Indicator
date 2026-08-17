# Phase 3 · BOS / CHoCH Market Structure Improvements

> **Back:** [05 — Order Blocks](05-order-blocks.md) · **Next:** [07 — Liquidity Sweeps](07-liquidity-sweeps.md)

**File:** [`SMC/Indicator3.MarketStructure.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.MarketStructure.cs)

---

## 6.1 Volume-Filtered Break Confirmation

**Current logic** (bullish BOS, `ProcessBullishTrend`):

```csharp
else if (!double.IsNaN(_bosLevel) && this.Close(0) >= _bosLevel)
{
    _lastEventType = "bos";
    CreateOrderBlock(...);
    ...
}
```

**Proposed filter:**

```csharp
// Build the swing profile for the preceding leg
var profile = BuildSwingProfile(_swingStartAbsIdx, this.Count - 1);

bool volumeConfirmed = profile.NetDelta > 0              // buyers dominated the swing
                    && this.Close(0) > profile.Vwap;     // close above VWAP = reclaimed fair value

if (!double.IsNaN(_bosLevel) && this.Close(0) >= _bosLevel && volumeConfirmed)
{
    _lastEventType = "bos";
    CreateOrderBlock(...);
    ...
}
```

**Why:** Many BOS signals are "air breaks" — price closes above a level on low delta (no real buying pressure). Requiring `Close > SwingVwap` and `NetDelta > 0` ensures the break has institutional backing. This will produce fewer but far higher-quality structure breaks.

New input parameter: `MS - Require Volume Confirmation` (bool, default: `true`). See [11-input-parameters.md](11-input-parameters.md).

---

## 6.2 Swing Quality Labels on BOS/CHoCH Lines

Currently [`StructureSegment`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Models.cs) only shows `"BOS"` or `"CHoCH"` text. With swing data:

```
"BOS  Δ+61%"       ← high-conviction break
"CHoCH  Δ-12%"    ← weak reversal, be cautious
```

Drawing code in `DrawStructureSegments`:

```csharp
string display = seg.HasSegmentProfile
    ? $"{seg.Text}  Δ{seg.SegmentDeltaRatio:+0%;-0%}"
    : seg.Text;
```

---

## 6.3 Soft CHoCH Warning at VWAP Breach

When trend is bullish and price closes **below** the current swing's VWAP (even if still above the structural CHoCH level), draw a subtle dashed horizontal at the VWAP with a small "⚠ VWAP" label. This acts as an early warning before a full CHoCH.

```csharp
// In ProcessBullishTrend, VWAP soft-warning:
if (!double.IsNaN(_currentSwingVwap)
    && this.Close(0) < _currentSwingVwap
    && this.Close(0) > _chochLevel)
{
    DrawVwapWarningLine(_currentSwingVwap, this.Time(0));
}
```

This gives traders a "yellow light" before the structure actually breaks.

---

## 6.4 Cumulative Volume Delta (CVD) Trend Anchoring

**Logic Flow:**
1. In `StructureSegment`, store the historical `SegmentNetDelta`, `SegmentDeltaRatio`, and segment length (`BarCount`) of the previous trend segment.
2. Upon confirmation of a new BOS/CHoCH segment:
   - Calculate normalized delta for the current and previous segments: `NormalizedDelta = NetDelta / BarCount`.
   - Compare `CurrentNormalizedDelta` to `PreviousNormalizedDelta`.
   - For a bullish BOS: if `CurrentNormalizedDelta < PreviousNormalizedDelta` (price makes a higher high, but normalized buying aggression decreases), flag the segment:
     ```csharp
     seg.CvdDivergenceLabel = "BOS (Bearish CVD Div)";
     ```
   - For a bearish BOS: if `CurrentNormalizedDelta > PreviousNormalizedDelta` (price makes a lower low, but normalized selling aggression decreases), flag the segment:
     ```csharp
     seg.CvdDivergenceLabel = "BOS (Bullish CVD Div)";
     ```

**Why:** Filters fakeouts by confirming if structural expansions are supported by normalized cumulative order flow aggression, preventing traders from buying into exhausted breakouts and resolving false divergence issues caused by segments of different lengths.

