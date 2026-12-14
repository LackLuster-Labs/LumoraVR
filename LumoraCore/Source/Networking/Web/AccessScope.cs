// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Networking.Web;

// scope IDs form persisted keys and must remain stable
// perWorld grants cover only the named world - xlinka
public sealed class AccessScope
{
    private static readonly Dictionary<string, AccessScope> ById = new(StringComparer.Ordinal);

    public static readonly AccessScope Web = new("", AccessTargetShape.Host,
        "WebAccess.Scope.Web".AsLocale("Web"),
        "WebAccess.Prompt.Title".AsLocale("Allow web access?"),
        default);

    public static readonly AccessScope OscSend = new("osc-send", AccessTargetShape.HostAndPort,
        "WebAccess.Scope.OscSend".AsLocale("Send OSC"),
        "WebAccess.Prompt.TitleOscSend".AsLocale("Allow sending OSC?"),
        "WebAccess.Reason.OscSend".AsLocale("Send OSC messages to this address, on this computer, your local network or beyond."),
        perWorld: true);

    public static readonly AccessScope OscSendFrom = new("osc-send-from", AccessTargetShape.LocalPort,
        "WebAccess.Scope.OscSendFrom".AsLocale("Send OSC from"),
        "WebAccess.Prompt.TitleOscSendFrom".AsLocale("Allow sending OSC from this port?"),
        "WebAccess.Reason.OscSendFrom".AsLocale("Hold this port open on your computer while sending OSC from it."),
        perWorld: true);

    public static readonly AccessScope OscReceive = new("osc-receive", AccessTargetShape.LocalPort,
        "WebAccess.Scope.OscReceive".AsLocale("Receive OSC"),
        "WebAccess.Prompt.TitleOscReceive".AsLocale("Allow receiving OSC?"),
        "WebAccess.Reason.OscReceive".AsLocale("Open this port on your computer. Anything on it or on your local network can then send OSC to this world."),
        perWorld: true);

    public static readonly AccessScope ArtNetSend = new("artnet-send", AccessTargetShape.HostAndPort,
        "WebAccess.Scope.ArtNetSend".AsLocale("Send Art-Net"),
        "WebAccess.Prompt.TitleArtNetSend".AsLocale("Allow this world to control lights?"),
        "WebAccess.Reason.ArtNetSend".AsLocale("Send lighting data to this device. This world can then control real lights on your network, fast flashing included."),
        perWorld: true);

    public static readonly AccessScope ArtNetReceive = new("artnet-receive", AccessTargetShape.LocalPort,
        "WebAccess.Scope.ArtNetReceive".AsLocale("Receive Art-Net"),
        "WebAccess.Prompt.TitleArtNetReceive".AsLocale("Allow receiving Art-Net?"),
        "WebAccess.Reason.ArtNetReceive".AsLocale("Open this port on your computer. Lighting desks on your network can then send levels, triggers and commands to this world, and it sees their addresses. It can answer them under a name of its own."),
        perWorld: true);

    public static readonly AccessScope ArtNetFind = new("artnet-find", AccessTargetShape.LocalNetwork,
        "WebAccess.Scope.ArtNetFind".AsLocale("Find Art-Net devices"),
        "WebAccess.Prompt.TitleArtNetFind".AsLocale("Allow searching your network?"),
        "WebAccess.Reason.ArtNetFind".AsLocale("Ask your whole local network for lighting devices, and keep asking while this world wants. This world gets what they say of themselves, addresses and names included."),
        perWorld: true);

    public static readonly AccessScope ArtNetSync = new("artnet-sync", AccessTargetShape.LocalNetwork,
        "WebAccess.Scope.ArtNetSync".AsLocale("Sync Art-Net lights"),
        "WebAccess.Prompt.TitleArtNetSync".AsLocale("Allow syncing lights on your network?"),
        "WebAccess.Reason.ArtNetSync".AsLocale("Tell your whole local network to apply lighting data at once. Only devices already listening to this computer act on it, which includes any lighting program you run here."),
        perWorld: true);

