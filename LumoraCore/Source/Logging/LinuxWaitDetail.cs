// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Lumora.Core.Logging;

// what a thread asleep in the kernel is waiting on, read from its own proc entries while it sleeps. the call and its
// file, the far end of a socket by path and process, and the code addresses on its stack by library. a frame stuck in
// a read on some socket gets its other end named instead of guessed. only runs on a stuck frame - xlinka
[SupportedOSPlatform("linux")]
internal static unsafe class LinuxWaitDetail
{
    private const int StackBytes = 64 * 1024;
    private const int MostFrames = 24;
    private const int MostOthers = 6;
    private const int ReadLimit = 4096;
    private const int FamilyUnix = 1, FamilyInet = 2, FamilyInet6 = 10;
    private const int SolSocket = 1, PeerCredentials = 17;

    // the overlay's in-game part talks to its helper over a socket from inside the present, and the helper has been
    // seen to stop answering after window size changes. the game then never finishes another frame
    private const string OverlayHint = "the Steam overlay's in-game part is waiting on its own helper process here. "
        + "Steam's overlay has hung games this way after window size changes, turning the overlay off for Lumora "
        + "(Steam, Lumora, Properties, General) gets past it";

    private static readonly Dictionary<long, string> X64Calls = new()
    {
        [0] = "read",
        [1] = "write",
        [7] = "poll",
        [16] = "ioctl",
        [17] = "pread64",
        [19] = "readv",
        [20] = "writev",
        [23] = "select",
        [35] = "nanosleep",
        [42] = "connect",
        [43] = "accept",
        [44] = "sendto",
        [45] = "recvfrom",
        [46] = "sendmsg",
        [47] = "recvmsg",
        [61] = "wait4",
        [202] = "futex",
        [230] = "clock_nanosleep",
        [232] = "epoll_wait",
        [270] = "pselect6",
        [271] = "ppoll",
        [281] = "epoll_pwait",
        [288] = "accept4",
        [299] = "recvmmsg",
        [441] = "epoll_pwait2",
    };

    private static readonly Dictionary<long, string> Arm64Calls = new()
    {
        [22] = "epoll_pwait",
        [29] = "ioctl",
        [63] = "read",
        [64] = "write",
        [65] = "readv",
        [67] = "pread64",
        [73] = "ppoll",
        [98] = "futex",
        [101] = "nanosleep",
        [115] = "clock_nanosleep",
        [202] = "accept",
        [203] = "connect",
        [206] = "sendto",
        [207] = "recvfrom",
        [211] = "sendmsg",
        [212] = "recvmsg",
        [242] = "accept4",
    };

    // calls whose first argument is a file
    private static readonly HashSet<string> FileCalls = new(StringComparer.Ordinal)
    {
        "read", "write", "ioctl", "pread64", "readv", "writev", "connect", "accept", "accept4", "sendto", "recvfrom",
        "sendmsg", "recvmsg", "recvmmsg",
    };

    private static bool X64 => RuntimeInformation.ProcessArchitecture == Architecture.X64;
    private static bool Arm64 => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    // the main thread always, and every other thread asleep on another process (a socket or a pipe)
    public static void Report(uint mainThread, double silentSeconds, IReadOnlyDictionary<uint, LinuxThreadReport.Sample> threads)
    {
        try
        {
            var code = CodeMap.Read();
            var line = new StringBuilder($"Linux blocked calls, {silentSeconds:0} s without a frame: main ");
            line.Append(Describe(mainThread, code));
            int others = 0;
            foreach (var sample in threads.Values)
            {
                if (sample.Id == mainThread || !WaitsOnAnotherProcess(sample.Wait))
                    continue;
                if (++others > MostOthers)
                    break;
                line.Append("; thread ").Append(sample.Id).Append(" '").Append(sample.Name).Append("' wait=")
                    .Append(sample.Wait).Append(' ').Append(Describe(sample.Id, code));
            }
            string text = line.ToString();
            Logger.Warn(text);
            if (text.Contains("gameoverlayrenderer", StringComparison.OrdinalIgnoreCase)
                || text.Contains("steam_chrome_overlay", StringComparison.OrdinalIgnoreCase)
                || text.Contains("'gameoverlayui'", StringComparison.OrdinalIgnoreCase))
                Logger.Warn("Linux blocked calls: " + OverlayHint);
        }
        catch (Exception ex)
        {
            Logger.Warn($"Linux blocked calls unavailable: {ex.GetType().Name}");
        }
    }

    internal static bool WaitsOnAnotherProcess(string wait)
        => wait.Contains("unix_", StringComparison.Ordinal) || wait.Contains("pipe_", StringComparison.Ordinal)
            || wait.Contains("sk_wait", StringComparison.Ordinal) || wait.Contains("tcp_", StringComparison.Ordinal)
            || wait.Contains("inet_", StringComparison.Ordinal);

