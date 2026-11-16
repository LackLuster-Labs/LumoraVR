// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Variables;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// accept Name or Scope/Name; invalid scope characters resolve nothing and host-only relays stay hidden
// validate all holders before any write; attach/remove only variable components on editable slots, excluding root, protected slots, bodies and held items
// user script variables use the host allocation range and are unsaved; creation counts warn rather than refuse - xlinka
internal static class ScriptScopedVariables
{
    public const int WarnMadePerSecond = 256;

    private sealed class MadeCount
    {
        public double Window = double.NegativeInfinity;
        public int Count;
    }

    private static readonly ConditionalWeakTable<ScriptContext, MadeCount> _made = new();

    public static bool CanHold(Type type)
        => Variables.IsSupportedValueType(type) || typeof(IWorldElement).IsAssignableFrom(type);

    // paths parsed once per string, not every read, a script's paths are its constants
    // bounded so paths a script builds at runtime can't grow it forever
    private sealed class ParsedPath
    {
        public readonly string? ScopeName;
        public readonly string? Name;
        public readonly bool Valid;

        public ParsedPath(string path)
        {
            Variables.ParsePath(path, out ScopeName, out Name);
            Valid = !string.IsNullOrWhiteSpace(Name) && !(path.Contains('/') && ScopeName == null);
        }
    }

    private const int MaxParsedPaths = 4096;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ParsedPath> _paths = new(StringComparer.Ordinal);

    // invalidate scope cache on reparent or scope identity/rule changes - xlinka
    private sealed class Found
    {
        public VariableScope Scope = null!;
        public string Name = null!;
        public string? ScopeName;
        public int Hierarchy;
        public int Scopes;
        public VariableManager? Manager;

        // a list variable kept under its concrete list type, looked for again once the scope's revision moves -xlinka
        public VariableManager? Concrete;
        public int ConcreteAt = -1;
    }

    private sealed class Lookups
    {
        public const int Max = 1024;
        public readonly Dictionary<(Slot Slot, string Path), Found> Map = new(SameKey.Instance);
    }

    // compares slot and path by reference, a script passes the same string for the same path every call
    private sealed class SameKey : IEqualityComparer<(Slot Slot, string Path)>
    {
        public static readonly SameKey Instance = new();

        public bool Equals((Slot Slot, string Path) a, (Slot Slot, string Path) b)
            => ReferenceEquals(a.Slot, b.Slot) && ReferenceEquals(a.Path, b.Path);

        public int GetHashCode((Slot Slot, string Path) key)
            => RuntimeHelpers.GetHashCode(key.Slot) * 31 + RuntimeHelpers.GetHashCode(key.Path);
    }

    private static Found? Cached(ScriptContext ctx, Slot slot, string path)
    {
        if (ctx.ScopeLookups is not Lookups lookups || !lookups.Map.TryGetValue((slot, path), out var found))
            return null;
        if (found.Hierarchy != Slot.HierarchyEpoch || found.Scopes != VariableScope.ScopeEpoch || found.Scope.IsDestroyed)
            return null;
        return found;
    }

    private static Found Remember(ScriptContext ctx, Slot slot, string path, VariableScope scope, string name, string? scopeName,
        int hierarchy, int scopes)
    {
        var lookups = ctx.ScopeLookups as Lookups;
        if (lookups == null)
            ctx.ScopeLookups = lookups = new Lookups();
        if (lookups.Map.Count >= Lookups.Max)
            lookups.Map.Clear();
        var found = new Found { Scope = scope, Name = name, ScopeName = scopeName, Hierarchy = hierarchy, Scopes = scopes };
        lookups.Map[(slot, path)] = found;
        return found;
    }

    // scopeName is the scope part as written
    public static bool TryFind(ScriptContext ctx, Slot? slot, string? path, out VariableScope scope, out string name, out string? scopeName)
        => TryFind(ctx, slot, path, out scope, out name, out scopeName, out _);

