// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Components.Files;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Math;
using Lumora.Core.Packages;
using Lumora.Nexus.Packages;

namespace Lumora.Core.Components.Import;

public static partial class ImportDispatcher
{
    // an open one goes straight in, a locked one asks for its key first
    private static async Task OpenPackageAsync(string path, World world, float3 position, floatQ rotation)
    {
        await WorldContext.ToBackground();
        PackageReader? package = null;
        PackageContents? contents = null;
        string? problem = null;
        try
        {
            if (!await Reachable(path))
                throw new PackageException(PackageLocale.NotAPackage);
            package = PackageOpening.Open(path);
            if (package.Unlocked)
            {
                var name = FileNames.Clean(package.Card.Name);
                world.RunSynchronously(() => ToolNotice.Say(world, PackageLocale.OpeningTitle.Resolve(), name, DashTheme.Accent));
                contents = await PackageOpening.ReadAsync(package);
            }
        }
        catch (PackageException ex)
        {
            problem = ex.Message;
        }
        if (problem != null || contents != null)
            package?.Dispose();
        await WorldContext.ToWorld();
        if (world.IsDestroyed)
        {
            package?.Dispose();
            return;
        }
        if (problem != null)
            ToolNotice.Say(world, PackageLocale.OpenFailedTitle.Resolve(), problem);
        else if (contents != null)
            PlacePackage(contents, world, position, rotation);
        else
            PackageKeyPanel.Open(world, package!, position, rotation, opened => PlacePackage(opened, world, position, rotation));
    }

    private static void PlacePackage(PackageContents contents, World world, float3 position, floatQ rotation)
    {
        // asked again, typing a key takes long enough for the host to change their mind
        if (ImportPanel.SpawnRefusal(world) is { } refusal)
        {
            ToolNotice.Say(world, PackageLocale.OpenFailedTitle.Resolve(), refusal);
            return;
        }
        var manifest = contents.Manifest;
        var name = Inventory.CleanName(manifest.Name);
        Inventory.LoadItemStaged(world, contents.Tree, name, placed =>
        {
            placed.GlobalPosition = position;
            placed.GlobalRotation = rotation;
        }, loaded =>
        {
            if (loaded != null)
            {
                using (world.EnterSpawnAllocation())
                    PackageOpening.Settle(loaded, manifest);
            }
            if (loaded == null || loaded.IsDestroyed)
            {
                ToolNotice.Say(world, PackageLocale.OpenFailedTitle.Resolve(), PackageLocale.NotPlaced.Resolve());
                return;
            }
            InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { loaded }, UndoLocale.ImportFile));
            var maker = FileNames.Clean(manifest.MakerName);
            ToolNotice.Say(world, PackageLocale.Opened(name).Resolve(),
                (contents.MakerChecked ? PackageLocale.SignedBy(maker) : PackageLocale.MakerUnknown(maker)).Resolve(),
                contents.MakerChecked ? DashTheme.Positive : DashTheme.Warning);
        });
    }
}
