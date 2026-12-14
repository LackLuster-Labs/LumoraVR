// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

// fixture's own labels, empty where it gave none. untrusted text, bounded and printable
public readonly record struct ArtNetFixtureLabels(WebOutcome Outcome, string Label, string Model, string Manufacturer, string Error)
{
    public static ArtNetFixtureLabels Failed(string error) => new(WebOutcome.Failed, string.Empty, string.Empty, string.Empty, error);

    public static ArtNetFixtureLabels Denied(string error) => new(WebOutcome.Denied, string.Empty, string.Empty, string.Empty, error);
}
