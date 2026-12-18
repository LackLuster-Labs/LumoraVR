// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Core;

// driver caching replaces the disabled pipeline cache whose whole-file reloads stall under the render lock - xlinka
// a cache that outgrew the renderer's size limit was set aside under a longer name and never read again, 2 GB of
// it sat there for good, so any name the renderer's cache started as goes - xlinka
public static class StalePipelineCache
{
    public static void Remove(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            foreach (var path in Directory.GetFiles(folder, "pipelines.*.cache*"))
            {
                // the editor's cache stays, it belongs to the editor and is read there
                string name = Path.GetFileName(path);
                if (name.Contains(".editor.cache", StringComparison.OrdinalIgnoreCase))
                    continue;
                long size = new FileInfo(path).Length;
                File.Delete(path);
                Logging.Logger.Log($"Removed the old pipeline cache {name}, {size >> 20} MB");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logging.Logger.Log($"Could not remove the old pipeline cache: {ex.Message}");
        }
    }
}
