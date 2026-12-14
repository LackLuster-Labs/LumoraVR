// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using Godot;
using Lumora.Core.Assets.Poiyomi;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// builder threads only. the include files never change while the game runs, read once -xlinka
internal static class ToonSourceFiles
{
    private static readonly ConcurrentDictionary<string, string?> Includes = new(StringComparer.Ordinal);

    // a toon source compiles from its trimmed text, PoiyomiSourceTrim, anything else as it came. a trimmed text the
    // compiler refuses comes back with no fucking uniforms so that one compiles as generated
    public static Shader Make(string source)
    {
        if (!PoiyomiSourceTrim.IsToonSource(source))
            return new Shader { Code = source };
        string? trimmed = PoiyomiSourceTrim.Trim(source, Read);
        if (trimmed == null)
        {
            LumoraLogger.Warn("ToonSourceFiles: a toon source could not be trimmed, it compiles as generated");
            return new Shader { Code = source };
        }
        var shader = new Shader { Code = trimmed };
        shader.GetRid();
        if (shader.GetShaderUniformList().Count > 0)
            return shader;
        LumoraLogger.Warn("ToonSourceFiles: the trimmed toon source did not compile, it compiles as generated");
        shader.Code = source;
        return shader;
    }

    private static string? Read(string path) => Includes.GetOrAdd(path, p => FileAccess.FileExists(p) ? FileAccess.GetFileAsString(p) : null);
}
