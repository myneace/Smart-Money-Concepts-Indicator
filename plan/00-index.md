# SMC Indicator — Swing Volume Profile · Plan Index

> **Project:** `Indicator3` — Smart Money Concepts (Quantower Algo / C#)  
> **Codebase root:** `c:\Users\LJ JOLO\source\repos\Indicator3\Indicator3`  
> **Master doc:** [`Inution.md`](../Inution.md)

This folder contains the modular, flow-managed breakdown of the full design document.  
Each file is a self-contained unit of work that can be planned, reviewed, and implemented independently.

---

## Plan Flow

```
Phase 1 — Foundation
  01-codebase-state.md         Current state audit & reference architecture
  02-data-sources.md           Volume Profile · Delta Profile · A-VWAP Series · KDE LVN Pipeline
  03-swing-profile-core.md     ComputeProfile engine + KDE smoothing + LVN detection + Cache

Phase 2 — Models & Schema
  04-models.md                 SwingProfile (Price/Delta/Smoothed levels, VwapPoints, LVN), OBZ, SS, FVG

Phase 3 — Feature Implementations
  05-order-blocks.md           OB zone sizing (VAH/VAL/POC/VWAP/LVN), strength grading,
                               label dashboard, Wyckoff Spring, Fortress OB, Absorption Wall
  06-market-structure.md       BOS/CHoCH volume filter, swing quality labels,
                               soft VWAP warning, CVD divergence anchoring
  07-liquidity-sweeps.md       Sweep absorption detection & quality grading
  08-fair-value-gaps.md        FVG void score, VWAP context, KDE LVN-to-HVN bridging

Phase 4 — Drawing & UI
  09-drawing-labels.md         Three-layer OB rendering, delta-graded opacity,
                               adaptive label modes, session tags, Spring/Fortress visuals

Phase 5 — Advanced Horizons
  10-advanced-horizons.md      Value area migrations, MTF A-VWAP series, absorption wall,
                               sweep quality, volume-weighted FVG mitigation,
                               CVD anchoring, session-weighted VAs, approach velocity

Phase 6 — Input Parameters & Decisions
  11-input-parameters.md       All new InputParameter declarations (KDE LVN, VA%, Sessions)
  12-open-questions.md         Q1–Q5 design decisions (All locked via Indicator1 reference)

Phase 7 — Delta Logic Replacement
  13-delta-logic-replacement.md  Critique of GetPeakDeltaPrice, delta profile design,
                                  concrete code replacement with DeltaLevels
```

---

## Decision Registry (Quick Reference)

| Decision | Status | Where |
|---|---|---|
| Q1 — When to compute swing profile | ✅ LOCKED (via `Indicator1.VolumeProfile.cs`) | [12-open-questions.md](12-open-questions.md#q1) |
| Q2 — OB zone sizing (±1σ 68% VA, three-element system) | ✅ LOCKED | [12-open-questions.md](12-open-questions.md#q2) |
| Q3 — Fallback on missing footprint data | ✅ LOCKED | [12-open-questions.md](12-open-questions.md#q3) |
| Q4 — BuildSwingProfile performance | ✅ LOCKED (cache + async load event) | [12-open-questions.md](12-open-questions.md#q4) |
| Q5 — New input parameters | ✅ LOCKED (includes KDE LVN + VA%) | [11-input-parameters.md](11-input-parameters.md) |
| Delta profile replacement | ✅ LOCKED (ready for implementation) | [13-delta-logic-replacement.md](13-delta-logic-replacement.md) |

---

## Files Affected (Cheat Sheet)

| File | Touched By |
|---|---|
| `SMC/Models.cs` | [04-models.md](04-models.md) |
| `SMC/Indicator3.Helpers.cs` | [03-swing-profile-core.md](03-swing-profile-core.md) |
| `SMC/Indicator3.Core.cs` | [03-swing-profile-core.md](03-swing-profile-core.md) (cache field) |
| `SMC/Indicator3.OrderBlocks.cs` | [05-order-blocks.md](05-order-blocks.md), [13-delta-logic-replacement.md](13-delta-logic-replacement.md) |
| `SMC/Indicator3.MarketStructure.cs` | [06-market-structure.md](06-market-structure.md) |
| `SMC/Indicator3.FairValueGaps.cs` | [08-fair-value-gaps.md](08-fair-value-gaps.md) |
| `SMC/Indicator3.Drawing.cs` | [09-drawing-labels.md](09-drawing-labels.md) |
| `Indicator3.cs` | [11-input-parameters.md](11-input-parameters.md) |
