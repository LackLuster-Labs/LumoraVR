// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Files;

// /proc/self/mountinfo filtered to drives = disks under /mnt, /media and /run/media, network mounts, the Deck's card
// pseudo filesystems and system partitions get skipped
public static class MountTable
{
    public readonly struct Mount
    {
        public readonly string Device;
        public readonly string Point;
        public readonly string Label;
        public readonly PlaceKind Kind;

        public Mount(string device, string point, string label, PlaceKind kind)
        {
            Device = device;
            Point = point;
            Label = label;
            Kind = kind;
        }
    }

    private static readonly HashSet<string> NetworkTypes = new(StringComparer.Ordinal)
    {
        "nfs", "nfs4", "cifs", "smb3", "smbfs", "fuse.sshfs", "sshfs", "fuse.rclone", "davfs", "fuse.davfs2", "ceph", "glusterfs", "afs",
    };

    private static readonly string[] SystemPrefixes =
    {
        "/boot", "/efi", "/usr", "/var", "/etc", "/opt", "/snap", "/sys", "/proc", "/dev", "/tmp", "/nix", "/root",
        "/srv", "/bin", "/sbin", "/lib", "/run/user", "/run/lock", "/run/snapd", "/run/credentials", "/home/.steamos",
    };

    public static List<Mount> Parse(string? mountinfo)
    {
        var mounts = new List<Mount>();
        if (string.IsNullOrEmpty(mountinfo))
            return mounts;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in mountinfo.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;

            // id parent major:minor root point options [optional...] - type device superoptions
            var fields = line.Split(' ');
            int dash = Array.IndexOf(fields, "-");
            if (fields.Length < 5 || dash < 5 || dash + 2 >= fields.Length)
                continue;

            string root = Unescape(fields[3]);
            string point = Unescape(fields[4]);
            string type = fields[dash + 1];
            string device = Unescape(fields[dash + 2]);

            // a bind of a subfolder is a second view of a disk already listed
            if (root != "/" && !NetworkTypes.Contains(type))
                continue;
            if (point == "/" || !IsPersonal(point))
                continue;

            bool network = NetworkTypes.Contains(type);
            if (!network && !device.StartsWith("/dev/", StringComparison.Ordinal))
                continue;
            if (!seen.Add(point))
                continue;

            PlaceKind kind = network ? PlaceKind.Network
                : device.StartsWith("/dev/mmcblk", StringComparison.Ordinal) ? PlaceKind.Card
                : point.StartsWith("/run/media/", StringComparison.Ordinal) || point.StartsWith("/media/", StringComparison.Ordinal) ? PlaceKind.Removable
                : PlaceKind.Drive;
            mounts.Add(new Mount(device, point, LabelOf(point, kind), kind));
        }
        return mounts;
    }

    private static bool IsPersonal(string point)
    {
        foreach (var prefix in SystemPrefixes)
        {
            if (point == prefix || point.StartsWith(prefix + "/", StringComparison.Ordinal))
                return false;
        }
        // /home itself is where the Home entry already lands
        return point != "/home";
    }

    private static string LabelOf(string point, PlaceKind kind)
    {
        int cut = point.LastIndexOf('/');
        string name = cut >= 0 ? point.Substring(cut + 1) : point;
        if (name.Length == 0)
            name = point;
        return kind == PlaceKind.Card && name.StartsWith("mmcblk", StringComparison.Ordinal) ? "SD card" : name;
    }

    // mountinfo writes a space as \040, a tab as \011, a backslash as \134
    private static string Unescape(string field)
    {
        if (field.IndexOf('\\') < 0)
            return field;
        var text = new StringBuilder(field.Length);
        for (int i = 0; i < field.Length; i++)
        {
            if (field[i] == '\\' && i + 3 < field.Length
                && field[i + 1] is >= '0' and <= '7' && field[i + 2] is >= '0' and <= '7' && field[i + 3] is >= '0' and <= '7')
            {
                text.Append((char)(((field[i + 1] - '0') << 6) | ((field[i + 2] - '0') << 3) | (field[i + 3] - '0')));
                i += 3;
            }
            else
                text.Append(field[i]);
        }
        return text.ToString();
    }
}
