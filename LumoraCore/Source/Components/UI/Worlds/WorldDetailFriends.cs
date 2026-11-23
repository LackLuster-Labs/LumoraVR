// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldDetailFriends
{
    private const float TileWidth = 208f;
    private const float TileHeight = 52f;
    private const float FaceSize = 36f;
    private const float FaceDot = 11f;
    private const float Inset = 8f;

    private static LocaleText Heading(int count) => "Worlds.Friends.Here".AsLocale("Friends here · {0}", count);

    public readonly Slot Root;
    private readonly BrowserParts _parts;
    private readonly PeoplePictureCache _faces;
    private readonly Text _heading;
    private readonly Slot _rows;
    private string _signature = string.Empty;

    public WorldDetailFriends(BrowserParts parts, Slot parent, PeoplePictureCache faces)
    {
        _parts = parts;
        _faces = faces;
        Root = parent.AddSlot("Friends");
        Root.AttachComponent<RectTransform>();
        var column = Root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;
        var title = Root.AddSlot("Heading");
        title.AttachComponent<RectTransform>();
        BrowserParts.Height(title, 26f);
        _heading = parts.Label(title, string.Empty, DashTheme.FontHeading, DashTheme.Text, BrowserParts.Weight.Semibold);
        _rows = Root.AddSlot("Tiles");
        _rows.AttachComponent<RectTransform>();
        var wrap = _rows.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = wrap.LineSpacing.Value = DashTheme.Gap;
        Root.ActiveSelf.Value = false;
    }

    public void Apply(IReadOnlyList<FriendInfo> friends, int landed)
    {
        bool show = friends.Count > 0;
        BrowserParts.SetActive(Root, show);
        if (!show)
        {
            _signature = string.Empty;
            return;
        }

        var signature = new StringBuilder().Append(landed);
        foreach (var friend in friends)
        {
            signature.Append('\n').Append(friend.UserId).Append('|').Append(friend.Username).Append('|').Append(friend.AvatarHash)
                .Append('|').Append(friend.Presence?.Mode);
        }
        string key = signature.ToString();
        if (key == _signature)
            return;
        _signature = key;

        BrowserParts.SetText(_heading, Heading(friends.Count).Resolve());
        _rows.DestroyChildren();
        foreach (var friend in friends)
            AddTile(friend);
    }

    private void AddTile(FriendInfo friend)
    {
        var tile = _rows.AddSlot("Friend");
        tile.AttachComponent<RectTransform>();
        tile.AttachComponent<GraphicChunkRoot>();
        BrowserParts.Size(tile, TileWidth, TileHeight);
        BrowserParts.Panel(tile, DashTheme.Surface, DashTheme.RadiusControl);

        var tint = PeopleFormat.NameColor(friend.NameColor);
        var face = SettingsUI.Child(tile, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(Inset, -FaceSize * 0.5f), new float2(Inset + FaceSize, FaceSize * 0.5f));
        PeopleAvatar.Build(face, _parts.FontFor(BrowserParts.Weight.Semibold), FaceSize, 0f, FaceDot, 15f)
            .Bind(_faces, friend.AvatarHash, friend.Username, tint, friend.Presence?.Mode, friend.AnimatedPictures);

        float left = Inset + FaceSize + 10f;
        var name = tile.AddSlot("Name");
        var nameRect = name.AttachComponent<RectTransform>();
        nameRect.AnchorMin.Value = float2.Zero;
        nameRect.AnchorMax.Value = new float2(1f, 0f);
        nameRect.OffsetMin.Value = new float2(left, 26f);
        nameRect.OffsetMax.Value = new float2(-Inset, 46f);
        var link = ProfileLink.On(_parts.Label(name, friend.Username, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold));
        link.Add(face);
        link.Bind(friend.UserId, tint);

        var mode = tile.AddSlot("Mode");
        var modeRect = mode.AttachComponent<RectTransform>();
        modeRect.AnchorMin.Value = float2.Zero;
        modeRect.AnchorMax.Value = new float2(1f, 0f);
        modeRect.OffsetMin.Value = new float2(left, 7f);
        modeRect.OffsetMax.Value = new float2(-Inset, 25f);
        _parts.Label(mode, PeopleFormat.StatusLabel(friend.Presence?.Mode), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
    }
}
