// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Files;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Import;

public static partial class ImportDispatcher
{
    public static void Import(AssetKind assetClass, IEnumerable<string> files, World world, float3 position, floatQ rotation, bool silent = false)
    {
        if (world == null) return;
        var list = new List<string>();
        foreach (var f in files)
        {
            if (!string.IsNullOrEmpty(f)) list.Add(f.Trim());
        }
        if (list.Count == 0) return;

        // a world that refuses this import gets none of it. one notice, local machine only since nothing of ours may
        // stand in that world, reason in the log -xlinka
        if (ImportPanel.SpawnRefusal(world) is { } refusal)
        {
            Logger.Warn($"ImportDispatcher: {refusal} {list.Count} file(s) not imported; the notice is shown only on this machine.");
            SpawnRawDialog(assetClass, list, world, position, rotation, local: true);
            return;
        }

        Logger.Debug($"ImportDispatcher: Importing {list.Count} file(s) as {assetClass}");

        switch (assetClass)
        {
            case AssetKind.Folder:
                SpawnFolderDialog(list[0], world, position, rotation);
                break;
            case AssetKind.Texture:
                SpawnImageDialog(list, world, position, rotation, silent);
                break;
            case AssetKind.Model:
                SpawnModelDialog(list, world, position, rotation, silent);
                break;
            case AssetKind.Video:
                SpawnVideoDialog(list, world, position, rotation, silent);
                break;
            case AssetKind.Audio:
                SpawnAudioDialog(list, world, position, rotation, silent);
                break;
            // PointCloud cant use the model dialog, extensions outside ModelImporter's supported set and it throws
            case AssetKind.Shader:
                SpawnShaderDialog(list, world, position, rotation, silent);
                break;
            case AssetKind.Package:
                SpawnPackageDialog(list, world, position, rotation, silent);
                break;
            case AssetKind.Text:
                SpawnTextDialog(list, world, position, rotation, silent);
                break;
            case AssetKind.Link:
                OpenShortcuts(list, world, position, rotation);
                break;
            case AssetKind.Font:
                SpawnFonts(list, world, position, rotation);
                break;
            case AssetKind.Object:
                SpawnObjects(list, world, position, rotation);
                break;
            case AssetKind.Volume:
                SpawnVolumes(list, world, position, rotation);
                break;
            // nothing here reads point clouds, documents, subtitle tracks or motion capture, so they come in as files people
            // can carry and save back out
            case AssetKind.PointCloud:
            case AssetKind.Unknown:
            case AssetKind.Document:
            case AssetKind.Subtitle:
            case AssetKind.Animation:
            case AssetKind.Cubemap:
            case AssetKind.Special:
                SpawnRawDialog(assetClass, list, world, position, rotation, silent: silent);
                break;
        }
    }

    // pasted text, no file behind it
    public static void ImportText(string text, World world, float3 position, floatQ rotation)
    {
        if (world == null || string.IsNullOrEmpty(text))
            return;
        if (ImportPanel.SpawnRefusal(world) is { } refusal)
        {
            Logger.Warn($"ImportDispatcher: {refusal} Pasted text not imported; the notice is shown only on this machine.");
            SpawnRawDialog(AssetKind.Text, new List<string>(), world, position, rotation, local: true);
            return;
        }
        var slot = CreateDialogSlot(world, "Text Import", position, rotation);
        var dialog = slot.AttachComponent<TextImportPanel>();
        dialog.TargetWorld = world;
        dialog.Pasted = text;
        dialog.SetLocalUserAsImporting();
    }

    // path can be an http(s) link or a stream address not a file, a video plays from either
    // and AssetHelper.IdentifyClass reads a URL as a URL instead of running Path.GetExtension on it
    public static void Import(string path, World world, float3 position, floatQ rotation, bool silent = false, bool rawFile = false)
    {
        var cls = rawFile ? AssetKind.Unknown : AssetHelper.IdentifyClass(path);
        Import(cls, new[] { path }, world, position, rotation, silent);
    }

