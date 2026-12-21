// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.Import;

public static class AssetHelper
{
    // pictures, models, object files and volumes come from the lists each kind's own importer reads, so a file never
    // gets sorted into a kind whose importer then refuses it -xlinka
    private static Dictionary<string, AssetKind> Table()
    {
        var table = new Dictionary<string, AssetKind>(Named, StringComparer.OrdinalIgnoreCase);
        foreach (var extension in PictureFormats.Extensions)
            table[extension] = AssetKind.Texture;
        foreach (var extension in ModelImporter.SupportedExtensions)
            table[extension] = AssetKind.Model;
        foreach (var extension in ImportDispatcher.ObjectFiles)
            table[extension] = AssetKind.Object;
        foreach (var extension in ImportDispatcher.WorldFiles)
            table[extension] = AssetKind.Object;
        table[CubeLutFile.Extension] = AssetKind.Volume;
        table[VolumeTextureFile.Extension] = AssetKind.Volume;
        return table;
    }

    private static readonly Dictionary<string, AssetKind> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        // PointCloud
        { ".pts", AssetKind.PointCloud }, { ".xyz", AssetKind.PointCloud }, { ".pcd", AssetKind.PointCloud },

        { ".mp4", AssetKind.Video }, { ".mov", AssetKind.Video }, { ".avi", AssetKind.Video },
        { ".webm", AssetKind.Video }, { ".mkv", AssetKind.Video }, { ".m4v", AssetKind.Video },
        { ".wmv", AssetKind.Video }, { ".flv", AssetKind.Video }, { ".ts", AssetKind.Video },
        { ".ogv", AssetKind.Video },
        // manifests not containers, what a live or adaptive stream serves
        { ".m3u8", AssetKind.Video }, { ".mpd", AssetKind.Video },

        { ".mp3", AssetKind.Audio }, { ".wav", AssetKind.Audio }, { ".wave", AssetKind.Audio },
        { ".ogg", AssetKind.Audio }, { ".oga", AssetKind.Audio },
        { ".flac", AssetKind.Audio }, { ".m4a", AssetKind.Audio }, { ".aac", AssetKind.Audio },
        { ".opus", AssetKind.Audio }, { ".aiff", AssetKind.Audio },

        { ".ttf", AssetKind.Font }, { ".otf", AssetKind.Font },
        { ".woff", AssetKind.Font }, { ".woff2", AssetKind.Font },
        { ".ttc", AssetKind.Font }, { ".otc", AssetKind.Font },

        // Subtitle
        { ".srt", AssetKind.Subtitle }, { ".vtt", AssetKind.Subtitle }, { ".ass", AssetKind.Subtitle },
        { ".ssa", AssetKind.Subtitle },

        { ".bvh", AssetKind.Animation },

        { ".txt", AssetKind.Text }, { ".md", AssetKind.Text }, { ".rst", AssetKind.Text },
        { ".log", AssetKind.Text }, { ".csv", AssetKind.Text }, { ".tsv", AssetKind.Text },
        { ".json", AssetKind.Text }, { ".xml", AssetKind.Text }, { ".yaml", AssetKind.Text },
        { ".yml", AssetKind.Text }, { ".toml", AssetKind.Text }, { ".ini", AssetKind.Text },
        { ".cfg", AssetKind.Text }, { ".conf", AssetKind.Text }, { ".cs", AssetKind.Text },
        { ".py", AssetKind.Text }, { ".css", AssetKind.Text }, { ".html", AssetKind.Text },
        { ".htm", AssetKind.Text }, { ".c", AssetKind.Text }, { ".cc", AssetKind.Text },
        { ".cpp", AssetKind.Text }, { ".h", AssetKind.Text }, { ".hpp", AssetKind.Text },
        { ".java", AssetKind.Text }, { ".lua", AssetKind.Text },

        // Document
        { ".pdf", AssetKind.Document }, { ".doc", AssetKind.Document }, { ".docx", AssetKind.Document },
        { ".rtf", AssetKind.Document }, { ".odt", AssetKind.Document }, { ".epub", AssetKind.Document },

        // object packages are self-contained archives, every mesh texture and clip the object references is inside so
        // import never needs the network
        { ".resonitepackage", AssetKind.Package },

