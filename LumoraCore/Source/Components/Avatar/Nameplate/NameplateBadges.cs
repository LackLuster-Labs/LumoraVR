// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// EITHER a glyph or an icon, never both. a glyph uses the plate font so a letter, not a private-use codepoint -xlinka
public readonly struct NameplateBadge : IEquatable<NameplateBadge>
{
    // stable id, also the chips slot name and the dedup key so two sources cant fight over one chip
    public readonly string Key;

    public readonly string Glyph;

    // file name under Assets/Textures/Icons, no extension. empty on a letter badge
    public readonly string IconName;

    // the badge's colour. no chip square is drawn any more, the icon or letter itself wears it over a soft dark halo
    public readonly color Chip;

    // kept for sources that set it, a bare badge doesnt use a second colour
    public readonly color Ink;

    // lower sorts further left, ties break on Key so row order is stable frame to frame
    public readonly int Order;

    public NameplateBadge(string key, string glyph, color chip, color ink, int order)
        : this(key, glyph, string.Empty, chip, ink, order)
    {
    }

    public NameplateBadge(string key, string glyph, string? iconName, color chip, color ink, int order)
    {
        Key = key ?? string.Empty;
        Glyph = glyph ?? string.Empty;
        IconName = iconName ?? string.Empty;
        Chip = chip;
        Ink = ink;
        Order = order;
    }

    // a letter in the badge colour with a dark outline round it, for sources that bring a letter not an icon
    public static NameplateBadge Letter(string key, string glyph, color chip, int order)
        => new NameplateBadge(key, glyph, string.Empty, chip, NameplateBadgeColors.Ink, order);

    // a bare icon in the badge colour, no chip, a soft dark halo under it so it reads on any room -xlinka
    public static NameplateBadge Icon(string key, string iconName, color chip, int order)
        => new NameplateBadge(key, string.Empty, iconName, chip, NameplateBadgeColors.Ink, order);

    public bool Equals(NameplateBadge other)
        => Key == other.Key && Glyph == other.Glyph && IconName == other.IconName
           && Chip == other.Chip && Ink == other.Ink && Order == other.Order;

    public override bool Equals(object? obj) => obj is NameplateBadge other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Key, Glyph, IconName, Order);
}

// badge source input, replicated state or a local read of the permission gate only. sources mustnt write anything
public readonly struct NameplateBadgeContext
{
    public readonly World World;
    public readonly User User;
    public readonly UserRoot Root;

    public NameplateBadgeContext(World world, User user, UserRoot root)
    {
        World = world;
        User = user;
        Root = root;
    }
}

public interface INameplateBadgeSource
{
    void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output);
}

// process-wide not per-world. Collect runs on the world update thread per visible user so it mustnt allocate
// registration can come from anywhere, lock on the list, snapshot copy -xlinka
public static class NameplateBadgeRegistry
{
    private static readonly object Gate = new();
    private static readonly List<INameplateBadgeSource> Sources = new();
    private static INameplateBadgeSource[] _snapshot = Array.Empty<INameplateBadgeSource>();

    static NameplateBadgeRegistry()
    {
        Register(new HostBadgeSource());
        Register(new RoleBadgeSource());
        Register(new VoiceBadgeSource());
        Register(new LiveBadgeSource());
        Register(new SupporterBadgeSource());
        Register(new StaffBadgeSource());
        Register(new BotBadgeSource());
    }

    public static void Register(INameplateBadgeSource source)
    {
        if (source == null)
            return;
        lock (Gate)
        {
            if (Sources.Contains(source))
                return;
            Sources.Add(source);
            _snapshot = Sources.ToArray();
        }
    }

    public static bool Unregister(INameplateBadgeSource source)
    {
        if (source == null)
            return false;
        lock (Gate)
        {
            if (!Sources.Remove(source))
                return false;
            _snapshot = Sources.ToArray();
            return true;
        }
    }

    public static int SourceCount
    {
        get { lock (Gate) return Sources.Count; }
    }

