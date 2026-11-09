// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Networking.Session;

public static class JoinProof
{
    // joiner side refusal, kept as the worlds failure reason and shown through BuildRefusals.Localize
    public const string HostUnproven = "The host could not prove who it is, so you did not join. Something between you and the host may be reading the connection.";

    public static readonly LocaleText HostUnprovenText = "Session.Join.HostUnproven".AsLocale(HostUnproven);
}
