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

    // matches the plain type name, or for generics the browser name "ValueVariable<float>" and the runtime spelling
    // older scripts use "ValueVariable<Single>"
    // then the same for each base type up to Component so "Collider" finds every collider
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
            || component.GetSyncMemberFieldInfo(index).GetCustomAttribute<HideInInspectorAttribute>() != null)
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
        return -1;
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

    // the inspector's buttons on the type by that name, every overload, empty when there are none
    // exactly what gets a button row so a graph can never reach a method a person couldn't press, less the inspector
    // only ones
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
