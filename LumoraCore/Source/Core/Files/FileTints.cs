// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Files;

public static class FileTints
{
    // null for a type with no colour of its own
    public static color? For(string? name)
    {
        return FileNames.Extension(name) switch
        {
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".tga" or ".tif" or ".tiff"
                => new color(0.45f, 0.85f, 0.55f, 1f),
            ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" or ".aac" or ".opus"
                => new color(0.85f, 0.55f, 0.95f, 1f),
            ".mp4" or ".mov" or ".avi" or ".webm" or ".mkv" or ".m4v" or ".wmv"
                => new color(0.95f, 0.45f, 0.55f, 1f),
            ".obj" or ".fbx" or ".glb" or ".gltf" or ".dae" or ".blend" or ".stl" or ".unitypackage" or ".lumpackage"
                => new color(0.95f, 0.62f, 0.25f, 1f),
            ".cs" or ".py" or ".js" or ".ts" or ".cpp" or ".c" or ".h" or ".hpp" or ".java" or ".go" or ".rs" or ".rb" or ".lua" or ".swift" or ".kt"
                => new color(0.45f, 0.65f, 0.95f, 1f),
            ".txt" or ".md" or ".rst" or ".log"
                => new color(0.85f, 0.85f, 0.95f, 1f),
            ".pdf" or ".doc" or ".docx" or ".rtf" or ".odt"
                => new color(0.95f, 0.75f, 0.55f, 1f),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz"
                => new color(0.70f, 0.55f, 0.35f, 1f),
            ".exe" or ".bat" or ".sh" or ".msi" or ".cmd" or ".com" or ".app" or ".dll"
                => new color(0.95f, 0.40f, 0.40f, 1f),
            ".ttf" or ".otf" or ".woff" or ".woff2" or ".ttc" or ".otc"
                => new color(0.95f, 0.85f, 0.45f, 1f),
            ".json" or ".xml" or ".yaml" or ".yml" or ".toml" or ".ini" or ".cfg" or ".conf" or ".csv" or ".tsv"
                => new color(0.55f, 0.85f, 0.85f, 1f),
            _ => null,
        };
    }
}
