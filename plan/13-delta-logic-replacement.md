# Phase 7 · Delta Logic Replacement Analysis

> **Back:** [12 — Open Questions](12-open-questions.md)

---

## 13.1 What the Current Logic Does

The current implementation uses **two functions** to position an OB zone:

1. **`GetPeakDeltaPrice(absoluteBarIdx, wantPositive)`** — iterates every `PriceLevel` on the **single origin candle** and returns the price tick with the single most extreme delta value (highest positive for bullish, lowest negative for bearish).
2. **`CreateOrderBlock` / `RefineOrderBlockWithDelta`** — takes that single peak price and **centres** the zone on it using the full OHLC candle height as the zone's vertical extent.

```csharp
// Current — single-candle peak delta, centred with OHLC height
double peakDeltaPrice = GetPeakDeltaPrice(idx, wantPositive: isBullish);
double height     = candleHigh - candleLow;  // full candle range
double newTop    = peakDeltaPrice + height / 2.0;
double newBottom = peakDeltaPrice - height / 2.0;
// + clamp back to OHLC wick boundaries
```

---

## 13.2 ❌ Cons of the Current Approach

| # | Issue | Root Cause | Impact |
|---|---|---|---|
| 1 | **Single-tick anchor is fragile** | One outlier print at a fringe price (fat-finger, spoofed level, low-volume edge tick) becomes the zone's entire basis | Zone can be placed far from where real absorption happened |
| 2 | **No density awareness** | The algorithm ignores how volume/delta is *distributed*; it only cares about the extreme | A bar with 80% of its delta packed in a $5 band but a single outlier tick $20 away will anchor at the outlier |
| 3 | **OHLC height centring is arbitrary** | The zone height is the full candle range divided by 2 on each side — has zero relationship to where volume was actually clustered | Zones are mechanically the same height regardless of delta concentration |
| 4 | **No POC / weighted average concept** | Peak level ≠ Point of Control. The code returns the extreme, not the mode of the distribution | Zone is anchored at a low-volume extreme rather than the highest-conviction price node |
| 5 | **Centring can self-negate** | If the peak delta price is near the top wick, the downward half (`peakDeltaPrice - height/2`) falls below `candleLow`, triggering the clamp — which then snaps the zone back to OHLC boundaries, completely defeating the delta work | Delta refinement silently reverts to OHLC positioning |
| 6 | **O(n) scan on every tick (live bar)** | `RefineOrderBlockWithDelta` re-scans all price levels on every tick for the live bar with no caching | Unnecessary per-tick computation; worsens as tick rate increases |
| 7 | **Refinement freezes on bar close** | Once `IsDeltaRefined = true` (bar confirmed), the zone is never re-evaluated | Back-filled or corrected footprint data arriving after bar close is silently ignored |
| 8 | **Single-candle scope misses swing context** | Origin candle delta may be strong, but if the broader swing had opposing delta, the OB is against the flow | No way to detect a structurally weak OB from a single-candle read |

---

## 13.3 ✅ What a Delta Profile Gives You

A **delta profile** aggregates all `PriceLevels` across the origin candle (or the full swing leg) into a structured delta distribution — like a volume profile but using `AskVolume − BidVolume` as the value. This gives:

### Delta POC (Point of Control)
The price with the **highest absolute delta imbalance** — far more stable than a raw extreme because it reflects the *peak of the distribution*, not a single tail tick.

### Delta Value Area
The contiguous band of prices accounting for **68% of total delta activity** (by absolute magnitude). This gives a zone **top and bottom with real economic meaning** — the region where the decisive majority of aggressive order flow was expressed.

### Zone that Emerges from the Data
Instead of imposing a geometrically centred box, the zone *grows naturally* from the distribution:
- Wide zone → delta was spread out (mixed, lower conviction)
- Narrow zone → delta was concentrated (high conviction, institutions were very precise)

---

## 13.4 Replacement Design

