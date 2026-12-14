// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

// device table for one universe. Total is the device's claimed count, can exceed Uids if a packet was lost
public sealed record ArtNetFixtureList(WebOutcome Outcome, IReadOnlyList<string> Uids, int Total, string Error)
{
    public static ArtNetFixtureList Failed(string error) => new(WebOutcome.Failed, Array.Empty<string>(), 0, error);

    public static ArtNetFixtureList Denied(string error) => new(WebOutcome.Denied, Array.Empty<string>(), 0, error);
}