    // shader confirm dialog. the .gdshader/other split happens HERE so glsl/hlsl go straight to the unsupported
    // notice and only orb-capable files reach the dialog
    // silent imports skip the dialog like every other class -xlinka
    private static void SpawnShaderDialog(List<string> files, World world, float3 position, floatQ rotation, bool silent)
    {
        var supported = new List<string>();
        var unsupported = new List<string>();
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file);
            if (string.Equals(extension, ".gdshader", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, Lumora.Core.Assets.ShaderBundle.Extension, StringComparison.OrdinalIgnoreCase))
                supported.Add(file);
            else
                unsupported.Add(file);
        }

        if (unsupported.Count > 0)
            SpawnRawDialog(AssetKind.Shader, unsupported, world, position, rotation);
        if (supported.Count == 0)
            return;

        var slot = CreateDialogSlot(world, "Shader Import", position, rotation);
        var dialog = slot.AttachComponent<ShaderImportPanel>();
        dialog.TargetWorld = world;
        dialog.Paths.AddRange(supported);
        dialog.SetLocalUserAsImporting();
        if (silent) dialog.RunImport();
    }

    public static void SpawnShaderOrbs(List<string> files, World world, float3 position, floatQ rotation)
    {
        var supported = new List<string>();
        var unsupported = new List<string>();
        foreach (var file in files)
        {
            if (string.Equals(Path.GetExtension(file), ".gdshader", StringComparison.OrdinalIgnoreCase))
                supported.Add(file);
            else
                unsupported.Add(file);
        }

        if (unsupported.Count > 0)
        {
            Logger.Warn($"ImportDispatcher: {unsupported.Count} shader file(s) skipped (only .gdshader imports as a material).");
            SpawnRawDialog(AssetKind.Shader, unsupported, world, position, rotation);
        }

        int rowSize = (int)System.Math.Max(1, System.Math.Ceiling(System.Math.Sqrt(supported.Count)));
        int index = 0;
        foreach (var file in supported)
        {
            var offset = GridOffset(ref index, rowSize);
            var spawnAt = position + rotation * offset;
            world.StartTask(() => ImportShaderOrbAsync(file, world, spawnAt, rotation));
        }
    }

    private static async System.Threading.Tasks.Task ImportShaderOrbAsync(string path, World world, float3 position, floatQ rotation)
    {
        await WorldContext.ToBackground();

        byte[] bundle;
        string source;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            if (Lumora.Core.Assets.ShaderBundle.IsBundle(bytes))
            {
                if (!Lumora.Core.Assets.ShaderBundle.TryOpen(bytes, out _, out source))
                {
                    Logger.Warn($"ImportDispatcher: '{Path.GetFileName(path)}' is not a shader bundle this build can open.");
                    return;
                }
                bundle = bytes;
            }
            else
            {
                var text = System.Text.Encoding.UTF8.GetString(bytes);
                var includes = Lumora.Core.Assets.ShaderBundle.CollectIncludes(text, Path.GetDirectoryName(path));
                source = Lumora.Core.Assets.ShaderBundle.Inline(text, includes);
                bundle = Lumora.Core.Assets.ShaderBundle.Build(Path.GetFileNameWithoutExtension(path), text, includes);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"ImportDispatcher: failed to read shader '{path}': {ex.Message}");
            return;
        }

        // early verdict for the log. the orb gets made either way so the user can read the full sandbox report in its
        // inspector
        // a rejected shader never compiles anyway, the material gate re-validates on every peer
        var verdict = Lumora.Core.Assets.ShaderSourceValidator.Validate(source);
        if (!verdict.IsValid)
        {
            Logger.Warn($"ImportDispatcher: shader '{Path.GetFileName(path)}' fails the sandbox ({verdict.Errors[0]}); importing anyway so the inspector can show the report.");
        }

        var localDb = Engine.Current?.LocalDB;
        if (localDb == null)
        {
            Logger.Warn("ImportDispatcher: no local asset database; cannot import shader.");
            return;
        }

        string uri;
        try
        {
            uri = await localDb.SaveAssetAsync(bundle, Lumora.Core.Assets.ShaderBundle.Extension);
        }
        catch (Exception ex)
        {
            Logger.Warn($"ImportDispatcher: failed to store shader '{path}': {ex.Message}");
            return;
        }

        // datamodel writes happen on the world update thread, everything below is back on it
        await WorldContext.ToWorld();

        var slot = world.AddSpawnSlot(world.RootSlot, Path.GetFileNameWithoutExtension(path));
        slot.GlobalPosition = position;
        slot.GlobalRotation = rotation;
        slot.AttachComponent<Grabbable>();

        var mesh = slot.AttachComponent<SphereMesh>();
        mesh.Radius.Value = 0.18f;
        mesh.Segments.Value = 32;
        mesh.Rings.Value = 16;
        mesh.UVScale.Value = new float2(5f, 2.5f);

        var collider = slot.AttachComponent<SphereCollider>();
        collider.Radius.Value = mesh.Radius.Value;
        collider.Type.Value = ColliderType.Trigger;

        var provider = slot.AttachComponent<Lumora.Core.Components.Assets.ShaderSourceProvider>();
        provider.URL.Value = new Uri(uri);

        var material = slot.AttachComponent<Lumora.Core.Components.Assets.CustomShaderMaterial>();
        material.Shader.Target = provider;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;

        MaterialInspectorPanel.Spawn(world, material, position + rotation * new float3(0.5f, 0f, 0f), rotation);

        Lumora.Core.Components.InspectorUndo.Record(world,
            Lumora.Core.Components.SlotExistenceUndoBatch.Created(world, new[] { slot }, Lumora.Core.Components.UndoLocale.ImportShader));
        Logger.Debug($"ImportDispatcher: shader orb '{slot.SlotName.Value}' created ({uri}).");
    }

    // world thread, the address goes in never a path

    public static Slot SpawnFileCard(World world, Uri url, string name, string kind, long size, float3 position, floatQ rotation)
    {
        var clean = FileNames.Clean(name);
        var slot = FileSlot(world, clean, position, rotation);
        var card = slot.AttachComponent<FileCard>();
        FillIn(card, world, url, name, kind, size);
        Lumora.Core.Components.InspectorUndo.Record(world,
            Lumora.Core.Components.SlotExistenceUndoBatch.Created(world, new[] { slot }, Lumora.Core.Components.UndoLocale.ImportFile));
        return slot;
    }

    // whole = size of the file a cut sheet came from, 0 when the sheet holds all of it
    public static Slot SpawnTextSheet(World world, Uri url, string name, long size, long whole, float3 position, floatQ rotation)
    {
        var clean = FileNames.Clean(name);
        var slot = FileSlot(world, clean, position, rotation);
        var provider = slot.AttachComponent<TextFileProvider>();
        provider.URL.Value = url;
        var sheet = slot.AttachComponent<TextSheet>();
        sheet.Source.Target = provider;
        sheet.WholeSize.Value = whole;
        FillIn(sheet, world, url, name, FileSniff.Text, size);
        Lumora.Core.Components.InspectorUndo.Record(world,
            Lumora.Core.Components.SlotExistenceUndoBatch.Created(world, new[] { slot }, Lumora.Core.Components.UndoLocale.ImportFile));
        return slot;
    }

    // the address goes in with any user info stripped, the title as the site gave it
    public static Slot SpawnLinkCard(World world, Uri url, string? title, float3 position, floatQ rotation)
    {
        var clean = Lumora.Core.Networking.Web.LinkFetcher.WithoutUserInfo(url);
        var shown = PageTitle.Tidy(title);
        var slot = FileSlot(world, shown.Length > 0 ? shown : clean.IdnHost, position, rotation);
        var card = slot.AttachComponent<LinkCard>();
        card.URL.Value = clean;
        card.Title.Value = shown;
        card.BroughtBy.Value = world.LocalUser?.UserName.Value ?? string.Empty;
        Lumora.Core.Components.InspectorUndo.Record(world,
            Lumora.Core.Components.SlotExistenceUndoBatch.Created(world, new[] { slot }, Lumora.Core.Components.UndoLocale.ImportLink));
        return slot;
    }

    // a saved link off the disk is the address in it, brought in like a pasted one. one that holds no web address is
    // just a file
    private static void OpenShortcuts(List<string> files, World world, float3 position, floatQ rotation)
    {
        world.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var links = new List<Uri>();
            var plain = new List<string>();
            foreach (var file in files)
            {
                var read = await BlockingCall.Run(PathInput.RootOf(file), FileSources.AnswerTimeout, () =>
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (stream.Length > LinkShortcut.MaxBytes)
                        return null;
                    var bytes = new byte[stream.Length];
                    stream.ReadExactly(bytes);
                    return LinkShortcut.Read(bytes);
                });
                if (read.Answered && read.Error == null && read.Value != null)
                    links.Add(read.Value);
                else
                    plain.Add(file);
            }
            await WorldContext.ToWorld();
            if (world.IsDestroyed)
                return;
            int index = 0;
            int rowSize = (int)System.Math.Max(1, System.Math.Ceiling(System.Math.Sqrt(links.Count + (plain.Count > 0 ? 1 : 0))));
            foreach (var link in links)
                LinkImporter.Import(link, world, position + rotation * (GridOffset(ref index, rowSize) * 0.4f), rotation);
            if (plain.Count > 0)
                SpawnRawDialog(AssetKind.Unknown, plain, world, position + rotation * (GridOffset(ref index, rowSize) * 0.4f), rotation);
        });
    }

    private static Slot FileSlot(World world, string name, float3 position, floatQ rotation)
    {
        var slot = world.AddSpawnSlot(world.RootSlot, name);
        slot.GlobalPosition = position;
        slot.GlobalRotation = rotation;
        slot.GlobalScale = float3.One;
        slot.AttachComponent<ObjectRoot>().ObjectName.Value = name;
        var grab = slot.AttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;
        return slot;
    }

    private static void FillIn(CarriedFile file, World world, Uri url, string name, string kind, long size)
    {
        file.URL.Value = url;
        file.FileName.Value = FileNames.Clean(name);
        file.ContentKind.Value = kind;
        file.ByteSize.Value = size;
        file.BroughtBy.Value = world.LocalUser?.UserName.Value ?? string.Empty;
    }

    // one file into the store and a card into the world. off the main thread for the disk, back on it for the card
    // null when it landed, else the reason it didnt
    internal static async System.Threading.Tasks.Task<LocaleText?> BringInRawAsync(string path, World world, float3 position, floatQ rotation)
    {
        await WorldContext.ToBackground();
        var name = FileNames.Clean(Path.GetFileName(path));
        var look = await BlockingCall.Run(PathInput.RootOf(path), FileSources.AnswerTimeout,
            () => StoredFiles.ReadHead(path, FileSniff.HeadBytes));
        if (!look.Answered)
            return LocaleSilent.WithArgs(name);
        if (look.Error != null)
            return LocaleCouldNotRead.WithArgs(name, look.Error.Message);
        if (look.Value.Size > StoredFiles.MaxFileBytes)
            return LocaleTooBig.WithArgs(name, FileNames.FormatBytes(look.Value.Size), FileNames.FormatBytes(StoredFiles.MaxFileBytes));
        var db = Engine.Current?.LocalDB;
        var uri = db == null ? null : await db.ImportLocalAssetAsync(path, LocalDB.ImportLocation.Copy);
        if (string.IsNullOrEmpty(uri))
            return LocaleCouldNotRead.WithArgs(name, Path.GetFileName(path));
        var kind = FileSniff.Identify(look.Value.Head);
        long size = look.Value.Size;
        await WorldContext.ToWorld();
        SpawnFileCard(world, new Uri(uri), name, kind, size, position, rotation);
        return null;
    }

    private static readonly LocaleText LocaleSilent = "Files.Dialog.Silent".AsLocale("{0} didn't answer. It may be on a drive that's offline.");
    private static readonly LocaleText LocaleCouldNotRead = "Files.Dialog.CouldNotRead".AsLocale("Couldn't read {0}: {1}");
    private static readonly LocaleText LocaleTooBig = "Files.RawDialog.TooBig".AsLocale("{0} is {1}. Files up to {2} can be brought in.");

    public static float3 GridOffset(ref int index, int rowSize)
    {
        var result = new float3(index % rowSize, index / rowSize, 0f);
        index++;
        return result;
    }

    private static void SpawnRawDialog(AssetKind assetClass, List<string> files, World world, float3 position, floatQ rotation,
        bool local = false, bool silent = false)
    {
        var slot = CreateDialogSlot(world, "File Import", position, rotation, local);
        var dialog = slot.AttachComponent<RawFileImportPanel>();
        dialog.TargetWorld = world;
        dialog.ClassName = assetClass == AssetKind.Unknown ? null : ClassDisplayName(assetClass);
        dialog.Paths.AddRange(files);
        dialog.SetLocalUserAsImporting();
        if (silent)
            dialog.AsRawFile();
    }

    private static string ClassDisplayName(AssetKind assetClass) => assetClass switch
    {
        AssetKind.PointCloud => "Import.Class.PointCloud".AsLocale("Point cloud").Resolve(),
        AssetKind.Package => "Import.Class.Package".AsLocale("Object package").Resolve(),
        _ => assetClass.ToString(),
    };

    private static void SpawnTextDialog(List<string> files, World world, float3 position, floatQ rotation, bool silent)
    {
        var slot = CreateDialogSlot(world, "Text Import", position, rotation);
        var dialog = slot.AttachComponent<TextImportPanel>();
        dialog.TargetWorld = world;
        dialog.Paths.AddRange(files);
        dialog.SetLocalUserAsImporting();
        dialog.GoStraightIn = silent;
    }

    private static Slot CreateDialogSlot(World world, string name, float3 position, floatQ rotation, bool local = false)
    {
        // panel and progress are shared, file paths stay on the importer and its canvas only takes that users pointers
        // a spawn refusal notice can still show locally
        var slot = local ? world.RootSlot.AddLocalSlot(name) : world.AddSpawnSlot(world.RootSlot, name);
        slot.Persistent.Value = false;
        slot.GlobalPosition = position;
        slot.GlobalRotation = rotation;
        slot.GlobalScale = float3.One;
        return slot;
    }

    // ignores `silent`, converting a package always drops something so never convert without the dialog -xlinka
    private static void SpawnPackageDialog(List<string> files, World world, float3 position, floatQ rotation, bool silent)
    {
        int index = 0;
        int rowSize = (int)System.Math.Max(1, System.Math.Ceiling(System.Math.Sqrt(files.Count)));
        foreach (var file in files)
        {
            var offset = GridOffset(ref index, rowSize);
            if (string.Equals(System.IO.Path.GetExtension(file), ".unitypackage", StringComparison.OrdinalIgnoreCase))
            {
                // nothing to do silently, which model to bring in and as what is the users call
                var unitySlot = CreateDialogSlot(world, "Unity Package Import", position + rotation * offset, rotation);
                var unity = unitySlot.AttachComponent<UnityPackageImportPanel>();
                unity.TargetWorld = world;
                unity.Paths.Add(file);
                unity.SetLocalUserAsImporting();
                continue;
            }
            var slot = CreateDialogSlot(world, "Package Import", position + rotation * offset, rotation);
            var dialog = slot.AttachComponent<PackageImportPanel>();
            dialog.TargetWorld = world;
            dialog.Paths.Add(file);
            dialog.SetLocalUserAsImporting();
            if (silent) dialog.RunImport();
        }
    }

    private static void SpawnFolderDialog(string folder, World world, float3 position, floatQ rotation)
    {
        var slot = CreateDialogSlot(world, "Folder Import", position, rotation);
        var dialog = slot.AttachComponent<FolderImportPanel>();
        dialog.TargetWorld = world;
        dialog.Path = folder;
        dialog.SetLocalUserAsImporting();
    }

    private static void SpawnImageDialog(List<string> files, World world, float3 position, floatQ rotation, bool silent)
    {
        var slot = CreateDialogSlot(world, "Image Import", position, rotation);
        var dialog = slot.AttachComponent<ImageImportPanel>();
        dialog.TargetWorld = world;
        dialog.Paths.AddRange(files);
        dialog.SetLocalUserAsImporting();
        if (silent) dialog.RunImport();
    }

    private static void SpawnModelDialog(List<string> files, World world, float3 position, floatQ rotation, bool silent)
    {
        var slot = CreateDialogSlot(world, "Model Import", position, rotation);
        var dialog = slot.AttachComponent<ModelImportPanel>();
        dialog.TargetWorld = world;
        dialog.Paths.AddRange(files);
        dialog.SetLocalUserAsImporting();
        if (silent)
        {
            dialog.AutoScale.Value = true;
            dialog.RunImport();
        }
    }

    // a sound is shown before it comes in, player or clip orb, how it plays, a local listen first
    // formats the decoders cant read get named there not dropped here -xlinka
    private static void SpawnAudioDialog(List<string> files, World world, float3 position, floatQ rotation, bool silent)
    {
        var slot = CreateDialogSlot(world, "Audio Import", position, rotation);
        var dialog = slot.AttachComponent<AudioImportPanel>();
        dialog.TargetWorld = world;
        dialog.Paths.AddRange(files);
        dialog.SetLocalUserAsImporting();
        if (silent) dialog.RunImport();
    }

    private static void SpawnVideoDialog(List<string> files, World world, float3 position, floatQ rotation, bool silent)
    {
        var slot = CreateDialogSlot(world, "Video Import", position, rotation);
        var dialog = slot.AttachComponent<VideoImportPanel>();
        dialog.TargetWorld = world;
        dialog.Paths.AddRange(files);
        dialog.SetLocalUserAsImporting();
        if (silent) dialog.RunImport();
    }
}
