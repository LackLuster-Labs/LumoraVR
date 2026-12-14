// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.Variables;

// Cache changes arrive off-thread; compare versions and apply on the next world-thread change pass.
public abstract class CloudVariableLink<T> : Component, ICloudVariableLink
{
    // the definition owner's id, a dot and the subpath
    public readonly Sync<string> Path;

    Sync<string> ICloudVariableLink.PathField => Path;

    Sync<string>? ICloudVariableLink.OwnerField => OwnerField;

    Type ICloudVariableLink.ValueType => typeof(T);

    protected virtual Sync<string>? OwnerField => null;

    private CloudVariableEntry? _entry;
    private int _seen = -1;
    private int _generation = -1;

    protected CloudVariableLink()
    {
        Path = new Sync<string>(this, "");
    }

    public static bool IsValidGenericType => CloudVariableValues.Supports(typeof(T));

    // whose value, null for nobody
    protected abstract string? OwnerId { get; }

    protected abstract bool ShouldUpdate { get; }

    protected abstract void ValueUpdated(in CloudVariableView view);

    // soft = the variable changed, what the field holds stays till the new one is read
    protected abstract void ValueReset(bool soft);

    protected bool CanRead(in CloudVariableView view) => CloudVariables.CanRead(view, CloudVariables.PrivateSpace(World));

    protected bool CanWrite(in CloudVariableView view) => CloudVariables.CanWrite(view, CloudVariables.PrivateSpace(World));

    // pushes the value to the variable from this machine, false when not allowed or it doesn't fit
    protected bool Push(T value)
    {
        var cache = CloudVariables.Cache;
        var entry = _entry;
        if (cache == null || entry == null)
            return false;
        var view = cache.View(entry);
        if (!CanWrite(view))
            return false;
        string? text = CloudVariableValues.Format(value);
        return CloudVariableValues.Accepts(view.Definition!.VariableType, text) && cache.Set(entry, text);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        var cache = CloudVariables.Cache;
        bool update = cache != null && ShouldUpdate;
        string? path = update ? Path.Value : null;
        string? owner = update ? OwnerId : null;
        int generation = cache?.Generation ?? -1;
        if (_entry?.Path != path || _entry?.Owner != owner || _generation != generation)
        {
            Release();
            ValueReset(soft: true);
            _generation = generation;
            if (cache != null && !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(owner) && cache.Get(owner, path) is { } entry)
            {
                cache.Listen(entry);
                _entry = entry;
            }
        }
        if (!update)
            return;
        if (_entry == null)
        {
            ValueReset(soft: false);
            return;
        }
        var view = cache!.View(_entry);
        _seen = view.Version;
        if (CanRead(view))
            ValueUpdated(view);
        else
            ValueReset(soft: false);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var cache = CloudVariables.Cache;
        if (cache == null)
            return;
        if (cache.Generation != _generation || (_entry != null && _entry.Version != _seen))
            MarkChangeDirty();
    }

    public override void OnDestroy()
    {
        Release();
        base.OnDestroy();
    }

    private void Release()
    {
        if (_entry != null)
            CloudVariables.Cache?.Unlisten(_entry);
        _entry = null;
        _seen = -1;
    }
}
