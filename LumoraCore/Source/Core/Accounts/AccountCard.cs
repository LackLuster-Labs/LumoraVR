// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Text;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

// only built from the accounts service record of an account that signed the hosts challenge
// peer claims never reach a name or colour -xlinka
public sealed record AccountCard(
    string AccountId,
    string Username,
    color NameColor,
    bool IsSupporter,
    string SupporterTier,
    color SupporterColor,
    bool IsStaff = false,
    RepresentedGroupInfo? Group = null,
    string SupporterStyle = "",
    string AccountKind = AccountKinds.User,
    string ProfileStamp = "",
    string NameplateEffect = "",
    string PictureHash = "",
    bool PictureMoves = false,
    string Titles = "")
{
    public const int MaxNameLength = 32;

    // no 0/O or 1/I, nothing that reads alike
    private const string GuestAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static AccountCard? From(PublicUserInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.Id) || string.IsNullOrWhiteSpace(info.Username))
            return null;

        bool supporter = false;
        string tier = string.Empty;
        foreach (var tag in info.Tags)
        {
            if (tag == "supporter")
                supporter = true;
            else if (tag.StartsWith("tier:", StringComparison.Ordinal))
                tier = tag.Substring(5);
        }

        return new AccountCard(
            info.Id,
            Clip(info.Username.Trim()),
            ParseHex(info.NameColor),
            supporter,
            supporter ? Clip(tier) : string.Empty,
            supporter ? ParseHex(info.SupporterColor) : default,
            info.IsStaff,
            UsableGroup(info.RepresentedGroup),
            supporter ? Clip(info.SupporterStyle ?? string.Empty) : string.Empty,
            AccountKinds.IsBot(info.AccountKind?.Trim()) ? Clip(info.AccountKind!.Trim()) : AccountKinds.User,
            StampOf(info),
            NameplateEffects.IsKnown(info.NameplateEffect?.Trim()) ? info.NameplateEffect!.Trim() : NameplateEffects.None,
            Components.UI.PeopleFormat.IsHash(info.AvatarHash) ? info.AvatarHash! : string.Empty,
            info.AnimatedPictures,
            StaffTitles.Join(info.Titles, info.IsQa));
    }

    // short hash of what others see of the account outside the name, picture, banner, shown badges. hosts copy it
    // onto the user so everyone in the room knows to reread the profile when it moves, the profile itself still
    // comes off the service -xlinka
    public static string StampOf(PublicUserInfo info)
    {
        var text = new StringBuilder();
        text.Append(info.NameColor).Append('|').Append(info.AvatarHash).Append('|').Append(info.BannerHash)
            .Append('|').Append(info.AnimatedPictures ? '1' : '0').Append('|').Append(info.NameplateEffect);
        foreach (var badge in info.ShownBadges)
            text.Append('|').Append(badge.Key);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToHexString(hash, 0, 8);
    }

    public bool IsBot => AccountKinds.IsBot(AccountKind);

    // '#' is illegal in account names, so a guest never reads as an account -xlinka
    public static string GuestName(string? machineKey)
    {
        if (string.IsNullOrEmpty(machineKey))
            return "Guest";

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(machineKey));
        uint bits = (uint)(hash[0] << 16 | hash[1] << 8 | hash[2]);
        Span<char> code = stackalloc char[4];
        for (int i = 0; i < code.Length; i++)
        {
            code[i] = GuestAlphabet[(int)(bits & 31)];
            bits >>= 5;
        }
        return "Guest #" + new string(code);
    }

    // "#RRGGBB" or "#RRGGBBAA", decoded once so downstream gets linear. unparseable = clear colour, read as unset
    public static color ParseHex(string? hex)
    {
        if (string.IsNullOrEmpty(hex))
            return default;
        var span = hex.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#')
            span = span.Slice(1);
        if (span.Length != 6 && span.Length != 8)
            return default;
        if (!int.TryParse(span.Slice(0, 2), System.Globalization.NumberStyles.HexNumber, null, out int r)
            || !int.TryParse(span.Slice(2, 2), System.Globalization.NumberStyles.HexNumber, null, out int g)
            || !int.TryParse(span.Slice(4, 2), System.Globalization.NumberStyles.HexNumber, null, out int b))
        {
            return default;
        }
        int a = 255;
        if (span.Length == 8 && !int.TryParse(span.Slice(6, 2), System.Globalization.NumberStyles.HexNumber, null, out a))
            a = 255;
        return new color(r / 255f, g / 255f, b / 255f, a / 255f).ToLinear();
    }

    // a group with no id counts as none
    private static RepresentedGroupInfo? UsableGroup(RepresentedGroupInfo? group)
        => group == null || string.IsNullOrWhiteSpace(group.Id) ? null : group;

    private static string Clip(string text)
        => text.Length <= MaxNameLength ? text : text.Substring(0, MaxNameLength);
}
