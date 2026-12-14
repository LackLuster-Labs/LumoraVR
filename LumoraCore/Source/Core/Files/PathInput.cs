// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Localization;

namespace Lumora.Core.Files;

// typed or pasted text to a full path, or why it isn't one. no disk access, runs on the main thread
public static class PathInput
{
    public static readonly LocaleText Empty = "Files.Path.Empty".AsLocale("Type a folder path first.");
    public static readonly LocaleText WebAddress = "Files.Path.Web".AsLocale("That's a web address, not a folder.");
    public static readonly LocaleText BadCharacters = "Files.Path.Characters".AsLocale("That has characters a path can't have.");
    public static readonly LocaleText Device = "Files.Path.Device".AsLocale("That's a device, not a folder.");
    public static readonly LocaleText NeedsFull = "Files.Path.Relative".AsLocale("Type the full path, starting from a drive.");
    public static readonly LocaleText MountFirst = "Files.Path.MountFirst".AsLocale("Paths like that only work on Windows. Mount the share and it shows with your drives.");
    public static readonly LocaleText Malformed = "Files.Path.Malformed".AsLocale("That isn't a path.");

    public readonly struct Result
    {
        public readonly string? Path;
        public readonly LocaleText Problem;
        // \\server with no share, list its shares not a folder
        public readonly bool ServerOnly;

        public Result(string? path, LocaleText problem, bool serverOnly)
        {
            Path = path;
            Problem = problem;
            ServerOnly = serverOnly;
        }

        public bool Ok => Path != null;
    }

    private static Result Fail(LocaleText problem) => new(null, problem, false);

    public static Result Normalize(string? typed, string? current, bool windows)
    {
        string text = (typed ?? string.Empty).Trim().Trim('"', '\'').Trim();
        if (text.Length == 0)
            return Fail(Empty);

        foreach (char c in text)
        {
            if (char.IsControl(c))
                return Fail(BadCharacters);
        }

        if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(text, UriKind.Absolute, out var fileUri) && fileUri.IsFile)
            text = fileUri.LocalPath;
        else if (text.Contains("://", StringComparison.Ordinal))
            return Fail(WebAddress);

        if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal) || text.StartsWith(@"~\", StringComparison.Ordinal))
            text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + text.Substring(1);
        text = Environment.ExpandEnvironmentVariables(text);
        if (text.StartsWith("$HOME", StringComparison.Ordinal))
            text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + text.Substring(5);

        return windows ? ForWindows(text, current) : ForUnix(text, current);
    }

    private static Result ForUnix(string text, string? current)
    {
        if (text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("//", StringComparison.Ordinal))
            return Fail(MountFirst);
        if (!text.StartsWith('/'))
        {
            if (string.IsNullOrEmpty(current))
                return Fail(NeedsFull);
            text = current.TrimEnd('/') + "/" + text;
        }
        return Full(text);
    }

    private static Result ForWindows(string text, string? current)
    {
        text = text.Replace('/', '\\');

        if (text.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            text = @"\\" + text.Substring(8);
        else if (text.StartsWith(@"\\?\", StringComparison.Ordinal))
            text = text.Substring(4);
        if (text.StartsWith(@"\\.\", StringComparison.Ordinal) || text.StartsWith(@"\\?\", StringComparison.Ordinal))
            return Fail(Device);

        foreach (char c in text)
        {
            if (c is '<' or '>' or '"' or '|' or '?' or '*')
                return Fail(BadCharacters);
        }

        bool unc = text.StartsWith(@"\\", StringComparison.Ordinal);
        if (unc)
        {
            var parts = text.Substring(2).Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return Fail(Malformed);
            if (parts.Length == 1)
                return new Result(@"\\" + parts[0], default, true);
        }
        else if (text.Length >= 2 && char.IsLetter(text[0]) && text[1] == ':')
        {
            if (text.Length == 2)
                text += '\\';
            else if (text[2] != '\\')
                text = text.Substring(0, 2) + '\\' + text.Substring(2);
        }
        else if (text.StartsWith('\\') && text.Length > 0 && !string.IsNullOrEmpty(current) && current.Length >= 2 && current[1] == ':')
            text = current.Substring(0, 2) + text;
        else
        {
            if (string.IsNullOrEmpty(current))
                return Fail(NeedsFull);
            text = current.TrimEnd('\\') + '\\' + text;
        }

        if (text.IndexOf(':', unc ? 0 : 2) >= 0)
            return Fail(BadCharacters);

        foreach (var segment in text.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.Length == 2 && segment[1] == ':')
                continue;
            if (segment is "." or "..")
                continue;
            if (FileNames.Clean(segment).StartsWith('_') && !segment.StartsWith('_'))
                return Fail(Device);
        }
        return Full(text);
    }

    private static Result Full(string text)
    {
        try
        {
            return new Result(Path.GetFullPath(text), default, false);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return Fail(Malformed);
        }
    }

    // parent folder, empty = the places list. \\server\share goes to \\server, then to the places
    public static string Parent(string path)
    {
        if (string.IsNullOrEmpty(path))
            return string.Empty;
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                var parts = path.Substring(2).Split('\\', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length <= 1)
                    return string.Empty;
                if (parts.Length == 2)
                    return @"\\" + parts[0];
                return Path.GetDirectoryName(path) ?? string.Empty;
            }
            return Path.GetDirectoryName(path) ?? string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return string.Empty;
        }
    }

    // the paths place for the stuck-call count, the drive or server and share
    public static string RootOf(string path)
    {
        if (string.IsNullOrEmpty(path))
            return string.Empty;
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = path.Substring(2).Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? @"\\" + parts[0] + @"\" + parts[1] : path;
        }
        try
        {
            return Path.GetPathRoot(path) ?? path;
        }
        catch (ArgumentException)
        {
            return path;
        }
    }
}
