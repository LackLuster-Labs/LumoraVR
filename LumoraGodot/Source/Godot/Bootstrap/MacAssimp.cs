// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
#if GODOT_PC

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Assimp.Unmanaged;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

internal static class MacAssimp
{
    private static bool _configured;

    internal static void Initialize()
    {
        if (!OperatingSystem.IsMacOS() || _configured)
            return;
        try
        {
            foreach (string? directory in CandidateDirectories())
            {
                if (string.IsNullOrEmpty(directory) || !File.Exists(Path.Combine(directory, "libassimp.dylib")))
                    continue;
                // Assimp otherwise tries runtimes/ first even if its old Homebrew-linked copy is still there - xlinka
                AssimpLibrary.Instance.Resolver.SetProbingPaths(directory);
                _configured = true;
                return;
            }
            LumoraLogger.Warn("MacAssimp: bundled libassimp.dylib was not found");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MacAssimp: could not configure the bundled importer: {ex.Message}");
        }
    }

    private static IEnumerable<string?> CandidateDirectories()
    {
        yield return Path.GetDirectoryName(typeof(MacAssimp).Assembly.Location);
        yield return AppContext.BaseDirectory;
        string? executableDirectory = Path.GetDirectoryName(global::Godot.OS.GetExecutablePath());
        if (string.IsNullOrEmpty(executableDirectory))
            yield break;
        string resources = Path.GetFullPath(Path.Combine(executableDirectory, "..", "Resources"));
        if (!Directory.Exists(resources))
            yield break;
        string architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        foreach (string directory in Directory.EnumerateDirectories(resources, $"data_*_macos_{architecture}"))
            yield return directory;
    }
}
#endif
