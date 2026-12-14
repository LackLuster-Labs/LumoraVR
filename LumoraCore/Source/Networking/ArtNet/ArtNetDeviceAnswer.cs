// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

public readonly record struct ArtNetDeviceAnswer(WebOutcome Outcome, string ShortName, string LongName, string Error)
{
    public static ArtNetDeviceAnswer Failed(string error) => new(WebOutcome.Failed, string.Empty, string.Empty, error);

    public static ArtNetDeviceAnswer Denied(string error) => new(WebOutcome.Denied, string.Empty, string.Empty, error);
}
