// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// the underlined line that swaps the quick menu and the big dash, the same look on both so each finds the other
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DashModeLink : UIComponent
{
    private Text? _text;
    private LocaleText _label;
    private bool _hovered;
    private bool _hooked;

    public EngineSettings.InterfaceMode Target { get; private set; }
    public Button? Button { get; private set; }
    public string Shown => _text?.Content.Value ?? string.Empty;

    internal void Setup(Dashboard dash, EngineSettings.InterfaceMode target, in LocaleText label, TextHorizontalAlignment align)
    {
        Target = target;
        _label = label;
        Slot.AttachComponent<DrawBatchRoot>();
        _text = SettingsUI.FillLabel(Slot, "Text", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim, align);
        _text.RichText.Value = true;
        _text.HitTarget.Value = false;
        Button = Slot.AttachComponent<Button>();
        Button.Clicked += (_, _) => EngineSettings.UiMode = Target;
        Button.HoverEntered += _ => { _hovered = true; Paint(); };
        Button.HoverExited += _ => { _hovered = false; Paint(); };
        LocaleManager.Changed += Paint;
        _hooked = true;
        Paint();
    }

    public override void OnDestroy()
    {
        if (_hooked)
            LocaleManager.Changed -= Paint;
        base.OnDestroy();
    }

    private void Paint()
    {
        if (_text == null || _text.IsDestroyed)
            return;
        ListingStyle.SetText(_text, "<u>" + _label.Resolve() + "</u>");
        ListingStyle.SetTextColor(_text, _hovered ? DashTheme.Text : DashTheme.TextDim);
    }
}
