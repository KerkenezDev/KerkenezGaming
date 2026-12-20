using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using GenshinOverlay.App.UI;
using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Monitoring;
using GenshinOverlay.Core.Overlay;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.App.Services;

internal sealed class OverlayRenderController : IDisposable
{
    private readonly AppConfig _config;
    private readonly Func<CombatEngineSnapshot> _getCombatSnapshot;
    private readonly Func<IReadOnlyCollection<string>> _getRunningMacroIds;
    private readonly Func<DialogueDiagnosticOverlayState?>? _getDialogueDiagnosticState;
    private readonly OverlayWindow _window;
    private readonly DispatcherTimer _renderTimer;
    private readonly Stopwatch _previewWatch = new();

    private HudDetectionResult _hudResult = HudDetectionResult.Hidden(default, 1.0);
    private ScreenRect _gameClientRect;
    private double _gameDpiScale = 1.0;
    private bool _gameFocused;
    private TimeSpan _previewDuration;
    private bool _isPreviewActive;
    private bool _isMacroMarkerPreviewOnly;
    private bool _disposed;

    public OverlayRenderController(
        AppConfig config,
        Func<CombatEngineSnapshot> getCombatSnapshot,
        Func<IReadOnlyCollection<string>> getRunningMacroIds,
        Dispatcher dispatcher,
        Func<DialogueDiagnosticOverlayState?>? getDialogueDiagnosticState = null)
    {
        _config = config;
        _getCombatSnapshot = getCombatSnapshot;
        _getRunningMacroIds = getRunningMacroIds;
        _getDialogueDiagnosticState = getDialogueDiagnosticState;
        _window = new OverlayWindow();

        _renderTimer = new DispatcherTimer(DispatcherPriority.Render, dispatcher)
        {
            Interval = GetRefreshInterval()
        };
        _renderTimer.Tick += (_, _) => RenderTick();
    }

    public void UpdateGameSnapshot(GameProcessSnapshot snapshot, double dpiScale)
    {
        _gameFocused = snapshot.IsForeground;
        _gameClientRect = snapshot.ClientRect;
        _gameDpiScale = double.IsFinite(dpiScale) && dpiScale >= 0.5 ? dpiScale : 1.0;
        UpdateTimerState();
    }

    public void UpdateRunningMacros()
    {
        UpdateTimerState();
    }

    public void UpdateDialogueDiagnostic()
    {
        UpdateTimerState();
    }

    public void UpdateHudState(HudDetectionResult hudResult)
    {
        _hudResult = hudResult;
        if (!hudResult.ClientRect.IsEmpty)
        {
            _gameClientRect = hudResult.ClientRect;
        }

        if (double.IsFinite(hudResult.DpiScale) && hudResult.DpiScale >= 0.5)
        {
            _gameDpiScale = hudResult.DpiScale;
        }

        UpdateTimerState();
    }

    public void ApplySettings()
    {
        _renderTimer.Interval = GetRefreshInterval();
        _window.ApplyStyle(_config.Overlay);
        UpdateTimerState();
        if (_renderTimer.IsEnabled)
        {
            RenderTick();
        }
    }

    public void StartPreview(TimeSpan duration)
    {
        _previewDuration = duration;
        _isMacroMarkerPreviewOnly = false;
        _previewWatch.Restart();
        _isPreviewActive = true;
        UpdateTimerState();
        RenderTick();
    }

    public void StartMacroMarkerPreview(TimeSpan duration)
    {
        _previewDuration = duration;
        _isMacroMarkerPreviewOnly = true;
        _previewWatch.Restart();
        _isPreviewActive = true;
        UpdateTimerState();
        RenderTick();
    }

    private TimeSpan GetRefreshInterval()
    {
        var hz = _config.Overlay.RefreshRateHz >= 45 ? 60 : 30;
        return TimeSpan.FromMilliseconds(1000.0 / hz);
    }

    private ScreenRect GetEffectiveClientRect() =>
        _hudResult.IsHudVisible && !_hudResult.ClientRect.IsEmpty
            ? _hudResult.ClientRect
            : _gameClientRect;

    private void UpdateTimerState()
    {
        if (_disposed)
        {
            return;
        }

        var hasCombatOverlay = _config.Overlay.Enabled && _gameFocused && _hudResult.IsHudVisible;
        var hasActiveMacroMarkers = _gameFocused && !GetEffectiveClientRect().IsEmpty && ResolveActiveMacroMarkers().Count > 0;
        var hasDialogueDiag = _gameFocused && !GetEffectiveClientRect().IsEmpty && _getDialogueDiagnosticState?.Invoke()?.IsVisible == true;

        if (_isPreviewActive || hasCombatOverlay)
        {
            if (!_renderTimer.IsEnabled)
            {
                _renderTimer.Start();
            }

            RenderTick();
        }
        else if (hasActiveMacroMarkers || hasDialogueDiag)
        {
            // Corner markers & diagnostic pill are pushed directly on change / 20 Hz diag tick.
            _renderTimer.Stop();
            RenderTick();
        }
        else
        {
            _renderTimer.Stop();
            _window.HideOverlay();
        }
    }

