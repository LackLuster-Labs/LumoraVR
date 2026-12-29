// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// type swap destroys the old child and takes a fresh RefID, a peer holding the old one mustnt reinterpret it
// INSTANTIATION IS GATED. type names come from saves and peers so check before constructing -xlinka
public class SyncVariant : ConflictingSyncElement, ISyncMemberCopy
{
    private SyncElement? _element;

    public SyncElement? Element => _element;

    public bool IsNull => _element == null;

    public event Action<SyncVariant>? ElementChanged;

    // a different type replaces the child, null clears it
    public Type? ElementType
    {
        get => _element?.GetType();
        set
        {
            if (value == ElementType)
                return;
            if (value == null)
            {
                InternalSetElement(null);
                return;
            }
            if (!IsSupportedElementType(value))
                throw new ArgumentException($"{value} is not a usable sync element type", nameof(value));
            InternalCreateElement(RefID.Null, value);
        }
    }

    // concrete constructible SyncElement only. a Worker like a component or slot must never be reachable from here
    public static bool IsSupportedElementType(Type? type)
        => type != null
        && !type.IsAbstract
        && !type.IsGenericTypeDefinition
        && typeof(SyncElement).IsAssignableFrom(type)
        && type.GetConstructor(Type.EmptyTypes) != null;

    public void SetNull() => ElementType = null;

    // TYPED ACCESS
    // setIfDifferent false only inspects, null then means another type is held not empty

    public Sync<T>? AsField<T>(bool setIfDifferent = true)
    {
        if (setIfDifferent)
            ElementType = typeof(Sync<T>);
        return _element as Sync<T>;
    }

    public SyncRef<T>? AsRef<T>(bool setIfDifferent = true) where T : class, IWorldElement
    {
        if (setIfDifferent)
            ElementType = typeof(SyncRef<T>);
        return _element as SyncRef<T>;
    }

    public SyncList<T>? AsList<T>(bool setIfDifferent = true) where T : SyncElement, new()
    {
        if (setIfDifferent)
            ElementType = typeof(SyncList<T>);
        return _element as SyncList<T>;
    }

    public SyncArray<T>? AsArray<T>(bool setIfDifferent = true)
    {
        if (setIfDifferent)
            ElementType = typeof(SyncArray<T>);
        return _element as SyncArray<T>;
    }

    public SyncFieldList<T>? AsFieldList<T>(bool setIfDifferent = true)
    {
        if (setIfDifferent)
            ElementType = typeof(SyncFieldList<T>);
        return _element as SyncFieldList<T>;
    }

    public SyncList<SyncVariant>? AsVariantList(bool setIfDifferent = true)
    {
        if (setIfDifferent)
            ElementType = typeof(SyncList<SyncVariant>);
        return _element as SyncList<SyncVariant>;
    }

    public SyncElementDictionary<string, SyncVariant>? AsVariantDictionary(bool setIfDifferent = true)
    {
        if (setIfDifferent)
            ElementType = typeof(SyncElementDictionary<string, SyncVariant>);
        return _element as SyncElementDictionary<string, SyncVariant>;
    }

    public IField? AsGenericField() => _element as IField;

    public T GetValue<T>(bool setIfDifferent = true) => AsField<T>(setIfDifferent) is { } field ? field.Value : default!;

    public bool TryGetValue<T>(out T value)
    {
        if (AsField<T>(setIfDifferent: false) is { } field)
        {
            value = field.Value;
            return true;
        }
        value = default!;
        return false;
    }

    public void SetValue<T>(T value, bool setIfDifferent = true)
    {
        var field = AsField<T>(setIfDifferent);
        if (field != null)
            field.Value = value;
    }

    private SyncElement InternalCreateElement(RefID id, Type elementType, bool sync = true, bool change = true)
    {
        SyncElement element;
        using (World.ReferenceController.ElementAllocationScope(id, IsLocalElement))
        {
            element = (SyncElement)Activator.CreateInstance(elementType)!;
            element.Initialize(World, this);
        }

        InternalSetElement(element, sync, change);
        return element;
    }

