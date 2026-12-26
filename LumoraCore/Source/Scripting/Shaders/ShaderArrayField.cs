// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// an array property as one list. a write fills it from the first entry and zeroes whatever the list doesnt reach, the
// entry count follows the shader and never the list
internal sealed class ShaderArrayField<T> : IField<ScriptList<T>>, IFieldView
{
    private readonly ShaderUniformParam _param;
    // a read makes its list outside any graph, so it counts against this instead
    private readonly ScriptCollectionBudget _loose = new();
    private Action<IChangeable>? _changed;
    private Action<IChangeable>? _entryChanged;
    private SyncListElementsEvent<Sync<float4>>? _added;
    private SyncListElementsEvent<Sync<float4>>? _removing;

    public ShaderArrayField(ShaderUniformParam param)
    {
        _param = param;
    }

    public ShaderUniformParam Param => _param;

    SyncElement IFieldView.Member => _param.Elements;

    IWorldElement IFieldView.Owner => _param;

    public static int Count(ShaderUniformParam param) => System.Math.Min(param.ArraySize.Value, param.Elements.Count);

    public static float4 Entry(ScriptList<T>? list, int index, bool threeNumbers)
        => list != null && index < list.Count ? ShaderPropertyLanes.Write(float4.Zero, list.Items[index], threeNumbers) : float4.Zero;

    public ScriptList<T> Value
    {
        get
        {
            var list = new ScriptList<T>(_loose);
            bool three = ShaderPropertyLanes.IsThreeNumbers(_param);
            for (int i = 0, count = Count(_param); i < count; i++)
                list.Add(ShaderPropertyLanes.Read<T>(_param.Elements[i], three));
            return list;
        }
        set
        {
            bool three = ShaderPropertyLanes.IsThreeNumbers(_param);
            var entries = _param.Elements;
            for (int i = 0, count = Count(_param); i < count; i++)
            {
                var next = Entry(value, i, three);
                if (entries[i] != next)
                    entries[i] = next;
            }
        }
    }

    public object BoxedValue
    {
        get => Value;
        set => Value = (value as ScriptList<T>)!;
    }

    public Type ValueType => typeof(ScriptList<T>);

    public bool CanWrite => _param.Elements.AllowsConfigWrite;

    // a list never says when one of its entries changes, so every entry gets heard on its own
    public event Action<IChangeable> Changed
    {
        add
        {
            _changed += value;
            if (_entryChanged == null)
                Listen();
        }
        remove
        {
            _changed -= value;
            if (_changed == null && _entryChanged != null)
                StopListening();
        }
    }

    private void Listen()
    {
        _entryChanged = _ => _changed?.Invoke(this);
        _added = (list, index, count) =>
        {
            for (int i = 0; i < count; i++)
                ((IChangeable)list[index + i]).Changed += _entryChanged;
            _changed?.Invoke(this);
        };
        _removing = (list, index, count) =>
        {
            for (int i = 0; i < count; i++)
                ((IChangeable)list[index + i]).Changed -= _entryChanged;
            _changed?.Invoke(this);
        };
        var entries = _param.Elements;
        for (int i = 0; i < entries.Count; i++)
            ((IChangeable)entries.GetElement(i)).Changed += _entryChanged;
        entries.ElementsAdded += _added;
        entries.ElementsRemoving += _removing;
    }

    private void StopListening()
    {
        var entries = _param.Elements;
        entries.ElementsAdded -= _added;
        entries.ElementsRemoving -= _removing;
        for (int i = 0; i < entries.Count; i++)
            ((IChangeable)entries.GetElement(i)).Changed -= _entryChanged;
        _entryChanged = null;
        _added = null;
        _removing = null;
    }

    public World World => _param.World;

    public RefID ReferenceID => _param.ReferenceID;

    public bool IsInitialized => _param.IsInitialized;

    public bool IsDestroyed => _param.IsDestroyed || _param.Elements.IsDestroyed || !ShaderPropertyLanes.FitsEntries(typeof(T), _param);

    public bool IsPersistent => _param.IsPersistent;

    public bool IsLocalElement => _param.IsLocalElement;

    public string ParentHierarchyToString() => _param.ParentHierarchyToString();

    public bool IsInInitPhase => _param.Elements.IsInInitPhase;

    public void EndInitPhase()
    {
    }

    public bool IsLinked => _param.Elements.IsLinked;

    public bool IsDriven => _param.Elements.IsDriven;

    public bool IsHooked => _param.Elements.IsHooked;

    public ILinkRef? ActiveLink => _param.Elements.ActiveLink;

    public ILinkRef? DirectLink => _param.Elements.DirectLink;

    public ILinkRef? InheritedLink => _param.Elements.InheritedLink;

    public IEnumerable<ILinkable>? LinkableChildren => null;

    // drives go on the entries one by one through ScriptShaderArrayDrive, never on this
    public void Link(ILinkRef link) => throw new InvalidOperationException("a shader array is linked through its entries");

    public void InheritLink(ILinkRef link) => throw new InvalidOperationException("a shader array is linked through its entries");

    public void ReleaseLink(ILinkRef link)
    {
    }

    public void ReleaseInheritedLink(ILinkRef link)
    {
    }

    public override string ToString() => _param.Name.Value ?? "property";
}