    private void RenderTick()
    {
        if (_disposed)
        {
            return;
        }

        if (_isPreviewActive)
        {
            if (_previewWatch.Elapsed >= _previewDuration)
            {
                _isPreviewActive = false;
                _isMacroMarkerPreviewOnly = false;
                _previewWatch.Stop();
                UpdateTimerState();
                return;
            }

            if (_isMacroMarkerPreviewOnly)
            {
                RenderMacroMarkerPreviewFrame();
            }
            else
            {
                RenderPreviewFrame();
            }

            return;
        }

        if (!_gameFocused)
        {
            _window.HideOverlay();
            return;
        }

        var effectiveHud = _hudResult.IsHudVisible && !_hudResult.ClientRect.IsEmpty
            ? _hudResult
            : HudDetectionResult.Hidden(_gameClientRect, _gameDpiScale);

        if (effectiveHud.ClientRect.IsEmpty)
        {
            _window.HideOverlay();
            return;
        }

        var activeMarkers = ResolveActiveMacroMarkers();
        var diagState = _getDialogueDiagnosticState?.Invoke();
        var shouldRenderCombat = _config.Overlay.Enabled && effectiveHud.IsHudVisible;
        if (!shouldRenderCombat && activeMarkers.Count == 0 && diagState?.IsVisible != true)
        {
            _window.HideOverlay();
            return;
        }

        var (dpiX, dpiY) = ResolveWindowDpiScale(effectiveHud.DpiScale);
        var combat = shouldRenderCombat ? _getCombatSnapshot() : new CombatEngineSnapshot(null, new Dictionary<PartySlotIndex, SlotTimerSnapshot>());
        var plan = OverlayLayoutCalculator.BuildFrame(
            effectiveHud,
            combat,
            _config.Overlay,
            dpiX,
            dpiY,
            activeMarkers,
            _config.Macros.IndicatorSizeDip,
            diagState);
        _window.ApplyFrame(plan, _config.Overlay);
    }

    private void RenderMacroMarkerPreviewFrame()
    {
        var screenW = SystemParameters.PrimaryScreenWidth;
        var screenH = SystemParameters.PrimaryScreenHeight;
        var source = PresentationSource.FromVisual(_window);
        var dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var physW = (int)Math.Round(screenW * dpiX);
        var physH = (int)Math.Round(screenH * dpiY);
        var client = new ScreenRect(0, 0, physW, physH);

        var markers = ResolvePreviewMacroMarkers();
        var previewHud = HudDetectionResult.Hidden(client, dpiX);
        var emptyCombat = new CombatEngineSnapshot(null, new Dictionary<PartySlotIndex, SlotTimerSnapshot>());
        var plan = OverlayLayoutCalculator.BuildFrame(
            previewHud,
            emptyCombat,
            _config.Overlay,
            dpiX,
            dpiY,
            markers,
            _config.Macros.IndicatorSizeDip);
        _window.ApplyFrame(plan, _config.Overlay);
    }

    private List<ActiveMacroMarkerInput> ResolveActiveMacroMarkers()
    {
        if (!_config.Macros.EngineEnabled || _config.Macros.Macros.Count == 0)
        {
            return [];
        }

        var runningIds = _getRunningMacroIds();
        if (runningIds.Count == 0)
        {
            return [];
        }

        var runningSet = runningIds as HashSet<string> ?? new HashSet<string>(runningIds, StringComparer.Ordinal);
        var result = new List<ActiveMacroMarkerInput>(Math.Min(4, runningSet.Count));
        foreach (var macro in _config.Macros.Macros)
        {
            if (macro.IndicatorCorner != MacroIndicatorCorner.None && runningSet.Contains(macro.Id))
            {
                result.Add(new ActiveMacroMarkerInput(macro.IndicatorCorner, macro.IndicatorColorHex));
            }
        }

        return result;
    }

    private List<ActiveMacroMarkerInput> ResolvePreviewMacroMarkers()
    {
        var configured = _config.Macros.Macros
            .Where(m => m.IndicatorCorner != MacroIndicatorCorner.None)
            .Select(m => new ActiveMacroMarkerInput(m.IndicatorCorner, m.IndicatorColorHex))
            .ToList();

        if (configured.Count > 0)
        {
            return configured;
        }

        // Fallback when no macro has a corner assigned yet: preview all 4 corners in default lime.
        return
        [
            new(MacroIndicatorCorner.TopLeft, MacroDefinition.DefaultIndicatorColorHex),
            new(MacroIndicatorCorner.TopRight, MacroDefinition.DefaultIndicatorColorHex),
            new(MacroIndicatorCorner.BottomLeft, MacroDefinition.DefaultIndicatorColorHex),
            new(MacroIndicatorCorner.BottomRight, MacroDefinition.DefaultIndicatorColorHex)
        ];
    }

