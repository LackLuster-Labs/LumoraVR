// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

public abstract class FieldCurveSource : ICurveSource
{
    protected readonly Component Owner;
    private readonly string _member;
    private readonly CurveTrackInfo[] _tracks;

    protected FieldCurveSource(Component owner, string member, string[] channels, bool whole)
    {
        Owner = owner;
        _member = Spaced(member);
        _tracks = new[]
        {
            new CurveTrackInfo
            {
                Group = OwnerName(owner),
                Name = _member,
                Channels = channels,
                Whole = whole,
                AllowHold = false,
                AllowSmooth = false,
            },
        };
    }

    // value with no points at all
    protected abstract float EmptyValue { get; }

    protected abstract SyncElement ListElement { get; }

    protected abstract List<CurveKeyRow> ReadRows();

    protected abstract void WriteRows(IReadOnlyList<CurveKeyRow> rows);

    protected abstract long Hash();

    public LocaleText Title => LocaleText.Plain($"{OwnerName(Owner)} · {_member}");

    private static string OwnerName(Component owner)
    {
        string name = owner.Slot?.Name.Value ?? "";
        return string.IsNullOrWhiteSpace(name) ? owner.GetType().Name : name;
    }

    // "GravityCurve" -> "Gravity curve".
    private static string Spaced(string member)
    {
        var text = new System.Text.StringBuilder(member.Length + 4);
        for (int i = 0; i < member.Length; i++)
        {
            char c = member[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(member[i - 1]))
            {
                text.Append(' ');
                c = char.ToLowerInvariant(c);
            }
            text.Append(c);
        }
        return text.ToString();
    }

    public bool IsAlive => !Owner.IsDestroyed && !ListElement.IsDestroyed;

    public bool IsReady => IsAlive;

    public long Version => IsAlive ? Hash() : 0;

    public bool CanEdit => IsAlive && !ListElement.IsConfigLocked;

    public LocaleText ReadOnlyReason => !IsAlive ? CurvesLocale.FieldGone : ListElement.IsConfigLocked ? CurvesLocale.FieldHostConfigured : LocaleText.Empty;

    public IReadOnlyList<CurveTrackInfo> Tracks => _tracks;

    public float Duration => 1f;

    public bool FixedTimeRange => true;

    public float SnapStep => 0.05f;

    public List<CurveKeyRow> ReadKeys(int track)
    {
        var rows = IsAlive ? ReadRows() : new List<CurveKeyRow>();
        rows.Sort((a, b) => a.Time.CompareTo(b.Time));
        return rows;
    }

    public ICurveSampler CreateSampler(int track, IReadOnlyList<CurveKeyRow> rows)
        => new LinearRowSampler(rows, _tracks[0].Channels.Length, EmptyValue);

    public void Preview(int track, IReadOnlyList<CurveKeyRow> rows)
    {
        if (!CanEdit)
            return;
        try
        {
            WriteRows(rows);
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Commit(int track, IReadOnlyList<CurveKeyRow> before, IReadOnlyList<CurveKeyRow> after, LocaleText step, Action<LocaleText> report)
    {
        if (!CanEdit)
        {
            report(ReadOnlyReason);
            return;
        }
        try
        {
            WriteRows(after);
        }
        catch (UnauthorizedAccessException)
        {
            report(CurvesLocale.FieldNotAllowed);
            return;
        }
        InspectorUndo.Record(Owner, new FieldCurveUndoBatch(this, before, after, step));
        report(LocaleText.Empty);
    }

    internal bool Restore(IReadOnlyList<CurveKeyRow> rows)
    {
        if (!CanEdit)
            return false;
        try
        {
            WriteRows(rows);
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"FieldCurveSource: undo on {Title.Fallback} refused: {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
    }

    protected static long Mix(long hash, float value) => unchecked(hash * 31 + BitConverter.SingleToInt32Bits(value));
}
