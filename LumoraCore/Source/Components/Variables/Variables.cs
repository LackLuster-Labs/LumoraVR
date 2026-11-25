// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Reflection;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Variables;

public static class Variables
{
    // empty is valid and binds nothing so a freshly attached component is inert
    // narrow charset, '/' separates scopes and other punctuation is reserved so future path syntax cant break saved names -xlinka
    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return true;

        foreach (char c in name!)
        {
            if (c == ' ' || c == '-' || c == '.' || c == '_')
                continue;
            if (!char.IsLetterOrDigit(c))
                return false;
        }
        return true;
    }

    // null for an illegal name so it binds nothing, never something the author didn't type
    public static string? ProcessName(string? name)
    {
        if (!IsValidName(name))
            return null;
        return name?.Trim();
    }

    public static void ParsePath(string? path, out string? scopeName, out string? variableName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            scopeName = null;
            variableName = null;
            return;
        }

        int separator = path!.IndexOf('/');
        if (separator < 0)
        {
            scopeName = null;
            variableName = ProcessName(path);
            return;
        }

        scopeName = ProcessName(path.Substring(0, separator));
        variableName = ProcessName(path.Substring(separator + 1));
    }

    public static VariableScope? FindScope(this Slot? slot, string? scopeName)
    {
        if (slot == null || slot.IsDestroyed)
            return null;

        bool unnamed = string.IsNullOrWhiteSpace(scopeName);
        for (var current = slot; current != null; current = current.Parent)
        {
            var components = current.Components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is not VariableScope scope)
                    continue;
                if (unnamed ? !scope.DirectBindingOnly.Value : string.Equals(scope.ActiveName, scopeName, StringComparison.Ordinal))
                    return scope;
            }
        }
        return null;
    }

    // false when nothing readable is bound
    public static bool ReadVariable<T>(this Slot? slot, string? path, out T value)
    {
        ParsePath(path, out var scopeName, out var variableName);
        if (string.IsNullOrWhiteSpace(variableName))
        {
            value = Networking.Sync.SyncCoder.GetDefault<T>();
            return false;
        }

        var scope = slot.FindScope(scopeName);
        if (scope == null)
        {
            value = Networking.Sync.SyncCoder.GetDefault<T>();
            return false;
        }

        return scope.TryRead(variableName, out value);
    }

    public static VariableWriteResult WriteVariable<T>(this Slot? slot, string? path, T value)
    {
        ParsePath(path, out var scopeName, out var variableName);
        if (string.IsNullOrWhiteSpace(variableName))
            return VariableWriteResult.Invalid;

        var scope = slot.FindScope(scopeName);
        if (scope == null)
            return VariableWriteResult.NotFound;

        return scope.TryWrite(variableName, value);
    }

    public static bool CreateVariable<T>(this Slot slot, string name, T value, bool persistent = true)
    {
        if (slot == null)
            throw new ArgumentNullException(nameof(slot));

        if (IsSupportedValueType(typeof(T)))
        {
            var variable = slot.AttachComponent<ValueVariable<T>>();
            variable.VariableName.Value = name;
            variable.Value.Value = value;
            variable.Persistent = persistent;
            variable.RefreshBinding();
            return true;
        }

        if (typeof(IWorldElement).IsAssignableFrom(typeof(T)))
        {
            // T is only known to be a world element at runtime, so the constrained generic goes through reflection
            var method = typeof(Variables)
                .GetMethod(nameof(CreateReferenceVariable), BindingFlags.Static | BindingFlags.Public)!
                .MakeGenericMethod(typeof(T));
            method.Invoke(null, new object?[] { slot, name, value, persistent });
            return true;
        }

        return false;
    }

    public static ReferenceVariable<T> CreateReferenceVariable<T>(this Slot slot, string name, T? target, bool persistent = true)
        where T : class, IWorldElement
    {
        if (slot == null)
            throw new ArgumentNullException(nameof(slot));

        var variable = slot.AttachComponent<ReferenceVariable<T>>();
        variable.VariableName.Value = name;
        variable.Reference.Target = target!;
        variable.Persistent = persistent;
        variable.RefreshBinding();
        return variable;
    }

    // a drive that takes writes through its hook, a per-user value on SetsOwn or SetsDefault, still lands them. only a
    // drive that would put its own value straight back refuses -xlinka
    internal static bool TakesWrites(ILinkable member)
        => member is Networking.Sync.SyncElement element ? !element.IsHeldAgainstWrites : !member.IsDriven;

    // the save coder is the guard, a type that cant be written to a data tree attaches fine then blows up on the
    // first save
    // a hand kept list would just drift from it -xlinka
    public static bool IsSupportedValueType(Type type)
        => type != null && DataTreeCoder.IsSupported(type);
}
