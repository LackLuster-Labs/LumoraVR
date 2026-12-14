// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Components.Utility;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// session clock matches across peers, so the anchor crosses the wire raw, no re-base -xlinka
public class SyncTimeAnchor : ConflictingSyncElement, ISyncMemberCopy
{
    private double _anchor;
    private bool _set;

    public event Action<SyncTimeAnchor>? OnAnchorChange;

    private double NowSeconds => UtilityClock.Seconds(World);

    // session-clock seconds. unset reads as now, so Elapsed is zero, not the whole session clock
    public double Anchor
    {
        get => _set ? _anchor : NowSeconds;
        set => InternalSetState(value, true);
    }

    public bool IsSet => _set;

    // seconds since anchor with negative values for scheduled future starts - xlinka
    public double Elapsed => ElapsedAt(NowSeconds);

    public double ElapsedAt(double sessionSeconds) => _set ? sessionSeconds - _anchor : 0.0;

    public bool HasElapsed(double seconds) => _set && Elapsed >= seconds;

    // seconds until Elapsed reaches span, floored at zero
    public double Remaining(double span)
    {
        if (!_set)
            return span;
        double left = span - Elapsed;
        return left > 0.0 ? left : 0.0;
    }

    public void SetNow() => InternalSetState(NowSeconds, true);

    public void SetIn(double seconds) => InternalSetState(NowSeconds + seconds, true);

    public void Clear() => InternalSetState(0.0, false);

    private void InternalSetState(double anchor, bool set, bool sync = true, bool change = true)
    {
        if (!double.IsFinite(anchor))
            anchor = 0.0;

        if (!BeginModification(throwOnError: false))
            return;

        _anchor = anchor;
        _set = set;

        if (sync)
            InvalidateSyncElement();

        if (change)
        {
            BlockModification();
            WasChanged = true;
            try
            {
                OnAnchorChange?.Invoke(this);
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"SyncTimeAnchor: anchor change handler threw: {ex}");
            }
            UnblockModification();
        }

        EndModification();
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write(_set);
        writer.Write(_anchor);
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        bool set = reader.ReadBoolean();
        double anchor = reader.ReadDouble();
        InternalSetState(anchor, set, sync: false);
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
        => InternalEncodeFull(writer, outboundMessage);

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
        => InternalDecodeFull(reader, inboundMessage);

    protected override void InternalClearDirty()
    {
    }

    // saves elapsed not the instant, a restored instant counts time on disk and expires cooldowns. re-anchors on load -xlinka

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Set", _set);
        dictionary.Add("Elapsed", _set ? Elapsed : 0.0);
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        bool set = dictionary.ExtractOrDefault("Set", false);
        double elapsed = dictionary.ExtractOrDefault("Elapsed", 0.0);
        InternalSetState(NowSeconds - elapsed, set, sync: LoadReplicates, change: false);
    }

    // two plain values, no sync member, so the duplication walk cant reach them
    // the ELAPSED span carries over so a copied cooldown stays as far through
    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not SyncTimeAnchor other || ReferenceEquals(other, this))
            return;
        InternalSetState(other._anchor, other._set);
    }

    public override void Dispose()
    {
        OnAnchorChange = null;
        base.Dispose();
    }

    public override string ToString() => _set ? $"{Elapsed:0.###}s ago" : "<unset>";
}
