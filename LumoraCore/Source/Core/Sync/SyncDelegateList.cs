// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

public class SyncDelegateList<T> : SyncElementList<SyncDelegate<T>>, IEnumerable<T?>, IEnumerable where T : Delegate
{
    public event Action<SyncDelegateList<T>>? OnChanged;

    public SyncDelegateList()
    {
        ElementsAdded += (list, idx, count) => OnChanged?.Invoke(this);
        ElementsRemoved += (list, idx, count) => OnChanged?.Invoke(this);
    }

    public SyncDelegateList(IWorldElement owner) : this()
    {
        if (owner?.World != null)
        {
            Initialize(owner.World, owner);
        }
    }

    // yields bound delegates, not the SyncDelegate elements. an unresolved target comes out null
    public new struct Enumerator : IEnumerator<T?>, IDisposable, IEnumerator
    {
        private SyncElementList<SyncDelegate<T>>.Enumerator _baseEnumerator;

        public T? Current => _baseEnumerator.Current.Target;

        object? IEnumerator.Current => Current;

        internal Enumerator(SyncElementList<SyncDelegate<T>>.Enumerator baseEnumerator)
        {
            _baseEnumerator = baseEnumerator;
        }

        public void Dispose() => _baseEnumerator.Dispose();

        public bool MoveNext() => _baseEnumerator.MoveNext();

        public void Reset() => _baseEnumerator.Reset();
    }

    public new T? this[int index]
    {
        get => GetElement(index).Target;
        set => GetElement(index).Target = value;
    }

    public void Add(T? target)
    {
        Add().Target = target;
    }

    public void Insert(int index, T? target)
    {
        Insert(index).Target = target;
    }

    public int IndexOf(T? target) => FindIndex(entry => Equals(entry.Target, target));

    public bool Contains(T? target) => IndexOf(target) >= 0;

    public bool Remove(T? target)
    {
        int index = IndexOf(target);
        if (index < 0)
            return false;
        RemoveAt(index);
        return true;
    }

    public int RemoveAll(T? target) => RemoveAll(entry => Equals(entry.Target, target));

    public SyncDelegate<T> GetDelegate(int index) => GetElement(index);

    // resolved entries only. a throwing handler gets logged per entry and the rest still run
    public void InvokeAll(params object?[]? args)
    {
        foreach (var entry in Elements)
        {
            if (entry.Target == null)
                continue;
            try
            {
                entry.Invoke(args);
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"SyncDelegateList: handler '{entry.MethodName}' threw: {ex}");
            }
        }
    }

    public Enumerator GetEnumerator() => new Enumerator(GetElementsEnumerator());

    IEnumerator<T?> IEnumerable<T?>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => $"SyncDelegateList<{typeof(T).Name}>[{Count}]";

    public override void Dispose()
    {
        OnChanged = null;
        base.Dispose();
    }
}
