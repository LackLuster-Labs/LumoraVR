// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// gate role names are identifiers since saved worlds, host config on the wire and script role checks carry them -xlinka
public static class RoleLabels
{
    public static readonly LocaleText Host = "Session.Role.Host".AsLocale("Host");
    public static readonly LocaleText CoHost = "Session.Role.CoHost".AsLocale("Co-host");
    public static readonly LocaleText Creator = "Session.Role.Creator".AsLocale("Creator");
    public static readonly LocaleText Moderator = "Session.Role.Moderator".AsLocale("Moderator");
    public static readonly LocaleText Member = "Session.Role.Member".AsLocale("Member");
    public static readonly LocaleText Viewer = "Session.Role.Viewer".AsLocale("Viewer");

    public static LocaleText Label(string? roleName) => roleName switch
    {
        "Host" => Host,
        "Admin" => CoHost,
        "Builder" => Creator,
        "Moderator" => Moderator,
        "User" => Member,
        "Spectator" => Viewer,
        _ => LocaleText.Plain(roleName ?? string.Empty),
    };

    public static string Of(string? roleName) => Label(roleName).Resolve();

    // a name the host gave wins, built-in or its own
    public static LocaleText Label(DataModelPermissionRole? role)
        => role == null ? LocaleText.Empty : role.Label.Length > 0 ? LocaleText.Plain(role.Label) : Label(role.Name);

    public static string Of(DataModelPermissionRole? role) => role == null ? string.Empty : Label(role).Resolve();

    public static string Badge(DataModelPermissionRole? role)
    {
        if (role == null)
            return "?";
        if (role.Label.Length == 0)
            return Badge(role.Name);
        string label = role.Label.Trim();
        return label.Length <= 2 ? label : label.Substring(0, 2);
    }

    // two letters since names pair up on initials, Co-host/Creator, Moderator/Member -xlinka
    public static string Badge(string? roleName) => roleName switch
    {
        "Host" => "H",
        "Admin" => "Co",
        "Builder" => "Cr",
        "Moderator" => "Mo",
        "User" => "Me",
        "Spectator" => "Vi",
        _ => string.IsNullOrEmpty(roleName) ? "?" : roleName!.Substring(0, 1).ToUpperInvariant(),
    };
}
