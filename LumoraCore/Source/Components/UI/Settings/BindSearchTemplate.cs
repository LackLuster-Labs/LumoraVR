// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BindSearchTemplate : SettingsRowTemplate
{
    private const float FieldHeight = 34f;
    private const float FieldMin = 220f;
    private const float Cross = 10f;
    private const float CrossBox = 28f;
    private const float ButtonPad = 24f;

    private static readonly LocaleText OpenAll = "Binds.OpenAll".AsLocale("Open all");
    private static readonly LocaleText CloseAll = "Binds.CloseAll".AsLocale("Close all");
    private static readonly LocaleText Prompt = "Binds.Search".AsLocale("Search by name or key");

    private readonly SettingsScreen _screen;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    // sits above the card and isnt part of it
    public override bool Joined => false;

    public BindSearchTemplate(SettingsFonts fonts, SettingsScreen screen, Func<string, IAssetProvider<TextureAsset>?> icons) : base(fonts)
    {
        _screen = screen;
        _icons = icons;
    }

    private float WidthOf(in LocaleText words) => ButtonPad + (Fit?.MeasureWidth(Fonts.Medium, words.Resolve(), DashTheme.FontSmall) ?? 70f);

    private bool OneLine => Fit is not { Measured: true }
        || Fit.Width - WidthOf(OpenAll) - WidthOf(CloseAll) - DashTheme.Gap * 2f >= FieldMin;

    public override float HeightFor(ListingItem item) => OneLine ? FieldHeight : FieldHeight * 2f + DashTheme.Gap;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var host = SettingsUI.Child(row, "Field", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var input = DashTextField.Attach(host, Fonts.Body, SettingsMetrics.LabelSize, string.Empty, 64, BigPaint.CardRim);
        host.GetComponent<RoundedPanel>()!.CornerRadius.Value = SettingsMetrics.ControlRadius;
        var middle = new float2(1f, 0.5f);
        var cross = SettingsUI.Child(host, "Empty", middle, middle, new float2(-CrossBox, -CrossBox * 0.5f), new float2(0f, CrossBox * 0.5f));
        // the cross is drawn on its own slot, a button takes over the tint of an image on the same one
        var crossGlyph = SettingsUI.Child(cross, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-Cross * 0.5f, -Cross * 0.5f), new float2(Cross * 0.5f, Cross * 0.5f)).AttachComponent<Image>();
        crossGlyph.PreserveAspect.Value = true;
        crossGlyph.HitTarget.Value = false;
        crossGlyph.Tint.Value = DashTheme.TextDim;
        crossGlyph.Texture.Target = _icons("close")!;
        SettingsUI.Panel(cross, color.Transparent, color.Transparent, DashTheme.RadiusChip);
        var empty = cross.AttachComponent<Button>();

        var made = new SearchRow
        {
            Template = this,
            Input = input,
            Field = host,
            Empty = cross,
            Open = AddButton(row, "Open"),
            Close = AddButton(row, "Close"),
        };
        input.EditingChanged += (_, text) => made.Find(text);
        // escape puts back what was there before, so it is read once more on the way out
        input.FocusLost += (_, _) => made.Find(input.Text.Value ?? string.Empty);
        empty.Clicked += (_, _) =>
        {
            if (input.IsFocused)
                input.Unfocus();
            input.Text.Value = string.Empty;
            made.Find(string.Empty);
        };
        made.Open.Button.Clicked += (_, _) => made.Fold(true);
        made.Close.Button.Clicked += (_, _) => made.Fold(false);
        return made;
    }

    private SettingsChip AddButton(Slot row, string name)
        => SettingsChip.Build(SettingsUI.Child(row, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero),
            Fonts.Medium, DashTheme.FontSmall, SettingsMetrics.ControlRadius);

    private sealed class SearchRow : ListingRow
    {
        public required BindSearchTemplate Template;
        public required TextInput Input;
        public required Slot Field;
        public required Slot Empty;
        public required SettingsChip Open;
        public required SettingsChip Close;

        public void Find(string text)
        {
            if (Item?.Tag is BindSheet sheet)
                Template._screen.FindBinds(sheet, text);
            ListingStyle.SetActive(Empty, text.Length > 0);
        }

        public void Fold(bool open)
        {
            if (Item?.Tag is BindSheet sheet)
                Template._screen.FoldAll(sheet, open);
        }

        public override void Bind(ListingItem item)
        {
            if (item.Tag is not BindSheet sheet)
                return;
            float width = Template.Fit is { Measured: true } fit ? fit.Width : 800f;
            float open = Template.WidthOf(OpenAll), close = Template.WidthOf(CloseAll);
            bool oneLine = Template.OneLine;
            float top = oneLine ? 0f : FieldHeight + DashTheme.Gap;
            SettingsUI.Place(Field, 0f, 0f, oneLine ? width - open - close - DashTheme.Gap * 2f : width, FieldHeight);
            SettingsUI.Place(Open.Slot, width - close - DashTheme.Gap - open, top, open, FieldHeight);
            SettingsUI.Place(Close.Slot, width - close, top, close, FieldHeight);

            ListingStyle.SetText(Open.Text, OpenAll.Resolve());
            ListingStyle.SetText(Close.Text, CloseAll.Resolve());
            // matches are already open while searching, so both buttons go dead
            bool searching = sheet.Search.Length > 0;
            foreach (var chip in new[] { Open, Close })
            {
                chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, BigPaint.CardRim, searching ? DashTheme.TextMuted : DashTheme.Text);
                chip.SetInteractable(!searching);
            }

            string prompt = Prompt.Resolve();
            if (!string.Equals(Input.Placeholder.Value, prompt, StringComparison.Ordinal))
                Input.Placeholder.Value = prompt;
            ListingStyle.SetActive(Empty, searching);
            if (!Input.IsFocused && !string.Equals(Input.Text.Value, sheet.Search, StringComparison.Ordinal))
                Input.Text.Value = sheet.Search;
        }

        public override void Unbind()
        {
            if (Input.IsFocused)
                Input.Cancel();
        }
    }
}
