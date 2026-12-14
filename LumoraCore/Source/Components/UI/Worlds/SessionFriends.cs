// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SessionFriends
{
    private const float FaceSize = 24f;
    private const float Height = 32f;

    private readonly Slot _root;
    private readonly BrowserParts _parts;
    private readonly PeoplePictureCache _faces;
    private readonly List<Tile> _tiles = new();
    private int _count;
    private int _landed;

    private sealed class Tile
    {
        public required Slot Root;
        public required LayoutElement Size;
        public required PeopleAvatar Face;
        public required Text Name;
        public required ProfileLink Link;
        public FriendInfo? Friend;
    }

    public SessionFriends(BrowserParts parts, Slot parent, PeoplePictureCache faces)
    {
        _parts = parts;
        _faces = faces;
        _root = BrowserParts.Child(parent, "Friends");
        var wrap = _root.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = wrap.LineSpacing.Value = 6f;
        _root.ActiveSelf.Value = false;
    }

    public bool Apply(IReadOnlyList<FriendInfo> friends, int landed)
    {
        bool resized = _count != friends.Count;
        BrowserParts.SetActive(_root, friends.Count > 0);
        while (_tiles.Count < friends.Count)
            _tiles.Add(AddTile());
        for (int i = friends.Count; i < _count; i++)
        {
            BrowserParts.SetActive(_tiles[i].Root, false);
            _tiles[i].Friend = null;
        }

        for (int i = 0; i < friends.Count; i++)
        {
            var tile = _tiles[i];
            var friend = friends[i];
            if (tile.Friend == friend && landed == _landed)
                continue;
            var tint = PeopleFormat.NameColor(friend.NameColor);
            if (tile.Friend != friend)
            {
                BrowserParts.SetActive(tile.Root, true);
                float width = System.Math.Clamp(48f + friend.Username.Length * 7.5f, 80f, 200f);
                resized |= tile.Size.PreferredWidth.Value != width;
                BrowserParts.SetFloat(tile.Size.MinWidth, width);
                BrowserParts.SetFloat(tile.Size.PreferredWidth, width);
                BrowserParts.SetText(tile.Name, friend.Username);
                tile.Link.Bind(friend.UserId, tint);
                tile.Friend = friend;
            }
            tile.Face.Bind(_faces, friend.AvatarHash, friend.Username, tint, friend.Presence?.Mode, friend.AnimatedPictures);
        }
        _landed = landed;
        _count = friends.Count;
        return resized;
    }

    private Tile AddTile()
    {
        var root = BrowserParts.Child(_root, "Friend");
        var size = BrowserParts.Size(root, 80f, Height);
        BrowserParts.Panel(root, DashTheme.Field, Height * 0.5f);
        var face = SettingsUI.Child(root, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(4f, -FaceSize * 0.5f), new float2(4f + FaceSize, FaceSize * 0.5f));
        var avatar = PeopleAvatar.Build(face, _parts.FontFor(BrowserParts.Weight.Semibold), FaceSize, 0f, 9f, 11f);
        var name = _parts.Label(root, string.Empty, DashTheme.FontSmall, DashTheme.Text, BrowserParts.Weight.Semibold,
            TextHorizontalAlignment.Left, FaceSize + 10f, 10f);
        var link = ProfileLink.On(name);
        link.Add(face);
        return new Tile { Root = root, Size = size, Face = avatar, Name = name, Link = link };
    }
}