| Dimension | Current (`GetPeakDeltaPrice`) | With Delta Profile |
|---|---|---|
| **Anchor price** | Single extreme tick (highest/lowest delta) | Delta POC = price of maximum absolute delta across the full distribution |
| **Zone height** | Full OHLC candle range (`candleHigh − candleLow`) | Delta Value Area High → Low (68% of cumulative delta) |
| **Zone positioning** | Centre the OHLC height on the peak tick | Boundaries come **directly from the profile** — no centring math |
| **Clamp to OHLC** | Required — centring can produce out-of-range bounds | Rarely needed — value area is already inside the traded range by construction |
| **Outlier resilience** | One outlier tick anchors the entire zone | POC requires cumulative dominance — outliers have minimal effect |
| **Candle scope** | Single origin candle only | Can span origin candle or full swing leg (use `BuildSwingProfile`) |

### Concrete Code Replacement

**Remove:**
```csharp
// Indicator3.OrderBlocks.cs — CreateOrderBlock
double peakDeltaPrice = GetPeakDeltaPrice(idx, wantPositive: isBullish);
if (double.IsNaN(peakDeltaPrice))
    return false;

double height     = candleHigh - candleLow;
double newTop    = peakDeltaPrice + height / 2.0;
double newBottom = peakDeltaPrice - height / 2.0;
// ... tick rounding + clamp logic ...
```

**Replace with:**
```csharp
// Build or retrieve the profile for the origin swing leg
SwingProfile profile = GetOrBuildSwingProfile(swingStartAbsIdx, originAbsIdx);
if (profile == null || !profile.IsValid)
    return false;  // No footprint data — hard error, no OHLC fallback

// Zone boundaries come directly from the profile distribution
double newTop    = profile.ValueAreaHigh;   // Value Area upper bound (VAH)
double newBottom = profile.ValueAreaLow;    // Value Area lower bound (VAL)

// Clamp to OHLC wick only as a last-resort safety guard (should rarely trigger)
newTop    = Math.Min(newTop,    candleHigh);
newBottom = Math.Max(newBottom, candleLow);
```

And when constructing the zone:
```csharp
var zone = new OrderBlockZone
{
    IsBullish        = isBullish,
    Top              = newTop,
    Bottom           = newBottom,
    Avg              = profile.Vwap,           // Swing VWAP replaces arithmetic midpoint
    SwingPoc         = profile.Poc,            // POC line inside zone
    SwingLvn         = profile.LVN,            // Low Volume Node
    SwingNetDelta    = profile.NetDelta,
    SwingDeltaRatio  = profile.DeltaRatio,
    HasSwingProfile  = true,
    IsDeltaRefined   = true,                   // Profile-based zones are final at creation time
    // ... other existing fields ...
};
```

> [!NOTE]
> With the unified profile approach (`ComputeProfile`), Volume and Delta distributions (`PriceLevels` & `DeltaLevels`) are computed simultaneously. `RefineOrderBlockWithDelta` becomes **unnecessary** for zones built from closed swings. The profile is computed once at pivot confirmation and cached via `GetOrBuildSwingProfile` or managed via `RebuildProfiles()`. The live-bar refinement concept remains valid only for the actively developing swing.

---

## 13.5 Additional Pros of the Delta Profile Approach

- **Adaptive sizing:** Zones shrink when delta is concentrated (high conviction), widen when spread (uncertainty) — the box *reflects* market structure.
- **Visual accuracy:** The OB box shows where big players were trading, not a rectangle centred on an incidental tick.
- **Removes the clamp problem:** Value area boundaries are always within the bar's actual traded range.
- **Strength grading is free:** `DeltaRatio = NetDelta / TotalVolume` directly feeds the opacity grading.
- **Swing context:** Detects opposing swing delta that makes an OB structurally weak.
- **Foundation for all advanced features:** Delta divergence (§5.6), Fortress OB (§5.7), Absorption Wall (§5.8), CVD Anchoring (§14.10), and Sweep Quality (§14.4) all require the profile object.
- **No refinement phase needed:** Profile-based OBs are fully positioned at creation.
