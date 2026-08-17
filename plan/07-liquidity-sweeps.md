# Phase 3 · Liquidity Sweep Improvements

> **Back:** [06 — Market Structure](06-market-structure.md) · **Next:** [08 — Fair Value Gaps](08-fair-value-gaps.md)

**File:** [`SMC/Indicator3.MarketStructure.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.MarketStructure.cs)

---

## 7.1 Sweep Absorption Detection

**Current logic** (`MarkSweptAndStartNew`):

A sweep is flagged when price wicks through the level and closes back inside. All sweeps look identical: dashed-dot line + `"x"` label.

**Proposed enhancement:**

At the sweep bar, query `PriceLevels` at the wick extreme:
- If a bullish sweep (price wicked below support and closed above):
  - High **positive** delta at the wick low = **Absorption Sweep** — strong hands bought into the stop-run. Very bullish.
  - Low / negative delta at the wick low = **Weak Sweep** — just mechanical stop-running, no real buying. Lower confidence.

**Rendering:**
- Absorption sweeps: filled circle bubble (🟢/🔴)
- Weak sweeps: hollow bubble (existing)

**Encoding options:**
- Add a new field `SweepDelta` to `StructureSegment`, or
- Encode it in `StructureSegment.Text` as `"x(A)"` for absorbed vs `"x"` for plain

---

## 7.2 Sweep Quality — Wick Delta Concentration (Advanced Horizon)

Liquidity sweeps are currently flagged mechanically by price wicking through structure and closing back inside. We can separate high-conviction sweeps from weak/slow drifts by looking inside the wick's order flow.

**Imbalance Concentration:**  
Query the delta distribution within the swept portion of the wick itself (prices beyond the swept level).

- A *high-quality sweep* exhibits a sharp concentration of delta (e.g., >80% of the bar's total delta) at the extreme edge of the wick, accompanied by high volume, followed by a rapid rebound. This confirms stops were triggered and immediately absorbed by aggressive counter-orders.
- A *weak sweep* has delta spread evenly throughout the body and wick, representing a slow, drift-based penetration of the level.

**Visual:** Filled, vibrant bubble (🟢/🔴) for high-absorption sweeps, hollow muted bubble for weak sweeps.
