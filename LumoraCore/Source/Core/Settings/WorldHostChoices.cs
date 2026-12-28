// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Management;

namespace Lumora.Core;

// null retains the file value except Access which uses account default
// Mature can enable but never clear a saved age restriction - xlinka
public sealed record WorldHostChoices(string? SessionName, World.WorldAccessLevel? Access, int? MaxUsers, WorldMode? Mode, bool Mature = false)
{
    // null = a free port from the hosting range
    public ushort? Port { get; init; }

    // runs inside the load, before the world runs. a published world's mode lock is written after this, the session
    // name at session start from the name it was opened under
    public void Apply(World world, string ownName)
    {
        if (!string.IsNullOrWhiteSpace(SessionName))
            world.OwnWorldName = ownName;
        var settings = world.Configuration;
        if (settings == null)
            return;
        using (world.EnterConfigEdit())
        {
            if (Mode is { } mode)
                settings.Mode.Value = mode;
            if (MaxUsers is { } max)
                settings.MaxUsers.Value = System.Math.Max(1, max);
            if (Mature)
                settings.Mature.Value = true;
        }
        world.Session?.RefreshWorldClaim();
    }
}

// exactly one of a published world, an inventory item or a local file
public sealed record WorldHostTarget(string Name, WorldMode Mode)
{
    public string? WorldId { get; init; }
    public string? ItemId { get; init; }
    public string? ItemOwner { get; init; }
    public string? ItemFolder { get; init; }
    public string? FilePath { get; init; }
    public string? PictureHash { get; init; }
    // why this machine can't host it, if already known
    public string? Refusal { get; init; }

    // refusal text, or null once the world is on its way
    public async Task<string?> HostAsync(WorldHostChoices choices)
    {
        if (Refusal != null)
            return Refusal;
        if (WorldId != null)
        {
            var opened = await PublishedWorlds.OpenAsync(WorldId, choices: choices).ConfigureAwait(false);
            return opened.World != null ? null : PublishedWorldWords.Problem(opened.Code, opened.Message);
        }
        if (ItemId != null)
            return await SavedWorldLink.OpenAsync(ItemId, ItemOwner ?? string.Empty, ItemFolder ?? string.Empty, Name, choices).ConfigureAwait(false);
        return await OpenFileAsync(choices).ConfigureAwait(false);
    }

    private Task<string?> OpenFileAsync(WorldHostChoices choices)
    {
        var manager = Engine.Current?.WorldManager;
        var userspace = manager?.UserspaceWorld;
        if (manager == null || userspace == null || string.IsNullOrEmpty(FilePath))
            return Task.FromResult<string?>(PublishedWorldWords.Failed.Resolve());
        var opened = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        userspace.RunSynchronously(() =>
        {
            var world = manager.OpenSavedWorld(FilePath, choices.SessionName ?? Name, access: choices.Access, loaded: w => choices.Apply(w, Name),
                fixedPort: choices.Port, mature: choices.Mature);
            opened.TrySetResult(world == null ? PublishedWorldWords.Failed.Resolve() : null);
        });
        return opened.Task;
    }
}
