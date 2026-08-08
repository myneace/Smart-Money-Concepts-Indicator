namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;
using TradingPlatform.BusinessLayer;

public partial class SmartMoneyConceptsIndicator : Indicator, IVolumeAnalysisIndicator
{
    #region State fields (persisted across OnUpdate calls — analogous to Pine `var`)

    // --- swing tracking (the crossup/crossdn extreme tracker) ---
    private double _swingUp = double.NaN;
    private double _swingDn = double.NaN;

    // --- BOS/CHoCH state machine ---
    private int _structureStage;          // 0 = not started, 1 = first leg, 2 = trending
    private int _trend;                   // +1 bullish, -1 bearish
    private double _bosLevel = double.NaN;
    private double _chochLevel = double.NaN;
    private int _structureLocIdx;         // absolute bar index (Count-1 style) — Pine's ms.loc
    private double _mainExtreme;          // Pine's ms.main
    private int _tempExtremeIdx;          // Pine's ms.temp
    private string? _lastEventType;       // Pine's ms.txt ("bos" / "choch"), drives candle darkening

    // --- pivot tracking for "Adjusted Points" mode (only index 0 of the Pine arrays is ever read) ---
    private double? _pivotHighPrice;
    private DateTime _pivotHighTime;
    private int _pivotHighAbsIdx;
    private double? _pivotLowPrice;
    private DateTime _pivotLowTime;
    private int _pivotLowAbsIdx;

    // --- bar-rollover detection (drives the once-per-bar gated logic: pivots, FVG creation) ---
    private DateTime _lastProcessedBarTime = DateTime.MinValue;
    private bool _isNewBar;
    // Set each OnUpdate call so ProcessMarketStructure can gate OB creation to confirmed bars only.
    private bool _barConfirmedForStructure;

    // --- ATR(200) kept as a per-bar series so it can be looked up at arbitrary past offsets ---
    private readonly List<double> _atrSeries = new();
    private const int AtrPeriod = 200;

    // --- collections (index 0 = most recent, matching Pine's array.unshift convention) ---
    private readonly List<OrderBlockZone> _bullishObs = new();
    private readonly List<OrderBlockZone> _bearishObs = new();
    private readonly List<FairValueGapZone> _bullishFvgs = new();
    private readonly List<FairValueGapZone> _bearishFvgs = new();
    private readonly List<StructureSegment> _bullSegments = new();
    private readonly List<StructureSegment> _bearSegments = new();

    // min/max contribution for autoscaling (fed by OnTryGetMinMax)
    private double _drawnMin = double.NaN;
    private double _drawnMax = double.NaN;

    #endregion

    // ── IVolumeAnalysisIndicator ──────────────────────────────────────────────
    // Tells Quantower to load per-price (footprint / cluster) buy/sell volume for
    // every bar.  Without this flag, PriceLevels stays empty and delta lookup
    // silently falls back to the existing OHLC-derived boundaries.
    public bool IsRequirePriceLevelsCalculation => true;

    // Called by Quantower once the footprint data finishes loading.  Force a
    // repaint so blocks immediately re-centre themselves on the real delta peaks.
    public void VolumeAnalysisData_Loaded()
    {
        this.Refresh();
    }

    public SmartMoneyConceptsIndicator()
    {
        this.Name = "Smart Money Concepts";
        this.Description = "Market structure (BOS/CHoCH), order blocks and fair value gaps.";
        this.SeparateWindow = false; // overlay on the main price pane, like the original's overlay = true
        this.OnBackGround = true;    // draw behind candles, like Pine's boxes/lines under bars
    }

    protected override void OnInit()
    {
        _swingUp = double.NaN;
        _swingDn = double.NaN;
        _structureStage = 0;
        _trend = 0;
        _bosLevel = double.NaN;
        _chochLevel = double.NaN;
        _pivotHighPrice = null;
        _pivotLowPrice = null;
        _lastProcessedBarTime = DateTime.MinValue;
        _atrSeries.Clear();
        _bullishObs.Clear();
        _bearishObs.Clear();
        _bullishFvgs.Clear();
        _bearishFvgs.Clear();
        _bullSegments.Clear();
        _bearSegments.Clear();
        // Reset the embedded PSAR ZigZag swing-pivot engine.
        ResetPsarZigZag();
    }

