// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Source.Godot.UI;
using LumoraMeshes = Lumora.Core.Components.Meshes;

namespace Lumora.Godot.Input;

public partial class ClipboardImporter : Node
{
    // Windows clipboard P/Invoke for file drops
    private const uint CF_HDROP = 15;

    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder lpszFile, uint cch);

    private LocalDB _localDB = null!;
    private Camera3D _camera = null!;
    private Lumora.Core.Engine _engine = null!;

    public event Action<string, Slot> OnAssetImported = null!;

    public override void _Ready()
    {
        Lumora.Core.Logging.Logger.Debug("ClipboardImporter: Ready");

        GetTree().Root.FilesDropped += OnFilesDropped;
    }

    public override void _ExitTree()
    {
        GetTree().Root.FilesDropped -= OnFilesDropped;
        base._ExitTree();
    }

    // goes through ImportDispatcher so the matching import dialog (Image/Model/Video/Folder) shows at the users
    // view, no silent auto-import
    // one dialog per kind, a dozen dropped files is a dozen cards not a dozen windows stacked on one spot -xlinka
    private async void OnFilesDropped(string[] files)
    {
        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: {files.Length} file(s) dropped");

        var world = _engine?.WorldManager?.FocusedWorld;
        if (world == null)
        {
            GD.PrintErr("ClipboardImporter: No focused world for drop");
            return;
        }

        var (pos, rot) = GetSpawnPose();
        var folders = new List<string>();
        var byClass = new Dictionary<AssetKind, List<string>>();
        var links = new List<Uri>();
        foreach (var filePath in files)
        {
            var normalized = NormalizeFilePath(filePath);
            // a desktop can drop a browsers link as its address, not a file
            if (LinkImporter.ReadLinks(normalized) is { Count: 1 } dropped)
            {
                links.Add(dropped[0]);
                continue;
            }
            var kind = await ClassOf(normalized);
            if (kind == AssetKind.Folder)
            {
                folders.Add(normalized);
                continue;
            }
            if (!byClass.TryGetValue(kind, out var list))
                byClass[kind] = list = new List<string>();
            list.Add(normalized);
        }

        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed)
                return;
            int index = 0;
            int rowSize = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Sqrt(folders.Count + byClass.Count + links.Count)));
            foreach (var folder in folders)
                ImportDispatcher.Import(AssetKind.Folder, new[] { folder }, world, pos + rot * (ImportDispatcher.GridOffset(ref index, rowSize) * 0.55f), rot);
            foreach (var (kind, list) in byClass)
                ImportDispatcher.Import(kind, list, world, pos + rot * (ImportDispatcher.GridOffset(ref index, rowSize) * 0.55f), rot);
            foreach (var link in links)
                LinkImporter.Import(link, world, pos + rot * (ImportDispatcher.GridOffset(ref index, rowSize) * 0.55f), rot);
        });
    }

    // IdentifyClass reads the disk, maybe a share whose server has fucked off. off the main thread, by name on a timeout
    private static async Task<AssetKind> ClassOf(string path)
    {
        var asked = await BlockingCall.Run(PathInput.RootOf(path), FileSources.AnswerTimeout, () => AssetHelper.IdentifyClass(path));
        return asked.Answered && asked.Error == null ? asked.Value : AssetHelper.ClassifyName(path);
    }

    private (float3 position, floatQ rotation) GetSpawnPose()
    {
        if (_camera != null)
        {
            var camPos = _camera.GlobalPosition;
            var camFwd = -_camera.GlobalTransform.Basis.Z; // flatten -Z camera forward and use yaw only so looking up never tilts or raises the imported model - xlinka
            // LookRotation gives the wrong facing here, use AxisAngle - xlinka
            var flat = new float3(camFwd.X, 0f, camFwd.Z);
            flat = flat.LengthSquared < 1e-6f ? new float3(0f, 0f, 1f) : flat.Normalized;
            var spawn = new float3(camPos.X + flat.x * 1.5f, camPos.Y - 0.5f, camPos.Z + flat.z * 1.5f);
            var rot = floatQ.AxisAngle(float3.Up, System.MathF.Atan2(-flat.x, -flat.z));
            return (spawn, rot);
        }
        return (float3.Zero, floatQ.Identity);
    }

    public void Initialize(LocalDB localDB, Camera3D camera)
    {
        _localDB = localDB;
        _camera = camera;
    }

    public void SetEngine(Lumora.Core.Engine engine)
    {
        _engine = engine;
        RegisterImportHandlers();
    }

    private void RegisterImportHandlers()
    {
        ImportHandlers.Image = new ImageHandler(this);
        ImportHandlers.Model = new ModelHandler(this);
        ImportHandlers.Video = new VideoHandler(this);
        // bridges the real OS clipboard into the cores world-side Ctrl+V trigger,
        // Lumora.Core.Components.ClipboardImporter
        // that component owns the keystroke, this node never triggers paste in _Input -xlinka
        ImportHandlers.Clipboard = new ClipboardBridge(this);
        Lumora.Core.Logging.Logger.Debug("ClipboardImporter: Registered Image/Model/Video import + clipboard bridge");
    }

    private sealed class ClipboardBridge : IClipboardPasteHandler
    {
        private readonly ClipboardImporter _owner;
        public ClipboardBridge(ClipboardImporter owner) { _owner = owner; }
        public void Paste() => _owner.HandlePaste();
    }

    private sealed class ImageHandler : IImageImportHandler
    {
        private readonly ClipboardImporter _owner;
        public ImageHandler(ClipboardImporter owner) { _owner = owner; }
        public Task ImportAsync(Slot slot, string path) => _owner.PopulateImageSlotAsync(slot, path);
    }

    private sealed class ModelHandler : IModelImportHandler
    {
        private readonly ClipboardImporter _owner;
        public ModelHandler(ClipboardImporter owner) { _owner = owner; }
        public Task ImportAsync(Slot slot, string path, ModelImportRequest request)
        {
            if (request.Settings != null)
                return _owner.PopulateModelSlotAsync(slot, path, request.Settings.IsAvatarImport, request.Settings, exactSettings: true);
            // the dialog's answers drive the import, .vrm included. ToSettings keeps the avatar preset under them so
            // a plain avatar import still gets the avatar preset -xlinka
            var settings = request.ToSettings(path);
            return _owner.PopulateModelSlotAsync(slot, path, settings.IsAvatarImport, settings, exactSettings: true);
        }
    }

    private sealed class VideoHandler : IVideoImportHandler
    {
        private readonly ClipboardImporter _owner;
        public VideoHandler(ClipboardImporter owner) { _owner = owner; }
        public Task ImportAsync(Slot slot, string source, VideoImportOptions options)
            => _owner.PopulateVideoSlotAsync(slot, source, options);
    }

    // Ctrl+V belongs to the core ClipboardImporter component, it checks the focused world and calls HandlePaste
    // through the registered clipboard bridge
    // no self-triggered paste here or it double imports. drag & drop (OnFilesDropped) is still handled directly -xlinka

    // files copied with Ctrl+C in Explorer land here
    private List<string> GetClipboardFiles()
    {
        var files = new List<string>();

        if (OS.GetName() != "Windows")
            return files;

        try
        {
            if (!IsClipboardFormatAvailable(CF_HDROP))
                return files;

            if (!OpenClipboard(IntPtr.Zero))
                return files;

            try
            {
                IntPtr hDrop = GetClipboardData(CF_HDROP);
                if (hDrop == IntPtr.Zero)
                    return files;

                uint fileCount = DragQueryFile(hDrop, 0xFFFFFFFF, null!, 0);

                for (uint i = 0; i < fileCount; i++)
                {
                    uint size = DragQueryFile(hDrop, i, null!, 0) + 1;
                    var sb = new StringBuilder((int)size);
                    DragQueryFile(hDrop, i, sb, size);
                    files.Add(sb.ToString());
                }
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"ClipboardImporter: Error getting clipboard files: {ex.Message}");
        }

        return files;
    }

    public async void HandlePaste()
    {
        try { await HandlePasteAsync(); }
        catch (Exception ex) { GD.PrintErr($"ClipboardImporter: Paste failed: {ex.Message}"); }
    }

    private async Task HandlePasteAsync()
    {
        Lumora.Core.Logging.Logger.Debug("ClipboardImporter: Handling paste...");

        var clipboardFiles = GetClipboardFiles();
        var clipboardText = DisplayServer.ClipboardGet();
        if (clipboardFiles.Count == 0)
        {
            // every line is checked on disk, and a pasted \\server\share can take a minute
            bool windows = OperatingSystem.IsWindows();
            var parsed = await BlockingCall.Run("clipboard paths", FileSources.AnswerTimeout, () => Lumora.Core.Input.ClipboardFileList.Parse(clipboardText, windows));
            clipboardFiles = parsed.Value ?? clipboardFiles;
        }
        if (clipboardFiles.Count > 0)
        {
            Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Found {clipboardFiles.Count} file(s) in clipboard");
            foreach (var filePath in clipboardFiles)
            {
                Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Processing clipboard file: {filePath}");
                await HandleFilePath(filePath);
            }
            return;
        }

        if (DisplayServer.ClipboardHasImage())
        {
            Lumora.Core.Logging.Logger.Debug("ClipboardImporter: Found image in clipboard");
            await HandleClipboardImage();
            return;
        }

        if (string.IsNullOrEmpty(clipboardText))
        {
            Lumora.Core.Logging.Logger.Debug("ClipboardImporter: Clipboard is empty");
            return;
        }

        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Clipboard text, {clipboardText.Length} chars");

        var contentType = DetectContentType(clipboardText);

        switch (contentType)
        {
            case ClipboardContentType.Url:
                HandleUrls(clipboardText);
                break;

            case ClipboardContentType.Text:
                await HandleText(clipboardText);
                break;

            default:
                Lumora.Core.Logging.Logger.Debug("ClipboardImporter: Unknown content type");
                break;
        }
    }

    private enum ClipboardContentType
    {
        Unknown,
        Url,
        Text
    }

    // a link only when every line is one address and nothing else, a url with words after it is a note
    // live media protocols count too, they have no file behind them and mustnt land as a floating string -xlinka
    private ClipboardContentType DetectContentType(string content)
    {
        return LinkImporter.ReadLinks(content) != null ? ClipboardContentType.Url : ClipboardContentType.Text;
    }

    private static string NormalizeFilePath(string content)
    {
        return content?.Trim().Trim('"') ?? string.Empty;
    }

    // the source list was already checked on disk, here it's only what kind each one is
    private async Task HandleFilePath(string filePath)
    {
        filePath = NormalizeFilePath(filePath);
        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Handling file path: {filePath}");

        var world = _engine?.WorldManager?.FocusedWorld;
        if (world == null)
        {
            GD.PrintErr("ClipboardImporter: No focused world for paste");
            return;
        }

        var (pos, rot) = GetSpawnPose();
        var kind = await ClassOf(filePath);
        world.RunSynchronously(() =>
        {
            if (!world.IsDestroyed)
                ImportDispatcher.Import(kind, new[] { filePath }, world, pos, rot);
        });
    }

    // single chokepoint for any clipboard/url/text path that ends up as a file
    // goes through ImportDispatcher so the matching import dialog shows, no silent in-place attach -xlinka
    private Task AutoImport(string filePath)
    {
        var world = _engine?.WorldManager?.FocusedWorld;
        if (world == null)
        {
            GD.PrintErr("ClipboardImporter: No focused world for auto import");
            return Task.CompletedTask;
        }

        var (pos, rot) = GetSpawnPose();
        world.RunSynchronously(() =>
        {
            if (!world.IsDestroyed)
                ImportDispatcher.Import(filePath, world, pos, rot);
        });
        return Task.CompletedTask;
    }

    private Task HandleClipboardImage()
    {
        var image = DisplayServer.ClipboardGetImage();
        if (image == null || image.IsEmpty())
        {
            GD.PrintErr("ClipboardImporter: Failed to get image from clipboard");
            return Task.CompletedTask;
        }

        return ImportClipboardImage(image);
    }

    // PNG encoding large clipboard images can stall the world thread. Encode on a worker, then hand the file to the importer in its world update. - xlinka
    public async Task ImportClipboardImage(Image image)
    {
        var world = _engine?.WorldManager?.FocusedWorld;
        if (world == null)
        {
            GD.PrintErr("ClipboardImporter: No focused world for clipboard image");
            return;
        }

        var tempDir = OS.GetUserDataDir() + "/tmp";
        // to the millisecond, two pastes inside one second are two encodes at once and one name for both has them
        // writing the same file
        var tempPath = tempDir + "/clipboard_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
        var (pos, rot) = GetSpawnPose();

        Error error;
        try
        {
            error = await Task.Run(() =>
            {
                Directory.CreateDirectory(tempDir);
                return image.SavePng(tempPath);
            });
        }
        catch (Exception ex)
        {
            GD.PrintErr($"ClipboardImporter: Failed to save clipboard image: {ex.Message}");
            return;
        }
        finally
        {
            image.Dispose();
        }
        if (error != Error.Ok)
        {
            GD.PrintErr($"ClipboardImporter: Failed to save clipboard image: {error}");
            return;
        }

        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Saved clipboard image to {tempPath}");
        if (world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!world.IsDestroyed)
                ImportDispatcher.Import(tempPath, world, pos, rot);
        });
    }

    // attaches quad + texture + grabbable to an existing slot. the dialog flow creates the slot ahead of time at the
    // user-chosen spawn pose, this only fills it -xlinka
    public async Task PopulateImageSlotAsync(Slot imageSlot, string filePath)
    {
        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Populating image slot: {filePath}");

        var world = imageSlot?.World;
        if (imageSlot == null || imageSlot.IsDestroyed || world == null)
        {
            GD.PrintErr($"ClipboardImporter: image import target for {filePath} is gone");
            return;
        }
        // before the first await so every continuation here carries the slot's world - xlinka
        WorldContext.Enter(world, imageSlot);

        // read before anything is attached, an animated picture gets a frame player beside its material
        bool animated = await Task.Run(() => FrameSheet.IsAnimatedFile(filePath));

        string localUri = null!;
        if (_localDB != null)
        {
            localUri = await _localDB.ImportLocalAssetAsync(filePath, LocalDB.ImportLocation.Copy);
        }

        // the reads above finish on a worker or on main between frames where the sync thread can hold the world, so
        // the slot is filled inside its world's update - xlinka
        await WorldContext.ToWorld();

        // DualSided makes coplanar quads with mirrored UVs and z-fighting - xlinka
        // disable material culling instead - xlinka
        var quadMesh = imageSlot.AttachComponent<LumoraMeshes.QuadMesh>();
        quadMesh.Size.Value = new float2(1.0f, 1.0f);
        quadMesh.DoubleSided.Value = false;

        var meshRenderer = imageSlot.AttachComponent<MeshRenderer>();
        meshRenderer.Mesh.Target = quadMesh;

        var imageProvider = imageSlot.AttachComponent<ImageProvider>();
        var imageUri = new Uri(localUri ?? filePath);
        imageProvider.URL.Value = imageUri;

        var collider = imageSlot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(1f, 1f, 0.02f);

        imageSlot.AttachComponent<Grabbable>();

        var sizeDriver = imageSlot.AttachComponent<TextureSizeDriver>();
        sizeDriver.Source.Target = imageProvider;
        sizeDriver.Target.Target = quadMesh;
        sizeDriver.ColliderTarget.Target = collider;

        var material = imageSlot.AttachComponent<UnlitMaterial>();
        material.BaseTexture.Target = imageProvider;
        material.BlendMode.Value = BlendMode.Transparent;
        material.Culling.Value = Culling.None;
        meshRenderer.Material.Target = material;

        // a GIF or animated WebP plays on the quad on the session clock, same for everyone in the world. stills skip
        // all this -xlinka
        if (animated)
        {
            var player = imageSlot.AttachComponent<Lumora.Core.Components.Utility.TextureFramePlayer>();
            player.Texture.Target = imageProvider;
            player.Scale.DriveTarget(material.Tiling);
            player.Offset.DriveTarget(material.TilingOffset);
        }

        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Image populated with visual components from {localUri ?? filePath}");
        OnAssetImported?.Invoke(filePath, imageSlot);

        QueueTextureVariants(localUri, imageProvider.TreatAsNormalMap.Value);
        DropOwnTemp(filePath, localUri);
    }

    // a pasted picture, downloaded file or pasted shader text sat in our own temp file only so it could be imported.
    // once the store has it sealed the plain copy goes
    // a file the user dropped is never touched
    private void DropOwnTemp(string filePath, string? localUri)
    {
        if (string.IsNullOrEmpty(localUri) || string.IsNullOrEmpty(filePath))
            return;
        try
        {
            string full = Path.GetFullPath(filePath);
            string ownTmp = Path.GetFullPath(OS.GetUserDataDir() + "/tmp") + Path.DirectorySeparatorChar;
            string? dbTmp = _localDB == null ? null : Path.GetDirectoryName(Path.GetFullPath(_localDB.GetTempFilePath())) + Path.DirectorySeparatorChar;
            if (full.StartsWith(ownTmp, StringComparison.OrdinalIgnoreCase)
                || (dbTmp != null && full.StartsWith(dbTmp, StringComparison.OrdinalIgnoreCase)))
                File.Delete(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
    }

    // a video is never downloaded first, the player streams a URL as it plays
    // a local file gets copied into the local store like an image so the ADDRESS travels and other peers can fetch
    // it. a path handed straight to the provider only ever plays on this machine -xlinka
    public async Task PopulateVideoSlotAsync(Slot videoSlot, string source, VideoImportOptions options)
    {
        var world = videoSlot?.World;
        if (videoSlot == null || videoSlot.IsDestroyed || world == null)
        {
            GD.PrintErr($"ClipboardImporter: video import target for {source} is gone");
            return;
        }
        // before the first await so every continuation here carries the slot's world - xlinka
        WorldContext.Enter(world, videoSlot);

        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Populating video slot: {source} ({options.Projection}/{options.Layout})");

        Uri.TryCreate(source, UriKind.Absolute, out var parsed);
        bool isLocalFile = parsed == null || parsed.IsFile;

        string localUri = null!;
        if (isLocalFile && _localDB != null)
        {
            var path = parsed != null && parsed.IsFile ? parsed.LocalPath : source;
            if (File.Exists(path))
            {
                localUri = await _localDB.ImportLocalAssetAsync(path, LocalDB.ImportLocation.Copy);
            }
        }

        // the copy finishes off the world and a start handed to main runs between frames, the player goes on inside
        // the world's update either way - xlinka
        await WorldContext.ToWorld();
        if (videoSlot.IsDestroyed)
            return;

        // a favourite player may already be in the slot, it gets the video and no new player is made -xlinka
        var player = videoSlot.GetComponentInChildren<Lumora.Core.Components.Media.VideoPlayer>()
            ?? videoSlot.AttachComponent<Lumora.Core.Components.Media.VideoPlayer>();
        player.Projection.Value = options.Projection;
        player.StereoLayout.Value = options.Layout;

        if (!string.IsNullOrEmpty(localUri))
        {
            player.SetSource(new Uri(localUri), stream: false);
        }
        else if (parsed != null && !isLocalFile)
        {
            player.SetSource(parsed, options.Stream);
        }
        else
        {
            player.SetSource(source);
        }

        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Video populated from {localUri ?? source}");
        OnAssetImported?.Invoke(source, videoSlot);
    }

    // variants only help later loads, awaiting their filtering would delay the first visible image - xlinka
    private static void QueueTextureVariants(string? localUri, bool isNormalMap)
    {
        var db = Lumora.Core.Engine.Current?.LocalDB;
        if (db == null || string.IsNullOrEmpty(localUri))
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await TextureVariantStore.GenerateAsync(db, localUri!, isNormalMap).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // variants are an optimization, a failure here must never make the import look broken
                GD.PrintErr($"ClipboardImporter: texture variant generation failed for {localUri}: {ex.Message}");
            }
        });
    }

    // keep the import task open until mesh providers finish decoding - xlinka
    // cancel with the target slot so deleted models and closed worlds cannot receive later chunks - xlinka
    public async Task PopulateModelSlotAsync(Slot slot, string filePath, bool isAvatar, ModelImportSettings? settings = null, bool exactSettings = false)
    {
        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Populating model slot as {(isAvatar ? "avatar" : "3D model")}: {filePath}");

        var importWorld = slot?.World;
        if (slot == null || slot.IsDestroyed || importWorld == null)
        {
            GD.PrintErr($"ClipboardImporter: import target for {filePath} is gone before the import started");
            return;
        }

        // opened here not by the caller so every entry point, dialog, raw-file route, drop, gets the same owner
        // must happen before the first await, the async builder rewinds the execution context around the prologue so
        // the scope only reaches this methods continuations
        WorldContext.Enter(importWorld, slot);

        // IN-WORLD progress indicator, 3D in front of the user, not a flat screen overlay. non-modal so the game
        // stays interactive while it loads, the user gets a floating title + percent + progress bar
        // driven straight off the importers progress -xlinka
        var title = isAvatar
            ? "Import.Title.Avatar".AsLocale("Importing avatar")
            : "Import.Title.Model".AsLocale("Importing model");
        var token = ModelImportIndicator.Show(importWorld, slot, title, System.IO.Path.GetFileName(filePath));
        // the importer calls Complete when its last chunk lands, the meshes aren't finished yet
        // hold it back to the mesh band so the bar can't read 100% while mesh files are still decoding
        var progress = new Progress<ImportProgress>(u => ModelImportIndicator.Report(
            u.Stage == ImportStage.Complete ? new ImportProgress(ImportStage.Meshes, MeshWaitStart) : u, token));
        bool finished = false;
        try
        {
            ModelImportResult result;
            if (isAvatar && !exactSettings)
            {
                // avatar import uses fixed avatar settings (IK/rig), the dialogs material/texture options arent
                // exposed for avatars yet so keep the avatar preset -xlinka
                result = await ModelImporter.ImportAvatarAsync(filePath, slot, _localDB, progress);
            }
            else
            {
                result = await ModelImporter.ImportModelAsync(filePath, slot, settings, _localDB, progress);
            }
            if (!result.Success)
            {
                // the readout says why and stays up long enough to read. without it the plate vanishes and a failed
                // import looks the same as a finished one -xlinka
                finished = true;
                ModelImportIndicator.Fail(result.ErrorMessage, token);
                GD.PrintErr($"ClipboardImporter: Model import failed: {result.ErrorMessage}");
                return;
            }

            // assets alone have nothing drawing them so nothing loads them, no tail to wait out
            var (loaded, failedMeshes) = settings?.AssetsOnly == true ? (0, 0) : await AwaitMeshesAsync(result.RootSlot, token);
            finished = true;
            if (failedMeshes > 0)
            {
                var reason = "Import.MeshesMissing".AsLocale("{0} of {1} meshes did not load", failedMeshes, loaded + failedMeshes);
                ModelImportIndicator.Fail(reason.Resolve(), token);
                GD.PrintErr($"ClipboardImporter: {failedMeshes} of {loaded + failedMeshes} meshes failed to load for {filePath}");
                return;
            }

            ModelImportIndicator.Hide(token, default, isAvatar
                ? "Import.Done.Avatar".AsLocale("Avatar imported")
                : "Import.Done.Model".AsLocale("Model imported"));
            OnAssetImported?.Invoke(filePath, result.RootSlot);
        }
        catch (OperationCanceledException)
        {
            // target slot destroyed or its world gone, nothing to finish or report
            finished = true;
            ModelImportIndicator.Dismiss(token);
            Lumora.Core.Logging.Logger.Log($"ClipboardImporter: import of {filePath} cancelled - its target is gone");
        }
        finally
        {
            if (!finished)
                ModelImportIndicator.Fail(null!, token);
        }
    }

    // readout position once the importer is done attaching and the mesh files are still loading
    private const float MeshWaitStart = 0.95f;

    // no mesh resolved either way for this long, stop waiting, call the rest failed
    // the files are local and already baked, a minute and a half of no movement is a stuck load not a slow one and a
    // readout hung there forever tells the user fuck all -xlinka
    private const long MeshStallMs = 90_000;

    // providers load only after renderer references bind, so unreferenced providers need a grace period - xlinka
    private const long MeshBindGraceMs = 3_000;

    // returns (loaded, failed). polls one frame at a time, no subscription, the counts are a handful of field reads
    // on a handful of providers and the world hop is also the cancellation point that catches the target going away -xlinka
    private static async Task<(int loaded, int failed)> AwaitMeshesAsync(Slot rootSlot, object token)
    {
        // resumes on the world thread where reading the data model is legal, throws once the owner is gone
        await WorldContext.NextUpdate();

        if (rootSlot == null || rootSlot.IsDestroyed)
            return (0, 0);

        var providers = new List<MeshProvider>();
        rootSlot.GetComponentsInChildren(providers);
        if (providers.Count == 0)
            return (0, 0);

        int settled = -1;
        long started = System.Environment.TickCount64;
        long stallSince = started;
        bool warnedUnbound = false;

        while (true)
        {
            bool graceOver = System.Environment.TickCount64 - started > MeshBindGraceMs;
            int waiting = 0;
            int loaded = 0;
            int failed = 0;
            int unbound = 0;

            foreach (var provider in providers)
            {
                if (provider == null || provider.IsDestroyed)
                    continue;

                if (provider.AssetReferenceCount == 0 && !provider.IsAssetAvailable)
                {
                    // past the grace period nothing will ever ask for this one, waiting would hang the readout on a
                    // mesh no renderer wants
                    if (graceOver)
                    {
                        unbound++;
                        continue;
                    }
                    waiting++;
                    continue;
                }

                waiting++;
                if (provider.IsAssetAvailable)
                    loaded++;
                else if (!AssetReadiness.IsPending(provider))
                    failed++; // load ran and gave up, it won't arrive
            }

            if (unbound > 0 && !warnedUnbound)
            {
                warnedUnbound = true;
                GD.PrintErr($"ClipboardImporter: {unbound} mesh provider(s) have no renderer holding them; not waiting on those");
            }

            if (waiting == 0)
                return (loaded, failed);

            int done = loaded + failed;
            if (done != settled)
            {
                settled = done;
                stallSince = System.Environment.TickCount64;
            }

            ModelImportIndicator.Report(new ImportProgress(
                ImportStage.Meshes,
                MeshWaitStart + (1f - MeshWaitStart) * done / waiting,
                done, waiting), token);

            if (done >= waiting)
                return (loaded, failed);

            if (System.Environment.TickCount64 - stallSince > MeshStallMs)
            {
                GD.PrintErr($"ClipboardImporter: {waiting - done} mesh(es) stopped making progress; giving up on them");
                return (loaded, waiting - loaded);
            }

            await WorldContext.NextUpdate();
        }
    }

    // fetched and sorted in the core, see LinkImporter. one per line, laid out like dropped files
    private void HandleUrls(string text)
    {
        var links = LinkImporter.ReadLinks(text);
        var world = _engine?.WorldManager?.FocusedWorld;
        if (links == null || world == null)
        {
            if (world == null)
                GD.PrintErr("ClipboardImporter: No focused world for pasted links");
            return;
        }
        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: {links.Count} link(s) pasted");
        var (pos, rot) = GetSpawnPose();
        int index = 0;
        int rowSize = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Sqrt(links.Count)));
        foreach (var link in links)
            LinkImporter.Import(link, world, pos + rot * (ImportDispatcher.GridOffset(ref index, rowSize) * 0.55f), rot);
    }

    private async Task HandleText(string text)
    {
        Lumora.Core.Logging.Logger.Debug($"ClipboardImporter: Handling text content (length: {text.Length})");

        if (IsGdShaderText(text))
        {
            await ImportShaderText(text);
            return;
        }

        var world = _engine?.WorldManager?.FocusedWorld;
        if (world == null)
            return;
        var (pos, rot) = GetSpawnPose();
        world.RunSynchronously(() =>
        {
            if (!world.IsDestroyed)
                ImportDispatcher.ImportText(text, world, pos, rot);
        });
    }

    // the statement has to be a line of its own, a note that mentions shader_type is still a note
    private static bool IsGdShaderText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("shader_type ", StringComparison.Ordinal) && line.EndsWith(';'))
                return true;
        }
        return false;
    }

    // goes through the importer every other paste takes, the focused world now, its spawn rule and its notice. build
    // the workbench here and it targets whichever world was focused at boot -xlinka
    private async Task ImportShaderText(string shaderText)
    {
        var tempPath = _localDB?.GetTempFilePath(".gdshader");
        if (string.IsNullOrEmpty(tempPath))
        {
            var tempDir = OS.GetUserDataDir() + "/tmp";
            Directory.CreateDirectory(tempDir);
            tempPath = Path.Combine(tempDir, $"clipboard_shader_{DateTime.Now:yyyyMMdd_HHmmss_fff}.gdshader");
        }

        await File.WriteAllTextAsync(tempPath, shaderText);
        await AutoImport(tempPath);
    }
}