    private void RenderPreviewFrame()
    {
        var screenW = SystemParameters.PrimaryScreenWidth;
        var screenH = SystemParameters.PrimaryScreenHeight;
        var source = PresentationSource.FromVisual(_window);
        var dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var physW = (int)Math.Round(screenW * dpiX);
        var physH = (int)Math.Round(screenH * dpiY);
        var client = new ScreenRect(0, 0, physW, physH);

        // Scale preview boxes proportionally to primary monitor height.
        var boxH = Math.Max(18, (int)Math.Round(physH * 0.0213));
        var boxW = (int)Math.Round(boxH * 1.18);
        var boxX = physW - (int)Math.Round(physH * 0.052);
        var slot1Y = (int)Math.Round(physH * 0.308);
        var pitch = physH * 0.076;

        var boxes = new Dictionary<PartySlotIndex, ScreenRect>(4);
        for (var i = 1; i <= 4; i++)
        {
            boxes[(PartySlotIndex)i] = new ScreenRect(
                boxX,
                (int)Math.Round(slot1Y + ((i - 1) * pitch)),
                boxW,
                boxH);
        }

        var elapsed = _previewWatch.Elapsed.TotalSeconds;
        var total = Math.Max(1.0, _previewDuration.TotalSeconds);
        var rem = Math.Max(0.1, total - elapsed);

        var previewHud = new HudDetectionResult(
            IsHudVisible: true,
            IsPartialPartyWarning: false,
            DetectedActiveSlot: PartySlotIndex.Slot2,
            ClientRect: client,
            DpiScale: dpiX,
            SlotBoxes: boxes,
            RightStripRects: PartyHudDetector.ComputeRightStripRects(boxes, client),
            DetectedWhiteBoxCount: 3,
            FromCache: false);

        var slots = new Dictionary<PartySlotIndex, SlotTimerSnapshot>
        {
            // Slot 1: Item timer ticking on white box; E continuous Ready + Active (fully green), Q single Ready
            [PartySlotIndex.Slot1] = new(
                PartySlotIndex.Slot1, "p1", "Preview 1", false, 1, 1, true, false, 0, 0, true, 0, 0,
                ItemTimerPhase.Lasting, "Sacrificial Jade", rem, total,
                new WhiteBoxTimerReadout(true, WhiteBoxTimerKind.ItemTimer, TimerVisualState.ItemLasting, "Item", rem, total),
                HasSkillDuration: true, IsSkillDurationActive: true, SkillDurationRemainingSeconds: rem, SkillDurationTotalSeconds: total),
            // Slot 2: Active on-field; E On CD + Active (Red middle + Green top tip!), Q single Ready
            [PartySlotIndex.Slot2] = new(
                PartySlotIndex.Slot2, "p2", "Preview 2", true, 0, 1, false, true, rem, total, true, 0, 0,
                ItemTimerPhase.Disabled, null, 0, 0,
                new WhiteBoxTimerReadout(true, WhiteBoxTimerKind.SkillE, TimerVisualState.SkillCooldown, "E", rem, total),
                HasSkillDuration: true, IsSkillDurationActive: true, SkillDurationRemainingSeconds: rem, SkillDurationTotalSeconds: total),
            // Slot 3: E Ready + Inactive (Green middle + Yellow top tip!), Q On CD + Active (Red middle + Green bottom tip!)
            [PartySlotIndex.Slot3] = new(
                PartySlotIndex.Slot3, "p3", "Preview 3", false, 1, 1, true, false, 0, 0, false, rem, total,
                ItemTimerPhase.Disabled, null, 0, 0,
                WhiteBoxTimerReadout.Idle,
                HasSkillDuration: true, IsSkillDurationActive: false,
                HasBurstDuration: true, IsBurstDurationActive: true, BurstDurationRemainingSeconds: rem, BurstDurationTotalSeconds: total),
            // Slot 4: Standard single E & Q pieces (all Ready)
            [PartySlotIndex.Slot4] = new(
                PartySlotIndex.Slot4, "p4", "Preview 4", false, 1, 1, true, false, 0, 0, true, 0, 0,
                ItemTimerPhase.Disabled, null, 0, 0,
                WhiteBoxTimerReadout.Idle)
        };

        var previewCombat = new CombatEngineSnapshot(PartySlotIndex.Slot2, slots);
        var previewMarkers = ResolvePreviewMacroMarkers();
        var plan = OverlayLayoutCalculator.BuildFrame(
            previewHud,
            previewCombat,
            _config.Overlay,
            dpiX,
            dpiY,
            previewMarkers,
            _config.Macros.IndicatorSizeDip);
        _window.ApplyFrame(plan, _config.Overlay);
    }

    private (double DpiX, double DpiY) ResolveWindowDpiScale(double fallback)
    {
        var source = PresentationSource.FromVisual(_window);
        if (source?.CompositionTarget is not null)
        {
            return (source.CompositionTarget.TransformToDevice.M11, source.CompositionTarget.TransformToDevice.M22);
        }

        var safe = double.IsFinite(fallback) && fallback >= 0.5 ? fallback : 1.0;
        return (safe, safe);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _renderTimer.Stop();
        _window.Close();
    }
}
