// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldCard
{
    public static readonly LocaleText MatureWord = "Worlds.Published.Badge.Mature".AsLocale("18+");
    public static readonly color MatureFill = new(DashTheme.Negative.r, DashTheme.Negative.g, DashTheme.Negative.b, 0.92f);

    public const float DefaultWidth = 216f;
    public const float DefaultHeight = 150f;

    private const float ChipInset = 10f;
    private const float TextInset = 12f;
    private const float ModeChipWidth = 62f;
    private const float BadgeWidth = 88f;
    // group tag is 2-6 chars, about half a mode word. it takes the left corner and pushes the mode chip along, no
    // group = no change
    private const float GroupChipWidth = 52f;
    private const float ChipGap = 6f;

    // art has to inset by exactly this, a RoundedPanel outline is a shape with the fill drawn inset on top
    // so a transparent overlay panel floods the card with the outline colour instead of making a ring, ffs -xlinka
    private const float FrameThickness = 2f;

    // faces stay off the picture, each is a stencil mask and its square corners would show through
    private const float FriendsBandHeight = 34f;
    private const float FriendFace = 24f;
    private const float FriendFaceStep = 28f;
    private const float FriendDot = 9f;
    private const int FriendFacesShown = 3;
    private const float NameBottom = 32f;
    private const float MetaBottom = 12f;

    public readonly Slot Root;
    public Action? Activate;
    private Action? _closeAction;
    private readonly PillButton _close;

    private readonly ArtBlock _art;
    private readonly RoundedPanel _frame;
    private readonly Text _name;
    private readonly Text _meta;
    private readonly RectTransform _artRect;
    private readonly RectTransform _nameRect;
    private readonly RectTransform _metaRect;
    private Slot? _friendsBand;
    private Text? _friendsWho;
    private readonly List<(Slot Slot, PeopleAvatar Face)> _friendFaces = new(FriendFacesShown);
    private string _friendsKey = string.Empty;
    private readonly Chip _modeChip;
    private readonly Chip _groupChip;
    private readonly Chip _badge;
    private readonly Chip _matureChip;
    private readonly int _nameBudget;
    private readonly int _metaBudget;
    private readonly float _width;
    private string _chipLayout = string.Empty;

    public WorldCard(BrowserParts parts, Slot parent, string name,
        float width = DefaultWidth, float height = DefaultHeight)
    {
        // char budgets scale with card width so smaller template tiles clip in the right place
        _width = width;
        _nameBudget = (int)(width / 8.8f);
        _metaBudget = (int)(width / 6.5f);

        Root = parent.AddSlot(name);
        Root.AttachComponent<RectTransform>();
        Root.AttachComponent<GraphicChunkRoot>();
        BrowserParts.Size(Root, width, height);
        _frame = BrowserParts.Panel(Root, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline,
            FrameThickness);

        var button = Root.AttachComponent<Button>();
        button.Clicked += (_, _) => Activate?.Invoke();

        _art = new ArtBlock(parts, Root, DashTheme.RadiusCard - FrameThickness, height * 0.30f, FrameThickness);
        _artRect = _art.Root.GetComponent<RectTransform>()!;

        // floor the scrim so it always reaches above the name on short cards
        float scrimHeight = MathF.Max(66f, MathF.Min(height * 0.42f, 84f));
        var scrim = _art.Root.AddSlot("Scrim");
        BrowserParts.PinBottom(scrim.AttachComponent<RectTransform>(), 0f, scrimHeight);
        var scrimFill = scrim.AttachComponent<GradientPanel>();
        var clear = new color(DashTheme.Backdrop.r, DashTheme.Backdrop.g, DashTheme.Backdrop.b, 0f);
        var solid = new color(DashTheme.Backdrop.r, DashTheme.Backdrop.g, DashTheme.Backdrop.b, 0.88f);
        scrimFill.TopLeft.Value = clear;
        scrimFill.TopRight.Value = clear;
        scrimFill.BottomLeft.Value = solid;
        scrimFill.BottomRight.Value = solid;

        // name and meta hang off the card not the masked art, the masks shared stencil and trim window hide the name
        // -xlinka
        var nameSlot = Root.AddSlot("Name");
        _nameRect = nameSlot.AttachComponent<RectTransform>();
        BrowserParts.PinBottom(_nameRect, NameBottom, 26f, TextInset);
        _name = parts.Label(nameSlot, string.Empty, DashTheme.FontHeading, DashTheme.Text,
            BrowserParts.Weight.Bold);

        var metaSlot = Root.AddSlot("Meta");
        _metaRect = metaSlot.AttachComponent<RectTransform>();
        BrowserParts.PinBottom(_metaRect, MetaBottom, 20f, TextInset);
        _meta = parts.Label(metaSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim,
            BrowserParts.Weight.Regular);

        _modeChip = parts.AddChip(_art.Root, string.Empty, DashTheme.ModeBuilder, DashTheme.OnAccent, ModeChipWidth);
        BrowserParts.PinTopCorner(_modeChip.Root.GetComponent<RectTransform>()!, ChipInset, ModeChipWidth,
            DashTheme.ChipHeight, fromRight: false);
        _modeChip.Root.ActiveSelf.Value = false;

        _groupChip = parts.AddChip(_art.Root, string.Empty, DashTheme.Accent, DashTheme.OnAccent, GroupChipWidth);
        BrowserParts.PinTopCorner(_groupChip.Root.GetComponent<RectTransform>()!, ChipInset, GroupChipWidth,
            DashTheme.ChipHeight, fromRight: false);
        _groupChip.Root.ActiveSelf.Value = false;

        var badgeFill = new color(DashTheme.Backdrop.r, DashTheme.Backdrop.g, DashTheme.Backdrop.b, 0.8f);
        _badge = parts.AddChip(_art.Root, string.Empty, badgeFill, DashTheme.Text, BadgeWidth);
        BrowserParts.PinTopCorner(_badge.Root.GetComponent<RectTransform>()!, ChipInset, BadgeWidth,
            DashTheme.ChipHeight, fromRight: true);
        _badge.Root.ActiveSelf.Value = false;

        _matureChip = parts.AddChip(_art.Root, MatureWord.Resolve(), MatureFill, DashTheme.OnAccent, 40f);
        _matureChip.Root.ActiveSelf.Value = false;

        // hover wash and hairline sit ABOVE the art, a tint on the card fill would be hidden under the picture
        var wash = BrowserParts.Child(_art.Root, "Hover");
        var washImage = wash.AttachComponent<Image>();
        washImage.Tint.Value = color.Transparent;
        var washDriver = button.AddColorDriver(washImage.Tint, color.Transparent, InteractionColorMode.Direct);
        washDriver.HighlightColor.Value = new color(1f, 1f, 1f, 0.08f);
        washDriver.PressedColor.Value = new color(1f, 1f, 1f, 0.14f);
        washDriver.DisabledColor.Value = color.Transparent;
        _close = parts.AddButton(Root, "×", 26f, 26f, DashTheme.Field,
            DashTheme.Negative, DashTheme.NegativeHover, DashTheme.Negative,
            BrowserParts.Weight.Bold, () => _closeAction?.Invoke(), radius: 7f);
        _close.Root.Name.Value = "CloseWorld";
        _close.Text.Size.Value = 22f;
        var closeText = _close.Button.AddColorDriver(_close.Text.Color, DashTheme.Negative, InteractionColorMode.Direct);
        closeText.HighlightColor.Value = DashTheme.OnAccent;
        closeText.PressedColor.Value = DashTheme.OnAccent;
        closeText.DisabledColor.Value = DashTheme.TextMuted;
        BrowserParts.PinTopCorner(_close.Root.GetComponent<RectTransform>()!, 8f, 26f, 26f, fromRight: true);
        _close.SetActive(false);
    }

    public void SetCloseAction(Action? close)
    {
        bool changed = (_closeAction == null) != (close == null);
        _closeAction = close;
        _close.SetActive(close != null);
        if (changed) _chipLayout = string.Empty;
    }

    public void Destroy()
    {
        if (!Root.IsDestroyed)
            Root.Destroy();
    }

    public void Apply(string displayName, string meta, WorldMode? mode, string? badge, bool highlighted,
        string groupTag = "", bool mature = false)
    {
        BrowserParts.SetText(_name, BrowserParts.Truncate(displayName, _nameBudget));
        BrowserParts.SetText(_meta, BrowserParts.Truncate(meta, _metaBudget));

        string? groupLabel = string.IsNullOrEmpty(groupTag) ? null : BrowserParts.Truncate(groupTag, 6);
        if (groupLabel != null)
        {
            _groupChip.Set(groupLabel,
                new color(DashTheme.Accent.r, DashTheme.Accent.g, DashTheme.Accent.b, 0.85f), DashTheme.OnAccent);
        }

        string? modeLabel = mode.HasValue ? WorldsLocale.Mode(mode.Value).Resolve() : null;
        if (mode.HasValue)
        {
            var tint = DashTheme.ModeTint(mode.Value);
            _modeChip.Set(modeLabel!, new color(tint.r, tint.g, tint.b, 0.85f), DashTheme.OnAccent);
        }

        string? badgeLabel = string.IsNullOrEmpty(badge) ? null : badge;
        if (badgeLabel != null)
            BrowserParts.SetText(_badge.Text, badgeLabel);

        LayoutChips(groupLabel, modeLabel, badgeLabel, mature);

        BrowserParts.SetOutline(_frame, highlighted ? DashTheme.Accent : DashTheme.Outline,
            FrameThickness);

        _art.SetPlaceholder(mode, displayName);
    }

    public void ApplyArt(IAssetProvider<TextureAsset>? texture) => _art.SetTexture(texture);

    // landed moves when a face finishes loading, re-point the pictures then
    public void ApplyFriends(BrowserParts parts, PeoplePictureCache faces, IReadOnlyList<FriendInfo>? friends, int landed)
    {
        int count = friends?.Count ?? 0;
        string key = string.Empty;
        if (count > 0)
        {
            var signature = new StringBuilder().Append(landed);
            for (int i = 0; i < count; i++)
            {
                var friend = friends![i];
                signature.Append('|').Append(friend.UserId).Append(':').Append(friend.AvatarHash).Append(':').Append(friend.Presence?.Mode)
                    .Append(':').Append(friend.Username);
            }
            key = signature.ToString();
        }
        if (key == _friendsKey)
            return;
        bool had = _friendsKey.Length > 0;
        _friendsKey = key;

        if (count > 0 && _friendsBand == null)
            BuildFriendsBand(parts, faces);
        if (_friendsBand != null)
            BrowserParts.SetActive(_friendsBand, count > 0);
        if (had != count > 0)
        {
            float band = count > 0 ? FriendsBandHeight : 0f;
            _art.ShowsLetter = count == 0;
            _artRect.OffsetMin.Value = new float2(FrameThickness, FrameThickness + band);
            BrowserParts.PinBottom(_nameRect, NameBottom + band, 26f, TextInset);
            BrowserParts.PinBottom(_metaRect, MetaBottom + band, 20f, TextInset);
        }
        if (count == 0)
            return;

        for (int i = 0; i < _friendFaces.Count; i++)
        {
            bool shown = i < count;
            BrowserParts.SetActive(_friendFaces[i].Slot, shown);
            if (!shown)
                continue;
            var friend = friends![i];
            _friendFaces[i].Face.Bind(faces, friend.AvatarHash, friend.Username, PeopleFormat.NameColor(friend.NameColor),
                friend.Presence?.Mode, friend.AnimatedPictures);
        }
        if (_friendsWho != null)
        {
            string first = friends![0].Username;
            BrowserParts.SetText(_friendsWho, count == 1 ? first : first + " +" + (count - 1));
            int faceCount = System.Math.Min(count, FriendFacesShown);
            var rect = SettingsUI.Rect(_friendsWho.Slot);
            SettingsUI.SetOffsets(rect, new float2(TextInset - 4f + faceCount * FriendFaceStep + 2f, 0f), new float2(-TextInset, 0f));
        }
    }

    private void BuildFriendsBand(BrowserParts parts, PeoplePictureCache faces)
    {
        _friendsBand = Root.AddSlot("Friends");
        BrowserParts.PinBottom(_friendsBand.AttachComponent<RectTransform>(), FrameThickness, FriendsBandHeight - FrameThickness);
        for (int i = 0; i < FriendFacesShown; i++)
        {
            float left = TextInset - 4f + i * FriendFaceStep;
            var slot = SettingsUI.Child(_friendsBand, "Face" + i, new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(left, -FriendFace * 0.5f), new float2(left + FriendFace, FriendFace * 0.5f));
            _friendFaces.Add((slot, PeopleAvatar.Build(slot, parts.FontFor(BrowserParts.Weight.Semibold), FriendFace, 0f, FriendDot, 11f)));
        }
        _friendsWho = SettingsUI.Label(_friendsBand, "Who", parts.FontFor(BrowserParts.Weight.Semibold), DashTheme.FontSmall, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, float2.Zero, float2.Zero, shrinkToFit: true);
    }

    // tags left to right 18+, group, mode, badge, each sized to its text with a gap. a fixed 88-unit badge pinned
    // right overlaps the mode chip on narrow cards. a tag with no room is hidden, never drawn over another. re-pin
    // only when tags change, each pin writes sync fields
    private void LayoutChips(string? group, string? mode, string? badge, bool mature)
    {
        string key = $"{mature}|{group}|{mode}|{badge}";
        if (key == _chipLayout)
            return;
        _chipLayout = key;
        float x = ChipInset;
        float limit = _width - ChipInset - (_closeAction != null ? 30f : 0f);
        x = PlaceChip(_matureChip, mature ? MatureWord.Resolve() : null, x, limit);
        x = PlaceChip(_groupChip, group, x, limit);
        x = PlaceChip(_modeChip, mode, x, limit);
        PlaceChip(_badge, badge, x, limit);
    }

    private static float PlaceChip(Chip chip, string? label, float x, float limit)
    {
        bool shown = !string.IsNullOrEmpty(label);
        float width = shown ? ChipWidthFor(label!) : 0f;
        if (shown && x + width > limit)
            shown = false;
        BrowserParts.SetActive(chip.Root, shown);
        if (!shown)
            return x;
        // pinned by hand along the top edge, PinTopCorner insets both ways and would walk each later chip down the
        // card
        var rect = chip.Root.GetComponent<RectTransform>()!;
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(0f, 1f);
        rect.OffsetMin.Value = new float2(x, -(ChipInset + DashTheme.ChipHeight));
        rect.OffsetMax.Value = new float2(x + width, -ChipInset);
        return x + width + ChipGap;
    }

    // FontLabel semibold is ~6.6 units per char, plus 20 padding
    private static float ChipWidthFor(string label) => MathF.Max(40f, label.Length * 6.6f + 20f);
}
