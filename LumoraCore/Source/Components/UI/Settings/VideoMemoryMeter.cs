// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Globalization;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// reads every 2 s, amber over 80% and red near full
// with an unknown card size it shows usage only, attached on its own it stays blank till the row template builds it
[ComponentCategory("Hidden")]
public sealed class VideoMemoryMeter : Component
{
    private const float TrackHeight = 6f;
    private const float ValueWidth = 112f;
    private const float ValueGap = 12f;
    private const double EverySeconds = 0.5;
    private const float WarnShare = 0.8f;
    private const float FullShare = 0.95f;

    private Slot? _track;
    private RectTransform? _fillRect;
    private RoundedPanel? _fill;
    private Text? _value;
    private double _next;
    private long _shownUsed = -1;
    private long _shownTotal = -1;

    internal void Build(SettingsFonts fonts)
    {
        Slot.AttachComponent<DrawBatchRoot>();
        _track = SettingsUI.Band(Slot, "Track", TrackHeight, 0f, ValueWidth + ValueGap);
        SettingsUI.Panel(_track, DashTheme.SurfaceHover, color.Transparent, TrackHeight * 0.5f);
        var fill = SettingsUI.Child(_track, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _fillRect = SettingsUI.Rect(fill);
        _fill = SettingsUI.Panel(fill, DashTheme.IconTeal, color.Transparent, TrackHeight * 0.5f);
        _value = SettingsUI.Label(Slot, "Value", fonts.Medium, DashTheme.FontSmall, BigPaint.RowWord, TextHorizontalAlignment.Right,
            new float2(1f, 0f), new float2(1f, 1f), new float2(-ValueWidth, 0f), float2.Zero, shrinkToFit: true);
        Show();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_value == null || !Slot.IsActive)
            return;
        double now = World.Time.TotalTime;
        if (now < _next)
            return;
        _next = now + EverySeconds;
        Show();
    }

    private void Show()
    {
        long used = MemoryWatch.CardBytes;
        long total = MemoryWatch.VideoTotalBytes;
        if (used == _shownUsed && total == _shownTotal)
            return;
        _shownUsed = used;
        _shownTotal = total;

        bool sized = total > 0;
        if (_track!.ActiveSelf.Value != sized)
            _track.ActiveSelf.Value = sized;
        float share = sized ? System.Math.Clamp((float)((double)used / total), 0f, 1f) : 0f;
        SettingsUI.SetAnchors(_fillRect!, float2.Zero, new float2(share, 1f));
        SettingsUI.SetFill(_fill!, share >= FullShare ? DashTheme.Negative : share >= WarnShare ? DashTheme.Warning : DashTheme.IconTeal);

        string text = used <= 0 ? "-" : sized ? $"{Gigabytes(used)} / {Gigabytes(total)} GB" : $"{Gigabytes(used)} GB";
        if (_value!.Content.Value != text)
            _value.Content.Value = text;
    }

    private static string Gigabytes(long bytes) => (bytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture);
}
