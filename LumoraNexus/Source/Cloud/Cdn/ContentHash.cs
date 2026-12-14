// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Lumora.Nexus.Cloud.Cdn;

public static class ContentHash
{
    public const string Scheme = "lumora";

    public static string FromFile(string path)
    {
        using var stream = File.OpenRead(path);
        return FromStream(stream);
    }

    public static string FromStream(Stream stream)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string FromBytes(byte[] data)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string FromString(string text)
    {
        return FromBytes(Encoding.UTF8.GetBytes(text));
    }

    public static Uri ToUri(string hash, string? extension = null)
    {
        var filename = string.IsNullOrEmpty(extension)
            ? hash
            : $"{hash}{(extension.StartsWith('.') ? extension : $".{extension}")}";
        return new Uri($"{Scheme}:///{filename}");
    }

    public static string ParseHash(Uri uri)
    {
        var path = uri.AbsolutePath.TrimStart('/');
        var dot = path.LastIndexOf('.');
        return dot > 0 ? path[..dot] : path;
    }

    public static (string Hash, string? Extension) Parse(Uri uri)
    {
        var path = uri.AbsolutePath.TrimStart('/');
        var dot = path.LastIndexOf('.');

        if (dot > 0)
            return (path[..dot], path[dot..]);

        return (path, null);
    }

    public static string GetFilename(Uri uri)
    {
        return uri.AbsolutePath.TrimStart('/');
    }

    public static bool IsContentUri(Uri uri)
    {
        return uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLocalUri(Uri uri)
    {
        return uri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase);
    }
}

public static class MimeTypes
{
    public static string FromExtension(string extension)
    {
        var ext = extension.TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "png" => "image/png",
            "jpg" or "jpeg" => "image/jpeg",
            "gif" => "image/gif",
            "webp" => "image/webp",
            "bmp" => "image/bmp",
            "tif" or "tiff" => "image/tiff",
            "svg" => "image/svg+xml",
            "ico" => "image/x-icon",
            "mp3" => "audio/mpeg",
            "wav" => "audio/wav",
            "ogg" => "audio/ogg",
            "flac" => "audio/flac",
            "m4a" => "audio/mp4",
            "aac" => "audio/aac",
            "opus" => "audio/ogg",
            "aiff" => "audio/aiff",
            "mp4" => "video/mp4",
            "webm" => "video/webm",
            "avi" => "video/x-msvideo",
            "mov" => "video/quicktime",
            "glb" => "model/gltf-binary",
            "gltf" => "model/gltf+json",
            "obj" => "model/obj",
            "fbx" => "application/octet-stream",
            "json" => "application/json",
            "xml" => "application/xml",
            "txt" => "text/plain",
            "html" or "htm" => "text/html",
            "css" => "text/css",
            "js" => "application/javascript",
            "wasm" => "application/wasm",
            "zip" => "application/zip",
            "7z" => "application/x-7z-compressed",
            "ttf" => "font/ttf",
            "otf" => "font/otf",
            "woff" => "font/woff",
            "woff2" => "font/woff2",
            _ => "application/octet-stream"
        };
    }
}