        { ".unitypackage", AssetKind.Package },
        { Packages.PackageExport.Extension, AssetKind.Package },

        { ".gdshader", AssetKind.Shader }, { ".lumshader", AssetKind.Shader }, { ".glsl", AssetKind.Shader },
        { ".hlsl", AssetKind.Shader }, { ".shader", AssetKind.Shader },

        // what dragging a link out of a browser leaves behind, only its address is read
        { ".url", AssetKind.Link }, { ".webloc", AssetKind.Link }, { ".desktop", AssetKind.Link },
    };

    // after Named, static fields fill in the order they are written
    private static readonly Dictionary<string, AssetKind> _byExtension = Table();

    // live-media schemes identify streams regardless of the URL extension - xlinka
    private static readonly HashSet<string> _streamingSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "rtp", "mms", "rtsp", "rtmp", "srt", "udp",
    };

    public static bool IsStreamingProtocol(Uri? uri)
        => uri != null && uri.IsAbsoluteUri && _streamingSchemes.Contains(uri.Scheme);

    // page address isnt the stream address so these go through the service resolver
    // matched on host so regional domains share a bucket
    public static bool IsVideoStreamingService(Uri? uri)
    {
        if (uri == null || !uri.IsAbsoluteUri)
            return false;

        string host = uri.Host;
        if (string.IsNullOrEmpty(host))
            return false;

        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            host = host.Substring(4);
        if (host.StartsWith("m.", StringComparison.OrdinalIgnoreCase))
            host = host.Substring(2);

        if (host.StartsWith("youtube.", StringComparison.OrdinalIgnoreCase)
            || host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("vimeo.", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("twitch.tv", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("twitter.", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("x.", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("soundcloud.", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("reddit.", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("dropbox.", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("mixer.", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("dailymotion.", StringComparison.OrdinalIgnoreCase))
            return true;

        // only a post carries media there, the rest of the site is text the resolver chokes on
        return host.StartsWith("bsky.app", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.Contains("post", StringComparison.OrdinalIgnoreCase);
    }

    public static AssetKind IdentifyClass(string path)
    {
        if (string.IsNullOrEmpty(path)) return AssetKind.Unknown;
        try
        {
            if (Directory.Exists(path)) return AssetKind.Folder;
        }
        catch { }

        // Path.GetExtension on a URL keeps the query string in the extension, cheers .NET, "clip.mp4?token=..."
        // identifies as nothing
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            if (IsStreamingProtocol(uri))
                return AssetKind.Video;

            if (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                if (IsVideoStreamingService(uri))
                    return AssetKind.Video;
                if (HasVideoExtension(uri.AbsolutePath) || QueryHasVideoExtension(uri))
                    return AssetKind.Video;
            }
        }

        return ClassifyName(path);
    }

    // from the name alone. IdentifyClass hits the disk first and that hangs a fucking minute on a dead network path
    // so the main thread uses this when it already knows a file from a folder
    public static AssetKind ClassifyName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return AssetKind.Unknown;
        string ext;
        try
        {
            ext = Path.GetExtension(name);
        }
        catch (ArgumentException)
        {
            return AssetKind.Unknown;
        }
        if (string.IsNullOrEmpty(ext)) return AssetKind.Unknown;
        return _byExtension.TryGetValue(ext, out var c) ? c : AssetKind.Unknown;
    }

    // CDN direct links often name the real file in a query param, the path is an opaque id
    private static bool QueryHasVideoExtension(Uri uri)
    {
        string query = uri.Query;
        if (string.IsNullOrEmpty(query))
            return false;

        foreach (var pair in query.TrimStart('?').Split('&'))
        {
            int equals = pair.IndexOf('=');
            if (equals < 0 || equals == pair.Length - 1)
                continue;
            string value;
            try
            {
                value = Uri.UnescapeDataString(pair.Substring(equals + 1));
            }
            catch (UriFormatException)
            {
                continue;
            }
            if (HasVideoExtension(value))
                return true;
        }
        return false;
    }

    private static bool HasVideoExtension(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        string ext;
        try
        {
            ext = Path.GetExtension(value);
        }
        catch (ArgumentException)
        {
            return false;
        }
        return !string.IsNullOrEmpty(ext)
            && _byExtension.TryGetValue(ext, out var c)
            && c == AssetKind.Video;
    }
}
