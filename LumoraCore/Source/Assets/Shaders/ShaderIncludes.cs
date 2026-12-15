// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets;

internal static class ShaderIncludes
{
    internal const int MaxFiles = 64;
    private const int MaxDepth = 12;
    private static readonly Regex Directive = new(
        """^[ \t]*#[ \t]*include[ \t]*(?:"([^"\r\n]+)"|<([^>\r\n]+)>)[ \t]*(?://[^\r\n]*)?\r?$""",
        RegexOptions.Multiline | RegexOptions.Compiled);

    // only the file importer reads from disk. peers and the editor use the bundle
    internal static Dictionary<string, string> Collect(string source, string? directory)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(directory))
            return files;
        int remaining = ShaderSourceValidator.MaxSourceBytes;
        string? Read(string path, string _)
        {
            if (files.TryGetValue(path, out var cached))
                return cached;
            if (files.Count >= MaxFiles || Path.GetExtension(path).ToLowerInvariant() is not
                (".gdshaderinc" or ".gdshader" or ".glsl" or ".glslinc" or ".inc" or ".shaderinc"))
                return null;
            try
            {
                var file = directory;
                foreach (var segment in path.Split('/'))
                {
                    file = Path.Combine(file, segment);
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        return null;
                }
                using var input = File.OpenRead(file);
                if (input.Length > remaining)
                    return null;
                var bytes = new byte[(int)input.Length];
                input.ReadExactly(bytes);
                remaining -= bytes.Length;
                return files[path] = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }
        Expand(source, Read);
        return files;
    }

    internal static string Expand(string source, IReadOnlyDictionary<string, string> files)
    {
        // older bundles used the name as written, even inside a subfolder
        return Expand(source, (path, original) =>
            files.TryGetValue(path, out var text) || files.TryGetValue(original, out text) ? text : null);
    }

    private static string? Resolve(string parent, string path)
    {
        if (path.StartsWith('/'))
            return null;
        if (path.StartsWith("res://", StringComparison.Ordinal))
            path = path[6..];
        else
            path = parent + path;
        if (path.StartsWith('/') || path.Contains(':') || path.Contains('\0'))
            return null;
        var parts = new List<string>();
        foreach (var part in path.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..")
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part.EndsWith('.') || part.EndsWith(' '))
                return null;
            else
                parts.Add(part);
        }
        return parts.Count == 0 ? null : string.Join("/", parts);
    }

    private static string Expand(string source, Func<string, string, string?> read)
    {
        if (!source.Contains('#') || source.Length > ShaderSourceValidator.MaxSourceBytes)
            return source;
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new StringBuilder();
        int visits = 0;
        bool Append(string text, string parent)
        {
            if (++visits > 256 || text.Length > ShaderSourceValidator.MaxSourceBytes)
                return false;
            var mask = ShaderRenderModes.CodeMask(text);
            int start = 0;
            foreach (Match match in Directive.Matches(text))
            {
                if (!mask[text.IndexOf('#', match.Index)])
                    continue;
                string name = (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).Replace('\\', '/');
                string? path = Resolve(parent, name);
                if (path == null || active.Count >= MaxDepth || !active.Add(path))
                    return false;
                string? child = read(path, name);
                if (child == null)
                    return false;
                output.Append(text, start, match.Index - start);
                if (output.Length > ShaderSourceValidator.MaxSourceBytes || !Append(child, path[..(path.LastIndexOf('/') + 1)]))
                    return false;
                active.Remove(path);
                start = match.Index + match.Length;
            }
            output.Append(text, start, text.Length - start);
            return output.Length <= ShaderSourceValidator.MaxSourceBytes;
        }
        return Append(source, "") ? output.ToString() : source;
    }
}
