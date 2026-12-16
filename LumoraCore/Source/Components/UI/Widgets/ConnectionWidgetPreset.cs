// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class ConnectionWidgetPreset : WidgetPreset, ILocaleLineHolder
{
    public readonly AssetRef<FontSet> Font;
    public readonly Sync<string> StatusText;
    public readonly Sync<color> DotColor;
    public readonly Sync<color> LabelColor;

    private static readonly color ConnectedDot = DashTheme.Positive;
    private static readonly color SoloDot = DashTheme.Accent;
    private static readonly color OfflineDot = DashTheme.TextMuted;

    private Image? _dotImage;
    private Text? _text;

    public ConnectionWidgetPreset()
    {
        Font = new AssetRef<FontSet>(this);
        StatusText = new Sync<string>(this, "Offline");
        DotColor = new Sync<color>(this, OfflineDot);
        LabelColor = new Sync<color>(this, DashTheme.TextMuted);
    }

    protected override void Build(Widget widget, Slot root)
    {
        var dot = root.AddSlot("Dot");
        var dotRect = dot.AttachComponent<RectTransform>();
        dotRect.AnchorMin.Value = new float2(0f, 0.5f);
        dotRect.AnchorMax.Value = new float2(0f, 0.5f);
        dotRect.OffsetMin.Value = new float2(14f, -5f);
        dotRect.OffsetMax.Value = new float2(24f, 5f);
        _dotImage = dot.AttachComponent<Image>();
        _dotImage.Tint.Value = DotColor.Value;
        if (BackgroundSprite.Target != null)
        {
            _dotImage.Texture.Target = BackgroundSprite.Target;
            _dotImage.NineSlice.Value = true;
            _dotImage.Borders.Value = new float4(5f, 5f, 5f, 5f);
        }

        var builder = new UIBuilder(root);
        builder.Font(Font.Target).FontSize(DashTheme.FontSmall);
        _text = builder.Text(StatusText.Value, DashTheme.FontSmall, LabelColor.Value);
        _text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        var rect = _text.RectTransform;
        if (rect != null)
        {
            rect.AnchorMin.Value = float2.Zero;
            rect.AnchorMax.Value = float2.One;
            rect.OffsetMin.Value = new float2(32f, 0f);
            rect.OffsetMax.Value = float2.Zero;
        }

        RefreshStatus();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        RefreshStatus();
    }

    // what the label last showed -1 offline 0 solo -2 guest N hosting N others, only rebuilt when it changes
    private int _shownState = int.MinValue;

    public void SwapLines(Dictionary<string, string> keys)
    {
        _shownState = int.MinValue;
        RefreshStatus();
    }

    // same source as DebugScreen.BuildNetworkInfo, Engine.Current.ActiveSessionTransferer.Session. no session =
    // offline, only the local user = solo, else connected with a peer count
    private void RefreshStatus()
    {
        if (_dotImage == null || _text == null || _dotImage.IsDestroyed || _text.IsDestroyed)
            return;

        var session = Engine.Current?.ActiveSessionTransferer?.Session;
        int state;
        if (session == null || session.IsDisposed)
        {
            state = -1;
        }
        else
        {
            var world = session.World;
            int users = world?.UserCount ?? 1;
            bool host = world?.IsAuthority ?? true;
            state = users <= 1 ? 0 : host ? users - 1 : -2;
        }
        if (state == _shownState)
            return;
        _shownState = state;

        string label;
        color dot;
        if (state == -1)
        {
            label = WidgetLocale.Offline.Resolve();
            dot = OfflineDot;
        }
        else if (state == 0)
        {
            label = WidgetLocale.Solo.Resolve();
            dot = SoloDot;
        }
        else
        {
            label = (state > 0 ? WidgetLocale.Hosting(state) : WidgetLocale.Connected).Resolve();
            dot = ConnectedDot;
        }

        if (StatusText.Value != label)
            StatusText.Value = label;
        if (_text.Content.Value != label)
        {
            _text.Content.Value = label;
            Slot.GetComponentInParents<Canvas>()?.MarkDirty();
        }
        if (_dotImage.Tint.Value != dot)
        {
            _dotImage.Tint.Value = dot;
            DotColor.Value = dot;
            Slot.GetComponentInParents<Canvas>()?.MarkDirty();
        }
    }
}
