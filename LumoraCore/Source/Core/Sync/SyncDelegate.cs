// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Reflection;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// duplication carries the method to the clone through this while the target RefID is remapped through ISyncRef
public interface ISyncDelegate
{
    string? MethodName { get; set; }
    Type? StaticType { get; }
    void SetMethod(string? method, Type? staticType);
    // target and method in one write, only when that method exists on the target with this field's signature and
    // may be bound from data. false writes nothing
    bool TryBind(IWorldElement target, string? method);
    bool CanBind(IWorldElement? target, string? method);
}

// the ISyncRef target takes part in duplication remapping, an action bound to a world element follows the clone, not the original
public class SyncDelegate<T> : SyncField<WorldDelegate>, IWorldElementReceiver, ISyncRef, ISyncDelegate where T : Delegate
{
    private T? _target;
    private IWorldElement? _targetElement;
    private bool _isPreassigned;
    private ReferenceState _state;

    public event Action<SyncDelegate<T>>? DelegateChanged;

    public event Action<SyncDelegate<T>>? MethodAvailable;

    static SyncDelegate()
    {
        if (!typeof(Delegate).IsAssignableFrom(typeof(T)))
        {
            throw new Exception($"{typeof(T)} is not a delegate");
        }
    }

    public SyncDelegate() : base()
    {
        _state = ReferenceState.Null;
    }

    public SyncDelegate(IWorldElement? owner, T? target = null) : base()
    {
        _state = ReferenceState.Null;
        if (target != null)
        {
            Target = target;
        }
    }

    public ReferenceState State
    {
        get
        {
            if (_state == ReferenceState.Available && _targetElement != null && _targetElement.IsDestroyed)
            {
                return ReferenceState.Removed;
            }
            return _state;
        }
        private set => _state = value;
    }

    public T? Target
    {
        get => _target;
        set
        {
            // before the equality check, an unresolved or invalid binding has no live delegate but still has a value
            if (value == null)
            {
                _isPreassigned = false;
                Value = default;
                return;
            }

            if (Equals(_target, value))
                return;

            if (value is not Delegate del)
                throw new ArgumentException("Target must be a delegate", nameof(value));

            var method = del.Method;
            var methodName = method.Name;
            WorldDelegate info;
            IWorldElement? targetElement = null;

            if (del.Target == null)
            {
                info = new WorldDelegate(RefID.Null, methodName, method.DeclaringType!);
            }
            else
            {
                targetElement = del.Target as IWorldElement ??
                                throw new ArgumentException("Delegate target must be a world element");

                if (targetElement.World != World)
                    throw new ArgumentException("That method lives in another world");

                info = new WorldDelegate(targetElement.ReferenceID, methodName, null!);
            }

            var keptTarget = _target;
            var keptElement = _targetElement;
            _target = value;
            _targetElement = targetElement;
            _isPreassigned = true;
            Value = info;
            _isPreassigned = false;
            // a write the field refused, driven or locked, leaves the old value, so the live binding goes back too
            if (!Same(Value, info))
            {
                _target = keptTarget;
                _targetElement = keptElement;
            }
        }
    }

    private static bool Same(in WorldDelegate a, in WorldDelegate b)
        => a.Target == b.Target && a.Method == b.Method && a.Type == b.Type;

    public WorldDelegate DelegateInfo => Value;

    public bool IsNull => State == ReferenceState.Null;
    public bool IsAvailable => State == ReferenceState.Available;

    public string? MethodName
    {
        get => Value.Method;
        set
        {
            if (Value.Method == value)
                return;

            var updated = new WorldDelegate(Value.Target, value ?? string.Empty, Value.Type);
            Value = updated;
        }
    }

    public void Clear() => Target = null;

    RefID ISyncRef.Value
    {
        get => Value.Target;
        set => Value = new WorldDelegate(value, Value.Method, Value.Type);
    }

    IWorldElement ISyncRef.Target
    {
        get => _targetElement!;
        set => Value = new WorldDelegate(value?.ReferenceID ?? RefID.Null, Value.Method, Value.Type);
    }

    // unfiltered target, same as RawTarget on a plain ref -xlinka
    IWorldElement ISyncRef.RawTarget => _targetElement!;

    Type ISyncRef.TargetType => typeof(IWorldElement);

    // a new target keeps the method only when the target has it with this signature, otherwise nothing is written
    // and the binding stays as it was
    bool ISyncRef.TrySet(IWorldElement target)
    {
        if (target == null)
        {
            Clear();
            return true;
        }
        return TryBind(target, Value.Method);
    }

    public bool CanBind(IWorldElement? target, string? method)
        => target is { IsDestroyed: false } && ReferenceEquals(target.World, World)
           && CreateDelegate(target.GetType(), method, target, quiet: true) != null;

    public bool TryBind(IWorldElement target, string? method)
    {
        if (target is not { IsDestroyed: false } || !ReferenceEquals(target.World, World))
            return false;
        var bound = CreateDelegate(target.GetType(), method, target, quiet: true);
        if (bound == null)
            return false;
        Target = bound;
        return true;
    }

    Type? ISyncDelegate.StaticType => Value.Type;

