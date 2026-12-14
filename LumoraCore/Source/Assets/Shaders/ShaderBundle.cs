// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Lumora.Core.Assets;

public sealed class ShaderBundleInfo
{
    public string Name = "";
    public int FormatVersion;
    public bool Valid;
    public List<string> Errors = new();
    public List<(string name, string type)> Uniforms = new();
    public List<string> Includes = new();
    internal string? EntrySource;
    internal IReadOnlyDictionary<string, string>? IncludeSources;
    public DateTime CreatedUtc;
}

public static class ShaderBundle
{
    public const string Extension = ".lumshader";
    public const string EntryName = "shader.gdshader";
    public const string ManifestName = "manifest.json";
    public const string IncludeFolder = "include/";
    public const int FormatVersion = 1;

    public static bool IsBundle(byte[]? bytes)
        => bytes != null && bytes.Length > 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K' && bytes[2] == 3 && bytes[3] == 4;

    public static Dictionary<string, string> CollectIncludes(string source, string? baseDirectory)
        => ShaderIncludes.Collect(source, baseDirectory);

    // an include missing from the bundle stays as the directive so the sandbox reports it
    public static string Inline(string source, IReadOnlyDictionary<string, string> includes)
        => ShaderIncludes.Expand(source, includes);

    public static byte[] Build(string name, string source, IReadOnlyDictionary<string, string> includes)
    {
        var inlined = Inline(source, includes);
        var verdict = ShaderSourceValidator.Validate(inlined);
        var uniforms = new List<object>();
        try
        {
            foreach (var definition in ShaderUniformParser.Parse(inlined))
                uniforms.Add(new { name = definition.Name, type = definition.Type.ToString() });
        }
        catch { }

        var manifest = new
        {
            format = "lumshader",
            version = FormatVersion,
            name,
            entry = EntryName,
            includes = new List<string>(includes.Keys),
            valid = verdict.IsValid,
            errors = verdict.Errors,
            uniforms,
            created = DateTime.UtcNow,
        };

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, ManifestName, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            Write(zip, EntryName, source);
            foreach (var (includeName, text) in includes)
                Write(zip, IncludeFolder + includeName, text);
        }
        return stream.ToArray();
    }

    private static void Write(ZipArchive zip, string entryName, string text)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    // manifest plus shader text with includes inlined. false for non-bundles or a bundle with no shader entry
    public static bool TryOpen(byte[] bytes, out ShaderBundleInfo info, out string source)
    {
        info = new ShaderBundleInfo();
        source = string.Empty;
        if (!IsBundle(bytes))
            return false;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var entry = zip.GetEntry(EntryName);
            if (entry == null)
                return false;
            int remaining = 2 * ShaderSourceValidator.MaxSourceBytes;
            string raw = Read(entry, ref remaining);
            var includes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in zip.Entries)
            {
                if (item.FullName.StartsWith(IncludeFolder, StringComparison.Ordinal) && item.FullName.Length > IncludeFolder.Length)
                {
                    if (includes.Count >= ShaderIncludes.MaxFiles)
                        return false;
                    includes.Add(item.FullName.Substring(IncludeFolder.Length), Read(item, ref remaining));
                }
            }
            source = Inline(raw, includes);
            info.Includes.AddRange(includes.Keys);
            if (includes.Count > 0)
            {
                info.EntrySource = raw;
                info.IncludeSources = includes;
            }

            var manifestEntry = zip.GetEntry(ManifestName);
            if (manifestEntry != null)
            {
                int manifestBudget = ShaderSourceValidator.MaxSourceBytes;
                using var doc = JsonDocument.Parse(Read(manifestEntry, ref manifestBudget));
                var root = doc.RootElement;
                info.Name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                info.FormatVersion = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                info.Valid = root.TryGetProperty("valid", out var ok) && ok.ValueKind == JsonValueKind.True;
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
                    foreach (var e in errors.EnumerateArray())
                        if (e.ValueKind == JsonValueKind.String) info.Errors.Add(e.GetString() ?? "");
                if (root.TryGetProperty("uniforms", out var uniforms) && uniforms.ValueKind == JsonValueKind.Array)
                {
                    foreach (var u in uniforms.EnumerateArray())
                    {
                        string uname = u.TryGetProperty("name", out var un) ? un.GetString() ?? "" : "";
                        string utype = u.TryGetProperty("type", out var ut) ? ut.GetString() ?? "" : "";
                        if (uname.Length > 0)
                            info.Uniforms.Add((uname, utype));
                    }
                }
                if (root.TryGetProperty("created", out var created) && created.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(created.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var when))
                    info.CreatedUtc = when;
            }
            return true;
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"ShaderBundle: could not open a bundle: {ex.Message}");
            return false;
        }
    }

    private static string Read(ZipArchiveEntry entry, ref int remaining)
    {
        if (entry.Length > remaining)
            throw new InvalidDataException("Shader bundle exceeds the source size limit.");
        using var input = entry.Open();
        var bytes = new byte[(int)entry.Length];
        input.ReadExactly(bytes);
        remaining -= bytes.Length;
        return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
    }
}
