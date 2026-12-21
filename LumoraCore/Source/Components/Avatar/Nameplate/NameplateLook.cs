// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.Avatar;

// everything a plate draws, as one value. the room builds it off the user and their avatar, the profile preview off the
// page, both hand it to the same NameplateBody so theres one copy of the look -xlinka
public readonly record struct NameplateLook
{
    public string Name { get; init; }
    public color NameInk { get; init; }
    public color NameOutline { get; init; }
    // the short bar under the name
    public color Accent { get; init; }

    public bool IsGuest { get; init; }
    public bool IsStaff { get; init; }
    // StaffTitles ids joined, empty for none
    public string Titles { get; init; }
    public bool IsSupporter { get; init; }
    public color SupporterColor { get; init; }
    public string SupporterStyle { get; init; }

    // NameplateEffects id, empty = none
    public string Effect { get; init; }

    // content hash of the profile picture, empty = initial on a colour. Moves = the account may play animated pictures
    public string PictureHash { get; init; }
    public bool PictureMoves { get; init; }
    // with no picture the initial sits on the account's own name colour, or on a hue picked from Key like the dash faces
    public string Key { get; init; }
    public color OwnColour { get; init; }

    // empty GroupId = no strip
    public string GroupId { get; init; }
    public string GroupTag { get; init; }
    public string GroupIconHash { get; init; }
    public string GroupBannerHash { get; init; }
    public color GroupColor { get; init; }
    // the quiet dot for a group's own staff inside that group's world
    public bool GroupStaffDot { get; init; }

    public bool HasGroup => !string.IsNullOrEmpty(GroupId)
        && (!string.IsNullOrEmpty(GroupTag) || !string.IsNullOrEmpty(GroupIconHash) || !string.IsNullOrEmpty(GroupBannerHash));

    // the same rules the avatar uses for a worn plate, for a look built off an account rather than a body
    public static color InkFor(bool guest, in color nameColor)
        => guest ? NameplateTheme.GuestInk : nameColor.a > 0f ? nameColor : color.White;

    // the first titles colour, else staff cyan, else the tier colour, else the house accent
    public static color AccentFor(bool guest, bool staff, bool supporter, in color supporterColor, string? titles = null)
    {
        if (guest)
            return NameplateTheme.Accent;
        if (StaffTitles.First(titles) is { } title)
            return StaffTitleLook.Of(title).Rim;
        if (staff)
            return NameplateTheme.StaffRim;
        if (supporter)
            return supporterColor.a > 0f ? supporterColor : NameplateTheme.SupporterAccent;
        return NameplateTheme.Accent;
    }

    // a look for an account as the room would draw it, for previews
    public static NameplateLook ForAccount(string name, string? accountId, in color nameColor, bool guest, bool staff,
        bool supporter, in color supporterColor, string? supporterStyle, string? effect, string? pictureHash, bool pictureMoves,
        string? titles = null)
    {
        return new NameplateLook
        {
            Name = name ?? string.Empty,
            Key = string.IsNullOrEmpty(accountId) ? name ?? string.Empty : accountId,
            OwnColour = guest ? default : nameColor,
            NameInk = InkFor(guest, nameColor),
            NameOutline = NameplateTheme.NameOutline,
            Accent = AccentFor(guest, staff, supporter, supporterColor, titles),
            IsGuest = guest,
            IsStaff = !guest && staff,
            Titles = guest ? string.Empty : titles ?? string.Empty,
            IsSupporter = !guest && supporter,
            SupporterColor = supporter ? supporterColor : default,
            SupporterStyle = supporter ? supporterStyle ?? string.Empty : string.Empty,
            Effect = guest ? string.Empty : effect ?? string.Empty,
            PictureHash = guest ? string.Empty : pictureHash ?? string.Empty,
            PictureMoves = !guest && pictureMoves,
            GroupId = string.Empty,
            GroupTag = string.Empty,
            GroupIconHash = string.Empty,
            GroupBannerHash = string.Empty,
        };
    }

    public NameplateLook WithGroup(string? id, string? tag, string? iconHash, string? bannerHash, in color tint, bool staffDot)
        => this with
        {
            GroupId = id ?? string.Empty,
            GroupTag = tag ?? string.Empty,
            GroupIconHash = iconHash ?? string.Empty,
            GroupBannerHash = bannerHash ?? string.Empty,
            GroupColor = tint,
            GroupStaffDot = staffDot,
        };

    internal bool SameFrame(in NameplateLook other)
        => IsGuest == other.IsGuest && IsStaff == other.IsStaff && string.Equals(Titles ?? string.Empty, other.Titles ?? string.Empty, StringComparison.Ordinal) && IsSupporter == other.IsSupporter
           && SupporterColor.Equals(other.SupporterColor)
           && string.Equals(SupporterStyle, other.SupporterStyle, StringComparison.Ordinal);

    internal bool SameGroup(in NameplateLook other)
        => string.Equals(GroupId, other.GroupId, StringComparison.Ordinal)
           && string.Equals(GroupTag, other.GroupTag, StringComparison.Ordinal)
           && string.Equals(GroupIconHash, other.GroupIconHash, StringComparison.Ordinal)
           && string.Equals(GroupBannerHash, other.GroupBannerHash, StringComparison.Ordinal)
           && GroupColor.Equals(other.GroupColor) && GroupStaffDot == other.GroupStaffDot
           && NameInk.Equals(other.NameInk);
}
