# Phase 3 · Order Block Improvements

> **Back:** [04 — Models](04-models.md) · **Next:** [06 — Market Structure](06-market-structure.md)

**File:** [`SMC/Indicator3.OrderBlocks.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.OrderBlocks.cs)

---

## 5.1 Zone Boundaries → Value Area

**Current code** (`CreateOrderBlock` and `RefineOrderBlockWithDelta`):

```csharp
// Current: single candle peak delta, sized by candle OHLC height
double peakDeltaPrice = GetPeakDeltaPrice(idx, wantPositive: isBullish);
double height     = candleHigh - candleLow;
double newTop    = peakDeltaPrice + height / 2.0;
double newBottom = peakDeltaPrice - height / 2.0;
```

**Proposed replacement:**

```csharp
// New: swing-level value area from ComputeProfile
SwingProfile profile = GetOrBuildSwingProfile(swingStartAbsIdx, originAbsIdx);
if (profile != null && profile.IsValid)
{
    ob.Top             = profile.ValueAreaHigh;   // Configured volume core (e.g. 68%) — VAH
    ob.Bottom          = profile.ValueAreaLow;    // VAL
    ob.Avg             = profile.Vwap;            // Volume-weighted fair value = true midline
    ob.SwingPoc        = profile.Poc;             // Highest-volume node for POC line
    ob.SwingLvn        = profile.LVN;             // Low Volume Node inside or near zone
    ob.SwingNetDelta   = profile.NetDelta;
    ob.SwingDeltaRatio = profile.DeltaRatio;
    ob.HasSwingProfile = true;
}
```

**Why this is better:**
- The Value Area encloses the statistical heart of institutional order flow — where the decisive majority of contracts changed hands.
- Outlier single ticks no longer distort the zone geometry.
- Provides true institutional cost basis (`Vwap`) and maximum volume magnet (`Poc`).

---

## 5.2 OB Mid-Line → Swing VWAP

**Current code** (`DrawOrderBlocks`):

```csharp
ob.Avg = (ob.Top + ob.Bottom) / 2.0;  // geometric center, no volume info
```

**Proposed replacement:**

```csharp
ob.Avg = profile.Vwap;  // The true cost basis of the entire swing
```

**Why this is better:** The VWAP mid-line is where the "average" participant of the swing breaks even. A bounce off the VWAP dashed line signals average participants are defending their position — far more actionable than the geometric center.

---

## 5.3 POC Line & LVN Inside OB Zone

Add internal lines for key structural volume nodes:
1. **POC Line:** Solid horizontal line at `ob.SwingPoc` showing maximum volume concentration.
2. **LVN Line/Zone (Optional):** Faint dotted line at `ob.SwingLvn` showing internal liquidity vacuum where price passed through with minimal friction.

**Visual hierarchy inside the OB:**
1. **Filled zone** = Value Area (VAH to VAL) — the acceptance range
2. **Solid line** = POC (`ob.SwingPoc`) — maximum volume concentration
3. **Dashed line** = Swing VWAP (`ob.Avg`) — institutional cost basis
4. **Dotted line** = LVN (`ob.SwingLvn`) — liquidity void inside the swing
5. **Label** = full order flow dashboard

---

## 5.4 OB Strength Grading by Delta Ratio

Add a `StrengthGrade` enum to `OrderBlockZone`:

| Delta Ratio Range | Grade | Visual |
|---|---|---|
| `abs(ratio) > 0.60` | **Institutional** | Full opacity fill |
| `0.35 < abs(ratio) <= 0.60` | **Strong** | 75% opacity |
| `0.15 < abs(ratio) <= 0.35` | **Moderate** | 50% opacity |
| `abs(ratio) <= 0.15` | **Weak/Retail** | 25% opacity, dotted border |

Additionally, if the delta **opposes** the OB direction (e.g., a bearish OB where buyers were actually dominant = hidden demand), flag it as a **Hidden Divergence OB** with a special outline color.

---

## 5.5 OB Volume Metrics Label → Full Dashboard

**Current label:**
```
"1.23M (45%)"
```

**Proposed label:**
```
"POC: 18,245  |  Δ: +12.4K  |  VWAP: 18,241  |  VAH-VAL: 18,260-18,220"
```

Or compact two-line:
```
Line 1: "POC 18,245  VWAP 18,241"
Line 2: "Δ +12.4K (61%)"
```

Add input parameter `OB - Metrics Display Mode` with options `Compact`, `Full`, `Legacy`.  
See [11-input-parameters.md](11-input-parameters.md) for full parameter declarations.

---

## 5.6 Delta Divergence & The Wyckoff Spring (The "Trap" Detector)

**Logic Flow:**
1. Maintain a list of active `OrderBlockZone` objects.
2. In `OnUpdate`, if price breaches a Bullish OB's `VAL` (`ob.Bottom`):
   - Track the current bar index and record the `NetDelta` of each candle that remains below `VAL`.
   - If price closes back inside the OB (`Close > ob.Bottom`) within a user-defined threshold (e.g., 3 bars) and the cumulative or peak `NetDelta` during the breach was highly negative (e.g., `< -1.5 * AverageDelta`), flag the event:
     ```csharp
     ob.IsSpringActive = true;
     ob.SpringBreachingDelta = breachingDelta;
     ```
3. Set the OB's border rendering style to double-border to visually indicate an active trap.

**Why:** Traditional SMC marks an OB as invalidated the moment its bottom is breached. Order flow proves that stop-runs are often institutional accumulation phases. Tracking the delta during the breach confirms whether sellers were absorbed by a passive limit buyer.

---

## 5.7 Micro-Structure: Origin Candle Imbalance (The Fortress)

**Logic Flow:**
1. When generating a new `OrderBlockZone` at the origin bar (`originAbsIdx`):
   - Call helper `GetMicroDeltaProfile(originAbsIdx, candleHigh, candleLow)`.
   - Divide the candle range into three equal horizontal bands: Top, Middle, Bottom.
   - Sum the `Delta` of all price ticks within each band:
     ```csharp
     double bottomThirdDelta = SumDeltaInRange(profile, candleLow, candleLow + height / 3.0);
     double totalDelta = SumDeltaInRange(profile, candleLow, candleHigh);
     ```
   - If `bottomThirdDelta > (totalDelta * 0.60)` for a bullish OB, upgrade the block:
     ```csharp
     ob.IsFortressOb = true;
     ob.FortressLevel = candleLow + height / 3.0; // The Fortress boundary line
     ```

**Why:** Identifies the exact price levels where institutions were lifting the offer to build their long positions, providing a much higher precision "sniper entry" than the generic midline.

---

## 5.8 Approach Velocity & Volatility Decay (Absorption Wall)

**Logic Flow:**
1. When price comes within `0.5 * ATR` of an active OB zone, analyze the last 3 completed bars:
   - Compute `VolatilityDecayRatio = Sum(Abs(BarDelta)) / Sum(High - Low)`.
   - Compare it against the rolling historical average of the current swing.
   - If the ratio exceeds `AbsorptionRatioSd` (e.g. 1.5 standard deviations):
     - Flag `ob.IsAbsorptionWallActive = true`.
     - Alert user of high-probability hold (Absorption Wall).
   - If the ratio drops significantly while ranges expand:
     - Flag `ob.IsBreakerRiskActive = true`.
     - Alert user of high-probability breakout (Breaker Risk).

**Why:** Rather than waiting for a touch and hoping, the velocity of the approach tells us in advance if limit orders are absorbing the move (compressing range on high delta) or being run over (expanding range on low relative delta).
