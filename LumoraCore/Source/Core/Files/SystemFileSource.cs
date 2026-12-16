// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;

namespace Lumora.Core.Files;

public sealed class SystemFileSource : IFileSource
{
    private const int BadNetPath = unchecked((int)0x80070035);

    private static readonly EnumerationOptions ListOptions = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    public List<FilePlace> ListPlaces()
    {
        var places = new List<FilePlace>();
        if (OperatingSystem.IsWindows())
        {
            AddWindowsDrives(places);
            if (WinePlatform.IsWine)
                AddMounts(places, ReadMountText(@"Z:\proc\self\mountinfo"), @"Z:");
        }
        else if (OperatingSystem.IsAndroid())
            AddAndroidStorage(places);
        else
        {
            places.Add(new FilePlace { Path = "/", Label = FilePlaceLocale.Computer.Resolve(), Badge = "/", Kind = PlaceKind.Drive });
            AddMounts(places, ReadMountText("/proc/self/mountinfo"), string.Empty);
        }
        AddFolders(places);
        return places;
    }

    public void Probe(FilePlace place)
    {
        if (place.Kind == PlaceKind.Folder)
        {
            place.State = Directory.Exists(place.Path) ? PlaceState.Ready : PlaceState.Unavailable;
            return;
        }

        try
        {
            var drive = new DriveInfo(place.Path);
            if (!drive.IsReady)
            {
                place.State = PlaceState.Unavailable;
                return;
            }
            place.Free = drive.AvailableFreeSpace;
            place.Total = drive.TotalSize;
            if (string.IsNullOrEmpty(place.Label) || OperatingSystem.IsWindows())
            {
                var label = drive.VolumeLabel;
                if (!string.IsNullOrWhiteSpace(label) && place.Kind != PlaceKind.Network)
                    place.Label = label;
            }
            place.State = PlaceState.Ready;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            place.State = PlaceState.Unavailable;
        }
    }

    public PathKind Stat(string path)
    {
        if (Directory.Exists(path))
            return PathKind.Folder;
        if (File.Exists(path))
            return PathKind.File;

        // Exists reads false for a dead share and a mistyped folder alike
        string root = PathInput.RootOf(path);
        if (root.Length > 0 && IsNetworkRoot(root) && !Directory.Exists(root))
            throw new IOException($"{root} can't be reached.", BadNetPath);
        return PathKind.Missing;
    }

    private static bool IsNetworkRoot(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
            return true;
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            return new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public IEnumerable<FileRow> List(string path)
    {
        return new FileSystemEnumerable<FileRow>(path,
            static (ref FileSystemEntry entry) => new FileRow(entry.FileName.ToString(), entry.IsDirectory, entry.IsDirectory ? 0 : entry.Length),
            ListOptions)
        {
            // $Recycle.Bin, pagefile.sys, System Volume Information. plain hidden stays cos AppData is plain hidden
            ShouldIncludePredicate = static (ref FileSystemEntry entry)
                => (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != (FileAttributes.Hidden | FileAttributes.System),
        };
    }

    public IEnumerable<FileRow> ListShares(string server)
    {
        foreach (var share in WindowsNetworkDrives.SharesOn(server))
            yield return new FileRow(share, true, 0);
    }

    private static void AddFolders(List<FilePlace> places)
    {
        void Add(Environment.SpecialFolder folder, string label, string icon)
        {
            string path;
            try { path = Environment.GetFolderPath(folder); }
            catch (PlatformNotSupportedException) { return; }
            AddFolder(places, path, label, icon);
        }
        Add(Environment.SpecialFolder.UserProfile, FilePlaceLocale.Home.Resolve(), "home");
        Add(Environment.SpecialFolder.Desktop, FilePlaceLocale.Desktop.Resolve(), "desktop");
        Add(Environment.SpecialFolder.MyDocuments, FilePlaceLocale.Documents.Resolve(), "document");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
            AddFolder(places, Path.Combine(home, "Downloads"), FilePlaceLocale.Downloads.Resolve(), "save");
        Add(Environment.SpecialFolder.MyPictures, FilePlaceLocale.Pictures.Resolve(), "image");
    }

    private static void AddFolder(List<FilePlace> places, string path, string label, string icon)
    {
        if (string.IsNullOrEmpty(path))
            return;
        foreach (var known in places)
        {
            if (string.Equals(known.Path, path, StringComparison.OrdinalIgnoreCase))
                return;
        }
        places.Add(new FilePlace { Path = path, Label = label, Kind = PlaceKind.Folder, Badge = label.Substring(0, 1), Icon = icon });
    }

    private static void AddWindowsDrives(List<FilePlace> places)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var drive in DriveInfo.GetDrives())
        {
            string root = drive.Name;
            string letter = root.TrimEnd('\\');
            seen.Add(letter);
            var type = drive.DriveType;
            string target = type == DriveType.Network ? WindowsNetworkDrives.TargetOf(letter) ?? string.Empty : string.Empty;
            places.Add(new FilePlace
            {
                Path = root,
                Label = type switch
                {
                    DriveType.Network => string.IsNullOrEmpty(target) ? FilePlaceLocale.NetworkDrive.Resolve() : LastSegment(target),
                    DriveType.Removable => FilePlaceLocale.UsbDrive.Resolve(),
                    DriveType.CDRom => FilePlaceLocale.Disc.Resolve(),
                    _ => FilePlaceLocale.LocalDisk.Resolve(),
                },
                Target = target,
                Badge = letter,
                Kind = type switch
                {
                    DriveType.Network => PlaceKind.Network,
                    DriveType.Removable => PlaceKind.Removable,
                    DriveType.CDRom => PlaceKind.Optical,
                    _ => PlaceKind.Drive,
                },
            });
        }

        // a remembered mapping whose server was down at logon isnt in the drive table, ffs
        foreach (var (letter, target) in WindowsNetworkDrives.Remembered())
        {
            if (!seen.Add(letter))
                continue;
            places.Add(new FilePlace
            {
                Path = letter + "\\",
                Label = LastSegment(target),
                Target = target,
                Badge = letter,
                Kind = PlaceKind.Network,
                State = PlaceState.Unavailable,
            });
        }
    }

    private static void AddAndroidStorage(List<FilePlace> places)
    {
        AddFolder(places, "/sdcard", FilePlaceLocale.Storage.Resolve(), "phone");
        try
        {
            foreach (var dir in Directory.GetDirectories("/storage"))
            {
                var name = Path.GetFileName(dir);
                if (name is "emulated" or "self")
                    continue;
                places.Add(new FilePlace { Path = dir, Label = name, Badge = "SD", Kind = PlaceKind.Card });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string ReadMountText(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return string.Empty; }
    }

    private static void AddMounts(List<FilePlace> places, string text, string pathPrefix)
    {
        foreach (var mount in MountTable.Parse(text))
        {
            string path = pathPrefix.Length == 0 ? mount.Point : pathPrefix + mount.Point.Replace('/', '\\');
            places.Add(new FilePlace
            {
                Path = path,
                Label = mount.Label,
                Target = mount.Kind == PlaceKind.Network ? mount.Device : string.Empty,
                Badge = mount.Kind switch
                {
                    PlaceKind.Network => "NET",
                    PlaceKind.Card => "SD",
                    PlaceKind.Removable => "USB",
                    _ => mount.Label.Substring(0, 1).ToUpperInvariant(),
                },
                Kind = mount.Kind,
            });
        }
    }

    private static string LastSegment(string target)
    {
        var trimmed = target.TrimEnd('\\', '/');
        int cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return cut >= 0 ? trimmed.Substring(cut + 1) : trimmed;
    }
}
