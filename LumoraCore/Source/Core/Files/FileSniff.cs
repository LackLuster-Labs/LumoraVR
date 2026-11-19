// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Files;

// type from the first bytes, sent with the card as a short token. each peer localizes it, an unknown token reads as a plain file
public static class FileSniff
{
    public const int HeadBytes = 4096;

    public const string Text = "text";
    public const string Unknown = "unknown";
    public const string WindowsProgram = "windows-program";
    public const string LinuxProgram = "linux-program";
    public const string MacProgram = "mac-program";
    public const string JavaClass = "java-class";
    public const string Shortcut = "shortcut";

    private static readonly Dictionary<string, LocaleText> Labels = new(StringComparer.Ordinal)
    {
        [Text] = "Files.Kind.Text".AsLocale("Text file"),
        [Unknown] = "Files.Kind.Unknown".AsLocale("File"),
        [WindowsProgram] = "Files.Kind.WindowsProgram".AsLocale("Windows program"),
        [LinuxProgram] = "Files.Kind.LinuxProgram".AsLocale("Linux program"),
        [MacProgram] = "Files.Kind.MacProgram".AsLocale("Mac program"),
        [JavaClass] = "Files.Kind.Java".AsLocale("Java program"),
        [Shortcut] = "Files.Kind.Shortcut".AsLocale("Windows shortcut"),
        ["zip"] = "Files.Kind.Zip".AsLocale("ZIP archive"),
        ["rar"] = "Files.Kind.Rar".AsLocale("RAR archive"),
        ["7z"] = "Files.Kind.SevenZip".AsLocale("7z archive"),
        ["gzip"] = "Files.Kind.Gzip".AsLocale("Gzip archive"),
        ["bzip2"] = "Files.Kind.Bzip2".AsLocale("Bzip2 archive"),
        ["xz"] = "Files.Kind.Xz".AsLocale("XZ archive"),
        ["tar"] = "Files.Kind.Tar".AsLocale("Tar archive"),
        ["pdf"] = "Files.Kind.Pdf".AsLocale("PDF document"),
        ["png"] = "Files.Kind.Png".AsLocale("PNG image"),
        ["jpeg"] = "Files.Kind.Jpeg".AsLocale("JPEG image"),
        ["gif"] = "Files.Kind.Gif".AsLocale("GIF image"),
        ["webp"] = "Files.Kind.Webp".AsLocale("WebP image"),
        ["bmp"] = "Files.Kind.Bmp".AsLocale("BMP image"),
        ["tiff"] = "Files.Kind.Tiff".AsLocale("TIFF image"),
        ["mp3"] = "Files.Kind.Mp3".AsLocale("MP3 audio"),
        ["wav"] = "Files.Kind.Wav".AsLocale("WAV audio"),
        ["ogg"] = "Files.Kind.Ogg".AsLocale("Ogg media"),
        ["flac"] = "Files.Kind.Flac".AsLocale("FLAC audio"),
        ["mp4"] = "Files.Kind.Mp4".AsLocale("MP4 video"),
        ["matroska"] = "Files.Kind.Matroska".AsLocale("Matroska video"),
        ["avi"] = "Files.Kind.Avi".AsLocale("AVI video"),
        ["glb"] = "Files.Kind.Glb".AsLocale("glTF model"),
        ["fbx"] = "Files.Kind.Fbx".AsLocale("FBX model"),
        ["sqlite"] = "Files.Kind.Sqlite".AsLocale("SQLite database"),
        ["wasm"] = "Files.Kind.Wasm".AsLocale("WebAssembly module"),
    };

