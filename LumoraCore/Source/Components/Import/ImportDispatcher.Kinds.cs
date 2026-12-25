// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Files;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Import;

public static partial class ImportDispatcher
{
    // a saved object, an inventory item's own file first. the .lumora names are what older builds wrote
    public static readonly string[] ObjectFiles = { Inventory.ItemExtension, ".lumora", ".lumoraobj" };

    public static readonly string[] WorldFiles = { Inventory.WorldExtension, ".lumoraworld" };

    private const float FontTextSize = 0.08f;
    private const float VolumeEdge = 0.3f;
    // the biggest grade table people make, 65 a side. its strip is about 1 MB raw
    private const int MostRawTableSide = 65;

    private static bool IsOneOf(string path, string[] extensions)
    {
        var extension = Path.GetExtension(path);
        foreach (var known in extensions)
        {
            if (string.Equals(extension, known, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static Task<bool> Reachable(string path)
        => BlockingCall.Run(PathInput.RootOf(path), FileSources.AnswerTimeout, () => File.Exists(path))
            .ContinueWith(t => t.Result.Answered && t.Result.Error == null && t.Result.Value, TaskScheduler.Default);

    // the fonts own name is written in it, carried like any other object
    private static void SpawnFonts(List<string> files, World world, float3 position, floatQ rotation)
    {
        int index = 0;
        int rowSize = (int)System.Math.Max(1, System.Math.Ceiling(System.Math.Sqrt(files.Count)));
        foreach (var file in files)
        {
            var spawnAt = position + rotation * (GridOffset(ref index, rowSize) * 0.4f);
            world.StartTask(() => SpawnFontAsync(file, world, spawnAt, rotation));
        }
    }

    private static async Task SpawnFontAsync(string path, World world, float3 position, floatQ rotation)
    {
        await WorldContext.ToBackground();
        var db = Engine.Current?.LocalDB;
        string? uri = db != null && await Reachable(path) ? await db.ImportLocalAssetAsync(path, LocalDB.ImportLocation.Copy) : null;
        await WorldContext.ToWorld();
        if (world.IsDestroyed)
            return;
        if (string.IsNullOrEmpty(uri))
        {
            Logger.Warn($"ImportDispatcher: font '{Path.GetFileName(path)}' could not be read; it comes in as a file instead.");
            SpawnRawDialog(AssetKind.Font, new List<string> { path }, world, position, rotation);
            return;
        }

        var name = Path.GetFileNameWithoutExtension(path);
        var slot = FileSlot(world, FileNames.Clean(Path.GetFileName(path)), position, rotation);
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = new Uri(uri);
        var text = slot.AttachComponent<TextRenderer>();
        text.Font.Target = font;
        text.Text.Value = name;
        text.Size.Value = FontTextSize;
        text.Color.Value = color.White;
        text.HorizontalAlign.Value = Helio.UI.TextHorizontalAlignment.Center;
        text.VerticalAlign.Value = Helio.UI.TextVerticalAlignment.Middle;
        // glyph widths aren't known till the font loads, about half an em a letter is near enough to grab by
        var collider = slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(System.Math.Max(1, name.Length) * FontTextSize * 0.55f, FontTextSize * 1.3f, 0.02f);
        collider.Type.Value = ColliderType.Trigger;
        InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { slot }, UndoLocale.ImportFile));
    }

    // an object lands where it was dropped and a world opens as a session of its own
    // another accounts sealed things in either stay out, a file is not its owners save
    private static void SpawnObjects(List<string> files, World world, float3 position, floatQ rotation)
    {
        int index = 0;
        int rowSize = (int)System.Math.Max(1, System.Math.Ceiling(System.Math.Sqrt(files.Count)));
        foreach (var file in files)
        {
            var spawnAt = position + rotation * (GridOffset(ref index, rowSize) * 0.6f);
            world.StartTask(() => SpawnObjectAsync(file, world, spawnAt, rotation));
        }
    }

    private static async Task SpawnObjectAsync(string path, World world, float3 position, floatQ rotation)
    {
        await WorldContext.ToBackground();
        bool isWorld = IsOneOf(path, WorldFiles);
        Persistence.DataTreeDictionary? tree = null;
        string? failure = null;
        if (!await Reachable(path))
            failure = "it isn't reachable";
        else if (!isWorld)
        {
            var read = await BlockingCall.Run(PathInput.RootOf(path), FileSources.AnswerTimeout, () => Inventory.ReadItem(path));
            tree = read.Answered && read.Error == null ? read.Value : null;
            if (tree == null)
                failure = read.Error?.Message ?? "it holds no saved object";
        }
        await WorldContext.ToWorld();
        if (world.IsDestroyed)
            return;
        if (failure != null)
        {
            Logger.Warn($"ImportDispatcher: '{Path.GetFileName(path)}' did not load, {failure}; it comes in as a file instead.");
            SpawnRawDialog(AssetKind.Object, new List<string> { path }, world, position, rotation);
            return;
        }

        if (isWorld)
        {
            var manager = Engine.Current?.WorldManager;
            if (manager?.OpenSavedWorld(path) == null)
                Logger.Warn($"ImportDispatcher: world file '{Path.GetFileName(path)}' could not be opened.");
            return;
        }

        var slot = world.AddSpawnSlot(world.RootSlot, Path.GetFileNameWithoutExtension(path));
        var spawned = slot;
        slot.LoadObjectStaged(tree!, null, placed =>
        {
            Inventory.RestorePlacement(placed, tree, world.LocalUser?.Root, turn: false);
            placed.GlobalPosition = position;
            placed.GlobalRotation = rotation;
        }, loaded =>
        {
            if (loaded != null)
                Security.ItemSeals.DropForeignOnLoad(loaded);
            if (loaded != null && !loaded.IsDestroyed)
                InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { loaded }, UndoLocale.ImportFile));
            else if (!spawned.IsDestroyed)
                spawned.Destroy();
        });
    }

