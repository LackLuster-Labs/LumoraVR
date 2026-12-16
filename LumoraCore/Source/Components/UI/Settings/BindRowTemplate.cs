// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// while it asks for a key the row says so itself, nothing opens over it - xlinka
internal sealed class BindRowTemplate : SettingsRowTemplate
{
    private const float Pad = 9f;
    private const float ChipHeight = 26f;
    private const float ChipPad = 20f;
    private const float Cross = 9f;
    private const float CrossRoom = 16f;
    private const float Space = 6f;
    private const float MoreWidth = 34f;
    private const float ButtonPad = 24f;
    // with less room than this for the keys the name gets the whole line and they go below it
    private const float KeysMin = 205f;
    private const float Unmeasured = 900f;

    private static readonly color AskFill = BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.2f);
    private static readonly color AskRim = BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.62f);

    private static readonly LocaleText Change = "Settings.Vehicles.Change".AsLocale("Change");
    private static readonly LocaleText SetWord = "Settings.Vehicles.Set".AsLocale("Set");
    private static readonly LocaleText Reset = "Settings.Row.Reset".AsLocale("Reset");
    private static readonly LocaleText Cancel = "Modal.Cancel".AsLocale("Cancel");
    private static readonly LocaleText Add = "Binds.Add".AsLocale("Add another");
    private static readonly LocaleText Pick = "Binds.Pick".AsLocale("Pick from a list");
    private static readonly LocaleText Invert = "Settings.Vehicles.Invert".AsLocale("Invert");
    private static readonly LocaleText Clear = "Settings.Row.Clear".AsLocale("Clear");
    private static readonly LocaleText NotSet = "Settings.Vehicles.NotSet".AsLocale("Not set");

    private static readonly LocaleText[] Extras = { Add, Pick, Invert, Clear };

    private readonly SettingsScreen _screen;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    public BindRowTemplate(SettingsFonts fonts, SettingsScreen screen, Func<string, IAssetProvider<TextureAsset>?> icons) : base(fonts)
    {
        _screen = screen;
        _icons = icons;
    }

    private readonly record struct Box(float X, float Top, float Width, float Height);

    // cached layout for one row, redone when the text, width or language changes
    private sealed class Plan
    {
        public (float Width, int Version, bool Drawer, BindAsk Ask, int Measures, string Locale) For;
        public float Height;
        public Box Label, Hint, Change, More, Reset, Cancel, Pick;
        public readonly List<Box> Chips = new();
        public Box Note;
        public readonly Box[] Extras = new Box[4];
    }

    private float WidthOf(in LocaleText words, float pad = ButtonPad) => pad + TextWidth(Fonts.Medium, words.Resolve());

    private float TextWidth(IAssetProvider<FontSet>? font, string words)
        => Fit?.MeasureWidth(font, words, DashTheme.FontSmall) ?? words.Length * 7f;

    private float NameHeight(string words, float width) => MathF.Max(17f, Room.Block(Fonts.Medium, words, SettingsMetrics.LabelSize, width));

    private float HintHeight(string words, float width) => words.Length == 0 ? 0f : SettingsMetrics.WordGap + Room.Block(Fonts.Body, words, SettingsMetrics.HintSize, width);

    private bool[] ExtrasOf(BindRow row) => new[]
    {
        row.Bound,
        row.Sheet.Page != BindPage.Keys,
        row.Bound && row.Action.AsksEachWay,
        row.Bound,
    };

    private Plan PlanOf(BindRow row)
    {
        float width = Fit is { Measured: true } ? Fit.Width : Unmeasured;
        var ask = _screen.AskOf(row);
        bool drawer = ReferenceEquals(row.Sheet.Drawer, row);
        var wanted = (width, row.Version, drawer, ask, Room.Measures, LocaleManager.CurrentLocale);
        if (row.Plan is Plan kept && kept.For.Equals(wanted))
            return kept;

        var plan = new Plan { For = wanted };
        row.Plan = plan;
        float inset = SettingsMetrics.RowInset, right = width - inset;
        float change = MathF.Max(WidthOf(Change), WidthOf(SetWord)), reset = WidthOf(Reset);
        float moreX = right - MoreWidth, changeX = moreX - Space - change, resetX = changeX - Space - reset;

        float labelWidth = System.Math.Clamp(width * 0.38f, 200f, 380f);
        bool oneLine = resetX - inset - labelWidth - SettingsMetrics.ValueGap * 2f >= KeysMin;
        if (!oneLine)
            labelWidth = right - inset;
        float keysX = oneLine ? inset + labelWidth + SettingsMetrics.ValueGap : inset;
        float keysRight = oneLine ? resetX - SettingsMetrics.ValueGap : right;

        float label = NameHeight(row.Item.Label, labelWidth), hint = HintHeight(row.Item.Detail, labelWidth);
        float name = label + hint;

        var keys = new List<Box>();
        bool crosses = drawer && row.Chips.Count > 1;
        float x = keysX, top = 0f;
        Box Flow(float wide, float gap)
        {
            wide = MathF.Min(wide, keysRight - keysX);
            if (x > keysX && x + wide > keysRight)
            {
                x = keysX;
                top += ChipHeight + Space;
            }
            var box = new Box(x, top, wide, ChipHeight);
            x += wide + gap;
            return box;
        }
        foreach (var chip in row.Chips)
            keys.Add(Flow(TextWidth(Fonts.Medium, chip.Words) + ChipPad + (crosses ? CrossRoom : 0f), Space));
        string note = NoteOf(row);
        var noteBox = note.Length > 0 ? Flow(TextWidth(Fonts.Body, note) + 4f, 0f) : default;
        float keysHeight = top + ChipHeight;
        bool beside = oneLine || (top == 0f && x <= resetX);

        float main = oneLine ? MathF.Max(MathF.Max(name, keysHeight), SettingsMetrics.ControlBand) : name + Space + keysHeight;
        float keysTop = oneLine ? Pad + (main - keysHeight) * 0.5f : Pad + name + Space;
        float nameTop = oneLine ? Pad + (main - name) * 0.5f : Pad;
        plan.Label = new Box(inset, nameTop, labelWidth, label);
        plan.Hint = new Box(inset, nameTop + label + SettingsMetrics.WordGap, labelWidth, MathF.Max(0f, hint - SettingsMetrics.WordGap));
        foreach (var box in keys)
            plan.Chips.Add(box with { Top = box.Top + keysTop });
        plan.Note = noteBox with { Top = noteBox.Top + keysTop };

        float band = SettingsMetrics.ControlBand;
        float buttonsTop = oneLine ? Pad + (main - band) * 0.5f : beside ? keysTop + (ChipHeight - band) * 0.5f : Pad + main + Space;
        plan.More = new Box(moreX, buttonsTop, MoreWidth, band);
        plan.Change = new Box(changeX, buttonsTop, change, band);
        plan.Reset = new Box(resetX, buttonsTop, reset, band);
        float bottom = beside ? Pad + main : buttonsTop + band;

        if (drawer)
        {
            var shown = ExtrasOf(row);
            x = keysX;
            top = bottom + Space + 2f;
            for (int i = 0; i < Extras.Length; i++)
            {
                if (!shown[i])
                    continue;
                float wide = WidthOf(Extras[i]);
                if (x > keysX && x + wide > right)
                {
                    x = keysX;
                    top += band + Space;
                }
                plan.Extras[i] = new Box(x, top, wide, band);
                x += wide + Space;
                bottom = top + band;
            }
        }
        plan.Height = MathF.Max(SettingsMetrics.RowHeight, bottom + Pad);

        if (!ask.Asking)
            return plan;

        // nothing sits where Change was. the pointer is still there and the answer may well be that very click
        float cancel = WidthOf(Cancel), pick = WidthOf(Pick);
        float cancelX = changeX - Space - cancel, pickX = cancelX - Space - pick;
        float askRight = oneLine ? (ask.CanPick ? pickX : cancelX) - SettingsMetrics.ValueGap : right;
        float title = NameHeight(ask.Title, askRight - inset), more = HintHeight(ask.Hint, askRight - inset);
        // a narrow list cant fit both buttons left of that gap
        bool apart = ask.CanPick && pickX < inset;
        float height = MathF.Max(plan.Height, Pad * 2f + title + more + (oneLine ? 0f : (Space + band) * (apart ? 2f : 1f)));
        float askTop = oneLine ? (height - title - more) * 0.5f : Pad;
        float askButtons = oneLine ? (height - band) * 0.5f : height - Pad - band;
        plan.Height = height;
        plan.Label = new Box(inset, askTop, askRight - inset, title);
        plan.Hint = new Box(inset, askTop + title + SettingsMetrics.WordGap, askRight - inset, MathF.Max(0f, more - SettingsMetrics.WordGap));
        plan.Cancel = new Box(cancelX, askButtons, cancel, band);
        plan.Pick = apart ? new Box(inset, askButtons - band - Space, pick, band) : new Box(pickX, askButtons, pick, band);
        return plan;
    }

    private static string NoteOf(BindRow row)
        => !row.Bound ? NotSet.Resolve() : row.Also.Length > 0 ? "Binds.Also".AsLocale("also {0}", row.Also).Resolve() : string.Empty;

    public override float HeightFor(ListingItem item) => item.Tag is BindRow row ? PlanOf(row).Height : Height;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var corner = new float2(0f, 1f);
        var made = new Row
        {
            Template = this,
            Card = SettingsUI.Card(row),
            Label = SettingsUI.Label(row, "Label", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text,
                TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero),
            Hint = SettingsUI.Label(row, "Hint", Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph,
                TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero),
            Ask = SettingsUI.Label(row, "Ask", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.AccentHover,
                TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero),
            Note = SettingsUI.Label(row, "Note", Fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted,
                TextHorizontalAlignment.Left, corner, corner, float2.Zero, float2.Zero),
            Change = AddButton(row, "Change"),
            More = AddButton(row, "More"),
            Reset = AddButton(row, "Reset"),
            Cancel = AddButton(row, "Cancel"),
            Pick = AddButton(row, "Pick"),
            Extras = new SettingsChip[Extras.Length],
        };
        foreach (var text in new[] { made.Label, made.Hint, made.Ask })
        {
            text.WordWrap.Value = true;
            text.Ellipsis.Value = false;
        }
        var dots = SettingsUI.Child(made.More.Slot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-8f, -8f), new float2(8f, 8f));
        made.Dots = dots.AttachComponent<Image>();
        made.Dots.PreserveAspect.Value = true;
        made.Dots.HitTarget.Value = false;
        made.Dots.Texture.Target = _icons("more")!;

        void On(SettingsChip chip, Action<BindRow> press)
            => chip.Button.Clicked += (_, _) =>
            {
                if (made.Item?.Tag is BindRow bind)
                    press(bind);
            };
        On(made.Change, bind => _screen.AskForBind(bind, add: false));
        On(made.More, _screen.ToggleDrawer);
        On(made.Reset, _screen.ResetBind);
        On(made.Cancel, _ => _screen.StopAsking());
        On(made.Pick, _screen.PickBind);
        for (int i = 0; i < Extras.Length; i++)
            made.Extras[i] = AddButton(row, "Extra");
        On(made.Extras[0], bind => _screen.AskForBind(bind, add: true));
        On(made.Extras[1], _screen.PickBind);
        On(made.Extras[2], _screen.InvertBind);
        On(made.Extras[3], _screen.ClearBind);
        Watch(made.Cancel, AskButton.Cancel);
        Watch(made.Pick, AskButton.Pick);
        return made;
    }

    // every press is the answer while a row asks, so these two are told apart by what the pointer is on
    private void Watch(SettingsChip chip, AskButton which)
    {
        chip.Button.HoverEntered += _ => _screen.OverAskButton = which;
        chip.Button.HoverExited += _ =>
        {
            if (_screen.OverAskButton == which)
                _screen.OverAskButton = AskButton.None;
        };
    }

    private SettingsChip AddButton(Slot row, string name)
        => SettingsChip.Build(SettingsUI.Child(row, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero),
            Fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusChip);

    private sealed class KeyCap
    {
        public required SettingsChip Chip;
        public required Image Cross;
        public required RectTransform Words;
    }

    private sealed class Row : ListingRow
    {
        public required BindRowTemplate Template;
        public required CardRow Card;
        public required Text Label;
        public required Text Hint;
        public required Text Ask;
        public required Text Note;
        public required SettingsChip Change;
        public required SettingsChip More;
        public required SettingsChip Reset;
        public required SettingsChip Cancel;
        public required SettingsChip Pick;
        public required SettingsChip[] Extras;
        public Image? Dots;
        public readonly List<KeyCap> Keys = new();

        public override void Bind(ListingItem item)
        {
            if (item.Tag is not BindRow row)
                return;
            var ask = Template._screen.AskOf(row);
            var plan = Template.PlanOf(row);
            bool drawer = ReferenceEquals(row.Sheet.Drawer, row) && !ask.Asking;
            SettingsUI.SetCard(Card, ask.Asking ? AskFill : BigPaint.Card, ask.Asking ? AskRim : BigPaint.CardRim);

            Say(Label, item.Label, plan.Label, !ask.Asking);
            Say(Ask, ask.Title, plan.Label, ask.Asking);
            string hint = ask.Asking ? ask.Hint : item.Detail;
            Say(Hint, hint, plan.Hint, hint.Length > 0);

            string note = NoteOf(row);
            Say(Note, note, plan.Note, note.Length > 0 && !ask.Asking);
            ListingStyle.SetTextColor(Note, row.Bound ? DashTheme.Warning : DashTheme.TextMuted);

            bool crosses = drawer && row.Chips.Count > 1;
            for (int i = 0; i < System.Math.Max(Keys.Count, row.Chips.Count); i++)
            {
                if (i >= Keys.Count)
                    Keys.Add(AddKey(i));
                bool shown = i < row.Chips.Count && !ask.Asking;
                ListingStyle.SetActive(Keys[i].Chip.Slot, shown);
                if (shown)
                    Show(Keys[i], row, plan.Chips[i], row.Chips[i].Words, crosses);
            }

            bool hasExtras = Array.IndexOf(Template.ExtrasOf(row), true) >= 0;
            Button(Change, plan.Change, row.Bound ? BindRowTemplate.Change : SetWord, !ask.Asking, DashTheme.Text);
            Button(Reset, plan.Reset, BindRowTemplate.Reset, row.Changed && !ask.Asking, DashTheme.TextDim);
            Button(Cancel, plan.Cancel, BindRowTemplate.Cancel, ask.Asking, DashTheme.Text, sunk: true);
            Button(Pick, plan.Pick, BindRowTemplate.Pick, ask.Asking && ask.CanPick, DashTheme.Text, sunk: true);
            Button(More, plan.More, default, hasExtras && !ask.Asking, DashTheme.TextDim, lit: drawer);
            if (Dots != null)
                SettingsUI.SetTint(Dots, drawer ? DashTheme.Accent : DashTheme.TextDim);
            var extras = Template.ExtrasOf(row);
            for (int i = 0; i < Extras.Length; i++)
                Button(Extras[i], plan.Extras[i], BindRowTemplate.Extras[i], drawer && extras[i], DashTheme.TextDim);
        }

        private KeyCap AddKey(int index)
        {
            var chip = Template.AddButton(Slot, "Key");
            var middle = new float2(1f, 0.5f);
            var cross = SettingsUI.Child(chip.Slot, "Cross", middle, middle, new float2(-(Cross + 9f), -Cross * 0.5f), new float2(-9f, Cross * 0.5f))
                .AttachComponent<Image>();
            cross.PreserveAspect.Value = true;
            cross.HitTarget.Value = false;
            cross.Tint.Value = DashTheme.TextDim;
            cross.Texture.Target = Template._icons("close")!;
            chip.Button.Clicked += (_, _) =>
            {
                if (Item?.Tag is BindRow row && index < row.Chips.Count)
                    Template._screen.RemoveBind(row, row.Chips[index]);
            };
            return new KeyCap { Chip = chip, Cross = cross, Words = SettingsUI.Rect(chip.Text.Slot) };
        }

        private static void Show(KeyCap key, BindRow row, in Box at, string words, bool cross)
        {
            SettingsUI.Place(key.Chip.Slot, at.X, at.Top, at.Width, at.Height);
            SettingsUI.SetOffsets(key.Words, new float2(6f, 0f), new float2(cross ? -(6f + CrossRoom) : -6f, 0f));
            ListingStyle.SetText(key.Chip.Text, words);
            key.Chip.SetPaint(row.Changed ? AskFill : DashTheme.Field, DashTheme.SurfaceHover, row.Changed ? AskRim : BigPaint.CardRim, DashTheme.Text);
            key.Chip.SetInteractable(cross);
            ListingStyle.SetActive(key.Cross.Slot, cross);
        }

        private static void Say(Text text, string words, in Box at, bool shown)
        {
            ListingStyle.SetActive(text.Slot, shown);
            if (!shown)
                return;
            SettingsUI.Place(text.Slot, at.X, at.Top, at.Width, at.Height);
            ListingStyle.SetText(text, words);
        }

        private static void Button(SettingsChip chip, in Box at, in LocaleText words, bool shown, in color ink, bool lit = false, bool sunk = false)
        {
            ListingStyle.SetActive(chip.Slot, shown);
            if (!shown)
                return;
            SettingsUI.Place(chip.Slot, at.X, at.Top, at.Width, at.Height);
            ListingStyle.SetText(chip.Text, words.Resolve());
            chip.SetPaint(lit ? AskFill : sunk ? DashTheme.Field : DashTheme.SurfaceHover, DashTheme.SurfacePressed, lit || sunk ? AskRim : BigPaint.CardRim, ink);
        }
    }
}
