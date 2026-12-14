// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one page of the quick menu, built the first time it shows and polled a few times a second while it does
[ComponentCategory("Hidden")]
[UserspaceOnly]
public abstract class QuickPage : UIComponent
{
    protected const float PollInterval = 0.25f;

    private bool _built;
    private float _poll = PollInterval;

    public QuickMenu? Menu { get; private set; }
    protected Dashboard? Dash => Menu?.Dash;

    public abstract LocaleText Title { get; }

    public bool Built => _built;

    internal void Bind(QuickMenu menu) => Menu = menu;

    public void Show()
    {
        _ = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        if (!_built && Dash != null)
        {
            _built = true;
            Build(Slot, Dash);
        }
        Slot.ActiveSelf.Value = true;
        _poll = PollInterval;
        Poll();
        OnShown();
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    public void Hide()
    {
        if (!Slot.ActiveSelf.Value)
            return;
        Slot.ActiveSelf.Value = false;
        OnHidden();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!_built || World == null)
            return;
        _poll += World.Time.WallDelta;
        if (_poll < PollInterval)
            return;
        _poll = 0f;
        Poll();
    }

    protected abstract void Build(Slot root, Dashboard dash);

    protected virtual void Poll()
    {
    }

    protected virtual void OnShown()
    {
    }

    protected virtual void OnHidden()
    {
    }

    protected static IAssetProvider<FontSet>? Regular(Dashboard dash) => dash.Font.Target;
    protected static IAssetProvider<FontSet>? Semibold(Dashboard dash) => dash.FontSemibold.Target ?? dash.Font.Target;
    protected static IAssetProvider<FontSet>? Bold(Dashboard dash) => dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target;

    protected static Slot Band(Slot parent, string name, float top, float height, float left = 0f, float right = 0f)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(1f, 1f),
            new float2(left, -(top + height)), new float2(-right, -top));

    protected static Text Heading(Slot parent, Dashboard dash, string name, float top, in LocaleText text)
    {
        var label = SettingsUI.Label(parent, name, Semibold(dash), DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(top + 22f)), new float2(0f, -top));
        LocaleTextRegistry.Bind(label, text);
        label.HitTarget.Value = false;
        return label;
    }

    protected static Slot[] Cells(Slot band, int count, float gap)
    {
        var cells = new Slot[count];
        for (int i = 0; i < count; i++)
        {
            float a = (float)i / count;
            float b = (float)(i + 1) / count;
            float left = i == 0 ? 0f : gap * 0.5f;
            float right = i == count - 1 ? 0f : gap * 0.5f;
            cells[i] = SettingsUI.Child(band, "Cell" + i, new float2(a, 0f), new float2(b, 1f), new float2(left, 0f), new float2(-right, 0f));
            cells[i].AttachComponent<DrawBatchRoot>();
        }
        return cells;
    }
}