    public static void Collect(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        if (output == null)
            return;
        output.Clear();
        if (context.World == null || context.World.IsDestroyed || context.User == null || context.User.IsDestroyed)
            return;

        var sources = _snapshot;
        for (int i = 0; i < sources.Length; i++)
        {
            try
            {
                sources[i].CollectBadges(in context, output);
            }
            catch (Exception ex)
            {
                // a throwing badge source mustnt take the plate or the frame down, drop its chips for this pass and carry on
                Logging.Logger.Warn($"NameplateBadgeRegistry: {sources[i].GetType().Name} threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        DedupAndSort(output);
    }

    private static void DedupAndSort(List<NameplateBadge> badges)
    {
        for (int i = badges.Count - 1; i > 0; i--)
        {
            for (int j = 0; j < i; j++)
            {
                if (badges[i].Key == badges[j].Key)
                {
                    badges.RemoveAt(i);
                    break;
                }
            }
        }

        badges.Sort(static (a, b) =>
        {
            int order = a.Order.CompareTo(b.Order);
            return order != 0 ? order : string.CompareOrdinal(a.Key, b.Key);
        });
    }
}

// SHIPPING SOURCES
// a badge must derive from replicated state or the gate

// stored linear like the palette, a chip mesh takes it as a vertex colour unconverted -xlinka
public static class NameplateBadgeColors
{
    public static readonly color Ink =
        new color(DashTheme.Panel.r, DashTheme.Panel.g, DashTheme.Panel.b, 1f);

    public static readonly color Host = DashTheme.Warning;
    public static readonly color Staff = NameplateTheme.StaffRim;
    public static readonly color Admin = DashTheme.Negative;
    public static readonly color Moderator = DashTheme.IconBlue;
    public static readonly color Builder = DashTheme.Positive;
    public static readonly color Member = DashTheme.TextDim;
    public static readonly color Viewer = DashTheme.TextMuted;

    public static readonly color Muted = DashTheme.Negative;
    public static readonly color Whisper = DashTheme.TextDim;
    public static readonly color Shout = DashTheme.Warning;
    public static readonly color Broadcast = DashTheme.ModeEvent;

    public static readonly color Live = new color(1f, 0.08f, 0.06f, 1f).ToLinear();

    public static readonly color Bot = new color(0.30f, 0.80f, 0.86f, 1f).ToLinear();

    // keyed on the gates role ids not the on-screen words, see RoleLabels. a member wears no badge
    public static string? IconForRole(string? roleName) => roleName switch
    {
        "Host" => "crown",
        "Admin" => "key",
        "Moderator" => "shield",
        "Builder" => "hammer",
        "Spectator" => "eye",
        _ => null,
    };

    public static color ForRole(string? roleName) => roleName switch
    {
        "Host" => Host,
        "Admin" => Admin,
        "Moderator" => Moderator,
        "Builder" => Builder,
        "Spectator" => Viewer,
        _ => Member,
    };
}

internal sealed class HostBadgeSource : INameplateBadgeSource
{
    public void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        var permissions = context.World?.DataModelPermissions;
        if (permissions == null || context.User == null)
            return;
        if (!ReferenceEquals(permissions.GetRole(context.User), permissions.HostRole))
            return;

        output.Add(NameplateBadge.Icon("host", "crown", NameplateBadgeColors.Host, 0));
    }
}

internal sealed class RoleBadgeSource : INameplateBadgeSource
{
    public void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        var world = context.World;
        var permissions = world?.DataModelPermissions;
        if (permissions == null || context.User == null)
            return;

        var role = permissions.GetRole(context.User);
        if (role == null || ReferenceEquals(role, permissions.HostRole))
            return;

        var fallback = ResolveWorldDefault(world!, permissions);
        if (fallback != null && ReferenceEquals(role, fallback))
            return;

        // the hosts See roles switch for whoever is looking, your own always shows
        if (!ReferenceEquals(context.User, world!.LocalUser) && !Networking.Session.SessionModeration.SeesRoles(world, world.LocalUser))
            return;

        string? icon = NameplateBadgeColors.IconForRole(role.ActsLike.Name);
        if (icon == null)
            return;
        output.Add(NameplateBadge.Icon("role", icon, NameplateBadgeColors.ForRole(role.ActsLike.Name), 1));
    }

    // user-independent, GetDefaultRole(GetAccessClass(user)) returns roughly the assigned role and badges vanish
    // RootSlot.GetComponent NOT World.PermissionConfig, that bloody property ATTACHES the config on the authority
    private static DataModelPermissionRole? ResolveWorldDefault(World world,
        DataModelPermissionController permissions)
    {
        var config = world.RootSlot?.GetComponent<WorldPermissionConfig>();
        var named = permissions.FindRole(config?.DefaultJoinerRole.Value);
        if (named != null)
            return named;
        return permissions.GetDefaultRole(DataModelAccessClass.Visitor);
    }
}


internal sealed class VoiceBadgeSource : INameplateBadgeSource
{
    public void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        var user = context.User;
        if (user == null || user.IsDestroyed)
            return;