    protected override void OnUpdate(UpdateArgs args)
    {
        if (this.Count < 1)
            return;

        DetectNewBar();
        UpdateAtrSeries();
        if (_isNewBar)
            UpdatePivots();

        // Propagate bar-confirmation state for the market structure engine.
        _barConfirmedForStructure = args.Reason != UpdateReason.NewTick;

        // Run PSAR ZigZag pivot engine before market structure so its signals
        // are available to ProcessMarketStructure() on the same tick.
        if (UsePsarZigZag)
            UpdatePsarZigZag();

        ProcessMarketStructure();
        ApplyCandleColor();

        bool barConfirmed = args.Reason != UpdateReason.NewTick;
        if (barConfirmed)
        {
            MitigateOrderBlocks(_bullishObs);
            MitigateOrderBlocks(_bearishObs);
            if (ObHideOverlap)
                HideOverlappingOrderBlocks();
            // Bug fix: only advance activity shading once per closed bar,
            // not on every tick — prevents supply/demand counts from inflating.
            UpdateOrderBlockActivity(_bullishObs);
            UpdateOrderBlockActivity(_bearishObs);
        }

        if (ShowFvg)
        {
            if (_isNewBar)
                CreateNewFairValueGaps();
            MitigateFvgList(_bullishFvgs, isBullishList: true);
            MitigateFvgList(_bearishFvgs, isBullishList: false);
            if (FvgHideOverlap)
                HideOverlappingFvgs();
        }

        RecomputeDrawnMinMax();
    }

    // Feeds OnTryGetMinMax so the price axis autoscales to include any zones currently drawn.
    private void RecomputeDrawnMinMax()
    {
        double min = double.NaN, max = double.NaN;

        void Consider(double v)
        {
            if (double.IsNaN(v)) return;
            if (double.IsNaN(min) || v < min) min = v;
            if (double.IsNaN(max) || v > max) max = v;
        }

        int obShown = Math.Max(0, OrderBlocksCount);
        for (int i = 0; i < Math.Min(obShown, _bullishObs.Count); i++) 
        { 
            // Bug fix: only re-run delta refinement for blocks that haven't been
            // confirmed yet (live bar). Confirmed blocks have stable boundaries.
            if (!_bullishObs[i].IsDeltaRefined)
                RefineOrderBlockWithDelta(_bullishObs[i]);
            Consider(_bullishObs[i].Top); 
            Consider(_bullishObs[i].Bottom); 
        }
        for (int i = 0; i < Math.Min(obShown, _bearishObs.Count); i++) 
        { 
            if (!_bearishObs[i].IsDeltaRefined)
                RefineOrderBlockWithDelta(_bearishObs[i]);
            Consider(_bearishObs[i].Top); 
            Consider(_bearishObs[i].Bottom); 
        }

        int fvgShown = Math.Max(0, FvgCount);
        if (ShowFvg)
        {
            for (int i = 0; i < Math.Min(fvgShown, _bullishFvgs.Count); i++) { Consider(_bullishFvgs[i].Top); Consider(_bullishFvgs[i].Bottom); }
            for (int i = 0; i < Math.Min(fvgShown, _bearishFvgs.Count); i++) { Consider(_bearishFvgs[i].Top); Consider(_bearishFvgs[i].Bottom); }
        }

        _drawnMin = min;
        _drawnMax = max;
    }

    protected override bool OnTryGetMinMax(int fromOffset, int toOffset, out double min, out double max)
    {
        // Our zones are anchored in the past but drawn extending toward the present, so rather
        // than attributing them to a specific offset range we simply union in whatever is
        // currently on screen — harmless over-inclusion that keeps the price axis correct
        // without needing precise per-offset attribution (see the accompanying notes).
        if (!double.IsNaN(_drawnMin) && !double.IsNaN(_drawnMax) && (ShowOrderBlocks || ShowFvg))
        {
            min = _drawnMin;
            max = _drawnMax;
            return true;
        }

        min = double.NaN;
        max = double.NaN;
        return false;
    }
}
