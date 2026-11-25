// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

// what a dropped folder can turn into. only the files right in it, never its subfolders, a folder of folders is
// somebody's whole bloody drive -xlinka
public static class FolderImports
{
    private static readonly LocaleText ByKind = "Files.FolderImport.ByKind".AsLocale("Everything, one window per kind");
    private static readonly LocaleText ByKindHint = "Files.FolderImport.ByKindHint".AsLocale("Every file in the folder goes to the importer for its kind, as if they were all dropped at once.");
    private static readonly LocaleText OneByOne = "Files.FolderImport.OneByOne".AsLocale("Every file on its own");
    private static readonly LocaleText OneByOneHint = "Files.FolderImport.OneByOneHint".AsLocale("Each file that can be read gets a window of its own.");
    private static readonly LocaleText Pictures = "Files.FolderImport.Pictures".AsLocale("Just the pictures");
    private static readonly LocaleText PicturesHint = "Files.FolderImport.PicturesHint".AsLocale("The pictures in the folder, together in one picture window.");
    private static readonly LocaleText Models = "Files.FolderImport.Models".AsLocale("Models and the textures beside them");
    private static readonly LocaleText ModelsHint = "Files.FolderImport.ModelsHint".AsLocale("The models in the folder, each one finding its textures beside it.");
    private static readonly LocaleText Slices = "Files.FolderImport.Slices".AsLocale("Picture slices as a volume");
    private static readonly LocaleText SlicesHint = "Files.FolderImport.SlicesHint".AsLocale("Two or more pictures of the same size, stacked in name order into one volume texture.");

    internal static List<FolderImporterInfo> BuiltIn() => new()
    {
        new FolderImporterInfo(ByKind, ByKindHint, ImportByKind),
        new FolderImporterInfo(OneByOne, OneByOneHint, ImportOneByOne),
        new FolderImporterInfo(Pictures, PicturesHint, (root, path) => ImportOnly(root, path, AssetClass.Texture)),
        new FolderImporterInfo(Models, ModelsHint, (root, path) => ImportOnly(root, path, AssetClass.Model)),
        new FolderImporterInfo(Slices, SlicesHint, ImportSlices),
    };

    private const float Spacing = 0.55f;