    public static string Identify(ReadOnlySpan<byte> head)
    {
        if (Starts(head, 0x4D, 0x5A))
            return WindowsProgram;
        if (Starts(head, 0x7F, 0x45, 0x4C, 0x46))
            return LinuxProgram;
        if (Starts(head, 0xFE, 0xED, 0xFA, 0xCE) || Starts(head, 0xFE, 0xED, 0xFA, 0xCF)
            || Starts(head, 0xCE, 0xFA, 0xED, 0xFE) || Starts(head, 0xCF, 0xFA, 0xED, 0xFE))
            return MacProgram;
        if (Starts(head, 0xCA, 0xFE, 0xBA, 0xBE))
            return JavaClass;
        if (Starts(head, 0x4C, 0x00, 0x00, 0x00, 0x01, 0x14, 0x02, 0x00))
            return Shortcut;
        if (Starts(head, 0x50, 0x4B, 0x03, 0x04) || Starts(head, 0x50, 0x4B, 0x05, 0x06) || Starts(head, 0x50, 0x4B, 0x07, 0x08))
            return "zip";
        if (Starts(head, 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07))
            return "rar";
        if (Starts(head, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C))
            return "7z";
        if (Starts(head, 0x1F, 0x8B))
            return "gzip";
        if (Starts(head, 0x42, 0x5A, 0x68))
            return "bzip2";
        if (Starts(head, 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00))
            return "xz";
        if (Starts(head, 0x25, 0x50, 0x44, 0x46))
            return "pdf";
        if (Starts(head, 0x89, 0x50, 0x4E, 0x47))
            return "png";
        if (Starts(head, 0xFF, 0xD8, 0xFF))
            return "jpeg";
        if (Starts(head, 0x47, 0x49, 0x46, 0x38))
            return "gif";
        if (Starts(head, 0x42, 0x4D) && head.Length > 14)
            return "bmp";
        if (Starts(head, 0x49, 0x49, 0x2A, 0x00) || Starts(head, 0x4D, 0x4D, 0x00, 0x2A))
            return "tiff";
        if (Starts(head, 0x52, 0x49, 0x46, 0x46) && head.Length >= 12)
        {
            if (Starts(head.Slice(8), 0x57, 0x45, 0x42, 0x50))
                return "webp";
            if (Starts(head.Slice(8), 0x57, 0x41, 0x56, 0x45))
                return "wav";
            if (Starts(head.Slice(8), 0x41, 0x56, 0x49, 0x20))
                return "avi";
        }
        if (Starts(head, 0x49, 0x44, 0x33) || Starts(head, 0xFF, 0xFB) || Starts(head, 0xFF, 0xF3))
            return "mp3";
        if (Starts(head, 0x4F, 0x67, 0x67, 0x53))
            return "ogg";
        if (Starts(head, 0x66, 0x4C, 0x61, 0x43))
            return "flac";
        if (head.Length >= 8 && Starts(head.Slice(4), 0x66, 0x74, 0x79, 0x70))
            return "mp4";
        if (Starts(head, 0x1A, 0x45, 0xDF, 0xA3))
            return "matroska";
        if (Starts(head, 0x67, 0x6C, 0x54, 0x46))
            return "glb";
        if (StartsAscii(head, "Kaydara FBX Binary"))
            return "fbx";
        if (StartsAscii(head, "SQLite format 3"))
            return "sqlite";
        if (Starts(head, 0x00, 0x61, 0x73, 0x6D))
            return "wasm";
        if (head.Length > 262 && StartsAscii(head.Slice(257), "ustar"))
            return "tar";
        return Unknown;
    }

    public static string Label(string? token)
        => token != null && Labels.TryGetValue(token, out var label) ? label.Resolve() : Labels[Unknown].Resolve();

    public static bool IsProgram(string? token)
        => token is WindowsProgram or LinuxProgram or MacProgram or JavaClass or Shortcut;

    // a program under a harmless name, the classic report.pdf
    public static bool IsDisguised(string? name, string? token)
        => IsProgram(token) && !FileNames.RunsPrograms(name) && !FileNames.ActsInFolder(name);

    private static bool Starts(ReadOnlySpan<byte> data, params byte[] magic) => data.Length >= magic.Length && data.Slice(0, magic.Length).SequenceEqual(magic);

    private static bool StartsAscii(ReadOnlySpan<byte> data, string magic)
    {
        if (data.Length < magic.Length)
            return false;
        for (int i = 0; i < magic.Length; i++)
        {
            if (data[i] != (byte)magic[i])
                return false;
        }
        return true;
    }
}
