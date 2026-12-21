// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Security.Integrity;

// wire strings in English, this build localizes and older builds print as-is
// must read fine alone and never change once out
public static class BuildRefusals
{
    public const string Modified = "Your game files are modified. Verify the game files in Steam to join this session.";

    public const string HostModified = "The host's game files are modified, so this session only takes games with the same changes.";

    // wire text from builds before the integrity check, older hosts still send it
    public const string OtherVersion = "Incompatible client version";

    public const string ServiceCode = "build_mismatch";

    public static bool IsBuildRefusal(string? reason)
        => reason is Modified or HostModified or OtherVersion;

    // localized when it's one of ours, else the host's text as-is
    public static string Localize(string? reason) => reason switch
    {
        Modified => IntegrityLocale.Modified.Resolve(),
        HostModified => IntegrityLocale.HostModified.Resolve(),
        OtherVersion => IntegrityLocale.OtherVersion.Resolve(),
        AgeJoinGate.Refusal => AgeJoinGate.RefusedText.Resolve(),
        AgeJoinGate.GuestRefusal => AgeJoinGate.GuestRefusedText.Resolve(),
        Networking.Session.JoinProof.HostUnproven => Networking.Session.JoinProof.HostUnprovenText.Resolve(),
        Networking.Session.JoinProof.ServerUnproven => Networking.Session.JoinProof.ServerUnprovenText.Resolve(),
        Networking.Session.SessionModeration.KickedRefusal => Networking.Session.SessionModeration.KickedRefusalText.Resolve(),
        Networking.Session.SessionModeration.BannedRefusal => Networking.Session.SessionModeration.BannedRefusalText.Resolve(),
        Networking.Session.GuestDoor.Refusal => Networking.Session.GuestDoor.RefusalText.Resolve(),
        _ => reason ?? string.Empty,
    };
}
