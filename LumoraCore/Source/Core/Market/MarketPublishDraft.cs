// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

// what the publish page hands over. ListingId set = a new version of that listing, its details stay as they are
public sealed record MarketPublishDraft
{
    public string? ListingId { get; init; }
    public string Kind { get; init; } = MarketKinds.Avatar;
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public bool Mature { get; init; }
    public string Lock { get; init; } = MarketLock.Locked;
    public bool PartsAllowed { get; init; } = true;
    public string Visibility { get; init; } = MarketVisibility.Listed;
    public int Price { get; init; }
    public int? TrialDays { get; init; }
    // null = the saved item's own picture
    public string? PictureHash { get; init; }
    // "I made this or have the right to share it"
    public bool Rights { get; init; }
    // the turntable the page already filmed, null = filmed while publishing
    public MarketSpinSheet? Spin { get; init; }

    public bool Locked => !string.Equals(Lock, MarketLock.Open, StringComparison.Ordinal);
}

public enum MarketPublishStep
{
    Checking,
    Sealing,
    Turning,
    Saving,
    Uploading,
    Listing,
    Done,
    Refused,
}

// Listing is set on Done
public readonly record struct MarketPublishReport(MarketPublishStep Step, LocaleText Words, MarketDetail? Listing = null)
{
    public bool Ended => Step is MarketPublishStep.Done or MarketPublishStep.Refused;
}
