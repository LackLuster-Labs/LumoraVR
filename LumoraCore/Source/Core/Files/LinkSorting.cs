// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Components.Import;

namespace Lumora.Core.Files;

public enum LinkOutcome
{
    // a web page, becomes a link in the world
    Page,
    // played from the address like any video link, never downloaded
    Video,
    // downloaded and run through the import a file of Kind gets
    File,
}

public readonly struct LinkSort
{
    public readonly LinkOutcome Outcome;
    public readonly AssetClass Kind;
    public readonly string Name;

    public LinkSort(LinkOutcome outcome, AssetClass kind, string name)
    {
        Outcome = outcome;
        Kind = kind;
        Name = name;
    }

    public override string ToString() => $"{Outcome} {Kind} {Name}";
}

// detect content from bytes before MIME type and filename
// rename media for extension-based decoders but preserve executable names to expose disguised files - xlinka
public static class LinkSorting
{
    private const string Fallback = "download";

    private static readonly Dictionary<string, (AssetClass Kind, string Ext)> ByMediaType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = (AssetClass.Texture, ".png"),
        ["image/apng"] = (AssetClass.Texture, ".png"),
        ["image/jpeg"] = (AssetClass.Texture, ".jpg"),
        ["image/jpg"] = (AssetClass.Texture, ".jpg"),
        ["image/pjpeg"] = (AssetClass.Texture, ".jpg"),
        ["image/gif"] = (AssetClass.Texture, ".gif"),
        ["image/webp"] = (AssetClass.Texture, ".webp"),
        ["image/bmp"] = (AssetClass.Texture, ".bmp"),
        ["image/x-bmp"] = (AssetClass.Texture, ".bmp"),
        ["image/x-ms-bmp"] = (AssetClass.Texture, ".bmp"),
        ["image/tiff"] = (AssetClass.Texture, ".tif"),
        ["image/x-tga"] = (AssetClass.Texture, ".tga"),
        ["image/x-targa"] = (AssetClass.Texture, ".tga"),
        ["image/tga"] = (AssetClass.Texture, ".tga"),
        ["image/vnd.radiance"] = (AssetClass.Texture, ".hdr"),
        ["image/x-hdr"] = (AssetClass.Texture, ".hdr"),
        ["image/x-exr"] = (AssetClass.Texture, ".exr"),
        ["image/aces"] = (AssetClass.Texture, ".exr"),
        ["image/vnd.adobe.photoshop"] = (AssetClass.Texture, ".psd"),

        ["audio/mpeg"] = (AssetClass.Audio, ".mp3"),
        ["audio/mp3"] = (AssetClass.Audio, ".mp3"),
        ["audio/wav"] = (AssetClass.Audio, ".wav"),
        ["audio/x-wav"] = (AssetClass.Audio, ".wav"),
        ["audio/wave"] = (AssetClass.Audio, ".wav"),
        ["audio/vnd.wave"] = (AssetClass.Audio, ".wav"),
        ["audio/ogg"] = (AssetClass.Audio, ".ogg"),
        ["audio/vorbis"] = (AssetClass.Audio, ".ogg"),
        ["audio/opus"] = (AssetClass.Audio, ".opus"),
        ["audio/flac"] = (AssetClass.Audio, ".flac"),
        ["audio/x-flac"] = (AssetClass.Audio, ".flac"),
        ["audio/mp4"] = (AssetClass.Audio, ".m4a"),
        ["audio/x-m4a"] = (AssetClass.Audio, ".m4a"),
        ["audio/m4a"] = (AssetClass.Audio, ".m4a"),
        ["audio/aac"] = (AssetClass.Audio, ".aac"),
        ["audio/x-aac"] = (AssetClass.Audio, ".aac"),
        ["audio/aiff"] = (AssetClass.Audio, ".aiff"),
        ["audio/x-aiff"] = (AssetClass.Audio, ".aiff"),

        ["model/gltf-binary"] = (AssetClass.Model, ".glb"),
        ["model/gltf+json"] = (AssetClass.Model, ".gltf"),
        ["model/obj"] = (AssetClass.Model, ".obj"),
        ["model/stl"] = (AssetClass.Model, ".stl"),
        ["application/sla"] = (AssetClass.Model, ".stl"),
        ["model/vnd.collada+xml"] = (AssetClass.Model, ".dae"),
        ["model/x3d+xml"] = (AssetClass.Model, ".x3d"),
        ["application/x-fbx"] = (AssetClass.Model, ".fbx"),

