// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialNoteTemplate : ListingRowTemplate
{
    private const float MaxWidth = 460f;

    private readonly Dashboard _dash;

    public SocialNoteTemplate(Dashboard dash) => _dash = dash;

    public override bool UsesRowBackground => false;

    public override float HeightFor(ListingItem item)
        => item is not SocialNoteItem note ? 60f : note.Aside ? 34f : note.Button.Length > 0 ? 196f : 148f;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new NoteRow(_dash, row);

    private sealed class NoteRow : ListingRow
    {
        private readonly Dashboard _dash;
        private readonly Slot _icon;
        private readonly Image _glyph;
        private readonly Text _words;
        private readonly Slot _chipRow;
        private readonly SocialChip _chip;
        private string _iconShown = string.Empty;

        public NoteRow(Dashboard dash, Slot row)
        {
            _dash = dash;
            _icon = SettingsUI.Child(row, "Icon", new float2(0.5f, 1f), new float2(0.5f, 1f), new float2(-24f, -72f), new float2(24f, -24f));
            SettingsUI.Panel(_icon, BigPaint.Soft(ActionColour.Of(ActionColour.Friends)), color.Transparent, 14f);
            var glyph = SettingsUI.Child(_icon, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-12f, -12f), new float2(12f, 12f));
            _glyph = glyph.AttachComponent<Image>();
            _glyph.PreserveAspect.Value = true;
            _glyph.HitTarget.Value = false;
            _glyph.Tint.Value = ActionColour.Of(ActionColour.Friends);
            _words = SettingsUI.Label(row, "Words", dash.Font.Target, DashTheme.FontSmall + 1f, DashTheme.TextDim, TextHorizontalAlignment.Center,
                new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
            _words.WordWrap.Value = true;
            _words.Ellipsis.Value = false;
            _words.HitTarget.Value = false;
            _chipRow = SettingsUI.Child(row, "Press", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(148f + SocialChip.Height)), new float2(0f, -148f));
            _chip = new SocialChip(dash, QuickCentre.Row(_chipRow, "Row", 0f), "Chip", _ => (Item as SocialNoteItem)?.Press?.Invoke());
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SocialNoteItem note)
                return;
            ListingStyle.SetText(_words, note.Words);
            ListingStyle.SetTextColor(_words, note.Loud ? DashTheme.Warning : DashTheme.TextDim);
            ListingStyle.SetActive(_icon, !note.Aside);
            bool press = !note.Aside && note.Button.Length > 0;
            ListingStyle.SetActive(_chipRow, press);
            if (press)
                _chip.Set(new SocialDeed(SocialAct.Open, note.Button, ActionColour.Of(ActionColour.Friends)));
            if (_iconShown != note.Icon)
            {
                _iconShown = note.Icon;
                _glyph.Texture.Target = _dash.IconProvider(note.Icon);
            }
            var rect = SettingsUI.Rect(_words.Slot);
            _words.HorizontalAlignment.Value = note.Aside ? TextHorizontalAlignment.Left : TextHorizontalAlignment.Center;
            if (note.Aside)
            {
                SettingsUI.SetAnchors(rect, new float2(0f, 1f), new float2(1f, 1f));
                SettingsUI.SetOffsets(rect, new float2(2f, -34f), float2.Zero);
                return;
            }
            float half = System.MathF.Min(MaxWidth, System.MathF.Max(200f, (Slot.Parent?.GetComponent<RectTransform>()?.ArrangedRect.width ?? MaxWidth) - 16f)) * 0.5f;
            SettingsUI.SetAnchors(rect, new float2(0.5f, 1f), new float2(0.5f, 1f));
            SettingsUI.SetOffsets(rect, new float2(-half, -136f), new float2(half, -84f));
        }
    }
}