    internal static string Describe(uint thread, CodeMap code)
    {
        string syscall = Read($"/proc/self/task/{thread.ToString(CultureInfo.InvariantCulture)}/syscall").Trim();
        if (syscall.Length == 0)
            return "call unavailable";
        if (syscall.StartsWith("running", StringComparison.Ordinal))
            return "running";
        string[] fields = syscall.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!long.TryParse(fields[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number))
            return "call unavailable";

        var text = new StringBuilder();
        ulong sp, pc;
        if (number < 0)
        {
            text.Append("outside a system call");
            sp = Hex(fields, 1);
            pc = Hex(fields, 2);
        }
        else
        {
            string name = NameOf(number);
            text.Append("in ").Append(name);
            sp = Hex(fields, 7);
            pc = Hex(fields, 8);
            if (FileCalls.Contains(name))
            {
                int fd = (int)Hex(fields, 1);
                text.Append(" on fd ").Append(fd).Append(' ').Append(FileOf(fd));
                if (name == "connect")
                    text.Append(", connecting to ").Append(AddressAt(Hex(fields, 2), (int)Hex(fields, 3)));
            }
        }
        text.Append(", at ").Append(code.Name(pc)).Append(", stack ").Append(Frames(sp, code));
        return text.ToString();
    }

    private static string NameOf(long number)
    {
        var table = X64 ? X64Calls : Arm64 ? Arm64Calls : null;
        return table != null && table.TryGetValue(number, out var name) ? name : "call " + number.ToString(CultureInfo.InvariantCulture);
    }

