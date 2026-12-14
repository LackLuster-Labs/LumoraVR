// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Persistence;

public static class WorldStorage
{
    public static byte[] Serialize(World world) => DataTreeConverter.SaveToBytes(world.SaveWorld());

    public static void Deserialize(World world, byte[] bytes)
    {
        world.LoadWorld((DataTreeDictionary)DataTreeConverter.LoadFromBytes(bytes));
        ObjectAssetHolders.SweepRoot(world);
    }

    // encrypt = AES-GCM at rest for saved worlds and inventory. the local home stays plain so it loads at startup
    // before anything else
    public static bool SaveToFile(World world, string path, bool encrypt = false)
    {
        // a world still being parsed off-thread is EMPTY, saving it would write fuck all over the file its loading from -xlinka
        if (world == null || world.IsSessionStartPending)
        {
            LumoraLogger.Warn($"WorldStorage: refusing to save '{world?.Name}' to '{path}' - it hasn't finished loading.");
            return false;
        }

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tree = world.SaveWorld();
            var bytes = DataTreeConverter.SaveToBytes(tree);
            if (encrypt)
                bytes = LocalEncryption.Encrypt(bytes);

            // on disk beside it before it swaps in, the last save stays as .bak, a crash or a pulled plug keeps one whole
            DurableFile.Write(path, bytes);
            CloudAssetPacker.KeepLocalFiles(tree, Engine.Current?.LocalDB);
            WriteThumbnailSidecar(path, encrypt);
            return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldStorage: failed to save '{world?.Name}' to '{path}': {ex.Message}");
            return false;
        }
    }

    public static string ThumbnailSidecarPath(string savePath) => savePath + ".jpg";

    // encrypted save gets its thumbnail sealed too, the local home's stays plain like the home
    private static void WriteThumbnailSidecar(string path, bool encrypt)
    {
        try
        {
            var input = Engine.Current?.InputInterface;
            if (input == null || !input.TryCaptureWorldView(ThumbnailWidth, ThumbnailHeight, out var jpeg)
                || jpeg == null || jpeg.Length == 0)
                return;
            if (encrypt)
            {
                LocalEncryption.WireSealedStorage();
                Lumora.Nexus.Storage.SealedFile.WriteAllBytes(ThumbnailSidecarPath(path), jpeg);
            }
            else
            {
                File.WriteAllBytes(ThumbnailSidecarPath(path), jpeg);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"WorldStorage: couldn't write the thumbnail beside '{path}': {ex.Message}");
        }
    }

    // same 256x144 as the session thumbnail, both feed the browser's 16:9 card art
    private const int ThumbnailWidth = 256;
    private const int ThumbnailHeight = 144;

    // false if absent or on failure
    public static bool LoadFromFile(World world, string path)
        => IntegrateTree(world, ReadTree(path), path);

    public static DataTreeDictionary? ReadTree(string path)
    {
        try
        {
            if (!DurableFile.Exists(path))
                return null;
            // Decrypt passes plain saves through, local home and legacy. a save that won't read falls back to the
            // one before it
            DataTreeDictionary? tree = null;
            string? failure = null;
            DurableFile.Read(path, bytes =>
            {
                try
                {
                    tree = DataTreeConverter.LoadFromBytes(LocalEncryption.Decrypt(bytes)) as DataTreeDictionary;
                    return tree != null;
                }
                catch (Exception ex)
                {
                    failure ??= ex.Message;
                    return false;
                }
            }, out var from);
            if (tree == null)
            {
                LumoraLogger.Error($"WorldStorage: failed to load from '{path}': {failure ?? "no readable copy"}");
                return null;
            }
            if (!string.Equals(from, path, StringComparison.Ordinal))
                LumoraLogger.Warn($"WorldStorage: '{path}' would not read, loaded the copy from the save before");
            return tree;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldStorage: failed to load from '{path}': {ex.Message}");
            return null;
        }
    }

    public static void IntegrateTreeStaged(World world, DataTreeDictionary? tree, string path, Action<bool>? whenDone = null)
    {
        if (tree == null)
        {
            whenDone?.Invoke(false);
            return;
        }
        world.BeginStagedLoad(tree, whole =>
        {
            if (!whole)
                LumoraLogger.Error($"WorldStorage: failed to load from '{path}'");
            else
                ObjectAssetHolders.SweepRoot(world);
            whenDone?.Invoke(whole);
        });
    }

    // the half that touches the world, world thread only
    public static bool IntegrateTree(World world, DataTreeDictionary? tree, string path)
    {
        if (tree == null)
            return false;

        try
        {
            world.LoadWorld(tree);
            ObjectAssetHolders.SweepRoot(world);
            return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldStorage: failed to load from '{path}': {ex.Message}");
            return false;
        }
    }
}
