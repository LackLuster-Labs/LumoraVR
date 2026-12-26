// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

internal sealed class MarketNoticeTemplate : ListingRowTemplate
{
    private const float Pad = 12f;
    private const float Badge = 32f;
    private const float ButtonGap = 8f;
    private const float WordsSize = DashTheme.FontSmall;
    // under this the buttons go below the words
    private const float StackUnder = 560f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;

    public required SettingsRowFit Fit { get; init; }

    public MarketNoticeTemplate(Dashboard dash, SettingsFonts fonts)
    {
        _dash = dash;
        _fonts = fonts;
    }

    public override bool UsesRowBackground => false;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    private float Width => Fit.Measured ? Fit.Width : 800f;

    private bool Stacked => Width < StackUnder;

    private float ButtonsWidth(MarketNotice notice)
    {
        float wide = 0f;
        foreach (var (word, _, _) in notice.Buttons)
            wide += System.MathF.Ceiling(11f + 15f + 8f + BigAction.Letters(word.Resolve()) + 11f) + ButtonGap;
        return wide;
    }

    private float WordsWidth(MarketNotice notice)
        => Width - Pad * 2f - Badge - 12f - (Stacked || notice.Buttons.Count == 0 ? 0f : ButtonsWidth(notice) + 4f);

    private float WordsTall(MarketNotice notice)
        => System.MathF.Max(1, Fit.MeasureLines(_fonts.Medium, notice.Label, WordsSize, WordsWidth(notice))) * 17f;

    public override float HeightFor(ListingItem item)
    {
        if (item is not MarketNotice notice)
            return 56f;
        float tall = System.MathF.Max(Badge, WordsTall(notice)) + Pad * 2f;
        if (Stacked && notice.Buttons.Count > 0)
            tall += BigTool.Height + ButtonGap;
        return tall;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        row.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(row, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl + 2f);
        var badge = SettingsUI.Child(row, "Badge", new float2(0f, 1f), new float2(0f, 1f), new float2(Pad, -(Pad + Badge)), new float2(Pad + Badge, -Pad));
        var disc = SettingsUI.Panel(badge, DashTheme.Field, color.Transparent, Badge * 0.5f);
        var glyph = SettingsUI.Fill(badge, "Glyph", 8f, 8f, 8f, 8f).AttachComponent<Image>();
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        var words = SettingsUI.Label(row, "Words", _fonts.Medium, WordsSize, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, float2.Zero);
        words.WordWrap.Value = true;
        words.HitTarget.Value = false;
        return new NoticeRow { Owner = this, Host = row, Plate = plate, Disc = disc, Glyph = glyph, Words = words };
    }

    internal sealed class NoticeRow : ListingRow
    {
        public required MarketNoticeTemplate Owner;
        public required Slot Host;
        public required RoundedPanel Plate;
        public required RoundedPanel Disc;
        public required Image Glyph;
        public required Text Words;
        private readonly List<BigTool> _tools = new();
        private readonly List<string> _toolIcons = new();
        private string _icon = string.Empty;

        public IReadOnlyList<BigTool> Tools => _tools;

        public override void Bind(ListingItem item)
        {
            if (item is not MarketNotice notice)
                return;
            // opaque mixes, the window is glass and a see through tint takes on the sky behind it
            SettingsUI.SetPaint(Plate, BigPaint.Mix(DashTheme.Surface, notice.Ink, 0.10f), BigPaint.Mix(DashTheme.Surface, notice.Ink, 0.55f));
            SettingsUI.SetFill(Disc, BigPaint.Mix(DashTheme.Surface, notice.Ink, 0.24f));
            if (_icon != notice.Icon)
            {
                _icon = notice.Icon;
                Glyph.Texture.Target = Owner._dash.IconProvider(notice.Icon)!;
            }
            SettingsUI.SetTint(Glyph, notice.Ink);
            ListingStyle.SetText(Words, notice.Label);
            for (int i = 0; i < notice.Buttons.Count; i++)
            {
                if (i < _tools.Count && _toolIcons[i] == notice.Buttons[i].Icon)
                    continue;
                int index = i;
                var tool = new BigTool(Owner._dash, Host, notice.Buttons[i].Icon, notice.Buttons[i].Word, notice.Ink, () =>
                {
                    if (Item is MarketNotice now && index < now.Buttons.Count)
                        now.Buttons[index].Press();
                });
                // a tool has no way to swap its glyph, so a row reused for another notice makes the button again
                if (i < _tools.Count)
                {
                    _tools[i].Slot.Destroy();
                    _tools[i] = tool;
                    _toolIcons[i] = notice.Buttons[i].Icon;
                }
                else
                {
                    _tools.Add(tool);
                    _toolIcons.Add(notice.Buttons[i].Icon);
                }
            }
            bool stacked = Owner.Stacked;
            float right = Pad, tall = Owner.HeightFor(notice);
            float wordsTall = Owner.WordsTall(notice);
            float body = System.MathF.Max(Badge, wordsTall);
            for (int i = _tools.Count - 1; i >= 0; i--)
            {
                bool on = i < notice.Buttons.Count;
                ListingStyle.SetActive(_tools[i].Slot, on);
                if (!on)
                    continue;
                _tools[i].Set(notice.Buttons[i].Word);
                float top = stacked ? Pad + body + ButtonGap : (tall - BigTool.Height) * 0.5f;
                right += _tools[i].Place(right, top, false) + ButtonGap;
            }
            float left = Pad + Badge + 12f;
            float wordsTop = Pad + (body - wordsTall) * 0.5f;
            SettingsUI.SetOffsets(SettingsUI.Rect(Words.Slot), new float2(left, -(wordsTop + wordsTall)),
                new float2(left + Owner.WordsWidth(notice), -wordsTop));
            SettingsUI.SetAnchors(SettingsUI.Rect(Words.Slot), new float2(0f, 1f), new float2(0f, 1f));
            var badge = SettingsUI.Rect(Disc.Slot);
            SettingsUI.SetOffsets(badge, new float2(Pad, -(Pad + (body - Badge) * 0.5f + Badge)), new float2(Pad + Badge, -(Pad + (body - Badge) * 0.5f)));
        }

        public override void Unbind()
        {
        }
    }
}
