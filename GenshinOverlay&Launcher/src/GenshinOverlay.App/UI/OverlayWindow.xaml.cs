using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Overlay;

namespace GenshinOverlay.App.UI;

public partial class OverlayWindow : Window
{
    private sealed class SlotVisualGroup
    {
        public required Border WhiteBoxBorder { get; init; }
        public required TextBlock WhiteBoxText { get; init; }
        public required Ellipse BoxWarningDot { get; init; }
        public required Border SkillTrack { get; init; }
        public required Border SkillFill { get; init; }
        public required Border SkillTipTrack { get; init; }
        public required Border SkillTipFill { get; init; }
        public required Border BurstTrack { get; init; }
        public required Border BurstFill { get; init; }
        public required Border BurstTipTrack { get; init; }
        public required Border BurstTipFill { get; init; }
        public required Ellipse StripWarningDot { get; init; }
    }

    private static readonly PartySlotIndex[] AllSlots =
    [
        PartySlotIndex.Slot1,
        PartySlotIndex.Slot2,
        PartySlotIndex.Slot3,
        PartySlotIndex.Slot4
    ];

    private static readonly MacroIndicatorCorner[] AllCorners =
    [
        MacroIndicatorCorner.TopLeft,
        MacroIndicatorCorner.TopRight,
        MacroIndicatorCorner.BottomLeft,
        MacroIndicatorCorner.BottomRight
    ];

    private readonly Dictionary<PartySlotIndex, SlotVisualGroup> _slotVisuals = new(4);
    private readonly Dictionary<MacroIndicatorCorner, Polygon> _macroMarkerVisuals = new(4);
    private readonly Dictionary<MacroIndicatorCorner, double> _lastMarkerSizes = new(4);
    private readonly Dictionary<string, SolidColorBrush> _markerBrushCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SolidColorBrush _trackBrush = CreateFrozenBrush(Color.FromArgb(0xB0, 0x14, 0x16, 0x20));
    private readonly SolidColorBrush _warningRedBrush = CreateFrozenBrush(Color.FromRgb(0xEF, 0x44, 0x44));
    private readonly SolidColorBrush _whiteStrokeBrush = CreateFrozenBrush(Colors.White);

    private SolidColorBrush _boxBgBrush = CreateFrozenBrush(Colors.White);
    private SolidColorBrush _boxBorderBrush = CreateFrozenBrush(Color.FromRgb(0xD2, 0xD2, 0xD2));
    private SolidColorBrush _boxTextBrush = CreateFrozenBrush(Color.FromRgb(0x3B, 0x42, 0x55));
    private SolidColorBrush _readyBrush = CreateFrozenBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
    private SolidColorBrush _cooldownBrush = CreateFrozenBrush(Color.FromRgb(0xEF, 0x44, 0x44));
    private SolidColorBrush _durationInactiveBrush = CreateFrozenBrush(Color.FromRgb(0xFA, 0xCC, 0x15));
    private FontFamily _boxFontFamily = new(OverlaySettings.DefaultFontFamily);

    private string _cachedStyleSignature = string.Empty;
    private DipRect _lastWindowRect;

    public OverlayWindow()
    {
        InitializeComponent();
        InitializeSlotVisuals();
        InitializeMacroMarkerVisuals();
        SourceInitialized += OnWindowSourceInitialized;
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = Win32Interop.GetWindowLongPtrW(hwnd, Win32Interop.GWL_EXSTYLE).ToInt64();
        exStyle |= Win32Interop.WS_EX_TRANSPARENT
                   | Win32Interop.WS_EX_LAYERED
                   | Win32Interop.WS_EX_NOACTIVATE
                   | Win32Interop.WS_EX_TOOLWINDOW;
        Win32Interop.SetWindowLongPtrW(hwnd, Win32Interop.GWL_EXSTYLE, new nint(exStyle));

        // Keep Phase 4's GDI ROI capture seeing straight through to Genshin's native HUD.
        try
        {
            _ = Win32Interop.SetWindowDisplayAffinity(hwnd, Win32Interop.WDA_EXCLUDEFROMCAPTURE);
        }
        catch
        {
            // Ignore on older Windows builds that lack WDA_EXCLUDEFROMCAPTURE.
        }
    }