    void ISyncDelegate.SetMethod(string? method, Type? staticType)
    {
        Value = new WorldDelegate(Value.Target, method ?? string.Empty, staticType!);
    }

    public bool TrySet(Delegate? target)
    {
        if (target == null)
        {
            Clear();
            return true;
        }
        if (target is T typed)
        {
            Target = typed;
            return true;
        }
        return false;
    }

    public void OnWorldElementAvailable(IWorldElement element)
    {
        if (element == null || element.ReferenceID != Value.Target || IsAvailable)
            return;

        ResolveInstanceDelegate(element);
    }

    public void Invoke(params object?[]? args)
    {
        _target?.DynamicInvoke(args);
    }

    protected override void ValueChanged()
    {
        if (!_isPreassigned)
        {
            _target = null;
            _targetElement = null;
        }

        var info = Value;

        if (info.Target == RefID.Null)
        {
            if (string.IsNullOrEmpty(info.Method) || info.Type == null)
            {
                State = ReferenceState.Null;
                base.ValueChanged();
                DelegateChanged?.Invoke(this);
                return;
            }

            var del = CreateDelegate(info.Type, info.Method, null);
            if (del != null)
            {
                _target = del;
                State = ReferenceState.Available;
                base.ValueChanged();
                DelegateChanged?.Invoke(this);
                MethodAvailable?.Invoke(this);
            }
            else
            {
                State = ReferenceState.Invalid;
                base.ValueChanged();
                DelegateChanged?.Invoke(this);
            }
            return;
        }

        if (_isPreassigned && _target != null)
        {
            // target already cached from preassignment
            State = ReferenceState.Available;
            base.ValueChanged();
            DelegateChanged?.Invoke(this);
            MethodAvailable?.Invoke(this);
            return;
        }

        State = ReferenceState.Waiting;
        World?.ReferenceController?.RequestObject(info.Target, this);
        base.ValueChanged();
        DelegateChanged?.Invoke(this);
    }

    private void ResolveInstanceDelegate(IWorldElement element)
    {
        var del = CreateDelegate(element.GetType(), Value.Method, element);
        if (del == null)
        {
            State = ReferenceState.Invalid;
            DelegateChanged?.Invoke(this);
            return;
        }

        _targetElement = element;
        _target = del;
        State = ReferenceState.Available;
        DelegateChanged?.Invoke(this);
        MethodAvailable?.Invoke(this);
    }

    // quiet for probes like a dropped slot trying each component, a miss there is no news
    private T? CreateDelegate(Type? declaringType, string? methodName, object? target, bool quiet = false)
    {
        if (declaringType == null || string.IsNullOrEmpty(methodName))
            return null;

        // target came from data so require [SyncMethod], or crafted save/sync data can bind any same-named method
        // runtime SetAction never reaches here
        if (!IsBindingAllowed(declaringType, methodName))
        {
            if (!quiet)
                LumoraLogger.Warn($"SyncDelegate: refusing to bind '{declaringType.FullName}.{methodName}' from data - the handler is not marked [SyncMethod].");
            return null;
        }

        try
        {
            var created = target == null
                ? Delegate.CreateDelegate(typeof(T), declaringType, methodName, false)
                : Delegate.CreateDelegate(typeof(T), target, methodName, false);
            return created as T;
        }
        catch
        {
            return null;
        }
    }

    // worker types cache their allowed methods in init info, a non-worker type like a static helper reflects the
    // marker directly -xlinka
    private static bool IsBindingAllowed(Type declaringType, string methodName)
    {
        if (typeof(Worker).IsAssignableFrom(declaringType))
        {
            var info = WorkerInitializer.GetInitInfo(declaringType);
            return info.ListedMethodNameToIndex != null && info.ListedMethodNameToIndex.ContainsKey(methodName);
        }

        foreach (var method in declaringType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy))
        {
            if (method.Name == methodName && method.GetCustomAttribute<SyncMethodAttribute>() != null)
                return true;
        }
        return false;
    }

    public override DataTreeNode Save(SaveControl control)
    {
        var info = Value;
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Method", info.Method ?? string.Empty);
        dictionary.Add("Type", info.Type?.AssemblyQualifiedName ?? string.Empty);
        if (info.Target != RefID.Null)
            dictionary.Add("Target", control.SaveReference(info.Target));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        var method = dictionary.ExtractOrDefault("Method", string.Empty);
        var typeName = dictionary.ExtractOrDefault("Type", string.Empty);
        var type = string.IsNullOrEmpty(typeName) ? null : Type.GetType(typeName);
        // a type renamed since still resolves, by its full name without the assembly part -xlinka
        if (type == null && !string.IsNullOrEmpty(typeName) && WorkerManager.TryGetType(typeName.Split(',')[0].Trim(), out var renamed))
            type = renamed;
        // seed method and type first, the delegate rebinds when the target ref resolves
        ((ISyncDelegate)this).SetMethod(method, type);
        if (dictionary.TryGetNode("Target") is { } targetNode)
            control.RequestReference(targetNode, this);
    }

    public override object? GetValueAsObject() => Value;

    public override void Dispose()
    {
        _target = null;
        _targetElement = null;
        DelegateChanged = null;
        MethodAvailable = null;
        base.Dispose();
    }

    public override string ToString() => Value.Method ?? "null";
}
