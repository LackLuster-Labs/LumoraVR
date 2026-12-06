// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using Lumora.Core.Localization;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Casting;

// a random ffmpeg on PATH can have the wrong ABI - xlinka
public static unsafe class ScreenCastCodecs
{
    public const int AvcodecMajor = 62;
    public const string Folder = "ffmpeg";

    private static readonly object Gate = new();
    private static int _state;
    private static LocaleText _problem = LocaleText.Empty;
    private static av_log_set_callback_callback? _log;
    private static long _logWindow;
    private static int _logLines;

    // where to look before the game folders, null = only next to the game
    public static string? NativeFolder { get; set; }

    // without loading, for a caller on main or a world thread that must not wait on the disk
    public static bool IsLoaded => _state > 0;
    public static bool Failed => _state < 0;

    public static void LoadInBackground()
    {
        if (_state == 0 && System.Threading.Interlocked.Exchange(ref _loading, 1) == 0)
            System.Threading.Tasks.Task.Run(EnsureLoaded);
    }

    private static int _loading;

    public static LocaleText Problem
    {
        get
        {
            EnsureLoaded();
            return _problem;
        }
    }

    public static string Version { get; private set; } = string.Empty;

    // hardware first, the platform encoder next, the software one last
    public static IReadOnlyList<string> EncoderOrder { get; } = OperatingSystem.IsWindows()
        ? new[] { "h264_nvenc", "h264_amf", "h264_qsv", "h264_mf", "libopenh264" }
        : OperatingSystem.IsMacOS() ? new[] { "h264_videotoolbox" }
        : new[] { "h264_nvenc", "h264_amf", "h264_qsv", "h264_vaapi", "libopenh264" };

    public static bool EnsureLoaded()
    {
        if (_state != 0)
            return _state > 0;
        lock (Gate)
        {
            if (_state != 0)
                return _state > 0;
            _state = Load() ? 1 : -1;
            return _state > 0;
        }
    }

    private static bool Load()
    {
        string? folder = Find();
        if (folder == null)
        {
            _problem = "ScreenCast.Problem.NoLibraries".AsLocale("Screen sharing needs the video libraries, they are missing from this install.");
            LumoraLogger.Warn("ScreenCast: no ffmpeg folder next to the game, sharing and watching are off");
            return false;
        }
        try
        {
            ffmpeg.RootPath = folder;
            uint version = ffmpeg.avcodec_version();
            int major = (int)(version >> 16);
            if (major != AvcodecMajor)
            {
                _problem = "ScreenCast.Problem.WrongLibraries".AsLocale("Screen sharing found video libraries of the wrong version.");
                LumoraLogger.Warn($"ScreenCast: avcodec {major} in {folder}, this build wants {AvcodecMajor}");
                return false;
            }
            Version = ffmpeg.av_version_info() ?? string.Empty;
            _log = OnLog;
            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_ERROR);
            ffmpeg.av_log_set_callback(_log);
            LumoraLogger.Log($"ScreenCast: ffmpeg {Version} from {folder}");
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
            or NotSupportedException or InvalidOperationException)
        {
            _problem = "ScreenCast.Problem.BrokenLibraries".AsLocale("Screen sharing could not load its video libraries.");
            LumoraLogger.Warn($"ScreenCast: ffmpeg in {folder} would not load: {ex.Message}");
            return false;
        }
    }

    private static string? Find()
    {
        foreach (var root in Roots())
        {
            if (string.IsNullOrEmpty(root))
                continue;
            try
            {
                if (HasAvcodec(root))
                    return root;
                string sub = Path.Combine(root, Folder);
                if (HasAvcodec(sub))
                    return sub;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    private static IEnumerable<string?> Roots()
    {
        yield return NativeFolder;
        yield return AppContext.BaseDirectory;
        yield return Path.GetDirectoryName(typeof(ScreenCastCodecs).Assembly.Location);
        if (!OperatingSystem.IsMacOS())
            yield break;
        string? executableDirectory = Path.GetDirectoryName(Environment.ProcessPath);
        if (string.IsNullOrEmpty(executableDirectory))
            yield break;
        string resources = Path.GetFullPath(Path.Combine(executableDirectory, "..", "Resources"));
        if (!Directory.Exists(resources))
            yield break;
        string architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        foreach (string directory in Directory.EnumerateDirectories(resources, $"data_*_macos_{architecture}"))
            yield return directory;
    }

    private static bool HasAvcodec(string folder)
        => File.Exists(Path.Combine(folder, OperatingSystem.IsWindows() ? $"avcodec-{AvcodecMajor}.dll"
            : OperatingSystem.IsMacOS() ? $"libavcodec.{AvcodecMajor}.dylib" : $"libavcodec.so.{AvcodecMajor}"));

    // any codec thread. errors only, a lossy link makes the decoder moan per macroblock so twenty lines a ten seconds
    private static void OnLog(void* avcl, int level, string format, byte* args)
    {
        if (level > ffmpeg.AV_LOG_ERROR)
            return;
        long window = Environment.TickCount64 / 10_000;
        if (System.Threading.Interlocked.Exchange(ref _logWindow, window) != window)
            System.Threading.Interlocked.Exchange(ref _logLines, 0);
        if (System.Threading.Interlocked.Increment(ref _logLines) > 20)
            return;
        const int size = 1024;
        byte* line = stackalloc byte[size];
        int prefix = 1;
        ffmpeg.av_log_format_line(avcl, level, format, args, line, size, &prefix);
        string text = Marshal.PtrToStringUTF8((IntPtr)line)?.TrimEnd() ?? string.Empty;
        if (text.Length > 0)
            LumoraLogger.Warn("[ffmpeg] " + text);
    }

    // the encoder that opened last time, tried first
    private static volatile string? _working;

    internal static string? Working
    {
        get => _working;
        set => _working = value;
    }

    internal static string Describe(int code)
    {
        const int size = 256;
        byte* text = stackalloc byte[size];
        ffmpeg.av_strerror(code, text, size);
        return Marshal.PtrToStringUTF8((IntPtr)text) ?? code.ToString();
    }
}
