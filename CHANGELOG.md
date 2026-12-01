# Changelog

All notable changes to **Smart Money Concepts** are documented here.

Format follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/) and this project adheres to [Semantic Versioning](https://semver.org/).

---

## [Unreleased]

---

## [1.0.0] — 2026-12-01

### Added
- Initial public release of **Smart Money Concepts** for Quantower (`net10.0-windows`).
- **Market Structure Engine**: Swing-based BOS / CHoCH detection with `ExtremePoints` and `AdjustedPoints` algorithms, liquidity sweeps, trend candle coloring, structure bubbles, and optional volume confirmation.
- **PSAR ZigZag Pivot Engine**: Parabolic SAR-driven swing pivot detection (`UsePsarZigZag`) feeding swing profile construction and structure breaks.
- **Swing Volume Profile & Footprint Enrichment**: `IVolumeAnalysisIndicator` integration (`IsRequirePriceLevelsCalculation => true`) with `VolumeAnalysisData_Loaded()` retroactive enrichment, Value Area (`ValueAreaPercent`) OB bounds, POC lines, and `ConcurrentDictionary` profile caching.
- **Gaussian KDE Topological LVN**: Low Volume Node detection (`LvnKdeBandwidth`, `LvnProminenceFraction`, `LvnMinWidthTicks`) with optional OB LVN line rendering.
- **Order Blocks**: ATR-limited or full-candle construction, Close/Wick/Average mitigation, overlap hiding, breaker block conversion, buy/sell activity shading, delta-graded opacity, Fortress OB delta threshold, approach combat badges, and downthrust/upthrust badges.
- **Fair Value Gaps (FVG)**: Bullish/bearish FVG detection, ATR threshold filter, Close/Wick/Average mitigation, breaker mode, overlap hiding, mid-line, unmitigated extension, and vacuum volume ratio filtering.
- **Session Filtering**: Configurable UTC session windows for Asian, London, NY AM, and NY PM sessions.
- **Multi-tick Real-time Rollback**: `SaveState`/`LoadState` and `CommitCollections`/`RollbackCollections` to keep live bar updates deterministic.

### Fixed
- Viewport-filtered `OnTryGetMinMax(fromOffset, toOffset, ...)` so off-screen OB/FVG zones do not squish visible candles on the price axis.

[Unreleased]: https://github.com/myneace/Smart-Money-Concepts-Indicator/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/myneace/Smart-Money-Concepts-Indicator/releases/tag/v1.0.0
