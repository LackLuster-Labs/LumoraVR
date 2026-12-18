// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Godot.Hooks;

// the installed fonts the fallback settings offer, one family a row with the file it loads from. nothing from godot in
// here, the os lookups happen first and only names and paths come in - xlinka
internal static class InstalledFonts
{
    // a han, a kana and a hangul letter, a family that draws any of them is offered for the cjk fallback - xlinka
    private static readonly int[] CjkProbes = { 0x4E00, 0x3042, 0xAC00 };

    public sealed record Listing(IReadOnlyList<string> All, IReadOnlyList<string> Cjk, IReadOnlyDictionary<string, string> Files);

    public static Listing Sort(IEnumerable<(string Family, string Path)> found)
    {
        var names = StringComparer.OrdinalIgnoreCase;
        var files = new Dictionary<string, string>(names);
        var faces = new Dictionary<string, List<FontFace>>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var all = new List<string>();
        var cjk = new List<string>();
        foreach (var (family, path) in found)
        {
            if (string.IsNullOrWhiteSpace(family) || string.IsNullOrEmpty(path) || files.ContainsKey(family) || !File.Exists(path))
                continue;
            if (!faces.TryGetValue(path, out var inFile))
                faces[path] = inFile = SfntTables.Faces(path);
            // only faces with outlines are listed, a colour bitmap font cant become a distance field - xlinka
            if (inFile.Count == 0)
                continue;
            files[family] = path;
            all.Add(family);
            int index = inFile.Find(face => names.Equals(face.Family, family))?.Index ?? inFile[0].Index;
            foreach (int probe in CjkProbes)
            {
                if (SfntTables.Covers(path, index, probe))
                {
                    cjk.Add(family);
                    break;
                }
            }
        }
        all.Sort(names);
        cjk.Sort(names);
        return new Listing(all, cjk, files);
    }
}
