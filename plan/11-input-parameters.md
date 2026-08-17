# Phase 6 · Input Parameters

> **Back:** [10 — Advanced Horizons](10-advanced-horizons.md) · **Next:** [12 — Open Questions](12-open-questions.md)

**File:** [`Indicator3.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/Indicator3.cs)

These are the new input parameter declarations to be added to the settings layout of the indicator.

---

## 11.1 Volume Profile & OB Settings Group

```csharp
[InputParameter("OB - Use Swing Profile for Bounds", 115)]
public bool ObUseSwingValueArea = true;

[InputParameter("VP - Value Area %", 116, 50.0, 95.0, 1.0, 1)]
public double ValueAreaPercent = 68.0;

[InputParameter("OB - Show POC Line", 117)]
public bool ShowObPocLine = true;

[InputParameter("OB - Show LVN Line", 118)]
public bool ShowObLvnLine = false;

[InputParameter("OB - Grade Opacity by Delta", 119)]
public bool ObGradeOpacityByDelta = true;

[InputParameter("OB - Metrics Display Mode", 120, variants: new object[]
{
    "Legacy", SmcObMetricsMode.Legacy,
    "Compact", SmcObMetricsMode.Compact,
    "Full",    SmcObMetricsMode.Full
})]
public SmcObMetricsMode ObMetricsMode = SmcObMetricsMode.Compact;

// ── Gaussian KDE & Topological LVN Parameters ─────────────────────────────
[InputParameter("LVN - Gaussian KDE Bandwidth", 121, 0.5, 10.0, 0.5, 1)]
public double LvnKdeBandwidth = 2.0;

[InputParameter("LVN - Prominence Fraction", 122, 0.05, 0.80, 0.05, 2)]
public double LvnProminenceFraction = 0.30;

[InputParameter("LVN - Minimum Width (Ticks)", 123, 1, 20, 1, 0)]
public int LvnMinWidthTicks = 3;

// ── Micro-structure & Volatility Parameters ───────────────────────────────
[InputParameter("OB - Fortress Delta Threshold %", 124, 50, 100, 5, 0)]
public int FortressDeltaThresholdPercent = 60;

[InputParameter("OB - Volatility Decay Absorption SD", 125, 1.0, 3.0, 0.1, 1)]
public double AbsorptionRatioSd = 1.5;

[InputParameter("OB - Invert Delta Sign", 126)]
public bool InvertDeltaSign = false;
```

---

## 11.2 Market Structure (MS) Settings Group

```csharp
[InputParameter("MS - Require Volume Confirmation on BOS/CHoCH", 20)]
public bool RequireVolumeConfirmation = true;

[InputParameter("MS - Show Soft VWAP Warning", 21)]
public bool ShowVwapWarning = true;

[InputParameter("MS - Show Swing Delta on Labels", 22)]
public bool ShowSwingDeltaLabel = true;
```

---

## 11.3 FVG Settings Group

```csharp
[InputParameter("FVG - Vacuum Volume Ratio Limit %", 121, 1, 20, 1, 0)]
public int FvgVacuumVolumeThresholdPercent = 5;
```

---

## 11.4 Session Filtering Settings Group

```csharp
[InputParameter("Session - Enable Session Filtering", 300)]
public bool EnableSessionFiltering = false;

[InputParameter("Session - Asian Hours (UTC)", 301)]
public string SessionAsianHours = "00:00-08:00";

[InputParameter("Session - London Hours (UTC)", 302)]
public string SessionLondonHours = "08:00-16:00";

[InputParameter("Session - NY AM Hours (UTC)", 303)]
public string SessionNyAmHours = "13:30-16:00";

[InputParameter("Session - NY PM Hours (UTC)", 304)]
public string SessionNyPmHours = "16:00-21:00";
```
