# SMC Indicator — Swing Volume Profile Intuition & Design Notes (Manifest)

> **Project:** `Indicator3` — Smart Money Concepts (Quantower Algo / C#)  
> **Codebase root:** [Indicator3 (Codebase)](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3)  
> **Modular Plans folder:** [plan](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan)  
> **Purpose:** Entry point for the design plans integrating Volume Profile, Delta Profile, and VWAP on every detected swing into the existing indicator.

---

## 🗺️ Architectural Evolution & Modular Plan

The design notes and implementation specifications have been broken down into structured, flow-managed modules. This allows incremental implementation, cleaner testing, and easy review of each phase.

### Phase 1: Foundation
1. **[Codebase State Audit](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/01-codebase-state.md)**  
   *Current state, PSAR ZigZag swing detection, footprint calculations, and existing limitations.*
2. **[The Three Data Sources](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/02-data-sources.md)**  
   *Volume Profile (POC, VAH/VAL), Delta Profile (Imbalances), and Swing VWAP trading intuition and visual mental model.*
3. **[Swing Profile Core & Caching](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/03-swing-profile-core.md)**  
   *The core `BuildSwingProfile` loop, ±1σ Value Area calculation, and `GetOrBuildSwingProfile` memory caching system to maintain performance.*

### Phase 2: Schema Configuration
4. **[New Models & Structs](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/04-models.md)**  
   *Updates to `Models.cs` containing the new `SwingProfile` struct and fields for `OrderBlockZone`, `StructureSegment`, and `FairValueGapZone`.*

### Phase 3: Core Indicators
5. **[Order Block (OB) Improvements](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/05-order-blocks.md)**  
   *Transitioning boundaries to Value Area limits, swing VWAP midlines, internal POC lines, strength grading, Wyckoff Spring trap detection, Fortress OB structures, and approach velocity indicators.*
6. **[Market Structure & Break Filters](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/06-market-structure.md)**  
   *Volume-filtered confirmation on BOS/CHoCH, swing quality delta labels, soft VWAP warnings, and Cumulative Volume Delta (CVD) divergence anchoring.*
7. **[Liquidity Sweep Improvements](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/07-liquidity-sweeps.md)**  
   *Active absorption vs. weak sweep detection using footprint wick delta concentration.*
8. **[Fair Value Gap (FVG) Improvements](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/08-fair-value-gaps.md)**  
   *Volume void score calculation, premium/discount labeling against swing VWAP, and LVN-to-HVN gap-fill bridging.*

### Phase 4: Drawing & Chart Interface
9. **[Drawing & Label Formatting](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/09-drawing-labels.md)**  
   *Multi-layer rendering, delta-graded opacities, height-gated adaptive metrics label rendering (micro/compact/full), and session/absorption warnings.*

### Phase 5: Predictive Auction Mechanics
10. **[Advanced Horizons Specs](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/10-advanced-horizons.md)**  
    *Complete specification for Value Area migrations, multi-timeframe VWAP confluence, passive absorption indicators, volume-weighted mitigations, and velocity failure predictors.*

### Phase 6: System Configuration
11. **[New Input Parameters](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/11-input-parameters.md)**  
    *C# parameters declaration schema for `Indicator3.cs` settings panel.*
12. **[Open Questions & Decisions](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/12-open-questions.md)**  
    *Locked decisions on Q2 (sizing), Q3 (footprint fallback constraints), Q4 (performance), and Q5 parameters, with Q1 pending user input.*

### Phase 7: Optimization & Refactoring
13. **[Delta Logic Replacement Analysis](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/plan/13-delta-logic-replacement.md)**  
    *Deep-dive critique comparing the fragile single-tick `GetPeakDeltaPrice` with the robust empirical `SwingProfile` delta distribution.*

---

## 🎯 Current Status

- **Plan Diversification:** Completed. The monolithic design document has been modularized and stored in the `/plan` directory.
- **Next Step:** Provide the reference sample for `GetOrBuildSwingProfile` execution timing to address Q1, then initiate code integration.
