// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigTitleRow
{
    public const float SearchWidth = 260f;
    private const float SearchHeight = 32f;
    private const float TitleHeight = 24f;
    private const float LineHeight = 16f;
    private const float BackSize = 32f;
    private const float Magnifier = 14f;
    private const float Tail = 24f;

    public readonly Slot Slot;
    public readonly TextInput? Search;
    private readonly Text _title;
    private readonly Text _line;
    private readonly Slot _back;
    private readonly Slot? _searchHost;
    private readonly Slot? _clear;
    private readonly Slot? _paste;
    private readonly Action<string>? _typed;
    private readonly Action? _entered;
    private readonly Dashboard _dash;
    private readonly System.Collections.Generic.List<BigTool> _tools = new();
    private bool _backShown;
    private bool _searchShown = true;
    private float _laidWidth = -1f;

    public float Height { get; private set; } = SearchHeight;
    public string TitleShown => _title.Content.Value;
    public string LineShown => _line.Slot.ActiveSelf.Value ? _line.Content.Value : string.Empty;
    public Slot BackSlot => _back;
    public Slot? ClearSlot => _clear;
    public Slot? PasteSlot => _paste;

    // no search box when typed and entered are both null
    public BigTitleRow(Dashboard dash, Slot host, Action back, LocaleText? hint = null, Action<string>? typed = null, Action? entered = null)
    {
        Slot = host;
        _dash = dash;
        _typed = typed;
        _entered = entered;
        var regular = dash.Font.Target;
        var bold = dash.FontBold.Target ?? dash.FontSemibold.Target ?? regular;
        _back = SettingsUI.Child(host, "Back", new float2(0f, 1f), new float2(0f, 1f), new float2(0f, -BackSize), new float2(BackSize, 0f));
        IconButton(dash, _back, "back", 14f, QuickLocale.Back, back, plated: true);
        _back.ActiveSelf.Value = false;
        _title = SettingsUI.Label(host, "Title", bold, 20f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero).Shrinks();
        _title.HitTarget.Value = false;
        _line = SettingsUI.Label(host, "Line", regular, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero).Shrinks();
        _line.HitTarget.Value = false;
        _line.Slot.ActiveSelf.Value = false;
        if (typed == null)
            return;

        _searchHost = SettingsUI.Child(host, "Search", new float2(1f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _searchHost.AttachComponent<DrawBatchRoot>();
        // the fields own outline only shows while typing, this one is there so the box can be found at rest - xlinka
        SettingsUI.Panel(_searchHost, BigPaint.CardRim, color.Transparent, DashTheme.RadiusControl + 1f);
        var field = SettingsUI.Fill(_searchHost, "Field", 1f, 1f, 1f, 1f);
        Search = DashTextField.Attach(field, regular, DashTheme.FontSmall, hint?.Resolve() ?? string.Empty, 64);
        if (hint is { } words)
            LocaleTextRegistry.Bind(Search.Placeholder, words);
        if (field.FindChild("Text", recursive: false) is { } text)
            SettingsUI.SetOffsets(SettingsUI.Rect(text), new float2(11f + Magnifier + 7f, 0f), new float2(-(Tail + 7f), 0f));
        var glass = SettingsUI.Child(_searchHost, "Magnifier", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(12f, -Magnifier * 0.5f), new float2(12f + Magnifier, Magnifier * 0.5f));
        var image = glass.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider("inspect");
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.TextMuted;
        Search.EditingChanged += (_, value) => Typed(value);
        Search.Text.OnChanged += _ => Typed(Search.Text.Value ?? string.Empty);
        Search.EditingFinished += (_, value) =>
        {
            Typed(value);
            _entered?.Invoke();
        };
        _clear = SettingsUI.Child(field, "Clear", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(Tail + 4f), -Tail * 0.5f), new float2(-4f, Tail * 0.5f));
        IconButton(dash, _clear, "close", 11f, QuickWorldLocale.ClearSearch, Clear, plated: false);
        _clear.ActiveSelf.Value = false;
        // an empty box gets a paste button where a full one has Clear, a headset or a phone has no Ctrl+V - xlinka
        _paste = SettingsUI.Child(field, "Paste", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(Tail + 4f), -Tail * 0.5f), new float2(-4f, Tail * 0.5f));
        IconButton(dash, _paste, "paste", 13f, QuickWorldLocale.PasteSearch, Paste, plated: false);
        _paste.ActiveSelf.Value = TextInput.ClipboardAvailable;
    }

    public System.Collections.Generic.IReadOnlyList<BigTool> Tools => _tools;

    // goes left of the search box, the last one added sits right next to it
    public BigTool AddTool(string icon, in LocaleText word, in color hue, Action press, color? ink = null)
    {
        var tool = new BigTool(_dash, Slot, icon, word, hue, press, ink);
        _tools.Add(tool);
        _laidWidth = -1f;
        return tool;
    }

    // call after a tools word changed length
    public void Relay()
    {
        float width = _laidWidth;
        _laidWidth = -1f;
        Layout(width);
    }

    internal static void IconButton(Dashboard dash, Slot host, string icon, float size, in LocaleText tip, Action press, bool plated)
    {
        host.AttachComponent<DrawBatchRoot>();
        var rest = plated ? DashTheme.Surface : color.Transparent;
        var plate = SettingsUI.Panel(host, rest, plated ? BigPaint.CardRim : color.Transparent, DashTheme.RadiusControl);
        var slot = SettingsUI.Child(host, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-size * 0.5f, -size * 0.5f), new float2(size * 0.5f, size * 0.5f));
        var glyph = slot.AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider(icon);
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = plated ? DashTheme.Text : DashTheme.TextMuted;
        var button = host.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        LocaleTextRegistry.Bind(button.Tip, tip);
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => { SettingsUI.SetFill(plate, DashTheme.SurfaceHover); SettingsUI.SetTint(glyph, DashTheme.Text); };
        button.HoverExited += _ => { SettingsUI.SetFill(plate, rest); SettingsUI.SetTint(glyph, plated ? DashTheme.Text : DashTheme.TextMuted); };
    }

    private void Typed(string value)
    {
        ListingStyle.SetActive(_clear!, value.Length > 0);
        ListingStyle.SetActive(_paste!, value.Length == 0 && TextInput.ClipboardAvailable);
        _typed?.Invoke(value);
    }

    public void Clear()
    {
        if (Search != null && !string.IsNullOrEmpty(Search.Text.Value))
            Search.Text.Value = string.Empty;
    }

    // first line only, a copied paragraph would search for all of it
    private void Paste()
    {
        if (Search == null)
            return;
        string text = Engine.Current?.InputInterface?.ClipboardText?.GetText() ?? string.Empty;
        int lineEnd = text.IndexOfAny(new[] { '\r', '\n' });
        if (lineEnd >= 0)
            text = text.Substring(0, lineEnd);
        text = text.Trim();
        int most = Search.MaxLength.Value;
        if (most > 0 && text.Length > most)
            text = text.Substring(0, most);
        if (text.Length > 0)
            Search.Text.Value = text;
    }

    public void Set(string title, string line, bool back, bool search = true)
    {
        ListingStyle.SetText(_title, title);
        ListingStyle.SetText(_line, line);
        bool lined = line.Length > 0;
        if (back == _backShown && search == _searchShown && lined == _line.Slot.ActiveSelf.Value)
            return;
        _backShown = back;
        _searchShown = search;
        ListingStyle.SetActive(_back, back);
        ListingStyle.SetActive(_line.Slot, lined);
        if (_searchHost != null)
            ListingStyle.SetActive(_searchHost, search);
        foreach (var tool in _tools)
            ListingStyle.SetActive(tool.Slot, search);
        float width = _laidWidth;
        _laidWidth = -1f;
        Layout(width);
    }

    // true when the row got taller or shorter and what is under it has to move
    public bool Layout(float width)
    {
        if (width <= 1f || MathF.Abs(width - _laidWidth) < 0.5f)
            return false;
        _laidWidth = width;
        bool search = _searchHost != null && _searchShown;
        bool tools = _searchShown && _tools.Count > 0;
        // too tight and the tools drop to icons first, after that the search box goes under everything
        bool tight = tools && width < (search ? SearchWidth : 0f) + ToolsWidth(false) + 260f;
        float beside = tools ? ToolsWidth(tight) : 0f;
        bool under = search && width < SearchWidth + beside + 220f;
        float left = _backShown ? BackSize + 12f : 0f;
        float right = (search && !under ? SearchWidth + 16f : 0f) + beside;
        bool lined = _line.Slot.ActiveSelf.Value;
        float words = lined ? TitleHeight + LineHeight : SearchHeight;
        if (tools)
        {
            float x = under || !search ? 0f : SearchWidth + 10f;
            for (int i = _tools.Count - 1; i >= 0; i--)
                x += _tools[i].Place(x, (words - BigTool.Height) * 0.5f, tight) + 8f;
        }
        SettingsUI.SetOffsets(SettingsUI.Rect(_title.Slot), new float2(left, -(lined ? TitleHeight : SearchHeight)), new float2(-right, 0f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_line.Slot), new float2(left, -(TitleHeight + LineHeight)), new float2(-right, -TitleHeight));
        if (search)
        {
            float top = under ? words + 8f : (words - SearchHeight) * 0.5f;
            SettingsUI.SetOffsets(SettingsUI.Rect(_searchHost!), new float2(under ? -width : -SearchWidth, -(top + SearchHeight)), new float2(0f, -top));
        }
        float height = under ? words + 8f + SearchHeight : words;
        if (height == Height)
            return false;
        Height = height;
        return true;
    }

    private float ToolsWidth(bool tight)
    {
        float width = 2f;
        foreach (var tool in _tools)
            width += tool.WidthFor(tight) + 8f;
        return width;
    }
}