    // a grade table or one of our own volume files, kept as a volume texture for particles and scripts and, when its
    // slices are square, also as the slice strip the volume and grade materials read, drawn in a box
    private static void SpawnVolumes(List<string> files, World world, float3 position, floatQ rotation)
    {
        int index = 0;
        int rowSize = (int)System.Math.Max(1, System.Math.Ceiling(System.Math.Sqrt(files.Count)));
        foreach (var file in files)
        {
            var spawnAt = position + rotation * (GridOffset(ref index, rowSize) * 0.5f);
            world.StartTask(() => SpawnVolumeAsync(file, world, spawnAt, rotation));
        }
    }

    private static async Task SpawnVolumeAsync(string path, World world, float3 position, floatQ rotation)
    {
        await WorldContext.ToBackground();
        VolumeTexels? texels = null;
        bool srgb = true;
        string? problem = null;
        if (!await Reachable(path))
            problem = "it isn't reachable";
        else
        {
            var read = await BlockingCall.Run(PathInput.RootOf(path), FileSources.AnswerTimeout, () => File.ReadAllBytes(path));
            if (!read.Answered || read.Error != null || read.Value == null)
                problem = read.Error?.Message ?? "it didn't answer";
            else if (VolumeTextureFile.IsVolumeFile(read.Value))
                VolumeTextureFile.TryDecode(read.Value, out texels, out srgb, out problem);
            else
                CubeLutFile.TryRead(System.Text.Encoding.UTF8.GetString(read.Value), out texels, out problem);
        }
        if (texels == null)
        {
            await WorldContext.ToWorld();
            if (world.IsDestroyed)
                return;
            Logger.Warn($"ImportDispatcher: volume '{Path.GetFileName(path)}' did not read, {problem}; it comes in as a file instead.");
            SpawnRawDialog(AssetKind.Volume, new List<string> { path }, world, position, rotation);
            return;
        }
        await SpawnVolumeAsync(texels, srgb, Path.GetFileNameWithoutExtension(path), world, position, rotation);
    }

    // background thread in, world thread out, folder slices come through here too
    internal static async Task<Slot?> SpawnVolumeAsync(VolumeTexels texels, bool srgb, string name, World world, float3 position, floatQ rotation)
    {
        var db = Engine.Current?.LocalDB;
        Uri? volume = null;
        Uri? strip = null;
        if (db != null)
        {
            try
            {
                volume = await VolumeTextureFile.SaveAsync(db, texels, srgb);
                if (texels.Format == VolumeTexelFormat.Rgba8 && texels.Width == texels.Height)
                {
                    var rgba = CubeLutFile.Strip(texels, out int width, out int height);
                    var png = Photos.PhotoEncoder.Png(rgba, width, height);
                    var address = await db.SaveAssetAsync(png, ".png");
                    strip = string.IsNullOrEmpty(address) ? null : new Uri(address);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"ImportDispatcher: volume '{name}' could not be stored: {ex.Message}");
            }
        }
        await WorldContext.ToWorld();
        if (world.IsDestroyed || volume == null)
            return null;

        var slot = FileSlot(world, FileNames.Clean(name), position, rotation);
        var stored = slot.AttachComponent<StoredVolumeTexture>();
        stored.URL.Value = volume;
        var collider = slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(VolumeEdge, VolumeEdge, VolumeEdge);
        collider.Type.Value = ColliderType.Trigger;
        if (strip != null)
        {
            var sheet = slot.AttachComponent<ImageProvider>();
            sheet.URL.Value = strip;
            sheet.WrapModeU.Value = TextureWrapMode.Clamp;
            sheet.WrapModeV.Value = TextureWrapMode.Clamp;
            sheet.GenerateMipmaps.Value = false;
            // a grade table is read texel by texel, block compression stretches a 33 strip to whole 4x4 blocks and shifts
            // the colours of the rest. big stacked volumes keep it for the memory -xlinka
            if (texels.Width <= MostRawTableSide)
                sheet.AllowCompression.Value = false;
            var box = slot.AttachComponent<BoxMesh>();
            box.Size.Value = new float3(VolumeEdge, VolumeEdge, VolumeEdge);
            var material = slot.AttachComponent<VolumeTextureMaterial>();
            material.VolumeTexture.Target = sheet;
            var renderer = slot.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = box;
            renderer.Material.Target = material;
        }
        InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { slot }, UndoLocale.ImportFile));
        return slot;
    }
}