        if (user.ActiveVoiceMode == Lumora.Core.Audio.VoiceMode.Mute
            || user.IsMuted.Value || user.IsSilenced.Value)
        {
            output.Add(NameplateBadge.Icon("voice", "mute", NameplateBadgeColors.Muted, 2));
            return;
        }

        switch (user.ActiveVoiceMode)
        {
            case Lumora.Core.Audio.VoiceMode.Whisper:
                output.Add(NameplateBadge.Icon("voice", "whisper", NameplateBadgeColors.Whisper, 2));
                break;
            case Lumora.Core.Audio.VoiceMode.Shout:
                output.Add(NameplateBadge.Icon("voice", "shout", NameplateBadgeColors.Shout, 2));
                break;
            case Lumora.Core.Audio.VoiceMode.Broadcast:
                output.Add(NameplateBadge.Icon("voice", "broadcast", NameplateBadgeColors.Broadcast, 2));
                break;
        }
    }
}

internal sealed class LiveBadgeSource : INameplateBadgeSource
{
    public void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        var user = context.User;
        if (user == null || user.IsDestroyed)
            return;

        var capture = user.Capture.Value;
        if (user.IsLive.Value || capture == Photos.CaptureState.Streaming)
            output.Add(NameplateBadge.Icon("live", "live", NameplateBadgeColors.Live, 3));
        else if (capture == Photos.CaptureState.Recording)
            output.Add(NameplateBadge.Icon("live", "rec", NameplateBadgeColors.Live, 3));
    }
}

// written by the host, never peer-claimed -xlinka
internal sealed class SupporterBadgeSource : INameplateBadgeSource
{
    public void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        var user = context.User;
        if (user == null || user.IsDestroyed)
            return;
        Add(user.IsGuest, user.IsSupporter.Value, user.IsStaff.Value, user.SupporterColor.Value, output);
    }

    // the account's own chip, also for a look with no user behind it like the profile preview
    internal static void Add(bool guest, bool supporter, bool staff, in color tint, List<NameplateBadge> output)
    {
        if (guest || !supporter || staff)
            return;
        output.Add(NameplateBadge.Icon("supporter", "heart", tint.a > 0f ? tint : NameplateTheme.SupporterAccent, 4));
    }
}

internal sealed class BotBadgeSource : INameplateBadgeSource
{
    public void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        var user = context.User;
        if (user == null || user.IsDestroyed || user.IsGuest || !user.IsBot)
            return;

        output.Add(NameplateBadge.Icon("bot", "bot", NameplateBadgeColors.Bot, -2));
    }
}

internal sealed class StaffBadgeSource : INameplateBadgeSource
{
    public static string IconName = string.Empty;

    public void CollectBadges(in NameplateBadgeContext context, List<NameplateBadge> output)
    {
        var user = context.User;
        if (user == null || user.IsDestroyed)
            return;
        Add(user.IsGuest, user.IsStaff.Value, output);
    }

    internal static void Add(bool guest, bool staff, List<NameplateBadge> output)
    {
        if (IconName.Length == 0 || guest || !staff)
            return;
        output.Add(NameplateBadge.Icon("staff", IconName, NameplateBadgeColors.Staff, -1));
    }
}
