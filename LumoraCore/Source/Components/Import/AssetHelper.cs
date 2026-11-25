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
    private static Dictionary<string, AssetClass> Table()
    {
        var table = new Dictionary<string, AssetClass>(Named, StringComparer.OrdinalIgnoreCase);
        foreach (var extension in PictureFormats.Extensions)
            table[extension] = AssetClass.Texture;
        foreach (var extension in ModelImporter.SupportedExtensions)
            table[extension] = AssetClass.Model;
        foreach (var extension in UniversalImporter.ObjectFiles)
            table[extension] = AssetClass.Object;
        foreach (var extension in UniversalImporter.WorldFiles)
            table[extension] = AssetClass.Object;
        table[CubeLutFile.Extension] = AssetClass.Volume;
        table[VolumeTextureFile.Extension] = AssetClass.Volume;
        return table;
    }

    private static readonly Dictionary<string, AssetClass> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        // PointCloud
        { ".pts", AssetClass.PointCloud }, { ".xyz", AssetClass.PointCloud }, { ".pcd", AssetClass.PointCloud },

        { ".mp4", AssetClass.Video }, { ".mov", AssetClass.Video }, { ".avi", AssetClass.Video },
        { ".webm", AssetClass.Video }, { ".mkv", AssetClass.Video }, { ".m4v", AssetClass.Video },
        { ".wmv", AssetClass.Video }, { ".flv", AssetClass.Video }, { ".ts", AssetClass.Video },
        { ".ogv", AssetClass.Video },
        // manifests not containers, what a live or adaptive stream serves
        { ".m3u8", AssetClass.Video }, { ".mpd", AssetClass.Video },

        { ".mp3", AssetClass.Audio }, { ".wav", AssetClass.Audio }, { ".wave", AssetClass.Audio },
        { ".ogg", AssetClass.Audio }, { ".oga", AssetClass.Audio },
        { ".flac", AssetClass.Audio }, { ".m4a", AssetClass.Audio }, { ".aac", AssetClass.Audio },
        { ".opus", AssetClass.Audio }, { ".aiff", AssetClass.Audio },

        { ".ttf", AssetClass.Font }, { ".otf", AssetClass.Font },
        { ".woff", AssetClass.Font }, { ".woff2", AssetClass.Font },
        { ".ttc", AssetClass.Font }, { ".otc", AssetClass.Font },

        // Subtitle
        { ".srt", AssetClass.Subtitle }, { ".vtt", AssetClass.Subtitle }, { ".ass", AssetClass.Subtitle },
        { ".ssa", AssetClass.Subtitle },

        { ".bvh", AssetClass.Animation },

        { ".txt", AssetClass.Text }, { ".md", AssetClass.Text }, { ".rst", AssetClass.Text },
        { ".log", AssetClass.Text }, { ".csv", AssetClass.Text }, { ".tsv", AssetClass.Text },
        { ".json", AssetClass.Text }, { ".xml", AssetClass.Text }, { ".yaml", AssetClass.Text },
        { ".yml", AssetClass.Text }, { ".toml", AssetClass.Text }, { ".ini", AssetClass.Text },
        { ".cfg", AssetClass.Text }, { ".conf", AssetClass.Text }, { ".cs", AssetClass.Text },
        { ".py", AssetClass.Text }, { ".css", AssetClass.Text }, { ".html", AssetClass.Text },
        { ".htm", AssetClass.Text }, { ".c", AssetClass.Text }, { ".cc", AssetClass.Text },
        { ".cpp", AssetClass.Text }, { ".h", AssetClass.Text }, { ".hpp", AssetClass.Text },
        { ".java", AssetClass.Text }, { ".lua", AssetClass.Text },

        // Document
        { ".pdf", AssetClass.Document }, { ".doc", AssetClass.Document }, { ".docx", AssetClass.Document },
        { ".rtf", AssetClass.Document }, { ".odt", AssetClass.Document }, { ".epub", AssetClass.Document },

        // object packages are self-contained archives, every mesh texture and clip the object references is inside so
        // import never needs the network
        { ".resonitepackage", AssetClass.Package },

        { ".unitypackage", AssetClass.Package },

        { ".gdshader", AssetClass.Shader }, { ".lumshader", AssetClass.Shader }, { ".glsl", AssetClass.Shader },
        { ".hlsl", AssetClass.Shader }, { ".shader", AssetClass.Shader },

        // what dragging a link out of a browser leaves behind, only its address is read
        { ".url", AssetClass.Link }, { ".webloc", AssetClass.Link }, { ".desktop", AssetClass.Link },
    };

    // after Named, static fields fill in the order they are written
    private static readonly Dictionary<string, AssetClass> _byExtension = Table();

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

    public static AssetClass IdentifyClass(string path)
    {
        if (string.IsNullOrEmpty(path)) return AssetClass.Unknown;
        try
        {
            if (Directory.Exists(path)) return AssetClass.Folder;
        }
        catch { }

        // Path.GetExtension on a URL keeps the query string in the extension, cheers .NET, "clip.mp4?token=..."
        // identifies as nothing
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            if (IsStreamingProtocol(uri))
                return AssetClass.Video;

            if (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                if (IsVideoStreamingService(uri))
                    return AssetClass.Video;
                if (HasVideoExtension(uri.AbsolutePath) || QueryHasVideoExtension(uri))
                    return AssetClass.Video;
            }
        }

        return ClassifyName(path);
    }

    // from the name alone. IdentifyClass hits the disk first and that hangs a fucking minute on a dead network path
    // so the main thread uses this when it already knows a file from a folder
    public static AssetClass ClassifyName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return AssetClass.Unknown;
        string ext;
        try
        {
            ext = Path.GetExtension(name);
        }
        catch (ArgumentException)
        {
            return AssetClass.Unknown;
        }
        if (string.IsNullOrEmpty(ext)) return AssetClass.Unknown;
        return _byExtension.TryGetValue(ext, out var c) ? c : AssetClass.Unknown;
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
            && c == AssetClass.Video;
    }
}