    public static readonly AccessScope ArtNetControl = new("artnet-control", AccessTargetShape.HostAndPort,
        "WebAccess.Scope.ArtNetControl".AsLocale("Trigger an Art-Net device"),
        "WebAccess.Prompt.TitleArtNetControl".AsLocale("Allow this world to operate this device?"),
        "WebAccess.Reason.ArtNetControl".AsLocale("Send triggers and commands to this device. This world can then press its keys and run its macros and shows, which goes beyond setting light levels."),
        perWorld: true);

    public static readonly AccessScope ArtNetAddress = new("artnet-address", AccessTargetShape.HostAndPort,
        "WebAccess.Scope.ArtNetAddress".AsLocale("Reconfigure an Art-Net device"),
        "WebAccess.Prompt.TitleArtNetAddress".AsLocale("Allow this world to reconfigure this device?"),
        "WebAccess.Reason.ArtNetAddress".AsLocale("Change this device's names, the universes its ports use, or its merge mode. The change stays on the device after you leave this world, and everything else that uses the device sees it. A yes here lasts until you leave this world."),
        perWorld: true);

    public static readonly AccessScope ArtNetRdm = new("artnet-rdm", AccessTargetShape.HostAndPort,
        "WebAccess.Scope.ArtNetRdm".AsLocale("Read fixtures on an Art-Net device"),
        "WebAccess.Prompt.TitleArtNetRdm".AsLocale("Allow reading the fixtures on this device?"),
        "WebAccess.Reason.ArtNetRdm".AsLocale("Ask this device which fixtures hang off it and what they call themselves. This world gets the list. Nothing on the device or the fixtures changes."),
        perWorld: true);

    public static readonly AccessScope SacnSend = new("sacn-send", AccessTargetShape.HostAndPort,
        "WebAccess.Scope.SacnSend".AsLocale("Send sACN"),
        "WebAccess.Prompt.TitleSacnSend".AsLocale("Allow this world to control lights?"),
        "WebAccess.Reason.SacnSend".AsLocale("Send lighting data to this device. This world can then control real lights on your network, fast flashing included."),
        perWorld: true);

    public static readonly AccessScope SacnMulticast = new("sacn-multicast", AccessTargetShape.LocalNetwork,
        "WebAccess.Scope.SacnMulticast".AsLocale("Send sACN to the network"),
        "WebAccess.Prompt.TitleSacnMulticast".AsLocale("Allow this world to control lights on your network?"),
        "WebAccess.Reason.SacnMulticast".AsLocale("Send lighting data to your whole local network, on any universe. This world can then control every light listening for sACN, fast flashing included."),
        perWorld: true);

    public static readonly AccessScope SacnReceive = new("sacn-receive", AccessTargetShape.LocalPort,
        "WebAccess.Scope.SacnReceive".AsLocale("Receive sACN"),
        "WebAccess.Prompt.TitleSacnReceive".AsLocale("Allow receiving sACN?"),
        "WebAccess.Reason.SacnReceive".AsLocale("Open this port on your computer. Lighting desks on your network can then send to this world, and it sees their addresses."),
        perWorld: true);

    public string Id { get; }
    public AccessTargetShape Shape { get; }
    public LocaleText Name { get; }
    public LocaleText Title { get; }

    // prompt line for what allowing means. client text only, never world-supplied
    public LocaleText Means { get; }

    public bool PerWorld { get; }

    private AccessScope(string id, AccessTargetShape shape, LocaleText name, LocaleText title, LocaleText means, bool perWorld = false)
    {
        Id = id;
        Shape = shape;
        Name = name;
        Title = title;
        Means = means;
        PerWorld = perWorld;
        ById.Add(id, this);
    }

    internal static bool TryFind(string id, out AccessScope scope)
    {
        bool found = ById.TryGetValue(id, out var match);
        scope = match!;
        return found;
    }
}