    private static bool TryFind(ScriptContext ctx, Slot? slot, string? path, out VariableScope scope, out string name, out string? scopeName,
        out Found? found)
    {
        scope = null!;
        name = string.Empty;
        scopeName = null;
        found = null;
        if (!ScriptReads.Reached(ctx, slot))
            return false;
        if (string.IsNullOrWhiteSpace(path))
        {
            ctx.Fail("no variable path");
            return false;
        }
        if (Cached(ctx, slot!, path) is { } known)
        {
            scope = known.Scope;
            name = known.Name;
            scopeName = known.ScopeName;
            found = known;
            return true;
        }
        int hierarchy = Slot.HierarchyEpoch;
        int scopes = VariableScope.ScopeEpoch;
        if (!_paths.TryGetValue(path, out var split))
        {
            if (_paths.Count >= MaxParsedPaths)
                _paths.Clear();
            split = _paths.GetOrAdd(path, static text => new ParsedPath(text));
        }
        scopeName = split.ScopeName;
        var parsed = split.Name;
        if (!split.Valid)
        {
            ctx.Fail($"'{path}' is not a variable path");
            return false;
        }
        var reached = slot!.FindScope(scopeName);
        if (reached == null || reached.IsDestroyed)
        {
            ctx.Fail(NoScope(slot, scopeName));
            return false;
        }
        scope = reached;
        name = parsed!;
        found = Remember(ctx, slot!, path, scope, name, scopeName, hierarchy, scopes);
        return true;
    }

    public static bool TryRead<T>(ScriptContext ctx, Slot? slot, string? path, out T value)
    {
        value = default!;
        if (!TryFind(ctx, slot, path, out var scope, out var name, out _, out var found))
            return false;
        VariableManager<T>? manager;
        if (found?.Manager is VariableManager<T> known && !known.IsDisposed && ReferenceEquals(known.Scope, scope))
        {
            manager = known;
        }
        else
        {
            manager = scope.GetManager<T>(name, createIfMissing: false);
            if (found != null)
                found.Manager = manager;
        }
        if (manager == null || manager.ReadableCount == 0)
            return typeof(T) == typeof(ISyncList) && TryReadConcrete(ctx, scope, name, found, out value);
        if (RelaysHostOnly(manager))
            return false;
        var read = manager.Value;
        if (read is IWorldElement element && !ScriptReads.VisibleElement(ctx, element))
            return true;
        value = read;
        return true;
    }

    // a list variable typed by its concrete list name still reads as the list type, the list type's own of that name
    // goes first -xlinka
    private static bool TryReadConcrete<T>(ScriptContext ctx, VariableScope scope, string name, Found? found, out T value)
    {
        value = default!;
        var manager = ConcreteList(scope, name, found);
        if (manager == null || RelaysHostOnly(manager))
            return false;
        var read = manager.BoxedValue;
        if (read is IWorldElement element && !ScriptReads.VisibleElement(ctx, element))
            return true;
        if (read is T list)
            value = list;
        return true;
    }

    private static VariableManager? ConcreteList(VariableScope scope, string name, Found? found)
    {
        if (found != null && found.ConcreteAt == scope.Revision)
            return found.Concrete is { IsDisposed: false, ReadableCount: > 0 } known && ReferenceEquals(known.Scope, scope) ? known : null;
        VariableManager? hit = null;
        foreach (var manager in scope.LiveVariables)
        {
            if (manager.ReadableCount > 0 && manager.ValueType != typeof(ISyncList) && typeof(ISyncList).IsAssignableFrom(manager.ValueType)
                && string.Equals(manager.Name, name, StringComparison.Ordinal))
            {
                hit = manager;
                break;
            }
        }
        if (found != null)
        {
            found.Concrete = hit;
            found.ConcreteAt = scope.Revision;
        }
        return hit;
    }