    // root only marks where to put things. the listing runs where a drive that went away cant hang the frame, then
    // `then` runs on the world thread with the files in name order
    private static void WithFiles(Slot root, string path, Func<World, float3, floatQ, List<string>, Task> then)
    {
        var world = root.World;
        var at = root.GlobalPosition;
        var facing = root.GlobalRotation;
        root.Destroy();
        world.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var listed = await BlockingCall.Run(PathInput.RootOf(path), FileSources.AnswerTimeout, () => Listing(path));
            await WorldContext.ToWorld();
            if (world.IsDestroyed)
                return;
            if (!listed.Answered || listed.Error != null || listed.Value == null)
            {
                Logger.Warn($"FolderImports: '{path}' could not be listed: {listed.Error?.Message ?? "it didn't answer"}");
                return;
            }
            var files = listed.Value;
            files.Sort(NaturalOrder);
            await then(world, at, facing, files);
        });
    }

    // hidden and system files are the folder's own housekeeping, thumbnail caches and the like
    private static List<string> Listing(string path)
    {
        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(path))
        {
            try
            {
                if ((File.GetAttributes(file) & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                    continue;
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            files.Add(file);
        }
        return files;
    }

    private static float3 Place(float3 at, floatQ facing, ref int index, int count)
    {
        int rowSize = (int)System.Math.Max(1, System.Math.Ceiling(System.Math.Sqrt(count)));
        return at + facing * (UniversalImporter.GridOffset(ref index, rowSize) * Spacing);
    }

    private static void ImportByKind(Slot root, string path) => WithFiles(root, path, (world, at, facing, files) =>
    {
        var groups = new Dictionary<AssetClass, List<string>>();
        var order = new List<AssetClass>();
        foreach (var file in files)
        {
            var kind = AssetHelper.ClassifyName(file);
            if (!groups.TryGetValue(kind, out var list))
            {
                groups[kind] = list = new List<string>();
                order.Add(kind);
            }
            list.Add(file);
        }
        int index = 0;
        foreach (var kind in order)
            UniversalImporter.Import(kind, groups[kind], world, Place(at, facing, ref index, order.Count), facing);
        return Task.CompletedTask;
    });

    private static void ImportOneByOne(Slot root, string path) => WithFiles(root, path, (world, at, facing, files) =>
    {
        var known = files.FindAll(file => AssetHelper.ClassifyName(file) != AssetClass.Unknown);
        int index = 0;
        foreach (var file in known)
            UniversalImporter.Import(AssetHelper.ClassifyName(file), new[] { file }, world, Place(at, facing, ref index, known.Count), facing);
        if (known.Count == 0)
            Logger.Log($"FolderImports: nothing in '{path}' is a kind of file anything here reads");
        return Task.CompletedTask;
    });

    private static void ImportOnly(Slot root, string path, AssetClass kind) => WithFiles(root, path, (world, at, facing, files) =>
    {
        var picked = files.FindAll(file => AssetHelper.ClassifyName(file) == kind);
        if (picked.Count > 0)
            UniversalImporter.Import(kind, picked, world, at, facing);
        else
            Logger.Log($"FolderImports: no {kind} files in '{path}'");
        return Task.CompletedTask;
    });

    // every slice decoded off the world thread and laid one after the next, all of them the size of the first
    private static void ImportSlices(Slot root, string path) => WithFiles(root, path, async (world, at, facing, files) =>
    {
        var pictures = files.FindAll(file => AssetHelper.ClassifyName(file) == AssetClass.Texture);
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        if (pictures.Count < 2)
        {
            Logger.Log($"FolderImports: '{name}' has {pictures.Count} picture(s), a volume needs two or more");
            return;
        }
        await WorldContext.ToBackground();
        var (texels, problem) = await StackAsync(pictures);
        if (texels == null)
        {
            Logger.Warn($"FolderImports: '{name}' could not become a volume, {problem}");
            return;
        }
        await UniversalImporter.SpawnVolumeAsync(texels, true, name, world, at, facing);
    });

    private static async Task<(VolumeTexels? Texels, string Problem)> StackAsync(List<string> pictures)
    {
        byte[]? level = null;
        int width = 0, height = 0, depth = pictures.Count;
        long sliceBytes = 0;
        for (int z = 0; z < depth; z++)
        {
            var file = pictures[z];
            var read = await BlockingCall.Run(PathInput.RootOf(file), FileSources.AnswerTimeout, () => File.ReadAllBytes(file));
            if (!read.Answered || read.Error != null || read.Value == null)
                return (null, $"{Path.GetFileName(file)} didn't read");
            byte[]? rgba;
            int w, h;
            try
            {
                rgba = TextureVariantStore.DecodeRgba(read.Value, out w, out h);
            }
            catch (Exception ex)
            {
                return (null, $"{Path.GetFileName(file)} didn't decode: {ex.Message}");
            }
            if (rgba == null)
                return (null, $"{Path.GetFileName(file)} didn't decode");
            if (level == null)
            {
                width = w;
                height = h;
                if (!VolumeTexels.Fits(width, height, depth))
                    return (null, $"{width}x{height}x{depth} is past what a volume texture holds");
                sliceBytes = (long)width * height * 4;
                level = new byte[sliceBytes * depth];
            }
            else if (w != width || h != height)
                return (null, $"{Path.GetFileName(file)} is {w}x{h}, the first slice is {width}x{height}");
            Buffer.BlockCopy(rgba, 0, level, (int)(sliceBytes * z), (int)sliceBytes);
        }
        return (VolumeTexels.Create(width, height, depth, VolumeTexelFormat.Rgba8, level!), string.Empty);
    }

    // slice2 before slice10, the way people number files
    private static int NaturalOrder(string left, string right)
    {
        var a = Path.GetFileName(left);
        var b = Path.GetFileName(right);
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i]))
                    i++;
                while (j < b.Length && char.IsDigit(b[j]))
                    j++;
                var na = a.AsSpan(si, i - si).TrimStart('0');
                var nb = b.AsSpan(sj, j - sj).TrimStart('0');
                if (na.Length != nb.Length)
                    return na.Length.CompareTo(nb.Length);
                int digits = na.CompareTo(nb, StringComparison.Ordinal);
                if (digits != 0)
                    return digits;
                continue;
            }
            int letter = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
            if (letter != 0)
                return letter;
            i++;
            j++;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}
