# Phase 1 · The Four Data Pillars

> **Back:** [01 — Codebase State](01-codebase-state.md) · **Next:** [03 — Swing Profile Core](03-swing-profile-core.md)

---

## 2.1 Volume Profile (per swing)

A Volume Profile aggregates `PriceLevels` data across **every bar** in the swing leg. For each price level tick, you sum all volume (buy + sell) transacted at that price, clamped strictly within the swing's price range `[pMin, pMax]`.

**Key outputs:**
- **POC (Point of Control):** The single price level where the most total volume traded during the swing. This is where the market spent the most "effort" — institutions that were accumulating or distributing did so heavily here.
- **Value Area High (VAH):** The upper boundary of the price range containing the configured volume percentage (default 68% ±1σ volume core) accumulated greedily from the POC.
- **Value Area Low (VAL):** The lower boundary of the same Value Area.
- **PriceLevels Histogram:** `SortedDictionary<double, double>` representing volume density at native tick granularity.

> **Trading intuition:** If price returns to the POC of a previous swing, it is returning to the price where the most contracts changed hands. This is a magnetic level — institutions have unfinished business there. The VAH and VAL (68% volume core) are the natural boundaries of the high-conviction institutional footprint zone for that swing.

---

## 2.2 Delta Profile (per swing)

Delta = Aggressive Buy Volume − Aggressive Sell Volume at each price level (`PriceLevels.Delta`).

A Delta Profile aggregates `PriceLevels.Delta` across every bar in the swing leg, stored in `SortedDictionary<double, double> DeltaLevels`.

**Key outputs:**
- **DeltaLevels Histogram:** Exact net aggressive buying/selling per price level.
- **Max Absolute Delta:** The peak delta magnitude across the profile (used to scale delta rendering).
- **Net Swing Delta:** Sum of all delta across the swing — the net directional aggression.
- **Delta Ratio:** `Net Swing Delta / Total Swing Volume` → normalized to `[-1, +1]`. Positive means buyers dominated overall.

> **Trading intuition:** High positive delta at a level = aggressive market orders hitting the ask. This is where institutions were *urgently* buying. High negative delta = urgent selling. When price returns to a high-delta level, it is returning to where the strongest conviction was expressed.

---

## 2.3 Chronological Anchored VWAP + Standard Deviation Series

Anchored VWAP is computed bar-by-bar starting from the first bar of the swing leg to the last bar (or current bar if developing).

For each bar:
$$\text{TypicalPrice} = \frac{\text{High} + \text{Low} + \text{Close}}{3.0}$$
$$\text{CurrentVWAP} = \frac{\sum (\text{TypicalPrice} \times \text{Vol})}{\sum \text{Vol}}$$
$$\text{Variance} = \frac{\sum (\text{TypicalPrice}^2 \times \text{Vol})}{\sum \text{Vol}} - \text{CurrentVWAP}^2$$
$$\text{StdDev} = \sqrt{\max(0, \text{Variance})}$$

**Key outputs:**
- **Final Swing VWAP:** Institutional break-even cost basis of the entire swing leg.
- **`VwapPoints` Series:** `List<VwapPoint>` containing `(Time, Vwap, StdDev)` points for dynamic multi-point tracking and volatility expansion analysis.

> **Trading intuition:** VWAP is the **institutional cost basis** of the swing. A position initiated during the swing breaks even at the VWAP. When price revisits the swing VWAP from above (in a bullish swing), it is testing whether the "average buyer" from that move is still in profit. If they absorb price there, the trend continues.

---

## 2.4 Gaussian KDE Smoothing & 3-Layer Topological LVN Detection

Raw volume profiles suffer from discrete tick discretization and noise. To identify genuine liquidity voids (Low Volume Nodes / LVNs), a 3-layer mathematical pipeline is applied:

1. **Gaussian Kernel Density Estimation (KDE):**
   - Convolves the raw histogram with a discrete Gaussian kernel $w_k = \exp\left(-0.5 \times (k / \sigma)^2\right)$ truncated at $\pm 3\sigma$.
   - Adaptive bandwidth $\sigma = \max(1.0, \min(\text{LvnKdeBandwidth}, n/3))$.
   - Mirror-reflection boundary conditions to eliminate edge bias.
2. **Topological Valley Prominence Scan:**
   - Evaluates local minima within the Value Area `[valIdx, vahIdx]` below floor threshold (`LvnProminenceFraction × maxSmoothed`).
   - Measures topological prominence: $\text{Prominence} = \min(P_{\text{left}}, P_{\text{right}}) - v$.
   - Defines valley zone width where smoothed volume is within the bottom 30% of valley depth ($\le v + 0.3 \times \text{Prominence}$).
3. **Scoring & POC Exclusion:**
   - Valley Score $= \text{Prominence} \times \text{Width}$.
   - Discards zones overlapping the POC or narrower than `LvnMinWidthTicks`.
   - Produces `LVN` midpoint, `LvnZoneLow`, and `LvnZoneHigh`.

> **Trading intuition:** An LVN represents a price zone where very few trades executed because price moved through it with extreme velocity or lack of counter-orders. When price returns to an LVN, there is minimal resting liquidity to slow it down — price will "vacuum" through the LVN toward the next High Volume Node (HVN/POC).

---

## Visual Mental Model

```
  SWING (Bearish: from confirmed HIGH to confirmed LOW)
  ─────────────────────────────────────────────────────

  Price │                     Volume Profile (KDE Smoothed)
  Axis  │                     (horizontal bars = volume at each price)
        │
  5430  │ ───── VAH ─────────────────────── ████
  5420  │                                   ██████████   ← POC (most volume here)
  5415  │ ─────────── VWAP ────────────────── ████████
  5410  │ ░░░░░░░░░░░ LVN Zone ░░░░░░░░░░░░ █            ← Deepest valley (Vacuum)
  5400  │                                   ██████
  5395  │ ───── VAL ─────────────────────── ████
        │
        │  Delta Profile (right side, + = buying, - = selling)
        │  5430: Δ -4,200  (sellers dominant at top)
        │  5420: Δ -12,800 ← Peak Negative Delta (strongest sell aggression)
        │  5415: Δ -3,100
        │  5410: Δ +100    (dry volume in LVN)
        │  5400: Δ -2,900
        │  5395: Δ -5,100

  ┌─────────────────────────────────────┐  ← ob.Top = VAH (5430)
  │                                     │
  │  ─ ─ ─ ─ ─ ─ VWAP (5415) ─ ─ ─   │  ← ob.Avg = Swing VWAP
  │  ▓▓▓▓▓▓ POC (5420) ▓▓▓▓▓▓▓▓▓▓▓   │  ← POC line inside zone
  │  ░░░░░░ LVN Zone (5410) ░░░░░░   │  ← Liquidity vacuum zone inside OB
  │  ██ Peak Delta (5420) ██           │  ← coincides with POC here (strong signal)
  │                                     │
  └─────────────────────────────────────┘  ← ob.Bottom = VAL (5395)

  Label: "POC: 5420 | Δ: -12.8K | VWAP: 5415 | LVN: 5410 | VAH-VAL: 5430-5395"
```
