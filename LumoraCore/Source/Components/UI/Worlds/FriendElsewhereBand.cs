// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class FriendElsewhereBand
{
    public const float TileHeight = 64f;
    private const float TileWidth = WorldCard.DefaultWidth;
    private const float FaceSize = 38f;
    private const float FaceDot = 11f;
    private const float Inset = 10f;
    private const float TextLeft = Inset + FaceSize + 10f;
    private const float JoinWidth = 58f;
    private const float JoinHeight = 28f;

    public static readonly LocaleText JoinLabel = "Worlds.Friends.Join".AsLocale("Join");

    public readonly Slot Root;
    public Action<string>? Join;

    private readonly BrowserParts _parts;
    private readonly PeoplePictureCache _faces;
    private readonly Dictionary<string, Tile> _tiles = new(StringComparer.Ordinal);
    private readonly List<string> _dead = new();
    private readonly List<string> _order = new();

    public FriendElsewhereBand(BrowserParts parts, Slot parent, PeoplePictureCache faces)
    {
        _parts = parts;
        _faces = faces;
        Root = parent.AddSlot("FriendsElsewhere");
        Root.AttachComponent<RectTransform>();
        BrowserParts.Height(Root, TileHeight);
        var wrap = Root.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = DashTheme.GapLarge;
        wrap.LineSpacing.Value = DashTheme.Gap;
        wrap.RowAlignment.Value = LayoutAlignment.Start;
        Root.ActiveSelf.Value = false;
    }

    // true when tile set or order changed, the canvas needs a relayout then
    public bool Apply(IReadOnlyList<FriendInfo> friends, int landed)
    {
        bool structural = false;
        _dead.Clear();
        foreach (var pair in _tiles)
        {
            bool stillThere = false;
            for (int i = 0; i < friends.Count; i++)
            {
                if (string.Equals(friends[i].UserId, pair.Key, StringComparison.Ordinal))
                {
                    stillThere = true;
                    break;
                }
            }
            if (!stillThere)
                _dead.Add(pair.Key);
        }
        foreach (var key in _dead)
        {
            _tiles[key].Destroy();
            _tiles.Remove(key);
            _order.Remove(key);
            structural = true;
        }

        for (int i = 0; i < friends.Count; i++)
        {
            var friend = friends[i];
            if (!_tiles.TryGetValue(friend.UserId, out var tile))
            {
                string id = friend.UserId;
                tile = new Tile(_parts, Root, _faces, () => Join?.Invoke(id));
                _tiles[id] = tile;
                _order.Add(id);
                structural = true;
            }
            tile.Apply(friend, landed);
            if (_order[i] != friend.UserId)
            {
                _order.Remove(friend.UserId);
                _order.Insert(i, friend.UserId);
                tile.Root.InsertAtIndex(i);
                structural = true;
            }
        }
        return structural;
    }

    private sealed class Tile
    {
        public readonly Slot Root;
        private readonly PeoplePictureCache _faces;
        private readonly PeopleAvatar _face;
        private readonly Text _name;
        private readonly ProfileLink _link;
        private readonly Text _line;
        private readonly RectTransform _nameRect;
        private readonly RectTransform _lineRect;
        private readonly PillButton _join;
        private string _key = string.Empty;

        public Tile(BrowserParts parts, Slot parent, PeoplePictureCache faces, Action join)
        {
            _faces = faces;
            Root = parent.AddSlot("Friend");
            Root.AttachComponent<RectTransform>();
            Root.AttachComponent<DrawBatchRoot>();
            BrowserParts.Size(Root, TileWidth, TileHeight);
            BrowserParts.Panel(Root, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline);

            var face = SettingsUI.Child(Root, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(Inset, -FaceSize * 0.5f), new float2(Inset + FaceSize, FaceSize * 0.5f));
            _face = PeopleAvatar.Build(face, parts.FontFor(BrowserParts.Weight.Semibold), FaceSize, 0f, FaceDot, 16f);

            var name = Root.AddSlot("Name");
            _nameRect = name.AttachComponent<RectTransform>();
            _name = parts.Label(name, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold);
            _link = ProfileLink.On(_name);
            _link.Add(face);

            var line = Root.AddSlot("Where");
            _lineRect = line.AttachComponent<RectTransform>();
            _line = parts.Label(line, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);

            _join = parts.AddButton(Root, JoinLabel.Resolve(), JoinWidth, JoinHeight, DashTheme.Accent, DashTheme.AccentHover,
                DashTheme.AccentPressed, DashTheme.OnAccent, BrowserParts.Weight.Semibold, join);
            var joinRect = _join.Root.GetComponent<RectTransform>()!;
            joinRect.AnchorMin.Value = joinRect.AnchorMax.Value = new float2(1f, 0.5f);
            joinRect.OffsetMin.Value = new float2(-(Inset + JoinWidth), -JoinHeight * 0.5f);
            joinRect.OffsetMax.Value = new float2(-Inset, JoinHeight * 0.5f);
            _join.SetActive(false);
        }

        public void Destroy()
        {
            if (!Root.IsDestroyed)
                Root.Destroy();
        }

        public void Apply(FriendInfo friend, int landed)
        {
            var presence = friend.Presence;
            bool showJoin = FriendJoinAccess.HasLocation(presence);
            bool joinable = FriendJoinAccess.CanJoin(presence);
            string where = PeopleFormat.WhereLine(presence);
            string key = new StringBuilder().Append(landed).Append('|').Append(friend.Username).Append('|').Append(friend.AvatarHash)
                .Append('|').Append(presence?.Mode).Append('|').Append(where).Append('|').Append(showJoin).Append('|').Append(joinable).ToString();
            if (key == _key)
                return;
            _key = key;

            var tint = PeopleFormat.NameColor(friend.NameColor);
            _face.Bind(_faces, friend.AvatarHash, friend.Username, tint, presence?.Mode, friend.AnimatedPictures);
            BrowserParts.SetText(_name, friend.Username);
            _link.Bind(friend.UserId, tint);
            BrowserParts.SetText(_line, where);

            float right = showJoin ? Inset + JoinWidth + 6f : Inset;
            Pin(_nameRect, 32f, 22f, right);
            Pin(_lineRect, 12f, 18f, right);
            _join.SetActive(showJoin);
            _join.SetEnabled(joinable);
        }

        private static void Pin(RectTransform rect, float y, float height, float right)
        {
            rect.AnchorMin.Value = float2.Zero;
            rect.AnchorMax.Value = new float2(1f, 0f);
            rect.OffsetMin.Value = new float2(TextLeft, y);
            rect.OffsetMax.Value = new float2(-right, y + height);
        }
    }
}
