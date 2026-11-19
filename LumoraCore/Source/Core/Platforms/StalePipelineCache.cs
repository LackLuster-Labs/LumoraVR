// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Core;

// driver caching replaces the disabled pipeline cache whose whole-file reloads stall under the render lock - xlinka
public static class StalePipelineCache
{
    public static void Remove(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            foreach (var path in Directory.GetFiles(folder, "pipelines.*.cache"))
            {
                // skip the editor's cache, and any name with more after .cache isn't one the renderer wrote
                if (path.EndsWith(".editor.cache", StringComparison.OrdinalIgnoreCase))
                    continue;
                long size = new FileInfo(path).Length;
                File.Delete(path);
                Logging.Logger.Log($"Removed the old pipeline cache {Path.GetFileName(path)}, {size >> 20} MB");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logging.Logger.Log($"Could not remove the old pipeline cache: {ex.Message}");
        }
    }
}
