// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using Lumora.Core.Components;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal static class ScriptComponents
{
    private static readonly ConcurrentDictionary<Type, string[]> Names = new();
    private static readonly ConcurrentDictionary<Type, Type?> ValueTypes = new();
    private static readonly ConcurrentDictionary<Type, Dictionary<string, MethodInfo[]>> MethodTable = new();
    private static readonly ConcurrentDictionary<Type, bool> Hidden = new();
    // a member's inspector hiding, read off its attribute once. scripts asking a field by name every frame read it each time
    private static readonly ConcurrentDictionary<FieldInfo, bool> HiddenMembers = new();
    // old member names off [OldName], per type, so a graph saved before a member was renamed still finds it -xlinka
    private static readonly ConcurrentDictionary<Type, Dictionary<string, int>> OldMembers = new();

    // plain type name, or for generics the browser name ValueVariable<float> and the ValueVariable<Single> older
    // scripts use, then the same up each base type to Component so Collider finds every collider - xlinka
    public static bool IsNamed(Component component, string type)
    {
        foreach (var name in Names.GetOrAdd(component.GetType(), NamesOf))
        {
            if (name == type)
                return true;
        }
        return false;
    }

    public static string TypeName(Component component) => ComponentLibrary.DisplayName(component.GetType());

    // a script can find what the inspector lists
    public static bool Findable(ScriptContext ctx, Component? component)
        => component != null && !component.IsDestroyed && !Hidden.GetOrAdd(component.GetType(), IsHidden) && ScriptReads.Visible(ctx, component);

    private static bool IsHidden(Type type) => type.GetCustomAttribute<HideInInspectorAttribute>() != null;

    private static string[] NamesOf(Type type)
    {
        var names = new List<string>();
        for (var current = type; current != null && current != typeof(Component); current = current.BaseType)
        {
            var plain = current.Name;
            int tick = plain.IndexOf('`');
            names.Add(tick >= 0 ? plain[..tick] : plain);
            // a type renamed since still answers to the name graphs saved it under -xlinka
            foreach (var old in WorkerManager.OldNamesOf(current))
            {
                var stem = old[(old.LastIndexOf('.') + 1)..];
                int mark = stem.IndexOf('`');
                names.Add(mark >= 0 ? stem[..mark] : stem);
            }
            if (current.IsGenericType)
            {
                names.Add(ComponentLibrary.DisplayName(current));
                names.Add(ComponentLibrary.DisplayName(current, clrNames: true));
            }
        }
        return names.ToArray();
    }

    public static bool IsValueField(Component component, int index, out IField field, out Type valueType)
    {
        field = null!;
        valueType = null!;
        if (component is AvatarProtection || component.GetSyncMember(index) is not IField member || member is ISyncRef
            || member is ConflictingSyncElement { IsHostOnly: true }
            || HiddenMembers.GetOrAdd(component.GetSyncMemberFieldInfo(index), static info => info.GetCustomAttribute<HideInInspectorAttribute>() != null))
            return false;
        if (ValueTypes.GetOrAdd(member.GetType(), ValueTypeOf) is not { } type)
            return false;
        field = member;
        valueType = type;
        return true;
    }

    public static int Find(Component component, string name)
    {
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            if (component.GetSyncMemberName(i) == name)
                return i;
        }
        return OldMembers.GetOrAdd(component.GetType(), static (_, c) => OldMembersOf(c), component).TryGetValue(name, out int old) ? old : -1;
    }

    private static Dictionary<string, int> OldMembersOf(Component component)
    {
        var old = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            if (component.GetSyncMemberFieldInfo(i)?.GetCustomAttribute<OldNameAttribute>() is { } renamed)
            {
                foreach (var name in renamed.OldNames)
                    old.TryAdd(name, i);
            }
        }
        return old;
    }

    private static Type? ValueTypeOf(Type memberType)
    {
        foreach (var face in memberType.GetInterfaces())
        {
            if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IField<>))
                return face.GetGenericArguments()[0];
        }
        return null;
    }

    // exactly what gets an inspector button row so a graph can never reach a method a person couldnt press, minus the
    // inspector only ones - xlinka
    public static MethodInfo[] Methods(Component component, string name)
        => MethodTable.GetOrAdd(component.GetType(), MethodsOf).GetValueOrDefault(name) ?? Array.Empty<MethodInfo>();

    public static IEnumerable<string> MethodNames(Component component) => MethodTable.GetOrAdd(component.GetType(), MethodsOf).Keys;

    public static bool Callable(MethodInfo method)
        => InspectorMethodButton.IsButton(method) && method.GetCustomAttribute<InspectorOnlyAttribute>() == null;

    private static Dictionary<string, MethodInfo[]> MethodsOf(Type type)
    {
        var found = new SortedDictionary<string, List<MethodInfo>>(StringComparer.Ordinal);
        foreach (var method in IsHidden(type) ? Array.Empty<MethodInfo>() : type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!Callable(method))
                continue;
            if (!found.TryGetValue(method.Name, out var list))
                found[method.Name] = list = new List<MethodInfo>();
            list.Add(method);
        }
        var table = new Dictionary<string, MethodInfo[]>(StringComparer.Ordinal);
        foreach (var (name, list) in found)
            table[name] = list.ToArray();
        return table;
    }
}