        ["text/plain"] = (AssetClass.Text, ".txt"),
        ["text/markdown"] = (AssetClass.Text, ".md"),
        ["text/x-markdown"] = (AssetClass.Text, ".md"),
        ["text/csv"] = (AssetClass.Text, ".csv"),
        ["text/tab-separated-values"] = (AssetClass.Text, ".tsv"),
        ["application/json"] = (AssetClass.Text, ".json"),
        ["text/json"] = (AssetClass.Text, ".json"),
        ["application/xml"] = (AssetClass.Text, ".xml"),
        ["text/xml"] = (AssetClass.Text, ".xml"),
        ["application/yaml"] = (AssetClass.Text, ".yaml"),
        ["application/x-yaml"] = (AssetClass.Text, ".yaml"),
        ["text/yaml"] = (AssetClass.Text, ".yaml"),
        ["application/toml"] = (AssetClass.Text, ".toml"),
        ["text/css"] = (AssetClass.Text, ".css"),
        ["text/x-python"] = (AssetClass.Text, ".py"),
        ["text/x-lua"] = (AssetClass.Text, ".lua"),

        ["text/vtt"] = (AssetClass.Subtitle, ".vtt"),
        ["application/x-subrip"] = (AssetClass.Subtitle, ".srt"),

        ["font/ttf"] = (AssetClass.Font, ".ttf"),
        ["font/otf"] = (AssetClass.Font, ".otf"),
        ["font/woff"] = (AssetClass.Font, ".woff"),
        ["font/woff2"] = (AssetClass.Font, ".woff2"),
        ["font/collection"] = (AssetClass.Font, ".ttc"),
        ["application/x-font-ttf"] = (AssetClass.Font, ".ttf"),