    private static ulong Hex(string[] fields, int index)
    {
        if (index >= fields.Length)
            return 0;
        string value = fields[index].StartsWith("0x", StringComparison.Ordinal) ? fields[index][2..] : fields[index];
        return ulong.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong parsed) ? parsed : 0;
    }

    private static string FileOf(int fd)
    {
        string? target;
        try
        {
            target = new FileInfo($"/proc/self/fd/{fd.ToString(CultureInfo.InvariantCulture)}").LinkTarget;
        }
        catch (Exception)
        {
            return "(unreadable)";
        }
        if (target == null)
            return "(closed)";
        return target.StartsWith("socket:", StringComparison.Ordinal) ? $"({target}, {Peer(fd)})" : $"({target})";
    }

    private static string Peer(int fd)
    {
        byte* address = stackalloc byte[128];
        uint length = 128;
        string where = getpeername(fd, address, &length) == 0 ? Address(address, (int)System.Math.Min(length, 128u)) : "none";
        int* credentials = stackalloc int[3];
        uint size = 12;
        if (getsockopt(fd, SolSocket, PeerCredentials, credentials, &size) == 0 && credentials[0] > 0)
            where += $" pid {credentials[0]} '{Comm(credentials[0])}'";
        return "peer " + where;
    }

    private static string Comm(int pid)
    {
        string name = Read($"/proc/{pid.ToString(CultureInfo.InvariantCulture)}/comm").Trim();
        return name.Length == 0 ? "unknown" : name;
    }

    private static string AddressAt(ulong pointer, int length)
    {
        if (pointer == 0 || length < 2 || length > 128)
            return "unreadable";
        byte* bytes = stackalloc byte[128];
        return ReadOwn(pointer, bytes, length) == length ? Address(bytes, length) : "unreadable";
    }

    private static string Address(byte* address, int length)
    {
        if (length < 2)
            return "unnamed";
        int family = address[0] | (address[1] << 8);
        if (family == FamilyUnix)
        {
            if (length <= 2)
                return "unnamed unix socket";
            bool hidden = address[2] == 0;
            int start = hidden ? 3 : 2;
            int end = start;
            while (end < length && (hidden || address[end] != 0))
                end++;
            string path = Encoding.UTF8.GetString(address + start, end - start).TrimEnd('\0');
            return hidden ? "@" + path : path;
        }
        if (family == FamilyInet && length >= 8)
            return $"{address[4]}.{address[5]}.{address[6]}.{address[7]}:{(address[2] << 8) | address[3]}";
        if (family == FamilyInet6 && length >= 24)
            return $"[{new IPAddress(new ReadOnlySpan<byte>(address + 8, 16))}]:{(address[2] << 8) | address[3]}";
        return "family " + family.ToString(CultureInfo.InvariantCulture);
    }

    // stale return addresses can sit on a stack too, the first few are the ones that count
    private static string Frames(ulong sp, CodeMap code)
    {
        if (sp == 0 || code.Count == 0)
            return "unavailable";
        var stack = new byte[StackBytes];
        int have;
        fixed (byte* into = stack)
            have = ReadOwn(sp, into, stack.Length);
        if (have < 8)
            return "unreadable";
        var text = new StringBuilder();
        int found = 0;
        for (int i = 0; i + 8 <= have && found < MostFrames; i += 8)
        {
            ulong value = BitConverter.ToUInt64(stack, i);
            if (!code.TryFind(value, out var range) || !FollowsCall(value))
                continue;
            if (found > 0)
                text.Append(' ');
            text.Append(range.Describe(value));
            found++;
        }
        return found == 0 ? "(no code address on it)" : text.ToString();
    }

    // a return address sits right after a call, a cheap filter for the other code pointers on a stack
    private static bool FollowsCall(ulong address)
    {
        if (address < 8)
            return false;
        byte* before = stackalloc byte[7];
        if (X64)
        {
            if (ReadOwn(address - 7, before, 7) != 7)
                return false;
            if (before[2] == 0xE8)
                return true;
            for (int length = 2; length <= 7; length++)
            {
                int at = 7 - length;
                if (before[at] == 0xFF && (before[at + 1] & 0x38) == 0x10)
                    return true;
            }
            return false;
        }
        if (Arm64)
        {
            if (ReadOwn(address - 4, before, 4) != 4)
                return false;
            uint instruction = (uint)(before[0] | (before[1] << 8) | (before[2] << 16) | (before[3] << 24));
            return (instruction & 0xFC000000u) == 0x94000000u || (instruction & 0xFFFFFC1Fu) == 0xD63F0000u;
        }
        return true;
    }

    // a checked read of our own memory, an unmapped page ends it with a short count instead of killing the game.
    // through our own mem file, a cross-process read call is what scanners flag -xlinka
    private static Microsoft.Win32.SafeHandles.SafeFileHandle? _ownMemory;

    private static int ReadOwn(ulong address, byte* into, int length)
    {
        try
        {
            _ownMemory ??= File.OpenHandle("/proc/self/mem", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return RandomAccess.Read(_ownMemory, new Span<byte>(into, length), (long)address);
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
        catch (ArgumentOutOfRangeException) { return 0; }
        catch (NotSupportedException) { return 0; }
    }

    private static string Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] bytes = new byte[ReadLimit];
            int count = 0;
            while (count < bytes.Length)
            {
                int read = stream.Read(bytes, count, bytes.Length - count);
                if (read == 0)
                    break;
                count += read;
            }
            return Encoding.UTF8.GetString(bytes, 0, count);
        }
        catch (IOException) { return string.Empty; }
        catch (UnauthorizedAccessException) { return string.Empty; }
    }

    // every executable mapping of the process, by library, sorted by address
    internal sealed class CodeMap
    {
        private readonly List<CodeRange> _ranges;

        private CodeMap(List<CodeRange> ranges) => _ranges = ranges;

        public int Count => _ranges.Count;

        public static CodeMap Read()
        {
            var ranges = new List<CodeRange>();
            string maps;
            try
            {
                maps = File.ReadAllText("/proc/self/maps");
            }
            catch (Exception)
            {
                return new CodeMap(ranges);
            }
            foreach (string line in maps.Split('\n'))
            {
                if (Parse(line) is { } range)
                    ranges.Add(range);
            }
            ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
            return new CodeMap(ranges);
        }

        internal static CodeRange? Parse(string line)
        {
            string[] fields = line.Split(' ', 6, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 5 || fields[1].Length < 3 || fields[1][2] != 'x')
                return null;
            int dash = fields[0].IndexOf('-');
            if (dash <= 0
                || !ulong.TryParse(fields[0][..dash], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong start)
                || !ulong.TryParse(fields[0][(dash + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong end)
                || !ulong.TryParse(fields[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong offset))
                return null;
            string path = fields.Length > 5 ? fields[5].Trim() : string.Empty;
            return new CodeRange(start, end, offset, NameOf(path));
        }

        private static string NameOf(string path)
        {
            if (path.Length == 0)
                return "generated code";
            if (path.StartsWith('['))
                return path;
            const string Deleted = " (deleted)";
            if (path.EndsWith(Deleted, StringComparison.Ordinal))
                path = path[..^Deleted.Length];
            string name = Path.GetFileName(path);
            // the runtime maps jitted code twice through a memfd so it is never writable and runnable at once
            return name.StartsWith("memfd:doublemapper", StringComparison.Ordinal) ? "managed code" : name;
        }

        public bool TryFind(ulong address, out CodeRange range)
        {
            int low = 0, high = _ranges.Count - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                var candidate = _ranges[middle];
                if (address < candidate.Start)
                    high = middle - 1;
                else if (address >= candidate.End)
                    low = middle + 1;
                else
                {
                    range = candidate;
                    return true;
                }
            }
            range = default;
            return false;
        }

        public string Name(ulong address) => TryFind(address, out var range) ? range.Describe(address) : "unmapped code";
    }

    internal readonly record struct CodeRange(ulong Start, ulong End, ulong FileOffset, string Name)
    {
        // the file offset of the address, what a symbol tool wants for a shared library
        public string Describe(ulong address)
            => Name is "generated code" or "managed code" || Name.StartsWith('[')
                ? Name
                : $"{Name}+0x{(address - Start + FileOffset).ToString("x", CultureInfo.InvariantCulture)}";
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int getpeername(int socket, byte* address, uint* length);

    [DllImport("libc", SetLastError = true)]
    private static extern int getsockopt(int socket, int level, int option, void* value, uint* length);
}
