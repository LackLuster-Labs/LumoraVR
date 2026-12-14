// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud;

namespace Lumora.Core.WorldBrowsing;

// the start sheet hands its choices here once the world exists. the name goes through the world's own setting so
// guests see it, the rest rides on the host's listing -xlinka
public static partial class WorldDirectory
{
    private const int ListingTries = 100;

    public static void SetListing(World world, SessionListing listing)
    {
        if (world == null || listing == null || world.IsDestroyed || !world.IsAuthority)
            return;
        world.RunSynchronously(() => ApplyListing(world, listing, 0));
    }

    public static SessionListing ReadListing(World world)
    {
        if (world == null || world.IsDestroyed)
            return new SessionListing();
        var metadata = world.Session?.Metadata;
        SessionListingTags.Read(metadata?.Tags, out var language, out var category, out var moods);
        return new SessionListing
        {
            Name = !string.IsNullOrEmpty(metadata?.Name) ? metadata!.Name : world.Name,
            Description = !string.IsNullOrEmpty(metadata?.Description) ? metadata!.Description : world.Configuration?.Description.Value ?? string.Empty,
            Language = language,
            Category = category,
            Moods = moods,
        };
    }

    // nodes of this region hold sessions started from now on, null or empty goes back to the nearest anywhere
    public static void SetHostRegion(string? region) => NetworkNodeDirectory.PreferredRegion = region ?? string.Empty;

    public static string? HostRegion(World world)
    {
        var region = world?.Session?.NatListener?.NatNode?.Region;
        return string.IsNullOrWhiteSpace(region) ? null : region.Trim();
    }

    // hosting builds the session over a few frames, so the listing waits for it
    private static void ApplyListing(World world, SessionListing listing, int tries)
    {
        if (world.IsDestroyed || !world.IsAuthority)
            return;
        var session = world.Session;
        if (session?.Metadata == null)
        {
            if (tries < ListingTries)
                _ = Task.Delay(100).ContinueWith(_ => world.RunSynchronously(() => ApplyListing(world, listing, tries + 1)), TaskScheduler.Default);
            return;
        }

        var config = world.Configuration;
        var name = listing.Name?.Trim();
        if (!string.IsNullOrEmpty(name) && config != null)
        {
            using var edit = world.EnterConfigEdit();
            config.SessionName.Value = name;
        }
        if (listing.Description != null)
        {
            var description = listing.Description.Trim();
            if (description.Length > SessionListing.DescriptionLimit)
                description = description[..SessionListing.DescriptionLimit];
            if (config != null)
            {
                using var edit = world.EnterConfigEdit();
                config.Description.Value = description;
            }
            session.UpdateMetadata(metadata => metadata.Description = description);
        }
        if (listing.Language != null || listing.Category != null || listing.Moods != null)
        {
            var known = ReadListing(world);
            var language = listing.Language ?? known.Language;
            var category = listing.Category ?? known.Category;
            IEnumerable<string?> moods = listing.Moods ?? known.Moods ?? Array.Empty<string>();
            session.UpdateMetadata(metadata => SessionListingTags.Stamp(metadata.Tags, language, category, moods));
        }
        Bump();
    }
}