        ["application/pdf"] = (AssetClass.Document, ".pdf"),
    };

    // what the bytes start with, and every extension that spells the same thing
    private static readonly Dictionary<string, (AssetClass Kind, string[] Exts)> ByMagic = new(StringComparer.Ordinal)
    {
        ["png"] = (AssetClass.Texture, new[] { ".png" }),
        ["jpeg"] = (AssetClass.Texture, new[] { ".jpg", ".jpeg", ".jfif", ".jpe" }),
        ["gif"] = (AssetClass.Texture, new[] { ".gif" }),
        ["webp"] = (AssetClass.Texture, new[] { ".webp" }),
        ["bmp"] = (AssetClass.Texture, new[] { ".bmp" }),
        ["tiff"] = (AssetClass.Texture, new[] { ".tif", ".tiff" }),
        ["mp3"] = (AssetClass.Audio, new[] { ".mp3" }),
        ["wav"] = (AssetClass.Audio, new[] { ".wav", ".wave" }),
        ["flac"] = (AssetClass.Audio, new[] { ".flac" }),
        ["glb"] = (AssetClass.Model, new[] { ".glb", ".vrm" }),
        ["fbx"] = (AssetClass.Model, new[] { ".fbx" }),
    };

    private static readonly HashSet<string> Archives = new(StringComparer.Ordinal)
    {
        "zip", "rar", "7z", "gzip", "bzip2", "xz", "tar", "pdf", "sqlite", "wasm",
    };

    // the class the address names by itself, the path first then any query value that reads as a file name
    // decides a video before anything is fetched
    public static AssetClass ClassOfAddress(Uri? url)
    {
        if (url == null || !url.IsAbsoluteUri)
            return AssetClass.Unknown;
        var kind = OwnClass(Unescape(url.AbsolutePath));
        if (kind != AssetClass.Unknown)
            return kind;
        foreach (var value in QueryValues(url))
        {
            kind = OwnClass(value);
            if (kind != AssetClass.Unknown)
                return kind;
        }
        return AssetClass.Unknown;
    }

    // what the download is called. the servers own name first, then whichever address names a file, the one it ended
    // up at before the one pasted
    public static string NameFrom(Uri pasted, Uri landed, string? disposition)
    {
        if (!string.IsNullOrWhiteSpace(disposition))
        {
            var given = FileNames.Clean(disposition);
            if (given != "file")
                return given;
        }
        foreach (var url in new[] { landed, pasted })
        {
            var segment = LastSegment(url);
            if (segment != null && OwnClass(segment) != AssetClass.Unknown)
                return FileNames.Clean(segment);
        }
        foreach (var url in new[] { landed, pasted })
        {
            foreach (var value in QueryValues(url))
            {
                if (OwnClass(value) != AssetClass.Unknown)
                    return FileNames.Clean(value);
            }
        }
        var last = LastSegment(landed) ?? LastSegment(pasted);
        return last != null ? FileNames.Clean(last) : Fallback;
    }

    public static LinkSort Decide(string name, string? mediaType, ReadOnlySpan<byte> head)
    {
        name = string.IsNullOrWhiteSpace(name) ? Fallback : FileNames.Clean(name);
        var nameKind = OwnClass(name);
        string media = Bare(mediaType);
        ByMediaType.TryGetValue(media, out var byMedia);
        bool mediaVideo = media.StartsWith("video/", StringComparison.Ordinal)
            || media is "application/vnd.apple.mpegurl" or "application/x-mpegurl" or "application/dash+xml";
        bool mediaAudio = media.StartsWith("audio/", StringComparison.Ordinal);
        bool text = LooksLikeText(head);
        string token = FileSniff.Identify(head);

        // a program under any name stays a plain file, the card calls it out and nothing here ever runs it
        if (FileSniff.IsProgram(token))
            return new LinkSort(LinkOutcome.File, AssetClass.Unknown, name);

        if (ByMagic.TryGetValue(token, out var magic) && !(token == "bmp" && text))
            return new LinkSort(LinkOutcome.File, magic.Kind, Spelled(name, magic.Exts));

        switch (token)
        {
            case "ogg":
                if (nameKind == AssetClass.Video || mediaVideo)
                    return new LinkSort(LinkOutcome.Video, AssetClass.Video, name);
                return new LinkSort(LinkOutcome.File, AssetClass.Audio, Spelled(name, ".ogg", ".oga", ".opus"));
            case "mp4":
                if (nameKind == AssetClass.Audio || mediaAudio)
                    return new LinkSort(LinkOutcome.File, AssetClass.Audio, Spelled(name, ".m4a", ".aac", ".mp4"));
                return new LinkSort(LinkOutcome.Video, AssetClass.Video, name);
            case "matroska":
            case "avi":
                return new LinkSort(LinkOutcome.Video, AssetClass.Video, name);
        }

        if (Archives.Contains(token))
        {
            // a unitypackage is a gzip and a package a zip, only the name tells which archive is which
            if (nameKind is AssetClass.Package or AssetClass.Object or AssetClass.Document)
                return new LinkSort(LinkOutcome.File, nameKind, name);
            return new LinkSort(LinkOutcome.File, token == "pdf" ? AssetClass.Document : AssetClass.Unknown,
                token == "pdf" ? Spelled(name, ".pdf") : name);
        }

        // explicit HTML MIME wins but text/plain HTML remains displayed source - xlinka
        if (media is "text/html" or "application/xhtml+xml")
            return new LinkSort(LinkOutcome.Page, AssetClass.Unknown, name);
        if ((media is "" or "application/octet-stream" or "binary/octet-stream") && LooksLikeHtml(head))
            return new LinkSort(LinkOutcome.Page, AssetClass.Unknown, name);

        if (mediaVideo || nameKind == AssetClass.Video)
            return new LinkSort(LinkOutcome.Video, AssetClass.Video, name);

        if (text)
        {
            // obj, gltf, srt, a shader, csv and the rest have no magic, their text name is the only word on it
            if (nameKind != AssetClass.Unknown && !IsBinaryKind(nameKind))
                return new LinkSort(LinkOutcome.File, nameKind, name);
            if (byMedia.Kind != AssetClass.Unknown && !IsBinaryKind(byMedia.Kind))
                return new LinkSort(LinkOutcome.File, byMedia.Kind, Spelled(name, byMedia.Ext));
            return new LinkSort(LinkOutcome.File, AssetClass.Text, Spelled(name, ".txt"));
        }

        if (nameKind != AssetClass.Unknown)
            return new LinkSort(LinkOutcome.File, nameKind, name);
        if (byMedia.Kind != AssetClass.Unknown)
            return new LinkSort(LinkOutcome.File, byMedia.Kind, Spelled(name, byMedia.Ext));
        return new LinkSort(LinkOutcome.File, AssetClass.Unknown, name);
    }

    // no NULs and good UTF-8, or a UTF-16 mark. a stray control char or two is fine, a run of them is binary
    public static bool LooksLikeText(ReadOnlySpan<byte> head)
    {
        if (head.Length == 0)
            return false;
        if (head.Length >= 2 && ((head[0] == 0xFF && head[1] == 0xFE) || (head[0] == 0xFE && head[1] == 0xFF)))
            return true;
        int controls = 0;
        int i = 0;
        while (i < head.Length)
        {
            byte b = head[i];
            if (b == 0)
                return false;
            if (b < 0x80)
            {
                if (b < 0x20 && b is not (0x09 or 0x0A or 0x0D or 0x0C or 0x1B))
                    controls++;
                i++;
                continue;
            }
            int follow = b >= 0xF0 && b <= 0xF4 ? 3 : b >= 0xE0 ? 2 : b >= 0xC2 && b < 0xE0 ? 1 : -1;
            if (follow < 0 || b > 0xF4)
                return false;
            // a sequence cut off by the end of the head is still text
            for (int k = 1; k <= follow; k++)
            {
                if (i + k >= head.Length)
                    return controls * 50 <= head.Length;
                if ((head[i + k] & 0xC0) != 0x80)
                    return false;
            }
            i += follow + 1;
        }
        return controls * 50 <= head.Length;
    }

    public static bool LooksLikeHtml(ReadOnlySpan<byte> head)
    {
        int start = head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF ? 3 : 0;
        while (start < head.Length && head[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            start++;
        var rest = head.Slice(start, System.Math.Min(head.Length - start, 2048));
        if (StartsLower(rest, "<!doctype html") || StartsLower(rest, "<html"))
            return true;
        if (StartsLower(rest, "<!--") || StartsLower(rest, "<?xml") || StartsLower(rest, "<head") || StartsLower(rest, "<meta")
            || StartsLower(rest, "<title") || StartsLower(rest, "<body"))
            return ContainsLower(rest, "<html") || ContainsLower(rest, "<head") || ContainsLower(rest, "<title") || ContainsLower(rest, "<body");
        return false;
    }

    // a shortcut file brought down off the web is kept as a file, a link to a link to a link goes nowhere good
    private static AssetClass OwnClass(string? name)
    {
        var kind = AssetHelper.ClassifyName(name);
        return kind == AssetClass.Link ? AssetClass.Unknown : kind;
    }

    private static bool IsBinaryKind(AssetClass kind)
        => kind is AssetClass.Texture or AssetClass.Audio or AssetClass.Video or AssetClass.Font or AssetClass.Package or AssetClass.Document;

    // the name with an extension that matches the bytes. a known extension of another kind is swapped, anything else
    // like report.php keeps its own and gets the right one after it
    private static string Spelled(string name, params string[] accepted)
    {
        string ext = Path.GetExtension(name);
        foreach (var good in accepted)
        {
            if (string.Equals(ext, good, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        string stem = !string.IsNullOrEmpty(ext) && AssetHelper.ClassifyName(name) != AssetClass.Unknown
            ? Path.GetFileNameWithoutExtension(name)
            : name;
        return FileNames.Clean(stem + accepted[0]);
    }

    private static string Bare(string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
            return string.Empty;
        int semi = mediaType.IndexOf(';');
        return (semi >= 0 ? mediaType.Substring(0, semi) : mediaType).Trim().ToLowerInvariant();
    }

    private static string? LastSegment(Uri url)
    {
        var path = Unescape(url.AbsolutePath).TrimEnd('/');
        int cut = path.LastIndexOf('/');
        var segment = cut >= 0 ? path.Substring(cut + 1) : path;
        return string.IsNullOrWhiteSpace(segment) ? null : segment;
    }

    private static IEnumerable<string> QueryValues(Uri url)
    {
        string query = url.Query;
        if (string.IsNullOrEmpty(query))
            yield break;
        foreach (var pair in query.TrimStart('?').Split('&'))
        {
            int equals = pair.IndexOf('=');
            if (equals < 0 || equals == pair.Length - 1)
                continue;
            var value = Unescape(pair.Substring(equals + 1).Replace('+', ' '));
            int slash = value.LastIndexOfAny(new[] { '/', '\\' });
            yield return slash >= 0 ? value.Substring(slash + 1) : value;
        }
    }

    private static string Unescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    private static bool StartsLower(ReadOnlySpan<byte> data, string ascii)
    {
        if (data.Length < ascii.Length)
            return false;
        for (int i = 0; i < ascii.Length; i++)
        {
            byte b = data[i];
            if (b >= (byte)'A' && b <= (byte)'Z')
                b = (byte)(b + 32);
            if (b != (byte)ascii[i])
                return false;
        }
        return true;
    }

    private static bool ContainsLower(ReadOnlySpan<byte> data, string ascii)
    {
        for (int i = 0; i + ascii.Length <= data.Length; i++)
        {
            if (StartsLower(data.Slice(i), ascii))
                return true;
        }
        return false;
    }
}
