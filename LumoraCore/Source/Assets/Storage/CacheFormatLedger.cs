// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Lumora.Core.Assets;

// which files in one cache folder were already opened and found in this build's format, so each is read once in its life
// a file written after Since came from a build with this format and never needs a look. a new format tag starts over
// lost or broken ledger = every older file gets looked at again, nothing worse
public sealed class CacheFormatLedger
{
    public const string FileName = ".formats";
    private const string Head = "lumora cache formats 1";

    private static readonly Dictionary<string, CacheFormatLedger> Open = new(StringComparer.Ordinal);

    private readonly string _path;
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private long _stamp;
    private bool _dirty;

    public string Tag { get; }
    public long Since { get; }
    public int Count => _names.Count;

    private CacheFormatLedger(string path, string tag, long since)
    {
        _path = path;
        Tag = tag;
        Since = since;
    }

    // the one kept from last time unless another instance wrote the file since
    public static CacheFormatLedger For(string folder, string tag)
    {
        var path = Path.Combine(folder, FileName);
        lock (Open)
        {
            if (Open.TryGetValue(path, out var kept) && kept.Tag == tag && kept._stamp == StampOf(path))
                return kept;
            var ledger = Read(path, tag) ?? Fresh(path, tag);
            Open[path] = ledger;
            return ledger;
        }
    }

    public bool Has(string name) => _names.Contains(name);

    public void Add(string name) => _dirty |= _names.Add(name);

    public void KeepOnly(Func<string, bool> keep) => _dirty |= _names.RemoveWhere(name => !keep(name)) > 0;

    public void SaveIfChanged()
    {
        if (!_dirty)
            return;
        Save();
    }

    // beside then moved, a crash mid-write leaves the old ledger or a stray temp the trim sweeps later
    private void Save()
    {
        var text = new StringBuilder(64 + _names.Count * 34);
        text.Append(Head).Append('\n');
        text.Append("tag ").Append(Tag).Append('\n');
        text.Append("since ").Append(Since).Append('\n');
        foreach (var name in _names)
            text.Append(name).Append('\n');
        string? temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, text.ToString());
            File.Move(temp, _path, overwrite: true);
            temp = null;
            _stamp = StampOf(_path);
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            if (temp != null)
            {
                try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static CacheFormatLedger Fresh(string path, string tag)
    {
        // anything this build wrote before the first trim got to it is still its own format
        var ledger = new CacheFormatLedger(path, tag, CacheUse.RunStartUtc.Ticks) { _dirty = true };
        ledger.Save();
        return ledger;
    }

    private static CacheFormatLedger? Read(string path, string tag)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            long stamp = StampOf(path);
            using var reader = new StreamReader(path, Encoding.UTF8);
            if (reader.ReadLine() != Head || reader.ReadLine() != "tag " + tag)
                return null;
            var since = reader.ReadLine();
            if (since == null || !since.StartsWith("since ", StringComparison.Ordinal)
                || !long.TryParse(since.AsSpan(6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long ticks)
                || ticks <= 0 || ticks > DateTime.UtcNow.Ticks)
                return null;
            var ledger = new CacheFormatLedger(path, tag, ticks) { _stamp = stamp };
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length > 0 && line.Length <= 255)
                    ledger._names.Add(line);
            }
            return ledger;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long StampOf(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
