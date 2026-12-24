// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

internal static class WorkerInitializer
{
    private static readonly ConcurrentDictionary<Type, WorkerInitInfo> Cache = new();

    internal static WorkerInitInfo GetInitInfo(Type workerType)
    {
        if (workerType == null)
            throw new ArgumentNullException(nameof(workerType));

        // two threads racing on one type both build it, both get the first one in
        if (!Cache.TryGetValue(workerType, out var info))
            info = Cache.GetOrAdd(workerType, Initialize(workerType));

        return info;
    }

    // inits every concrete worker type in the assembly ahead of first use, returns the count
    internal static int WarmUp(Assembly assembly)
    {
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types;
        }

        int count = 0;
        foreach (var type in types)
        {
            if (type == null || type.IsAbstract || type.ContainsGenericParameters || !typeof(Worker).IsAssignableFrom(type))
                continue;
            try
            {
                var info = GetInitInfo(type);
                if (RuntimeFeature.IsDynamicCodeCompiled && info.SyncMemberFields.Length > 0)
                    CompileMemberFill(type, info);
                count++;
            }
            catch (Exception)
            {
                // a type that fails here gets read and reported on first use
            }
        }
        return count;
    }

    // the member fill is generated code, compiled on its first call. a heavy avatar brings a hundred or more types this
    // machine never made and the sync thread compiled every one inside the one-go apply, half a second the world sat
    // waiting. one call here on an empty object, field reads only, does that compile on the warm-up thread -xlinka
    private static void CompileMemberFill(Type type, WorkerInitInfo info)
    {
        var empty = (Worker)RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(empty);
        info.FillSyncMembers(empty, new ISyncMember?[info.SyncMemberFields.Length]);
    }

    // what an arriving avatar's fields compile on first use, the methods a value decodes and lands through
    private static readonly HashSet<string> MemberPath = new(StringComparer.Ordinal)
    {
        "InternalDecodeDelta", "InternalDecodeFull", "InternalSetValue", "OnLinkStateChanged", "SyncElementChanged",
        "ValueChanged", "add_Changed", "set_Value", "SetupValueSetHook", "get_HookSetup", "add_OnChanged", "set_Holds",
        "EnsureCapacity", "add_ArrayChanged", "get_IsDriving", "set_LocalValueOnly",
    };

    private static readonly HashSet<string> CoderPath = new(StringComparer.Ordinal) { "Decode", "GetDefault", "Equals", "TryDecodeDirect" };

    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static
        | BindingFlags.Public | BindingFlags.NonPublic;

    // the generic component methods an arriving avatar's apply ran first, read off the trace
    private static readonly HashSet<string> ArrivalPath = new(StringComparer.Ordinal)
    {
        "OnAwake", "Initialize", "WatchAncestors", "UnwatchAncestors", "OnAncestorMoved", "MarkScopeDirty",
        "OnTargetReferenceChanged", "RewatchTarget", "Unwatch", "OnTargetValueChanged",
    };

    // closed generic types and value-type arguments compiled here already, by the warm-up or an arrival, any thread
    private static readonly ConcurrentDictionary<Type, byte> PreparedLevels = new();
    private static readonly ConcurrentDictionary<Type, byte> PreparedArguments = new();
    private static MethodInfo[]? _coderPath;

    // the closed sync member types the warmed worker fields use, compiled here. an arriving avatar compiled every one
    // on the sync thread inside the one-go apply. value-type arguments only, shared code for references is precompiled
    // already. returns how many methods it compiled -xlinka
    internal static int PrepareSyncMembers()
    {
        if (!RuntimeFeature.IsDynamicCodeCompiled)
            return 0;
        int prepared = 0;
        foreach (var info in Cache.Values)
        {
            foreach (var field in info.SyncMemberFields)
                prepared += PrepareLevels(field.FieldType, MemberPath);
        }
        return prepared;
    }

    // a worker type a queued batch names that this machine never made, readied on the sync thread before its apply
    // takes the data-model lock. nothing is made in a world, only its init info, its member fill and the generic
    // methods the apply runs first get compiled, the work the apply did itself while the world waited. false for a type
    // already made here -xlinka
    internal static bool WarmArriving(Type type)
    {
        if (Cache.ContainsKey(type))
            return false;
        var info = GetInitInfo(type);
        if (!RuntimeFeature.IsDynamicCodeCompiled)
            return true;
        if (info.SyncMemberFields.Length > 0)
            CompileMemberFill(type, info);
        PrepareLevels(type, ArrivalPath);
        foreach (var field in info.SyncMemberFields)
            PrepareLevels(field.FieldType, MemberPath);
        return true;
    }

    // each closed generic level of the type with a value-type argument, once: its constructors and the named methods.
    // each new value-type argument, once: the coder methods made for it and its equality comparer
    private static int PrepareLevels(Type type, HashSet<string> names)
    {
        int prepared = 0;
        for (var level = type; level != null && level != typeof(object); level = level.BaseType)
        {
            if (!level.IsConstructedGenericType || level.ContainsGenericParameters)
                continue;
            bool valueArgument = false;
            foreach (var argument in level.GenericTypeArguments)
            {
                if (!argument.IsValueType)
                    continue;
                valueArgument = true;
                if (PreparedArguments.TryAdd(argument, 0))
                    prepared += PrepareArgument(argument);
            }
            if (!valueArgument || !PreparedLevels.TryAdd(level, 0))
                continue;
            foreach (var constructor in level.GetConstructors(Declared))
                prepared += Prepare(constructor.MethodHandle);
            foreach (var method in level.GetMethods(Declared))
            {
                if (!method.IsAbstract && !method.ContainsGenericParameters && names.Contains(method.Name))
                    prepared += Prepare(method.MethodHandle);
            }
        }
        return prepared;
    }

    private static int PrepareArgument(Type argument)
    {
        int prepared = 0;
        var coder = _coderPath ??= typeof(SyncCoder).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(m => m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 && CoderPath.Contains(m.Name))
            .ToArray();
        foreach (var method in coder)
        {
            try
            {
                prepared += Prepare(method.MakeGenericMethod(argument).MethodHandle);
            }
            catch (ArgumentException)
            {
                // a constraint the argument doesn't meet, never called with it
            }
        }
        try
        {
            // the comparer a written value is checked against, made once here
            var comparer = typeof(EqualityComparer<>).MakeGenericType(argument).GetProperty("Default")!.GetValue(null);
            if (comparer?.GetType().GetMethod("Equals", new[] { argument, argument }) is { } equals)
                prepared += Prepare(equals.MethodHandle);
        }
        catch (Exception)
        {
            // left to its first use
        }
        return prepared;
    }

    private static int Prepare(RuntimeMethodHandle method)
    {
        try
        {
            RuntimeHelpers.PrepareMethod(method);
            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    internal static WorkerInitInfo GetInitInfo(IWorker worker)
    {
        if (worker == null)
            throw new ArgumentNullException(nameof(worker));

        return GetInitInfo(worker.GetType());
    }

    private static WorkerInitInfo Initialize(Type workerType)
    {
        var info = new WorkerInitInfo();
        var fields = new List<FieldInfo>();
        GatherWorkerFields(workerType, fields);

        info.SyncMemberFields = fields.ToArray();
        info.FillSyncMembers = BuildMemberFill(workerType, info.SyncMemberFields);
        info.SyncMemberNames = new string[info.SyncMemberFields.Length];
        info.SyncMemberNonpersistent = new bool[info.SyncMemberFields.Length];
        info.SyncMemberNonDrivable = new bool[info.SyncMemberFields.Length];
        info.SyncMemberDontCopy = new bool[info.SyncMemberFields.Length];
        info.DefaultValues = new object[info.SyncMemberFields.Length];
        info.SyncMemberNameToIndex = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int i = 0; i < info.SyncMemberFields.Length; i++)
        {
            var field = info.SyncMemberFields[i];

            info.SyncMemberNonpersistent[i] = field.GetCustomAttribute<NonPersistentAttribute>() != null;
            info.SyncMemberNonDrivable[i] = field.GetCustomAttribute<NonDrivableAttribute>() != null;
            info.SyncMemberDontCopy[i] = field.GetCustomAttribute<DontCopyAttribute>() != null;

            string name = field.GetCustomAttribute<NameOverrideAttribute>()?.Name!;
            if (string.IsNullOrEmpty(name))
            {
                name = field.Name;
                if (name.EndsWith("_Field", StringComparison.Ordinal) && name != "_Field")
                {
                    name = name[..name.LastIndexOf("_Field", StringComparison.Ordinal)];
                }
            }

            info.SyncMemberNames[i] = name;
            info.SyncMemberNameToIndex[name] = i;

            foreach (var oldName in field.GetCustomAttributes<OldNameAttribute>(inherit: false))
            {
                if (info.OldSyncMemberNames == null)
                {
                    info.OldSyncMemberNames = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                }

                if (!info.OldSyncMemberNames.TryGetValue(name, out var list))
                {
                    list = new List<string>();
                    info.OldSyncMemberNames.Add(name, list);
                }

                if (oldName.OldNames != null)
                {
                    foreach (var item in oldName.OldNames)
                    {
                        list.Add(item);
                    }
                }
            }

            if (field.GetCustomAttribute<DefaultValueAttribute>() is { } defaultValue)
            {
                info.DefaultValues[i] = defaultValue.Default;
            }
        }

        if (typeof(ComponentBase<>).IsAssignableFromGeneric(workerType))
        {
            var methodOrigin = workerType.FindGenericBaseClass(typeof(ComponentBase<>));
            bool isComponent = typeof(Component).IsAssignableFrom(workerType);

            // Component overrides OnCommonUpdate just to forward into OnUpdate, measuring against ComponentBase<> is
            // true for every component, thousands of no-op calls a frame. for a component test for overrides past
            // Component -xlinka
            var commonOrigin = isComponent ? typeof(Component) : methodOrigin;
            var hasUpdateMethods = workerType.OverridesMethod("OnCommonUpdate", commonOrigin) |
                                   workerType.OverridesMethod("OnBehaviorUpdate", methodOrigin);

            if (isComponent)
            {
                hasUpdateMethods |= workerType.OverridesMethod("OnUpdate", typeof(Component));
                info.HasLateUpdateMethod = workerType.OverridesMethod("OnLateUpdate", typeof(Component));
            }

            info.HasUpdateMethods = hasUpdateMethods;
            info.HasLinkedMethod = workerType.OverridesMethod("OnLinked", methodOrigin);
            info.HasUnlinkedMethod = workerType.OverridesMethod("OnUnlinked", methodOrigin);
            info.HasAudioUpdateMethod = workerType.OverridesMethod("OnAudioUpdate", methodOrigin);
            info.HasAudioConfigurationChangedMethod = workerType.OverridesMethod("OnAudioConfigurationChanged", methodOrigin);

            var eventCount = Enum.GetValues(typeof(World.WorldEvent)).Length;
            info.ReceivesWorldEvent = new bool[eventCount];
            for (int i = 0; i < eventCount; i++)
            {
                var worldEvent = (World.WorldEvent)i;
                if (workerType.OverridesMethod(worldEvent.ToString(), methodOrigin))
                {
                    info.ReceivesWorldEvent[i] = true;
                    info.ReceivesAnyWorldEvent = true;
                }
            }
        }

        var listedMethods = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
        GatherListedMethods(workerType, listedMethods);
        info.ListedMethods = new MethodInfo[listedMethods.Count];
        info.ListedMethodNameToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        int listedIndex = 0;
        foreach (var entry in listedMethods)
        {
            info.ListedMethods[listedIndex] = entry.Value;
            info.ListedMethodNameToIndex[entry.Key] = listedIndex;
            listedIndex++;
        }

        info.SingleInstancePerSlot = workerType.GetCustomAttribute<SingleInstancePerSlotAttribute>(inherit: true) != null;
        info.DontDuplicate = workerType.GetCustomAttribute<DontDuplicateAttribute>(inherit: true) != null;
        info.PreserveWithAssets = workerType.GetCustomAttribute<PreserveWithAssetsAttribute>(inherit: true) != null;
        info.RegisterGlobally = workerType.GetCustomAttribute<GloballyRegisteredAttribute>(inherit: true) != null;
        info.DefaultUpdateOrder = workerType.GetCustomAttribute<DefaultUpdateOrderAttribute>()?.Order ?? 0;

        return info;
    }

    // [SyncMethod] methods by name. base-first so a derived override replaces the base entry
    // binding from data is by name only, same as the delegate persists
    private static void GatherListedMethods(Type workerType, Dictionary<string, MethodInfo> methods)
    {
        if (workerType == null || workerType == typeof(object))
            return;

        GatherListedMethods(workerType.BaseType!, methods);

        foreach (var method in workerType.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (method.GetCustomAttribute<SyncMethodAttribute>() != null)
            {
                methods[method.Name] = method;
            }
        }
    }

    private static Action<Worker, ISyncMember?[]> BuildMemberFill(Type workerType, FieldInfo[] fields)
    {
        try
        {
            var method = new DynamicMethod("FillSyncMembers_" + workerType.Name, null,
                new[] { typeof(Worker), typeof(ISyncMember?[]) }, typeof(Worker).Module, skipVisibility: true);
            var il = method.GetILGenerator();
            for (int i = 0; i < fields.Length; i++)
            {
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, fields[i].DeclaringType!);
                il.Emit(OpCodes.Ldfld, fields[i]);
                il.Emit(OpCodes.Stelem_Ref);
            }
            il.Emit(OpCodes.Ret);
            return method.CreateDelegate<Action<Worker, ISyncMember?[]>>();
        }
        catch (Exception)
        {
            // fully AOT target, no runtime IL, reflected read, slower, same result
            return (worker, table) =>
            {
                for (int i = 0; i < fields.Length; i++)
                    table[i] = fields[i].GetValue(worker) as ISyncMember;
            };
        }
    }

    private static void GatherWorkerFields(Type workerType, List<FieldInfo> fields)
    {
        if (workerType.BaseType != typeof(Worker))
        {
            GatherWorkerFields(workerType.BaseType!, fields);
        }

        var declared = workerType.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => IsValidField(f, workerType));

        fields.AddRange(declared);
    }

    private static bool IsValidField(FieldInfo field, Type workerType)
    {
        if (!typeof(ISyncMember).IsAssignableFrom(field.FieldType))
        {
            return false;
        }

        if (field.FieldType.IsInterface)
        {
            return false;
        }

        if (!field.IsInitOnly)
        {
            return false;
        }

        if (field.FieldType.IsAbstract)
        {
            throw new Exception($"{workerType}.{field.Name} is declared as {field.FieldType}, which is abstract and cannot be made");
        }

        return true;
    }

    private static bool OverridesMethod(this Type type, string methodName, Type methodOrigin)
    {
        if (type == null || methodOrigin == null)
        {
            return false;
        }

        var method = type.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return method != null && method.DeclaringType != methodOrigin;
    }

    private static Type FindGenericBaseClass(this Type type, Type genericBase)
    {
        var current = type;
        while (current != null && current != typeof(object))
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == genericBase)
            {
                return current;
            }

            current = current.BaseType;
        }

        return null!;
    }

    private static bool IsAssignableFromGeneric(this Type genericType, Type toCheck)
    {
        if (genericType == null || toCheck == null)
        {
            return false;
        }

        var current = toCheck;
        while (current != null && current != typeof(object))
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == genericType)
            {
                return true;
            }

            current = current.BaseType;
        }

        return false;
    }
}
