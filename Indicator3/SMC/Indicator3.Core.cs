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

    // --- soft VWAP warning state ---
    private double _softVwapWarningLevel = double.NaN;
    private DateTime _softVwapWarningTime = DateTime.MinValue;

    // min/max contribution for autoscaling (fed by OnTryGetMinMax)
    private double _drawnMin = double.NaN;
    private double _drawnMax = double.NaN;

    // ── Master Rollback support (multi-tick real-time compatibility) ──────────
    private int _lastBarCount = -1;
    private SmcState _committedState;
    private readonly List<OrderBlockZone> _committedBullishObs = new();
    private readonly List<OrderBlockZone> _committedBearishObs = new();
    private readonly List<FairValueGapZone> _committedBullishFvgs = new();
    private readonly List<FairValueGapZone> _committedBearishFvgs = new();
    private readonly List<StructureSegment> _committedBullSegments = new();
    private readonly List<StructureSegment> _committedBearSegments = new();
    private readonly List<PsarPivot> _committedPsarPivots = new();
    private int _committedAtrCount;
    private double _committedLastAtr = double.NaN;

    private struct SmcState
    {
        public double SwingUp;
        public double SwingDn;
        public int StructureStage;
        public int Trend;
        public double BosLevel;
        public double ChochLevel;
        public int StructureLocIdx;
        public double MainExtreme;
        public int TempExtremeIdx;
        public string? LastEventType;

        public double? PivotHighPrice;
        public DateTime PivotHighTime;
        public int PivotHighAbsIdx;
        public double? PivotLowPrice;
        public DateTime PivotLowTime;
        public int PivotLowAbsIdx;

        public double SoftVwapWarningLevel;
        public DateTime SoftVwapWarningTime;

        public double DrawnMin;
        public double DrawnMax;

        public PsarZigZagState ZzState;
    }

    private void SaveState(ref SmcState s)
    {
        s.SwingUp = _swingUp;
        s.SwingDn = _swingDn;
        s.StructureStage = _structureStage;
        s.Trend = _trend;
        s.BosLevel = _bosLevel;
        s.ChochLevel = _chochLevel;
        s.StructureLocIdx = _structureLocIdx;
        s.MainExtreme = _mainExtreme;
        s.TempExtremeIdx = _tempExtremeIdx;
        s.LastEventType = _lastEventType;

        s.PivotHighPrice = _pivotHighPrice;
        s.PivotHighTime = _pivotHighTime;
        s.PivotHighAbsIdx = _pivotHighAbsIdx;
        s.PivotLowPrice = _pivotLowPrice;
        s.PivotLowTime = _pivotLowTime;
        s.PivotLowAbsIdx = _pivotLowAbsIdx;

        s.SoftVwapWarningLevel = _softVwapWarningLevel;
        s.SoftVwapWarningTime = _softVwapWarningTime;

        s.DrawnMin = _drawnMin;
        s.DrawnMax = _drawnMax;

        SavePsarZigZagState(ref s.ZzState);
    }

    private void LoadState(ref SmcState s)
    {
        _swingUp = s.SwingUp;
        _swingDn = s.SwingDn;
        _structureStage = s.StructureStage;
        _trend = s.Trend;
        _bosLevel = s.BosLevel;
        _chochLevel = s.ChochLevel;
        _structureLocIdx = s.StructureLocIdx;
        _mainExtreme = s.MainExtreme;
        _tempExtremeIdx = s.TempExtremeIdx;
        _lastEventType = s.LastEventType;

        _pivotHighPrice = s.PivotHighPrice;
        _pivotHighTime = s.PivotHighTime;
        _pivotHighAbsIdx = s.PivotHighAbsIdx;
        _pivotLowPrice = s.PivotLowPrice;
        _pivotLowTime = s.PivotLowTime;
        _pivotLowAbsIdx = s.PivotLowAbsIdx;

        _softVwapWarningLevel = s.SoftVwapWarningLevel;
        _softVwapWarningTime = s.SoftVwapWarningTime;

        _drawnMin = s.DrawnMin;
        _drawnMax = s.DrawnMax;

        LoadPsarZigZagState(ref s.ZzState);
    }

    private void CommitCollections()
    {
        _committedBullishObs.Clear();
        foreach (var ob in _bullishObs) _committedBullishObs.Add(ob.Clone());

        _committedBearishObs.Clear();
        foreach (var ob in _bearishObs) _committedBearishObs.Add(ob.Clone());

        _committedBullishFvgs.Clear();
        foreach (var fvg in _bullishFvgs) _committedBullishFvgs.Add(fvg.Clone());

        _committedBearishFvgs.Clear();
        foreach (var fvg in _bearishFvgs) _committedBearishFvgs.Add(fvg.Clone());

        _committedBullSegments.Clear();
        foreach (var seg in _bullSegments) _committedBullSegments.Add(seg.Clone());

        _committedBearSegments.Clear();
        foreach (var seg in _bearSegments) _committedBearSegments.Add(seg.Clone());

        _committedPsarPivots.Clear();
        _committedPsarPivots.AddRange(_zzConfirmedPivots);

        _committedAtrCount = _atrSeries.Count;
        _committedLastAtr = _atrSeries.Count > 0 ? _atrSeries[_atrSeries.Count - 1] : double.NaN;
    }

    private void RollbackCollections()
    {
        _bullishObs.Clear();
        foreach (var ob in _committedBullishObs) _bullishObs.Add(ob.Clone());

        _bearishObs.Clear();
        foreach (var ob in _committedBearishObs) _bearishObs.Add(ob.Clone());

        _bullishFvgs.Clear();
        foreach (var fvg in _committedBullishFvgs) _bullishFvgs.Add(fvg.Clone());

        _bearishFvgs.Clear();
        foreach (var fvg in _committedBearishFvgs) _bearishFvgs.Add(fvg.Clone());

        _bullSegments.Clear();
        foreach (var seg in _committedBullSegments) _bullSegments.Add(seg.Clone());

        _bearSegments.Clear();
        foreach (var seg in _committedBearSegments) _bearSegments.Add(seg.Clone());

        _zzConfirmedPivots.Clear();
        _zzConfirmedPivots.AddRange(_committedPsarPivots);

        while (_atrSeries.Count > _committedAtrCount)
            _atrSeries.RemoveAt(_atrSeries.Count - 1);

        if (_atrSeries.Count > 0 && _atrSeries.Count == _committedAtrCount)
            _atrSeries[_atrSeries.Count - 1] = _committedLastAtr;
    }

    #endregion

    // ── IVolumeAnalysisIndicator ──────────────────────────────────────────────
    // Tells Quantower to load per-price (footprint / cluster) buy/sell volume for
    // every bar.
    public bool IsRequirePriceLevelsCalculation => true;

    // Called by Quantower once the footprint data finishes loading.
    // Rebuild all profiles and retroactively enrich historical zones.
    public void VolumeAnalysisData_Loaded()
    {
        _swingProfileCache.Clear();
        RebuildProfiles();
        RefreshZonesWithFootprintData();
        RecomputeDrawnMinMax();
        SaveState(ref _committedState);
        CommitCollections();    // persist enriched bounds so the next rollback doesn't revert to candle-bounds clones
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
        _softVwapWarningLevel = double.NaN;
        _softVwapWarningTime = DateTime.MinValue;
        _atrSeries.Clear();
        _bullishObs.Clear();
        _bearishObs.Clear();
        _bullishFvgs.Clear();
        _bearishFvgs.Clear();
        _bullSegments.Clear();
        _bearSegments.Clear();
        _developingProfile = null;
        _swingProfileCache.Clear();

        // Rollback state reset
        _lastBarCount = -1;
        _committedState = default;
        _committedBullishObs.Clear();
        _committedBearishObs.Clear();
        _committedBullishFvgs.Clear();
        _committedBearishFvgs.Clear();
        _committedBullSegments.Clear();
        _committedBearSegments.Clear();
        _committedPsarPivots.Clear();
        _committedAtrCount = 0;
        _committedLastAtr = double.NaN;

        // Reset the embedded PSAR ZigZag swing-pivot engine.
        ResetPsarZigZag();
    }

    protected override void OnUpdate(UpdateArgs args)
    {
        if (this.Count < 2)
            return;

        // ── Master Rollback / Commit for multi-tick real-time bar updates ──────
        if (this.Count > _lastBarCount)
        {
            SaveState(ref _committedState);
            CommitCollections();
            _lastBarCount = this.Count;
        }
        else
        {
            LoadState(ref _committedState);
            RollbackCollections();
        }

        UpdateAtrSeries();

        UpdatePivots();

        // Run PSAR ZigZag pivot engine before market structure so its signals
        // are available to ProcessMarketStructure() on the same tick.
        if (UsePsarZigZag)
        {
            UpdatePsarZigZag();
            if (_zzNewPivotThisTick)
                RebuildProfiles();
            else
                UpdateDevelopingProfile();
        }

        ProcessMarketStructure();
        ApplyCandleColor();

        MitigateOrderBlocks(_bullishObs);
        MitigateOrderBlocks(_bearishObs);
        if (ObHideOverlap)
            HideOverlappingOrderBlocks();

        UpdateOrderBlockActivity(_bullishObs);
        UpdateOrderBlockActivity(_bearishObs);

        if (ShowFvg)
        {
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

        if (ShowOrderBlocks)
        {
            int obShown = Math.Max(0, OrderBlocksCount);
            for (int i = 0; i < Math.Min(obShown, _bullishObs.Count); i++) 
            { 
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

    // BUG 8 FIX: Filter zones to the visible bar window [fromOffset, toOffset] so scrolling far
    // from the recent zones does not lock the Y-axis to OB/FVG bounds and squish visible candles.
    protected override bool OnTryGetMinMax(int fromOffset, int toOffset, out double min, out double max)
    {
        if (!ShowOrderBlocks && !ShowFvg)
        {
            min = double.NaN;
            max = double.NaN;
            return false;
        }

        if (this.Count == 0)
        {
            min = double.NaN;
            max = double.NaN;
            return false;
        }

        // Convert offset window to time range so we can compare zone times.
        // fromOffset = right (newest visible bar), toOffset = left (oldest visible bar).
        DateTime rightTime = this.Time(Math.Max(0, fromOffset));
        DateTime leftTime  = this.Time(Math.Min(this.Count - 1, toOffset));

        double localMin = double.NaN, localMax = double.NaN;

        void Consider(double v)
        {
            if (double.IsNaN(v)) return;
            if (double.IsNaN(localMin) || v < localMin) localMin = v;
            if (double.IsNaN(localMax) || v > localMax) localMax = v;
        }

        if (ShowOrderBlocks)
        {
            int obShown = Math.Max(0, OrderBlocksCount);
            for (int i = 0; i < Math.Min(obShown, _bullishObs.Count); i++)
            {
                var z = _bullishObs[i];
                DateTime end = z.IsBreaker ? z.BreakerTime : rightTime;
                if (z.OriginTime <= rightTime && end >= leftTime)
                { Consider(z.Top); Consider(z.Bottom); }
            }
            for (int i = 0; i < Math.Min(obShown, _bearishObs.Count); i++)
            {
                var z = _bearishObs[i];
                DateTime end = z.IsBreaker ? z.BreakerTime : rightTime;
                if (z.OriginTime <= rightTime && end >= leftTime)
                { Consider(z.Top); Consider(z.Bottom); }
            }
        }

        if (ShowFvg)
        {
            int fvgShown = Math.Max(0, FvgCount);
            for (int i = 0; i < Math.Min(fvgShown, _bullishFvgs.Count); i++)
            {
                var z = _bullishFvgs[i];
                DateTime end = z.IsBreaker ? z.BreakerTime : (ExtendFvg ? DateTime.MaxValue : rightTime);
                if (z.OriginTime <= rightTime && end >= leftTime)
                { Consider(z.Top); Consider(z.Bottom); }
            }
            for (int i = 0; i < Math.Min(fvgShown, _bearishFvgs.Count); i++)
            {
                var z = _bearishFvgs[i];
                DateTime end = z.IsBreaker ? z.BreakerTime : (ExtendFvg ? DateTime.MaxValue : rightTime);
                if (z.OriginTime <= rightTime && end >= leftTime)
                { Consider(z.Top); Consider(z.Bottom); }
            }
        }

        if (!double.IsNaN(localMin) && !double.IsNaN(localMax))
        {
            min = localMin;
            max = localMax;
            return true;
        }

        min = double.NaN;
        max = double.NaN;
        return false;
    }
}

