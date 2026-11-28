// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Reflection;

namespace Lumora.Core.Components;

// dotted paths change one leaf but read and write the whole box empty path means the whole value
// nullable value paths use the contents boxing gives the value or null theres no bloody wrapper struct to walk - xlinka
public sealed class StructMemberAccessor
{
    private static readonly ConcurrentDictionary<(Type, string), StructMemberAccessor> _cache = new();

    // null at a step into a nullable, _made is the type that step makes when there's nothing to go into yet
    private readonly FieldInfo?[] _chain;
    private readonly Type?[] _made;
    public Type LeafType { get; }

    public static StructMemberAccessor Get(Type rootType, string path)
        => _cache.GetOrAdd((rootType, path ?? ""), key => new StructMemberAccessor(key.Item1, key.Item2));

    private StructMemberAccessor(Type rootType, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            _chain = Array.Empty<FieldInfo?>();
            _made = Array.Empty<Type?>();
            LeafType = rootType;
            return;
        }

        var parts = path.Split('.');
        _chain = new FieldInfo?[parts.Length];
        _made = new Type?[parts.Length];
        var current = rootType;
        for (int i = 0; i < parts.Length; i++)
        {
            if (Nullable.GetUnderlyingType(current) is { } held && parts[i] == "value")
            {
                _made[i] = held;
                current = held;
                continue;
            }
            var field = current.GetField(parts[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new ArgumentException($"No field '{parts[i]}' on {current.Name} (path '{path}' from {rootType.Name})");
            _chain[i] = field;
            current = field.FieldType;
        }
        LeafType = current;
    }

    public object? GetValue(object? root)
    {
        var value = root;
        for (int i = 0; i < _chain.Length && value != null; i++)
        {
            if (_chain[i] is { } field)
                value = field.GetValue(value);
        }
        return value;
    }

    public object? SetValue(object? root, object? leaf)
    {
        if (_chain.Length == 0)
            return leaf;
        if (root == null && _made[0] == null)
            return null;
        return SetRecursive(root, leaf, 0);
    }

    private object? SetRecursive(object? node, object? leaf, int depth)
    {
        var field = _chain[depth];
        if (field == null)
        {
            // into a nullable, a null one gets a value to write into
            if (depth == _chain.Length - 1)
                return leaf;
            node ??= Activator.CreateInstance(_made[depth]!);
            return SetRecursive(node, leaf, depth + 1);
        }
        if (node == null)
            return null;
        if (depth == _chain.Length - 1)
        {
            field.SetValue(node, leaf); // boxed struct mutation is legal via FieldInfo
            return node;
        }
        var child = field.GetValue(node);
        if (child == null && _made[depth + 1] == null)
            return node;
        field.SetValue(node, SetRecursive(child, leaf, depth + 1));
        return node;
    }
}