    public void ApplyStyle(OverlaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var sig = string.Join('|',
            settings.BoxBackgroundHex,
            settings.BoxBorderHex,
            settings.BoxTextColorHex,
            settings.ReadyColorHex,
            settings.CooldownColorHex,
            settings.DurationInactiveColorHex,
            settings.FontFamily);

        if (sig == _cachedStyleSignature)
        {
            return;
        }

        _cachedStyleSignature = sig;
        _boxBgBrush = ParseFrozenBrush(settings.BoxBackgroundHex, Colors.White);
        _boxBorderBrush = ParseFrozenBrush(settings.BoxBorderHex, Color.FromRgb(0xD2, 0xD2, 0xD2));
        _boxTextBrush = ParseFrozenBrush(settings.BoxTextColorHex, Color.FromRgb(0x3B, 0x42, 0x55));
        _readyBrush = ParseFrozenBrush(settings.ReadyColorHex, Color.FromRgb(0x22, 0xC5, 0x5E));
        _cooldownBrush = ParseFrozenBrush(settings.CooldownColorHex, Color.FromRgb(0xEF, 0x44, 0x44));
        _durationInactiveBrush = ParseFrozenBrush(settings.DurationInactiveColorHex, Color.FromRgb(0xFA, 0xCC, 0x15));

        try
        {
            _boxFontFamily = new FontFamily(settings.FontFamily);
        }
        catch
        {
            _boxFontFamily = new FontFamily(OverlaySettings.DefaultFontFamily);
        }

        foreach (var group in _slotVisuals.Values)
        {
            group.WhiteBoxBorder.Background = _boxBgBrush;
            group.WhiteBoxBorder.BorderBrush = _boxBorderBrush;
            group.WhiteBoxText.Foreground = _boxTextBrush;
            group.WhiteBoxText.FontFamily = _boxFontFamily;
        }
    }

