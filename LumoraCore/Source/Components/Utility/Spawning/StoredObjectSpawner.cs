// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Assets.Interop;
using Lumora.Core.Components.Files;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Files;
using Lumora.Core.Logging;

namespace Lumora.Core.Components.Utility;

// a press brings in the object a stored package file holds, in front of whoever pressed, on the pressing machine alone.
// the file travels with whatever carries this, an avatar's menu say, and nothing shows on the slot. the copy is the
// pressers own, so the same rule as taking a file decides whether they may - xlinka
[ComponentCategory("Utility/Spawning")]
public sealed class StoredObjectSpawner : Component, IPressReceiver
{
    public readonly Sync<Uri> URL;

    public readonly Sync<string> ObjectName;

    private bool _spawning;

    public StoredObjectSpawner()
    {
        URL = new Sync<Uri>(this, null!);
        ObjectName = new Sync<string>(this, string.Empty);
    }

    public bool RunsOnPresser => true;

    public void OnPressed(in PressEvent press)
    {
        var world = World;
        if (world == null || (press.Actor != null && !ReferenceEquals(press.Actor, world.LocalUser)))
            return;
        Spawn();
    }

    [SyncMethod]
    public bool Spawn()
    {
        var world = World;
        if (_spawning || world == null || URL.Value is not { } url || !StoredFiles.IsStoreAddress(url))
            return false;
        if (!CarriedFile.MayTake(Slot, world.LocalUser, out var refusal, out var reason))
        {
            Logger.Log($"StoredObjectSpawner: '{ObjectName.Value}' refused here: {reason}");
            ToolNotice.Say(world, CarriedFile.RefusedTitle.Resolve(), refusal ?? string.Empty);
            return false;
        }
        if (ImportPanel.SpawnRefusal(world) is { } worldRefusal)
        {
            ToolNotice.Say(world, CarriedFile.ImportLabel.Resolve(), worldRefusal);
            return false;
        }
        _spawning = true;
        StartTask(async () =>
        {
            string? temp = null;
            string? problem = null;
            await WorldContext.ToBackground();
            try
            {
                var db = Engine.Current?.LocalDB;
                if (db != null && await StoredFiles.EnsureHeldAsync(url, null, default))
                {
                    await using var source = await StoredFiles.OpenHeldAsync(url);
                    if (source != null)
                    {
                        temp = db.GetTempFilePath();
                        await using var sink = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        await source.CopyToAsync(sink);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Forget(temp);
                temp = null;
                problem = ex.Message;
            }

            await WorldContext.ToWorld();
            if (temp == null || IsDestroyed || world.IsDestroyed)
            {
                _spawning = false;
                if (!IsDestroyed)
                    ToolNotice.Say(world, CarriedFile.ImportLabel.Resolve(), problem ?? StoredFiles.NotHere.Resolve());
                Forget(temp);
                return;
            }
            if (!InspectorSpawnPose.TryInFront(world, InspectorSpawnPose.PanelDistance, out var at, out var facing))
            {
                at = Slot.GlobalPosition;
                facing = Slot.GlobalRotation;
            }
            var anchor = world.AddSpawnSlot(world.RootSlot, "Imported Package");
            anchor.GlobalPosition = at;
            anchor.GlobalRotation = facing;
            PackageImportResult result;
            try
            {
                result = await PackageObjectImporter.ImportAsync(temp, anchor);
            }
            catch (Exception ex)
            {
                result = new PackageImportResult { FailureReason = ex.Message };
            }
            await WorldContext.ToWorld();
            _spawning = false;
            Forget(temp);
            if (result.Succeeded)
            {
                // the turn it was saved with belongs to the world it was saved in, it comes in facing the presser - xlinka
                if (result.Root is { IsDestroyed: false } spawned && !spawned.LocalRotation.IsDriven)
                    spawned.LocalRotation.Value = Lumora.Core.Math.floatQ.Identity;
                Logger.Log($"StoredObjectSpawner: '{ObjectName.Value}' brought in {result.SlotsCreated} slots, {result.ComponentsAttached} components, "
                    + $"{result.ScriptsMade} scripts ({result.ScriptsRunning} ready)");
                return;
            }
            Logger.Warn($"StoredObjectSpawner: '{ObjectName.Value}' did not come in: {result.FailureReason}");
            if (!anchor.IsDestroyed)
                anchor.Destroy();
            ToolNotice.Say(world, CarriedFile.ImportLabel.Resolve(), result.FailureReason ?? StoredFiles.NotHere.Resolve());
        });
        return true;
    }

    private static void Forget(string? temp)
    {
        if (temp == null)
            return;
        try
        {
            File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
