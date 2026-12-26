// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SheetPictureTemplate : ListingRowTemplate
{
    private const float Wide = 176f;
    private const float Tall = 99f;
    private const float Pad = 12f;
    private const float ButtonGap = 8f;
    private const float StackUnder = 560f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;

    public required SettingsRowFit Fit { get; init; }

    public SheetPictureTemplate(Dashboard dash, SettingsFonts fonts)
    {
        _dash = dash;
        _fonts = fonts;
    }

    public override bool UsesRowBackground => false;
    public override bool Joined => true;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    private bool Stacked => Fit.Measured && Fit.Width < StackUnder;

    public override float HeightFor(ListingItem item)
        => Pad * 2f + Tall + (Stacked && item is SheetPicture { Buttons.Count: > 0 } ? ButtonGap + BigTool.Height : 0f);

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var picture = new SocialPicture(_dash, SettingsUI.Child(row, "Picture", float2.Zero, float2.Zero, float2.Zero, float2.Zero), 10f) { Large = true };
        SettingsUI.Place(picture.Slot, Pad, Pad, Wide, Tall);
        var corner = new float2(0f, 1f);
        var name = SettingsUI.Label(row, "Name", _fonts.Strong, 18f, DashTheme.Text, TextHorizontalAlignment.Left,
            corner, float2.One, new float2(Pad + Wide + 16f, -(Pad + 46f)), new float2(-Pad, -(Pad + 20f))).Shrinks();
        var line = SettingsUI.Label(row, "Line", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            corner, float2.One, new float2(Pad + Wide + 16f, -(Pad + 84f)), new float2(-Pad, -(Pad + 48f)));
        line.WordWrap.Value = true;
        line.VerticalAlignment.Value = TextVerticalAlignment.Top;
        name.HitTarget.Value = line.HitTarget.Value = false;
        return new PictureRow { Owner = this, Host = row, Picture = picture, Name = name, Line = line };
    }

    internal sealed class PictureRow : ListingRow
    {
        public required SheetPictureTemplate Owner;
        public required Slot Host;
        public required SocialPicture Picture;
        public required Text Name;
        public required Text Line;
        private readonly List<BigTool> _tools = new();

        public IReadOnlyList<BigTool> Tools => _tools;

        public override void Bind(ListingItem item)
        {
            if (item is not SheetPicture sheet)
                return;
            var world = sheet.Read();
            Picture.Bind(world, world.Name, world.Icon);
            ListingStyle.SetText(Name, world.Name);
            ListingStyle.SetText(Line, item.Detail);
            while (_tools.Count < sheet.Buttons.Count)
            {
                int index = _tools.Count;
                _tools.Add(new BigTool(Owner._dash, Host, sheet.Buttons[index].Icon, sheet.Buttons[index].Word, ActionColour.Of(ActionColour.PictureSave), () =>
                {
                    if (Item is SheetPicture now && index < now.Buttons.Count)
                        now.Buttons[index].Press();
                }));
            }
            float right = Pad, beside = 0f;
            for (int i = _tools.Count - 1; i >= 0; i--)
            {
                bool on = i < sheet.Buttons.Count;
                ListingStyle.SetActive(_tools[i].Slot, on);
                if (!on)
                    continue;
                _tools[i].Set(sheet.Buttons[i].Word);
                if (Owner.Stacked)
                    continue;
                float wide = _tools[i].WidthFor(false);
                _tools[i].Place(right, Pad + 14f + i * (BigTool.Height + ButtonGap), false);
                beside = System.MathF.Max(beside, wide + 14f);
            }
            if (Owner.Stacked)
            {
                float x = Pad;
                for (int i = 0; i < _tools.Count && i < sheet.Buttons.Count; i++)
                {
                    float wide = _tools[i].WidthFor(false);
                    _tools[i].Place(Owner.Fit.Width - x - wide, Pad + Tall + ButtonGap, false);
                    x += wide + ButtonGap;
                }
            }
            SettingsUI.SetOffsets(SettingsUI.Rect(Name.Slot), new float2(Pad + Wide + 16f, -(Pad + 46f)), new float2(-(Pad + beside), -(Pad + 20f)));
            SettingsUI.SetOffsets(SettingsUI.Rect(Line.Slot), new float2(Pad + Wide + 16f, -(Pad + 84f)), new float2(-(Pad + beside), -(Pad + 48f)));
        }

        public override void Unbind()
        {
        }
    }
}
