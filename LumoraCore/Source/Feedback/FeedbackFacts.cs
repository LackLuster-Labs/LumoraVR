// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Lumora.Core.Localization;
using Lumora.Core.Security.Integrity;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Feedback;

// what the game says about itself on a ticket, the service's keys only. nothing in here names the person or the
// machine, no machine name, no folders, no ids -xlinka
public static class FeedbackFacts
{
    private const string DevVersion = "0.0.0-dev";
    private const string ProfilePrefix = "/interaction_profiles/";

    private static readonly object Gate = new();
    private static (string Gpu, string Driver)? _graphics;

    // card name and driver from the renderer, asked for the first time a ticket needs them since the driver
    // lookup can fall back to a slow system query
    public static Func<(string Gpu, string Driver)>? GraphicsReader { get; set; }

    // the processor's own name from the renderer side, read once at startup
    public static string? ProcessorName { get; set; }

    // what the version field gets, the same words the dash shows
    public static string VersionField => BuildInfo.Version == DevVersion ? "Lumora development build" : $"Lumora v{BuildInfo.Version}";

    // main thread, the headset and the language are read live
    public static Dictionary<string, string> Gather()
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        void Put(string key, string? value)
        {
            value = Clean(value);
            if (value.Length > 0)
                facts[key] = value;
        }

        string version = BuildInfo.Version;
        // only once the startup check is done, asking before that blocks
        if (GameIntegrity.IsReady && GameIntegrity.IsModified)
            version += " (modified)";
        Put(FeedbackFactKeys.Version, version);

        var (os, build) = HostSystem();
        Put(FeedbackFactKeys.Os, os);
        Put(FeedbackFactKeys.Build, build);
        Put(FeedbackFactKeys.Platform, Platform);
        Put(FeedbackFactKeys.Arch, Arch());
        Put(FeedbackFactKeys.Wine, WinePlatform.IsWine ? WinePlatform.Describe() : "no");

        var input = Engine.Current?.InputInterface;
        bool vr = input?.IsVRActive == true;
        Put(FeedbackFactKeys.Mode, vr ? "vr" : "desktop");
        if (vr)
            Put(FeedbackFactKeys.Headset, Headset(input!.ActiveVRDriver));

        Put(FeedbackFactKeys.Cpu, ProcessorName);
        var (gpu, driver) = Graphics();
        Put(FeedbackFactKeys.Gpu, gpu);
        Put(FeedbackFactKeys.Driver, driver);
        Put(FeedbackFactKeys.Language, LocaleManager.CurrentLocale);
        return facts;
    }

    // the build that is running, a Windows build under Wine is still Windows
    public static string Platform
        => OperatingSystem.IsAndroid() ? "Android"
            : OperatingSystem.IsWindows() ? "Windows"
            : OperatingSystem.IsMacOS() ? "macOS"
            : "Linux";

    // the platforms dropdown option to start on. under Wine the person is on Linux whatever the build says
    public static string? PlatformOption(IReadOnlyList<string>? options)
    {
        if (options == null)
            return null;
        string want = WinePlatform.IsWine ? "Linux" : Platform;
        foreach (var option in options)
        {
            if (option.StartsWith(want, StringComparison.OrdinalIgnoreCase))
                return option;
        }
        return null;
    }

    // what the game runs as, and the machine under it when that differs. an x64 build on an arm64 box goes through
    // an emulator, which breaks in ways nothing else does
    private static string Arch()
    {
        string process = ArchName(RuntimeInformation.ProcessArchitecture);
        string machine = ArchName(RuntimeInformation.OSArchitecture);
        return process == machine ? process : $"{process} on {machine}";
    }

    private static string ArchName(Architecture arch) => arch switch
    {
        Architecture.X64 => "x64",
        Architecture.X86 => "x86",
        Architecture.Arm64 => "arm64",
        Architecture.Arm => "arm",
        _ => arch.ToString().ToLowerInvariant(),
    };

    private static (string Gpu, string Driver) Graphics()
    {
        lock (Gate)
        {
            if (_graphics is { } known)
                return known;
        }
        var reader = GraphicsReader;
        if (reader == null)
            return (string.Empty, string.Empty);
        (string Gpu, string Driver) read;
        try
        {
            read = reader();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Feedback: the graphics card could not be read: {ex.Message}");
            read = (string.Empty, string.Empty);
        }
        lock (Gate)
            _graphics = read;
        return read;
    }

    private static string Headset(Input.IVRDriver? driver)
    {
        if (driver == null)
            return string.Empty;
        var parts = new List<string>(4);
        void Add(string? part)
        {
            part = Clean(part);
            if (part.Length > 0 && !parts.Contains(part))
                parts.Add(part);
        }
        Add(driver.VRSystemName);
        Add(driver.RuntimeName);
        if (driver.Platform is not (Input.VRPlatform.None or Input.VRPlatform.DesktopOpenXR))
            Add(driver.Platform.ToString());
        Add(Profile(driver.LeftInteractionProfile));
        Add(Profile(driver.RightInteractionProfile));
        return string.Join(", ", parts);
    }

    private static string Profile(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return string.Empty;
        return path.StartsWith(ProfilePrefix, StringComparison.Ordinal) ? path[ProfilePrefix.Length..] : path;
    }

    // the host under Wine, the prefix says Windows 10 whatever it runs on
    private static (string Os, string Build) HostSystem()
    {
        if (WinePlatform.IsWine)
            return (WinePlatform.HostSystem ?? "unknown host", WinePlatform.HostRelease ?? string.Empty);
        var version = Environment.OSVersion.Version;
        if (OperatingSystem.IsWindows())
            return (version.Major >= 10 && version.Build >= 22000 ? "Windows 11" : $"Windows {version.Major}.{version.Minor}", version.ToString());
        if (OperatingSystem.IsAndroid())
            return ("Android", RuntimeInformation.OSDescription);
        if (OperatingSystem.IsMacOS())
            return ("macOS", version.ToString());
        return (LinuxName(), KernelRelease());
    }

    private static string LinuxName()
    {
        try
        {
            foreach (var line in File.ReadLines("/etc/os-release"))
            {
                if (line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
                    return line["PRETTY_NAME=".Length..].Trim().Trim('"', '\'');
            }
        }
        catch (Exception)
        {
            // no os-release on this one
        }
        return "Linux";
    }

    // "Linux 6.5.0-valve22-1-neptune #1 SMP ..." -> the release, the rest is build time noise
    private static string KernelRelease()
    {
        var words = RuntimeInformation.OSDescription.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 ? words[1] : RuntimeInformation.OSDescription;
    }

    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        var text = new StringBuilder(value.Length);
        foreach (char c in value.Trim())
            text.Append(char.IsControl(c) ? ' ' : c);
        string clean = text.ToString().Trim();
        return clean.Length > FeedbackLimits.FactMax ? clean[..FeedbackLimits.FactMax] : clean;
    }
}
