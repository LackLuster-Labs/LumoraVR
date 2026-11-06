// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

public readonly record struct ArtNetSendAnswer(WebOutcome Outcome, string Error)
{
    public static ArtNetSendAnswer Failed(string error) => new(WebOutcome.Failed, error);

    public static ArtNetSendAnswer Denied(string error) => new(WebOutcome.Denied, error);
}
