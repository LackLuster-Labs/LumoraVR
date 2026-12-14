// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Assimp;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

// companions must be relative read-only files beneath the model directory without links, bounded by per-file and total byte limits
// no directory means model bytes only and refused companions do not abort import - xlinka
internal sealed class ModelFileAccess : IOSystem
{
    public const long MaxFileBytes = 512L * 1024 * 1024;
    public const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;

    private readonly long _maxFile;
    private readonly long _maxTotal;

    private readonly byte[] _main;
    private readonly string? _folder;
    private long _served;

    public string MainName { get; }

    // parser asks for the file by mainName and picks the format off its extension, so no folder
    public ModelFileAccess(byte[] main, string mainName, string? folder, long maxFile = MaxFileBytes, long maxTotal = MaxTotalBytes)
    {
        _main = main;
        _maxFile = maxFile;
        _maxTotal = maxTotal;
        MainName = PlainName(Path.GetFileName(mainName));
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
        {
            var full = Path.GetFullPath(folder);
            _folder = full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
        }
    }

    public override IOStream OpenFile(string pathToFile, FileIOMode fileMode)
    {
        if (fileMode is not (FileIOMode.Read or FileIOMode.ReadBinary or FileIOMode.ReadText))
            return Refuse(pathToFile, "not a read");

        string name = Clean(pathToFile);
        if (string.Equals(name, MainName, StringComparison.OrdinalIgnoreCase))
            return new ReadStream(pathToFile, fileMode, new MemoryStream(_main, writable: false));

        if (_folder == null)
            return Refuse(pathToFile, "the model has no folder");
        name = Ungarbled(name);
        if (name.Length == 0 || name.StartsWith('/') || name.Contains(':') || Path.IsPathRooted(name))
            return Refuse(pathToFile, "not a path inside the model's folder");
        foreach (var part in name.Split('/'))
        {
            if (part == "..")
                return Refuse(pathToFile, "climbs out of the model's folder");
        }

        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(_folder, name.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception)
        {
            return Refuse(pathToFile, "not a path");
        }
        if (!full.StartsWith(_folder, StringComparison.OrdinalIgnoreCase))
            return Refuse(pathToFile, "outside the model's folder");

        var info = new FileInfo(full);
        if (!info.Exists)
            return Refuse(pathToFile, "not there", quiet: true);
        if (ThroughLink(info))
            return Refuse(pathToFile, "reached through a link");
        if (info.Length > _maxFile || _served + info.Length > _maxTotal)
            return Refuse(pathToFile, $"too big ({info.Length / (1024 * 1024)} MB)");

        try
        {
            var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            _served += info.Length;
            return new ReadStream(pathToFile, fileMode, stream);
        }
        catch (Exception ex)
        {
            return Refuse(pathToFile, ex.Message);
        }
    }

    // normalizes the parsers spelling, one separator style and the "./" or ".\\" it prefixes to sibling names
    // stripped
    // a rooted path without that prefix stays rooted and gets refused
    private static string Clean(string path)
    {
        var name = (path ?? string.Empty).Replace('\\', '/');
        while (name.StartsWith("./", StringComparison.Ordinal))
            name = name.Substring(2).TrimStart('/');
        return name;
    }

    // Assimp returns UTF-8 filenames decoded as ANSI on Windows
    // use a plain main filename and apply the same decode when matching companions - xlinka
    private static string PlainName(string name)
    {
        foreach (char c in name)
            if (c < 0x20 || c > 0x7E)
                return "model" + Path.GetExtension(name);
        return name;
    }

    private Dictionary<string, string>? _garbled;
    private const int MostScanned = 4096;

    private string Ungarbled(string name)
    {
        bool plain = true;
        foreach (char c in name)
            if (c > 0x7E)
                plain = false;
        if (plain || _folder == null)
            return name;
        if (_garbled == null)
        {
            _garbled = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 4,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
                };
                int seen = 0;
                foreach (var file in Directory.EnumerateFiles(_folder, "*", options))
                {
                    if (++seen > MostScanned)
                        break;
                    var relative = Path.GetRelativePath(_folder, file).Replace('\\', '/');
                    var garbled = Garble(relative);
                    if (!string.Equals(garbled, relative, StringComparison.Ordinal))
                        _garbled.TryAdd(garbled, relative);
                }
            }
            catch (Exception)
            {
            }
        }
        return _garbled.TryGetValue(name, out var real) ? real : name;
    }

    private static string Garble(string text)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text + "\0");
        var at = System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes.Length);
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, at, bytes.Length);
            return System.Runtime.InteropServices.Marshal.PtrToStringAnsi(at) ?? text;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(at);
        }
    }

    // true if the file or any folder between it and the model's folder is a link
    private bool ThroughLink(FileInfo info)
    {
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            return true;
        for (var dir = info.Directory; dir != null; dir = dir.Parent)
        {
            var path = dir.FullName.EndsWith(Path.DirectorySeparatorChar) ? dir.FullName : dir.FullName + Path.DirectorySeparatorChar;
            if (path.Length <= _folder!.Length)
                break;
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                return true;
        }
        return false;
    }

    // parser retries a missing companion under several spellings, log each refusal once and give up after a few
    private readonly HashSet<string> _said = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxSaid = 4;

    private IOStream Refuse(string path, string why, bool quiet = false)
    {
        if (!quiet && _said.Count < MaxSaid && _said.Add(Clean(path)))
            Logger.Warn($"ModelFileAccess: '{MainName}' asked for '{path}', refused: {why}");
        return null!;
    }

    private sealed class ReadStream : IOStream
    {
        private readonly Stream _stream;

        public ReadStream(string path, FileIOMode mode, Stream stream) : base(path, mode)
        {
            _stream = stream;
        }

        public override bool IsValid => _stream.CanRead;

        public override long Read(byte[] dataRead, long count)
        {
            int want = (int)System.Math.Min(count, dataRead.Length);
            int total = 0;
            while (total < want)
            {
                int got = _stream.Read(dataRead, total, want - total);
                if (got <= 0)
                    break;
                total += got;
            }
            return total;
        }

        public override long Write(byte[] dataToWrite, long count) => 0;

        public override ReturnCode Seek(long offset, Origin seekOrigin)
        {
            long target = seekOrigin switch
            {
                Origin.Set => offset,
                Origin.Current => _stream.Position + offset,
                _ => _stream.Length + offset,
            };
            if (target < 0 || target > _stream.Length)
                return ReturnCode.Failure;
            _stream.Position = target;
            return ReturnCode.Success;
        }

        public override long GetPosition() => _stream.Position;

        public override long GetFileSize() => _stream.Length;

        public override void Flush() { }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _stream.Dispose();
            base.Dispose(disposing);
        }
    }
}
