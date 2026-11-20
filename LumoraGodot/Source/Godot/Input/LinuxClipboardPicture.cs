// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Lumora.Core.Input;
using Lumora.Core.Localization;

namespace Lumora.Source.Godot.Input;

// wl-copy or xclip, whichever the session has. both leave a process behind serving the selection after the call
// returns
// and both offer one type per run so an animated GIF goes as its file and loses the still, right mess -xlinka
public sealed class LinuxClipboardPicture : IClipboardImage
{
    private const int ExitWaitMs = 4000;

    public static readonly LocaleText NoTool = "Pictures.Clipboard.NoTool".AsLocale("Needs wl-copy or xclip");
    public static readonly LocaleText ToolFailed = "Pictures.Clipboard.ToolFailed".AsLocale("{0} didn't take it.");

    private readonly string? _tool;
    private readonly bool _wayland;

    public LinuxClipboardPicture()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) && Find("wl-copy") is { } wl)
        {
            _tool = wl;
            _wayland = true;
        }
        else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) && Find("xclip") is { } x)
            _tool = x;
    }

    public string? Unavailable => _tool == null ? NoTool.Resolve() : null;

    public bool Copy(ClipboardPicture picture, out string? problem)
    {
        problem = null;
        if (_tool == null)
        {
            problem = NoTool.Resolve();
            return false;
        }
        var (type, data) = picture.AnimatedFile is { } file
            ? ("text/uri-list", Encoding.UTF8.GetBytes(new Uri(file).AbsoluteUri + "\r\n"))
            : ("image/png", picture.Png);

        var start = new ProcessStartInfo(_tool) { UseShellExecute = false, RedirectStandardInput = true };
        if (_wayland)
        {
            start.ArgumentList.Add("--type");
            start.ArgumentList.Add(type);
        }
        else
        {
            foreach (var arg in new[] { "-selection", "clipboard", "-t", type, "-i" })
                start.ArgumentList.Add(arg);
        }

        string tool = Path.GetFileName(_tool);
        try
        {
            using var process = Process.Start(start);
            if (process == null)
            {
                problem = ToolFailed.WithArgs(tool).Resolve();
                return false;
            }
            using (var input = process.StandardInput.BaseStream)
                input.Write(data, 0, data.Length);
            if (!process.WaitForExit(ExitWaitMs))
            {
                process.Kill();
                problem = ToolFailed.WithArgs(tool).Resolve();
                return false;
            }
            if (process.ExitCode != 0)
            {
                problem = ToolFailed.WithArgs(tool).Resolve();
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            problem = ToolFailed.WithArgs(tool).Resolve();
            return false;
        }
    }

    private static string? Find(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
            return null;
        foreach (var folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(folder, name);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }
}