    public static VariableWriteResult Write<T>(ScriptContext ctx, VariableScope scope, string name, T value)
    {
        var manager = scope.GetManager<T>(name, createIfMissing: false);
        if (manager == null || manager.ReadableCount == 0)
            return scope.TryWrite(name, value);
        value = Admit(ctx, scope.Slot, value);
        var holders = manager.Participants;
        for (int i = 0; i < holders.Count; i++)
        {
            var holder = holders[i];
            if (holder.IsWriteOnly || holder.IsDestroyed || !holder.AcceptsWrites)
                continue;
            var store = StoreOf(holder) ?? throw new UnauthorizedAccessException("the variable is held by something scripts do not write");
            ScriptWrites.Check(ctx, store);
        }
        return scope.TryWrite(name, value);
    }

    // made on the scope's slot, or on the slot the path was read from
    // false with exists set when a variable of that name and type is already there
    public static bool Create<T>(ScriptContext ctx, Slot? slot, string? path, T value, bool onSlot, bool saved, out bool exists)
    {
        exists = false;
        if (!TryFind(ctx, slot, path, out var scope, out var name, out var scopeName))
            return false;
        var manager = scope.GetManager<T>(name, createIfMissing: false);
        if (manager != null && manager.ReadableCount > 0)
        {
            exists = true;
            return false;
        }
        var target = onSlot ? slot! : scope.Slot;
        CheckPlace(ctx, target);
        value = Admit(ctx, target, value);
        CountMade(ctx);

        string full = string.IsNullOrEmpty(scopeName) ? name : scopeName + "/" + name;
        try
        {
            if (!Variables.CreateVariable(target, full, value, saved))
                throw new InvalidOperationException($"a {typeof(T).Name} cannot be kept in a variable");
        }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is UnauthorizedAccessException refused)
        {
            throw refused;
        }
        exists = true;
        return true;
    }

    // removes every component holding the variable, all or none
    public static bool Delete<T>(ScriptContext ctx, Slot? slot, string? path)
    {
        if (!TryFind(ctx, slot, path, out var scope, out var name, out _))
            return false;
        var manager = scope.GetManager<T>(name, createIfMissing: false);
        if (manager == null || manager.ReadableCount == 0)
            return false;
        var holders = new List<Component>();
        manager.CollectHolders(holders);
        return Remove(ctx, holders, new List<VariableManager> { manager }) > 0;
    }

    // empty name = nearest scope taking unnamed variables
    public static int Clear(ScriptContext ctx, Slot? slot, string? scopeName, Type? only, out bool found)
    {
        found = false;
        if (!ScriptReads.Reached(ctx, slot))
            return 0;
        string? wanted = null;
        var trimmed = scopeName?.Trim().TrimEnd('/');
        if (!string.IsNullOrEmpty(trimmed))
        {
            wanted = Variables.ProcessName(trimmed);
            if (wanted == null)
            {
                ctx.Fail($"'{trimmed}' is not a scope name");
                return 0;
            }
        }
        var scope = slot!.FindScope(wanted);
        if (scope == null || scope.IsDestroyed)
        {
            ctx.Fail(NoScope(slot, wanted));
            return 0;
        }
        found = true;

        var managers = new List<VariableManager>();
        var holders = new List<Component>();
        foreach (var manager in scope.LiveVariables)
        {
            if (manager.ReadableCount == 0 || (only != null && manager.ValueType != only))
                continue;
            managers.Add(manager);
            manager.CollectHolders(holders);
        }
        return Remove(ctx, holders, managers);
    }

    private static string NoScope(Slot slot, string? scopeName)
        => string.IsNullOrEmpty(scopeName)
            ? $"no variable scope reaches {ScriptReads.Named(slot)}"
            : $"no scope named '{scopeName}' reaches {ScriptReads.Named(slot)}";

    public static string Unwritten(VariableWriteResult result, string name) => result switch
    {
        VariableWriteResult.NotFound => $"no variable '{name}' of that type",
        VariableWriteResult.TypeMismatch => $"the variable '{name}' holds another type",
        _ => $"every holder of '{name}' is driven or read only",
    };

    // each once, the nearest scope taking unnamed variables and the nearest of each name
    public static void Reachable(Slot slot, List<VariableScope> into)
    {
        into.Clear();
        var unnamed = slot.FindScope(null);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var current = slot; current != null; current = current.Parent)
        {
            foreach (var scope in current.GetComponents<VariableScope>())
            {
                if (scope.IsDestroyed)
                    continue;
                bool reached = ReferenceEquals(scope, unnamed);
                if (!string.IsNullOrEmpty(scope.ActiveName) && names.Add(scope.ActiveName!))
                    reached = true;
                if (reached && !into.Contains(scope))
                    into.Add(scope);
            }
        }
    }

    private static int Remove(ScriptContext ctx, List<Component> holders, List<VariableManager> managers)
    {
        if (holders.Count == 0)
            return 0;
        foreach (var holder in holders)
            CheckRemove(ctx, holder);
        var hit = new HashSet<VariableManager>();
        foreach (var manager in managers)
        {
            var mine = new List<Component>();
            manager.CollectHolders(mine);
            if (mine.Count > 0)
                hit.Add(manager);
        }
        // destroyed components leave scope at frame end ffs, rebind now so the rest of this call reads the variable as gone
        foreach (var holder in holders)
        {
            if (holder.IsDestroyed)
                continue;
            holder.Destroy();
            if (holder is IVariableParticipant participant)
                participant.RefreshBinding();
        }
        return hit.Count;
    }

    private static void CheckPlace(ScriptContext ctx, Slot target)
    {
        if (target.IsLocalElement)
            throw new UnauthorizedAccessException("a script keeps its variables in the world, not on one machine");
        if (target.IsRootSlot || target.IsProtected)
            throw new UnauthorizedAccessException("scripts do not add variables to the world root or a protected slot");
        if (ScriptWrites.AnotherPersons(ctx, target))
            throw new UnauthorizedAccessException("scripts do not add variables to anything in someone else's body or hands");

        var world = ctx.World;
        var request = new DataModelPermissionRequest(world, null, target, target.Parent, target,
            DataModelPermissionSurface.Component, DataModelPermissionAction.Create, isNetwork: false);
        if (world.DataModelPermissions is { } permissions && !permissions.Authorize(request, out var reason))
            throw new UnauthorizedAccessException(reason ?? "the permission gate refused the new variable");
    }

    private static void CheckRemove(ScriptContext ctx, Component holder)
    {
        if (!ReferenceEquals(holder.World, ctx.World))
            throw new UnauthorizedAccessException("scripts write only their own world");
        var slot = holder.Slot;
        if (slot == null || slot.IsRootSlot || slot.IsProtected)
            throw new UnauthorizedAccessException("scripts do not remove variables from the world root or a protected slot");
        if (ScriptWrites.AnotherPersons(ctx, slot))
            throw new UnauthorizedAccessException("scripts do not remove variables from anything in someone else's body or hands");

        var world = ctx.World;
        var request = new DataModelPermissionRequest(world, null, holder, slot, holder,
            DataModelPermissionSurface.Component, DataModelPermissionAction.Destroy, isNetwork: false);
        if (world.DataModelPermissions is { } permissions && !permissions.Authorize(request, out var reason))
            throw new UnauthorizedAccessException(reason ?? "the permission gate refused the removal");
        if (!slot.MayRemoveComponent(holder))
            throw new UnauthorizedAccessException("the permission gate refused the removal");
    }

    // a slot, user or component stored in a variable must be visible to the script, and in the variable's world
    private static T Admit<T>(ScriptContext ctx, Slot? home, T value)
    {
        if (value is not IWorldElement element)
            return value;
        if (!ScriptReads.VisibleElement(ctx, element))
            return default!;
        if (element.IsLocalElement && home is { IsLocalElement: false })
            throw new UnauthorizedAccessException("a variable in the world cannot point at something on one machine");
        return value;
    }

    // cached per holder type, which member keeps the value
    private static readonly ConditionalWeakTable<Type, StoreMember> _storeMembers = new();

    private sealed class StoreMember
    {
        public int Index = -1;
        public bool Relays;
    }

    // the holder's own field or reference, or the field it relays
    private static SyncElement? StoreOf(object holder)
    {
        if (holder is not Component component)
            return null;
        var type = component.GetType();
        if (!_storeMembers.TryGetValue(type, out var known))
        {
            known = FindStore(component);
            _storeMembers.AddOrUpdate(type, known);
        }
        if (known.Index < 0 || known.Index >= component.SyncMemberCount)
            return null;
        var found = component.GetSyncMember(known.Index);
        return known.Relays ? (found as ISyncRef)?.Target as SyncElement : found as SyncElement;
    }

    private static StoreMember FindStore(Component component)
    {
        var known = new StoreMember();
        string? member = null;
        bool relays = false;
        for (var type = component.GetType(); type != null && member == null; type = type.BaseType)
        {
            if (type == typeof(TypeVariable))
            {
                member = "TypeName";
            }
            else if (type.IsGenericType)
            {
                var open = type.GetGenericTypeDefinition();
                if (open == typeof(ValueVariable<>))
                    member = "Value";
                else if (open == typeof(ReferenceVariable<>))
                    member = "Reference";
                else if (open == typeof(FieldVariable<>) || open == typeof(ReferenceFieldVariable<>))
                    (member, relays) = ("TargetField", true);
            }
        }
        if (member == null)
            return known;
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            if (component.GetSyncMemberName(i) != member)
                continue;
            known.Index = i;
            known.Relays = relays;
            break;
        }
        return known;
    }

    private static readonly ConditionalWeakTable<Type, int[]> _referenceMembers = new();

    private static int[] ReferenceMembers(Component component)
    {
        var type = component.GetType();
        if (_referenceMembers.TryGetValue(type, out var known))
            return known;
        var found = new List<int>();
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            if (component.GetSyncMember(i) is ISyncRef)
                found.Add(i);
        }
        known = found.ToArray();
        _referenceMembers.AddOrUpdate(type, known);
        return known;
    }

    private static bool RelaysHostOnly<T>(VariableManager<T> manager)
    {
        var holders = manager.Participants;
        for (int h = 0; h < holders.Count; h++)
        {
            var holder = holders[h];
            if (holder.IsWriteOnly || holder is not Component component)
                continue;
            if (RefersHostOnly(component))
                return true;
        }
        return false;
    }

    // the same look without the type, holders as the manager lists them -xlinka
    [ThreadStatic]
    private static List<Component>? _holders;

    private static bool RelaysHostOnly(VariableManager manager)
    {
        var holders = _holders ??= new List<Component>();
        holders.Clear();
        manager.CollectHolders(holders);
        try
        {
            for (int h = 0; h < holders.Count; h++)
            {
                if (RefersHostOnly(holders[h]))
                    return true;
            }
            return false;
        }
        finally
        {
            holders.Clear();
        }
    }

    private static bool RefersHostOnly(Component component)
    {
        foreach (int i in ReferenceMembers(component))
        {
            if (component.GetSyncMember(i) is ISyncRef { Target: ConflictingSyncElement { IsHostOnly: true } })
                return true;
        }
        return false;
    }

    private static void CountMade(ScriptContext ctx)
    {
        var made = _made.GetOrCreateValue(ctx);
        double now = ctx.Now;
        if (now - made.Window >= 1.0)
        {
            made.Window = now;
            made.Count = 0;
        }
        if (++made.Count == WarnMadePerSecond + 1)
            ctx.Warn(ScriptWarning.Variables, $"more than {WarnMadePerSecond} variables made in a second");
    }
}