    private void InternalSetElement(SyncElement? element, bool sync = true, bool change = true)
    {
        if (!IsLoading && !IsInInitPhase)
        {
            AuthorizeDataModelMutation(
                DataModelPermissionAction.Write | DataModelPermissionAction.Create,
                DataModelPermissionSurface.SyncElement);
        }

        BeginModification();

        var previous = _element;
        bool trashPrevious = false;
        _element = element;

        if (IsInInitPhase)
        {
            if (element != null)
                RegisterNewInitializable(element);
        }
        else
        {
            if (element != null && element.IsInInitPhase)
                element.EndInitPhase();

            if (sync && GenerateSyncData)
            {
                // a peer missing the previous child resolves a delta against nothing, keep it recoverable till the
                // swap is confirmed
                trashPrevious = !IsSyncDirty;
                InvalidateSyncElement();
            }
        }

        BlockModification();
        if (change)
        {
            try
            {
                ElementChanged?.Invoke(this);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Exception running ElementChanged on {this.ParentHierarchyToString()}:\n{ex}");
            }
        }
        UnblockModification();

        if (previous != null)
        {
            if (trashPrevious)
                World.ReferenceController.MoveToTrash(previous, World.SyncTick);
            else
                previous.Dispose();
        }

        EndModification();
    }

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not SyncVariant other || ReferenceEquals(other, this))
            return;

        ElementType = other.ElementType;
        if (_element != null && other._element != null)
            copyChild(other._element, _element);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        if (_element == null)
        {
            writer.Write7BitEncoded((ulong)RefID.Null);
            return;
        }
        writer.Write7BitEncoded((ulong)_element.ReferenceID);
        World.Workers.EncodeType(writer, _element.GetType());
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        var id = new RefID(reader.Read7BitEncoded());
        if (id == RefID.Null)
        {
            InternalSetElement(null, sync: false);
            return;
        }

        var elementType = World.Workers.DecodeType(reader);
        if (!IsSupportedElementType(elementType))
        {
            LumoraLogger.Error($"SyncVariant {ReferenceID}: refusing element type '{elementType?.FullName ?? "<unresolved>"}' from the network.");
            InternalSetElement(null, sync: false);
            return;
        }

        var tick = inboundMessage is ConfirmationMessage confirm ? confirm.ConfirmTime : World.SyncTick;
        if (World.ReferenceController.TryRetrieveFromTrash(tick, id) is SyncElement restored && restored.GetType() == elementType)
        {
            InternalSetElement(restored, sync: false);
            return;
        }

        InternalCreateElement(id, elementType, sync: false);
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        InternalEncodeFull(writer, outboundMessage);
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        InternalDecodeFull(reader, inboundMessage);
    }

    // a remote swap builds the new child at the id in the record, so that id must be in the sender's byte
    // clearing, or naming the child already held, creates nothing -xlinka
    public override MessageValidity Validate(BinaryMessageBatch syncMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        var validity = base.Validate(syncMessage, reader, rules);
        if (validity != MessageValidity.Valid || World?.IsAuthority != true)
            return validity;

        long position = reader.BaseStream.CanSeek ? reader.BaseStream.Position : -1;
        try
        {
            var id = new RefID(reader.Read7BitEncoded());
            if (id == RefID.Null || (_element != null && id == _element.ReferenceID))
                return MessageValidity.Valid;

            return IsCreatableBySender(syncMessage.SenderUser, id) ? MessageValidity.Valid : MessageValidity.Conflict;
        }
        catch
        {
            return MessageValidity.Conflict;
        }
        finally
        {
            if (position >= 0)
                reader.BaseStream.Position = position;
        }
    }

    protected override void InternalClearDirty()
    {
    }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Type", new DataTreeValue(_element?.GetType().FullName));
        if (_element != null)
            dictionary.Add("Data", _element.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;

        string? typeName = dictionary.TryGetNode("Type") is DataTreeValue { IsNull: false } value
            ? value.Extract<string>()
            : null;

        if (string.IsNullOrEmpty(typeName))
        {
            InternalSetElement(null, sync: LoadReplicates);
            return;
        }

        WorkerManager.TryGetType(typeName!, out var elementType);
        if (!IsSupportedElementType(elementType))
        {
            LumoraLogger.Error($"SyncVariant {ReferenceID}: saved element type '{typeName}' is not a usable sync element, loading empty.");
            InternalSetElement(null, sync: LoadReplicates);
            return;
        }

        var element = InternalCreateElement(RefID.Null, elementType, sync: LoadReplicates);
        if (dictionary.TryGetNode("Data") is { } data)
            element.Load(data, control);
    }

    // RAW DATA TREE BRIDGE
    // conversion not preservation, data that has to come back byte-for-byte belongs in a SyncRawData -xlinka

    public DataTreeNode ToRawDataTreeNode()
    {
        switch (_element)
        {
            case null:
                return new DataTreeValue((IConvertible?)null);

            case IField<Uri> url:
                return new DataTreeValue(url.Value);

            case IField<string> text:
                return new DataTreeValue(text.Value);

            case IField field:
                return new DataTreeValue(field.BoxedValue as IConvertible);

            case SyncList<SyncVariant> list:
                {
                    var node = new DataTreeList();
                    foreach (var child in list)
                        node.Add(child.ToRawDataTreeNode());
                    return node;
                }

            case SyncElementDictionary<string, SyncVariant> dictionary:
                {
                    var node = new DataTreeDictionary();
                    foreach (var (key, child) in dictionary)
                        node.Add(key, child.ToRawDataTreeNode());
                    return node;
                }

            default:
                throw new NotSupportedException($"SyncVariant holds a {_element.GetType()}, which has no data tree form.");
        }
    }

    public void FromRawDataTreeNode(DataTreeNode node)
    {
        switch (node)
        {
            case DataTreeValue { IsNull: true }:
            case null:
                SetNull();
                return;

            case DataTreeValue { IsUrl: true } url:
                SetValue(url.ExtractUrl());
                return;

            case DataTreeValue value:
                {
                    // stored strings carry the format's '@' escaping, so read through Extract, not the raw value
                    if (value.Value is string)
                    {
                        SetValue(value.Extract<string>());
                        return;
                    }
                    ElementType = typeof(Sync<>).MakeGenericType(value.Value!.GetType());
                    ((IField)_element!).BoxedValue = value.Value;
                    return;
                }

            case DataTreeList list:
                {
                    var elements = AsVariantList()!;
                    elements.Clear();
                    foreach (var child in list.Children)
                        elements.Add().FromRawDataTreeNode(child);
                    return;
                }

            case DataTreeDictionary dictionary:
                {
                    var entries = AsVariantDictionary()!;
                    entries.Clear();
                    foreach (var (key, child) in dictionary.Children)
                        entries.Add(key).FromRawDataTreeNode(child);
                    return;
                }

            default:
                throw new NotSupportedException($"SyncVariant cannot take a {node.GetType()}.");
        }
    }

    public override object? GetValueAsObject() => _element?.GetValueAsObject();

    public override string ToString() => ElementType?.Name ?? "<null>";

    public override void Dispose()
    {
        ElementChanged = null;
        _element?.Dispose();
        _element = null;
        base.Dispose();
    }
}
