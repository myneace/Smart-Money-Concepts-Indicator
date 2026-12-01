# Smart Money Concepts Indicator

A high-performance [Quantower](https://www.quantower.com/) chart indicator that combines **Smart Money Concepts (Market Structure, Order Blocks, Fair Value Gaps, Liquidity Sweeps)** with **Volume Analysis / Footprint data** — including PSAR ZigZag swing pivots, Swing Volume Profiles (Value Area, POC, VWAP), Gaussian KDE Low Volume Nodes (LVN), and multi-tick real-time state rollback.

![License](https://img.shields.io/badge/license-MIT-blue.svg)
![Platform](https://img.shields.io/badge/platform-Quantower-informational)
![.NET](https://img.shields.io/badge/.NET-10.0--windows-purple)
![Lang](https://img.shields.io/badge/language-C%23-green)

---

## Table of Contents

- [Features](#features)
- [Screenshots](#screenshots)
- [Requirements](#requirements)
- [Installation](#installation)
- [Configuration](#configuration)
- [Architecture](#architecture)
- [Building from Source](#building-from-source)
- [Contributing](#contributing)
- [License](#license)

---

## Features

| Feature | Description |
|---|---|
| **Market Structure (BOS / CHoCH)** | Swing-based Break of Structure and Change of Character with `ExtremePoints` and `AdjustedPoints` algorithms |
| **PSAR ZigZag Pivots** | Parabolic SAR-driven swing pivot engine feeding market structure and swing volume profiles |
| **Liquidity Sweeps & Bubbles** | Highlights liquidity sweeps, structure bubbles, optional trend candle coloring, and soft VWAP warnings |
| **Order Blocks & Breakers** | ATR-limited or full-candle OBs, Close/Wick/Average mitigation, overlap hiding, breaker conversion, and mid-lines |
| **Swing Volume Profile** | Uses Quantower `IVolumeAnalysisIndicator` footprint data for Value Area OB bounds, POC lines, and swing delta labels |
| **Gaussian KDE LVN** | Topological Low Volume Node detection with configurable KDE bandwidth, prominence fraction, and minimum tick width |
| **Micro-Structure Badges** | Delta-graded OB opacity, Fortress OB delta threshold, volatility decay absorption, approach combat, and spring/upthrust badges |
| **Fair Value Gaps (FVG)** | Bullish/bearish FVGs with ATR threshold filter, breaker mode, overlap hiding, unmitigated extension, and vacuum volume filter |
| **Session Filtering** | Optional UTC session windows for Asian, London, NY AM, and NY PM |
| **Multi-Tick Rollback** | Deterministic `CommitCollections` / `RollbackCollections` state management across live intra-bar ticks |

---

## Screenshots

### Chart View & Smart Money Concepts
![Quantower Chart](assets/screenshot.png)

---

## Requirements

| Component | Version |
|---|---|
| [Quantower](https://www.quantower.com/) | v1.146.18+ |
| .NET SDK | 10.0 (for building from source) |
| Windows | 10 / 11 |
| Feed | Volume Analysis / footprint data recommended for Swing Profile, POC, LVN, and Delta features |

---

## Installation

### Option A — Pre-built DLL (recommended)

1. Download the latest release from the [Releases](../../releases) page.
2. Copy the compiled files into:
   ```
   C:\Quantower\Settings\Scripts\Indicators\SmartMoneyConcepts\
   ```
   The folder must contain:
   - `SmartMoneyConcepts.dll`
3. Restart Quantower (or reload scripts from the Scripts panel).
4. Add **Smart Money Concepts** to any chart.

### Option B — Build from Source

See [Building from Source](#building-from-source).

---

## Configuration

All parameters are exposed in the Quantower indicator settings panel.

### PSAR ZigZag (Swing Pivot Engine)

| Parameter | Default | Description |
|---|---|---|
| **MS - Use PSAR ZigZag Pivots** | `true` | Enable Parabolic SAR ZigZag swing pivot detection |
| **MS - PSAR ZigZag: SAR Start** | `0.02` | Initial SAR acceleration factor |
| **MS - PSAR ZigZag: SAR Increment** | `0.02` | SAR acceleration step |
| **MS - PSAR ZigZag: SAR Maximum** | `0.2` | Maximum SAR acceleration factor |
| **MS - PSAR ZigZag: Draw Pivots** | `false` | Render confirmed PSAR ZigZag pivot markers on chart |

### Market Structure

| Parameter | Default | Description |
|---|---|---|
| **MS - Show Swing Structure (BOS / CHoCH)** | `true` | Draw BOS and CHoCH structure lines |
| **MS - Swing Length** | `5` | Lookback length for swing pivot detection |
| **MS - Structure Algorithm** | `AdjustedPoints` | `ExtremePoints` or `AdjustedPoints` |
| **MS - Show Liquidity Sweeps** | `true` | Highlight liquidity sweep events |
| **MS - Show Bubbles** | `true` | Render structure event bubbles |
| **MS - Color Candles By Trend** | `false` | Color chart bars according to current market structure trend |
| **MS - Max Structure Lines Kept** | `100` | Maximum historical structure segments retained (`10–200`) |
| **MS - Bullish / Bearish Color** | Cyan / Magenta | Colors for bullish and bearish structure elements |
| **MS - Require Volume Confirmation on BOS/CHoCH** | `true` | Gate structure breaks with volume confirmation |
| **MS - Show Soft VWAP Warning** | `true` | Display soft VWAP warning marker |
| **MS - Show Swing Delta on Labels** | `true` | Append swing delta metrics to structure labels |

### Order Blocks, Volume Profile & LVN

| Parameter | Default | Description |
|---|---|---|
| **OB - Show Order Blocks** | `true` | Render bullish and bearish order blocks |
| **OB - Show Last N** | `5` | Maximum number of recent OBs displayed (`0–50`) |
| **OB - Construction** | `Length` | `Length` (ATR limited) or `Full` candle |
| **OB - ATR Divisor Length** | `5` | ATR divisor length for OB construction (`1–50`) |
| **OB - Mitigation Method** | `Close` | `Close`, `Wick`, or `Average` |
| **OB - Hide Overlap** | `true` | Hide overlapping OBs (`KeepRecent` or `KeepOld`) |
| **OB - Show Breaker Blocks** | `false` | Convert mitigated OBs into breaker blocks |
| **OB - Show Buy/Sell Activity Shading** | `true` | Shade OB interior by buy/sell activity |
| **OB - Show Mid-Line / Volume Metrics** | `true` | Draw OB 50% mid-line and volume metrics (`Legacy`, `Compact`, `Full`) |
| **OB - Use Swing Profile for Bounds** | `true` | Refine OB bounds using Swing Volume Profile Value Area |
| **VP - Value Area %** | `68.0` | Value Area percentage (`50.0–95.0`) |
| **OB - Show POC Line / LVN Line** | `true` / `false` | Draw internal POC and LVN levels inside OBs |
| **OB - Grade Opacity by Delta** | `true` | Scale OB fill opacity by directional delta |
| **LVN - Gaussian KDE Bandwidth** | `2.0` | KDE smoothing bandwidth (`0.5–10.0`) |
| **LVN - Prominence Fraction** | `0.30` | Minimum topological prominence (`0.05–0.80`) |
| **LVN - Minimum Width (Ticks)** | `3` | Minimum LVN width in ticks (`1–20`) |
| **OB - Fortress Delta Threshold %** | `60` | Minimum delta % for Fortress OB classification (`50–100`) |
| **OB - Volatility Decay Absorption SD** | `1.5` | Standard deviation threshold for absorption detection (`1.0–3.0`) |
| **OB - Invert Delta Sign** | `false` | Invert delta sign interpretation if required by feed |
| **OB - Show Approach / Downthrust Badges** | `true` / `true` | Show approach combat and spring/upthrust badges |

### Fair Value Gaps (FVG)

| Parameter | Default | Description |
|---|---|---|
| **FVG - Show Fair Value Gaps** | `true` | Render bullish and bearish FVGs |
| **FVG - Display Mode** | `FairValueGap` | `FairValueGap` or `Breakers` |
| **FVG - Show Last N** | `5` | Maximum number of recent FVGs displayed (`0–50`) |
| **FVG - Mitigation Method** | `Close` | `Close`, `Wick`, or `Average` |
| **FVG - Threshold (x ATR)** | `0` | Minimum FVG size as a multiple of ATR (`0–2`) |
| **FVG - Hide Overlap** | `true` | Hide overlapping FVGs (`KeepRecent` or `KeepOld`) |
| **FVG - Show Mid-Line / Extend Unmitigated** | `true` / `false` | Draw 50% mid-line and extend unmitigated gaps |
| **FVG - Vacuum Volume Ratio Limit %** | `5` | Maximum volume ratio threshold for vacuum FVG detection (`1–20`) |

### Session Filtering

| Parameter | Default | Description |
|---|---|---|
| **Session - Enable Session Filtering** | `false` | Restrict session-aware logic to configured UTC windows |
| **Session - Asian / London / NY AM / NY PM (UTC)** | `00:00-08:00`, `08:00-13:30`, `13:30-16:00`, `16:00-21:00` | Configurable UTC session time ranges |

---

## Architecture

`SmartMoneyConceptsIndicator` is organized as a C# partial class across modular files in [`SmartMoneyConcepts/SMC/`](SmartMoneyConcepts/SMC/):

```
Quantower Engine (Bars + IVolumeAnalysisIndicator Footprint)
      │
      ├── VolumeAnalysisData_Loaded()   [retroactive footprint enrichment]
      │
      ▼ OnUpdate(args)
SmartMoneyConcepts.Core.cs
      ├── SaveState / LoadState + CommitCollections / RollbackCollections
      ├── UpdateAtrSeries() & UpdatePivots()
      ├── SmartMoneyConcepts.PsarZigZag.cs       [PSAR ZigZag pivots]
      ├── SmartMoneyConcepts.VolumeProfile.cs    [Swing Profile + KDE LVN]
      ├── SmartMoneyConcepts.MarketStructure.cs  [BOS / CHoCH / Sweeps]
      ├── SmartMoneyConcepts.OrderBlocks.cs      [OBs / Breakers / Activity]
      ├── SmartMoneyConcepts.FairValueGaps.cs    [FVGs / Breakers / Vacuum]
      └── RecomputeDrawnMinMax()                 [viewport-filtered OnTryGetMinMax]
                │
                ▼
SmartMoneyConcepts.Drawing.cs   [OnPaintChart() — GDI+ chart rendering]
```

**Module breakdown:**
- [`SmartMoneyConcepts.cs`](SmartMoneyConcepts/SmartMoneyConcepts.cs) — All `[InputParameter]` definitions and indicator configuration.
- [`Models.cs`](SmartMoneyConcepts/SMC/Models.cs) — Enums and zone/profile data structures (`OrderBlockZone`, `FairValueGapZone`, `StructureSegment`, `SwingProfile`).
- [`SmartMoneyConcepts.Core.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.Core.cs) — Lifecycle (`OnInit`, `OnUpdate`, `VolumeAnalysisData_Loaded`, `OnTryGetMinMax`) and multi-tick rollback state.
- [`SmartMoneyConcepts.PsarZigZag.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.PsarZigZag.cs) — Parabolic SAR ZigZag pivot engine.
- [`SmartMoneyConcepts.MarketStructure.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.MarketStructure.cs) — BOS/CHoCH state machine, sweeps, and candle coloring.
- [`SmartMoneyConcepts.OrderBlocks.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.OrderBlocks.cs) — OB detection, mitigation, overlap filtering, and activity updates.
- [`SmartMoneyConcepts.FairValueGaps.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.FairValueGaps.cs) — FVG detection, mitigation, and overlap filtering.
- [`SmartMoneyConcepts.VolumeProfile.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.VolumeProfile.cs) — Swing Volume Profile builder, `ConcurrentDictionary` cache, Gaussian KDE LVN, and session parsing.
- [`SmartMoneyConcepts.Drawing.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.Drawing.cs) — GDI+ rendering in `OnPaintChart`.
- [`SmartMoneyConcepts.Helpers.cs`](SmartMoneyConcepts/SMC/SmartMoneyConcepts.Helpers.cs) — Shared math, bar, and volume helpers.

---

## Building from Source

### Prerequisites
- .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`)
- Quantower v1.146.18 installed at `C:\Quantower\`

### Steps

```powershell
# Clone
git clone https://github.com/myneace/Smart-Money-Concepts-Indicator.git
cd Smart-Money-Concepts-Indicator

# Build Release (output goes directly to Quantower indicators folder)
dotnet build SmartMoneyConcepts\SmartMoneyConcepts.csproj --configuration Release
```

> [!NOTE]
> The `.csproj` output path is hardcoded to `C:\Quantower\TradingPlatform\v1.146.18\..\..\Settings\Scripts\Indicators\SmartMoneyConcepts`. If your Quantower is installed elsewhere or on a different version, update `OutputPath` and `HintPath` in [`SmartMoneyConcepts.csproj`](SmartMoneyConcepts/SmartMoneyConcepts.csproj).

### Expected Build Output
```
Build succeeded.
  0 Error(s)
```

---

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to report bugs, propose features, and submit pull requests.

---

## License

This project is licensed under the **MIT License** — see [LICENSE](LICENSE) for details.