    public void ApplyFrame(OverlayFramePlan plan, OverlaySettings settings)
    {
        if (!plan.ShouldShowWindow || plan.WindowDipRect.IsEmpty)
        {
            HideOverlay();
            return;
        }

        ApplyStyle(settings);

        if (plan.WindowDipRect != _lastWindowRect)
        {
            _lastWindowRect = plan.WindowDipRect;
            Left = plan.WindowDipRect.Left;
            Top = plan.WindowDipRect.Top;
            Width = plan.WindowDipRect.Width;
            Height = plan.WindowDipRect.Height;
        }

        OverlayCanvas.Opacity = plan.Opacity;

        foreach (var slot in AllSlots)
        {
            var group = _slotVisuals[slot];
            if (!plan.Slots.TryGetValue(slot, out var state))
            {
                HideGroup(group);
                continue;
            }

            // 1:1 On-Demand White Box
            if (state.ShowWhiteBox && !state.WhiteBoxRect.IsEmpty)
            {
                var br = state.WhiteBoxRect;
                var corner = Math.Clamp(br.Height * 0.14, 2.0, 6.0);
                group.WhiteBoxBorder.CornerRadius = new CornerRadius(corner);
                group.WhiteBoxBorder.Width = br.Width;
                group.WhiteBoxBorder.Height = br.Height;
                group.WhiteBoxText.FontSize = Math.Max(9.0, br.Height * 0.60);
                group.WhiteBoxText.Text = state.WhiteBoxText;

                Canvas.SetLeft(group.WhiteBoxBorder, br.Left);
                Canvas.SetTop(group.WhiteBoxBorder, br.Top);
                group.WhiteBoxBorder.Visibility = Visibility.Visible;

                if (state.ShowPartialPartyDot)
                {
                    var dotSize = Math.Clamp(br.Height * 0.24, 6.0, 10.0);
                    group.BoxWarningDot.Width = dotSize;
                    group.BoxWarningDot.Height = dotSize;
                    Canvas.SetLeft(group.BoxWarningDot, br.Right - (dotSize * 0.65));
                    Canvas.SetTop(group.BoxWarningDot, br.Top - (dotSize * 0.35));
                    group.BoxWarningDot.Visibility = Visibility.Visible;
                }
                else
                {
                    group.BoxWarningDot.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                group.WhiteBoxBorder.Visibility = Visibility.Collapsed;
                group.BoxWarningDot.Visibility = Visibility.Collapsed;
            }

            // Right-Side 2-Piece Strip (Top = E, Bottom = Q) + optional outer 20% duration tips
            if (state.ShowStrip && !state.SkillStripRect.IsEmpty && !state.BurstStripRect.IsEmpty)
            {
                if (state.HasSkillDurationTip && !state.SkillDurationTipRect.IsEmpty)
                {
                    RenderDurationTipPiece(
                        group.SkillTipTrack,
                        group.SkillTipFill,
                        state.SkillDurationTipRect,
                        state.SkillTipState,
                        state.SkillDurationFraction,
                        settings.StripMode,
                        anchorBottom: true);
                }
                else
                {
                    group.SkillTipTrack.Visibility = Visibility.Collapsed;
                }

                RenderStripPiece(
                    group.SkillTrack,
                    group.SkillFill,
                    state.SkillStripRect,
                    state.IsSkillReady,
                    state.SkillCooldownFraction,
                    settings.StripMode);

                RenderStripPiece(
                    group.BurstTrack,
                    group.BurstFill,
                    state.BurstStripRect,
                    state.IsBurstReady,
                    state.BurstCooldownFraction,
                    settings.StripMode);

                if (state.HasBurstDurationTip && !state.BurstDurationTipRect.IsEmpty)
                {
                    RenderDurationTipPiece(
                        group.BurstTipTrack,
                        group.BurstTipFill,
                        state.BurstDurationTipRect,
                        state.BurstTipState,
                        state.BurstDurationFraction,
                        settings.StripMode,
                        anchorBottom: false);
                }
                else
                {
                    group.BurstTipTrack.Visibility = Visibility.Collapsed;
                }

                if (state.ShowPartialPartyDot && !state.ShowWhiteBox)
                {
                    var topAnchor = state.HasSkillDurationTip && !state.SkillDurationTipRect.IsEmpty
                        ? state.SkillDurationTipRect
                        : state.SkillStripRect;
                    var dotSize = Math.Clamp(topAnchor.Width * 0.9, 6.0, 9.0);
                    group.StripWarningDot.Width = dotSize;
                    group.StripWarningDot.Height = dotSize;
                    Canvas.SetLeft(group.StripWarningDot, topAnchor.Right - (dotSize * 0.5));
                    Canvas.SetTop(group.StripWarningDot, topAnchor.Top - (dotSize * 0.5));
                    group.StripWarningDot.Visibility = Visibility.Visible;
                }
                else
                {
                    group.StripWarningDot.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                group.SkillTrack.Visibility = Visibility.Collapsed;
                group.SkillTipTrack.Visibility = Visibility.Collapsed;
                group.BurstTrack.Visibility = Visibility.Collapsed;
                group.BurstTipTrack.Visibility = Visibility.Collapsed;
                group.StripWarningDot.Visibility = Visibility.Collapsed;
            }
        }

        ApplyMacroMarkers(plan.ActiveMacroMarkers);
        ApplyDialogueDiagnostic(plan.DialogueDiagnostic);

        if (!IsVisible)
        {
            Show();
            EnsureTopmostNoActivate();
        }
    }

    private void ApplyDialogueDiagnostic(DialogueDiagnosticOverlayState? state)
    {
        if (state is null || !state.IsVisible)
        {
            DialogueDiagnosticPill.Visibility = Visibility.Collapsed;
            return;
        }

        var accent = GetCachedMarkerBrush(state.AccentHex);
        DialogueDiagDot.Fill = accent;
        DialogueDiagStateText.Foreground = accent;
        DialogueDiagStateText.Text = state.BadgeText;
        DialogueDiagMetricsText.Text = state.MetricsText;
        DialogueDiagnosticPill.BorderBrush = accent;
        DialogueDiagnosticPill.Visibility = Visibility.Visible;
    }

    private void ApplyMacroMarkers(IReadOnlyList<MacroCornerMarkerRenderState> markers)
    {
        foreach (var corner in AllCorners)
        {
            var poly = _macroMarkerVisuals[corner];
            MacroCornerMarkerRenderState? match = null;
            for (var i = 0; i < markers.Count; i++)
            {
                if (markers[i].Corner == corner)
                {
                    match = markers[i];
                    break;
                }
            }

            if (match is null || match.CornerRect.IsEmpty)
            {
                poly.Visibility = Visibility.Collapsed;
                continue;
            }

            var rect = match.CornerRect;
            var size = rect.Width;
            if (!_lastMarkerSizes.TryGetValue(corner, out var prevSize) || Math.Abs(prevSize - size) > 0.01)
            {
                _lastMarkerSizes[corner] = size;
                poly.Points = BuildCornerTrianglePoints(corner, size);
            }

            poly.Fill = GetCachedMarkerBrush(match.ColorHex);
            Canvas.SetLeft(poly, rect.Left);
            Canvas.SetTop(poly, rect.Top);
            poly.Visibility = Visibility.Visible;
        }
    }

    private SolidColorBrush GetCachedMarkerBrush(string colorHex)
    {
        var key = OverlaySettings.NormalizeHexColor(colorHex, MacroDefinition.DefaultIndicatorColorHex);
        if (_markerBrushCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_markerBrushCache.Count >= 32)
        {
            _markerBrushCache.Clear();
        }

        var brush = ParseFrozenBrush(key, Color.FromRgb(0x00, 0xFF, 0x00));
        _markerBrushCache[key] = brush;
        return brush;
    }

    private static PointCollection BuildCornerTrianglePoints(MacroIndicatorCorner corner, double size) =>
        corner switch
        {
            MacroIndicatorCorner.TopLeft => [new Point(0, 0), new Point(size, 0), new Point(0, size)],
            MacroIndicatorCorner.TopRight => [new Point(0, 0), new Point(size, 0), new Point(size, size)],
            MacroIndicatorCorner.BottomLeft => [new Point(0, 0), new Point(0, size), new Point(size, size)],
            MacroIndicatorCorner.BottomRight => [new Point(size, 0), new Point(size, size), new Point(0, size)],
            _ => []
        };

    public void HideOverlay()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    private void RenderStripPiece(
        Border track,
        Border fill,
        DipRect rect,
        bool isReady,
        double cooldownFraction,
        StripFillMode mode)
    {
        var corner = Math.Clamp(rect.Width * 0.30, 1.0, 3.0);
        track.Width = rect.Width;
        track.Height = rect.Height;
        track.CornerRadius = new CornerRadius(corner);
        fill.CornerRadius = new CornerRadius(corner);

        Canvas.SetLeft(track, rect.Left);
        Canvas.SetTop(track, rect.Top);

        if (mode == StripFillMode.Solid)
        {
            track.Background = Brushes.Transparent;
            fill.Background = isReady && cooldownFraction <= 0.001 ? _readyBrush : _cooldownBrush;
            fill.Height = rect.Height;
            fill.VerticalAlignment = VerticalAlignment.Stretch;
        }
        else
        {
            track.Background = _trackBrush;
            if (isReady && cooldownFraction <= 0.001)
            {
                fill.Background = _readyBrush;
                fill.Height = rect.Height;
                fill.VerticalAlignment = VerticalAlignment.Stretch;
            }
            else
            {
                // Draining progress bar anchored to the bottom of the piece
                var frac = Math.Clamp(cooldownFraction, 0.05, 1.0);
                fill.Background = _cooldownBrush;
                fill.Height = rect.Height * frac;
                fill.VerticalAlignment = VerticalAlignment.Bottom;
            }
        }

        track.Visibility = Visibility.Visible;
    }

    private void RenderDurationTipPiece(
        Border track,
        Border fill,
        DipRect rect,
        DurationTipState tipState,
        double durationFraction,
        StripFillMode mode,
        bool anchorBottom)
    {
        var corner = Math.Clamp(rect.Width * 0.25, 1.0, 2.5);
        track.Width = rect.Width;
        track.Height = rect.Height;
        track.CornerRadius = new CornerRadius(corner);
        fill.CornerRadius = new CornerRadius(corner);

        Canvas.SetLeft(track, rect.Left);
        Canvas.SetTop(track, rect.Top);

        switch (tipState)
        {
            case DurationTipState.Active:
                if (mode == StripFillMode.DrainingProgress)
                {
                    track.Background = _trackBrush;
                    fill.Background = _readyBrush;
                    fill.Height = rect.Height * Math.Clamp(durationFraction, 0.15, 1.0);
                    fill.VerticalAlignment = anchorBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
                }
                else
                {
                    track.Background = Brushes.Transparent;
                    fill.Background = _readyBrush;
                    fill.Height = rect.Height;
                    fill.VerticalAlignment = VerticalAlignment.Stretch;
                }
                break;

            case DurationTipState.ReadyInactive:
                track.Background = Brushes.Transparent;
                fill.Background = _durationInactiveBrush;
                fill.Height = rect.Height;
                fill.VerticalAlignment = VerticalAlignment.Stretch;
                break;

            case DurationTipState.CooldownInactive:
            default:
                track.Background = mode == StripFillMode.DrainingProgress ? _trackBrush : Brushes.Transparent;
                fill.Background = _cooldownBrush;
                fill.Height = rect.Height;
                fill.VerticalAlignment = VerticalAlignment.Stretch;
                break;
        }

        track.Visibility = Visibility.Visible;
    }

    private void EnsureTopmostNoActivate()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            _ = Win32Interop.SetWindowPos(
                hwnd,
                Win32Interop.HWND_TOPMOST,
                0, 0, 0, 0,
                Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
        }
    }

    private void InitializeSlotVisuals()
    {
        foreach (var slot in AllSlots)
        {
            var text = new TextBlock
            {
                Foreground = _boxTextBrush,
                FontFamily = _boxFontFamily,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0)
            };

            var boxBorder = new Border
            {
                Background = _boxBgBrush,
                BorderBrush = _boxBorderBrush,
                BorderThickness = new Thickness(1),
                Child = text,
                Visibility = Visibility.Collapsed
            };

            var boxWarningDot = new Ellipse
            {
                Fill = _warningRedBrush,
                Stroke = _whiteStrokeBrush,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed
            };

            var skillFill = new Border { Background = _readyBrush };
            var skillTrack = new Border
            {
                Child = skillFill,
                ClipToBounds = true,
                Visibility = Visibility.Collapsed
            };

            var skillTipFill = new Border { Background = _readyBrush };
            var skillTipTrack = new Border
            {
                Child = skillTipFill,
                ClipToBounds = true,
                Visibility = Visibility.Collapsed
            };

            var burstFill = new Border { Background = _readyBrush };
            var burstTrack = new Border
            {
                Child = burstFill,
                ClipToBounds = true,
                Visibility = Visibility.Collapsed
            };

            var burstTipFill = new Border { Background = _readyBrush };
            var burstTipTrack = new Border
            {
                Child = burstTipFill,
                ClipToBounds = true,
                Visibility = Visibility.Collapsed
            };

            var stripWarningDot = new Ellipse
            {
                Fill = _warningRedBrush,
                Stroke = _whiteStrokeBrush,
                StrokeThickness = 1,
                Visibility = Visibility.Collapsed
            };

            OverlayCanvas.Children.Add(boxBorder);
            OverlayCanvas.Children.Add(boxWarningDot);
            OverlayCanvas.Children.Add(skillTipTrack);
            OverlayCanvas.Children.Add(skillTrack);
            OverlayCanvas.Children.Add(burstTrack);
            OverlayCanvas.Children.Add(burstTipTrack);
            OverlayCanvas.Children.Add(stripWarningDot);

            _slotVisuals[slot] = new SlotVisualGroup
            {
                WhiteBoxBorder = boxBorder,
                WhiteBoxText = text,
                BoxWarningDot = boxWarningDot,
                SkillTrack = skillTrack,
                SkillFill = skillFill,
                SkillTipTrack = skillTipTrack,
                SkillTipFill = skillTipFill,
                BurstTrack = burstTrack,
                BurstFill = burstFill,
                BurstTipTrack = burstTipTrack,
                BurstTipFill = burstTipFill,
                StripWarningDot = stripWarningDot
            };
        }
    }

    private void InitializeMacroMarkerVisuals()
    {
        var defaultBrush = GetCachedMarkerBrush(MacroDefinition.DefaultIndicatorColorHex);
        foreach (var corner in AllCorners)
        {
            var polygon = new Polygon
            {
                Fill = defaultBrush,
                StrokeThickness = 0,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };

            MacroMarkersCanvas.Children.Add(polygon);
            _macroMarkerVisuals[corner] = polygon;
        }
    }

    private static void HideGroup(SlotVisualGroup group)
    {
        group.WhiteBoxBorder.Visibility = Visibility.Collapsed;
        group.BoxWarningDot.Visibility = Visibility.Collapsed;
        group.SkillTrack.Visibility = Visibility.Collapsed;
        group.SkillTipTrack.Visibility = Visibility.Collapsed;
        group.BurstTrack.Visibility = Visibility.Collapsed;
        group.BurstTipTrack.Visibility = Visibility.Collapsed;
        group.StripWarningDot.Visibility = Visibility.Collapsed;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush ParseFrozenBrush(string hex, Color fallback)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color c)
            {
                return CreateFrozenBrush(c);
            }
        }
        catch
        {
            // Fall back safely.
        }

        return CreateFrozenBrush(fallback);
    }
}
