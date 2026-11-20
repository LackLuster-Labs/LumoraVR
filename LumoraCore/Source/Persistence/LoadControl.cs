// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Persistence;

// member data is post-migration. null Type = nothing in this build can load it
public readonly struct ResolvedWorkerType
{
    public Type? Type { get; }
    public DataTreeNode Data { get; }

    public ResolvedWorkerType(Type? type, DataTreeNode data)
    {
        Type = type;
        Data = data;
    }
}

public sealed class LoadControl
{
    private readonly Dictionary<Type, int> _typeVersions = new();

    // same numbers keyed by the name in the FILE, a types Load reads by type but type replacement needs the version
    // before any type exists, including for names that dont resolve -xlinka
    private Dictionary<string, int>? _savedTypeVersions;

    private readonly List<(int order, Action action)> _onLoaded = new();

    public World World { get; }
    public ReferenceTranslator ReferenceTranslator { get; }

    public LoadControl(World world, ReferenceTranslator referenceTranslator)
    {
        World = world;
        ReferenceTranslator = referenceTranslator;
    }

    public void AssociateReference(RefID localReference, DataTreeNode globalReference)
    {
        if (localReference == RefID.Null || globalReference is not DataTreeValue value || value.IsNull)
            return;
        if (Guid.TryParse(value.Extract<string>(), out var global))
            ReferenceTranslator.Associate(localReference, global);
    }

    // defers until the target loads if needed
    public void RequestReference(DataTreeNode globalReference, ISyncRef requestee)
    {
        if (globalReference is not DataTreeValue value || value.IsNull)
        {
            requestee.Value = RefID.Null;
            return;
        }
        if (Guid.TryParse(value.Extract<string>(), out var global))
            ReferenceTranslator.Request(global, requestee);
        else
            requestee.Value = RefID.Null;
    }

    public void LoadTypeVersions(DataTreeDictionary dictionary)
    {
        foreach (var (key, node) in dictionary.Children)
        {
            if (node is not DataTreeValue value)
                continue;
            int version = value.Extract<int>();

            _savedTypeVersions ??= new Dictionary<string, int>(StringComparer.Ordinal);
            _savedTypeVersions[key] = version;

            // quiet lookup, a version entry for a type this build lacks is normal in a file. the component reports it
            // when it reaches the load path
            if (WorkerManager.TryGetType(key, out var type))
            {
                // a rename can map two saved names to one type, higher version wins. a loader that needs to tell them
                // apart reads its name directly
                if (!_typeVersions.TryGetValue(type, out var existing) || version > existing)
                    _typeVersions[type] = version;
            }
        }
    }

    public int GetTypeVersion<T>() => GetTypeVersion(typeof(T));

    public int GetTypeVersion(Type type)
        => _typeVersions.TryGetValue(type, out var version) ? version : 0;

    // version the FILE stamped for a type name, resolving or not. 0 when unstamped, ie every save from before the
    // type declared [SaveTypeVersion]
    public int GetSavedTypeVersion(string savedTypeName)
    {
        if (_savedTypeVersions != null && savedTypeName != null
            && _savedTypeVersions.TryGetValue(savedTypeName, out var version))
        {
            return version;
        }
        return 0;
    }

    // TYPE REPLACEMENT
    // checked BEFORE the rename alias map, so a fold into another class wins over a plain rename

    public Type? ResolveReplacement(string savedTypeName, int savedVersion, out Func<DataTreeNode, DataTreeNode>? transformData)
    {
        transformData = null;
        if (!TypeMigrations.HasAny || string.IsNullOrEmpty(savedTypeName))
            return null;
        if (!TypeMigrations.TryResolve(savedTypeName, savedVersion, out var migration))
            return null;

        transformData = migration.TransformData;
        return migration.ReplacementTypeName != null && WorkerManager.TryGetType(migration.ReplacementTypeName, out var replacement)
            ? replacement
            : null;
    }

    // migrations first, then the normal name lookup with rename aliases, migration data transform applied on the way
    public ResolvedWorkerType ResolveReplacement(string savedTypeName, DataTreeNode data)
        => Resolve(savedTypeName, data, this);

    // for a load with no control. version-ranged migrations see 0, same as an unstamped save
    internal static ResolvedWorkerType ResolveWithoutVersion(string savedTypeName, DataTreeNode data)
        => Resolve(savedTypeName, data, null);

    private static ResolvedWorkerType Resolve(string savedTypeName, DataTreeNode data, LoadControl? control)
    {
        var name = savedTypeName;
        var node = data;

        // version read once and only for a registered name, so content with nothing to migrate pays one dictionary
        // miss per worker
        int savedVersion = -1;

        // bounded, A -> B -> C is a real chain but A -> B -> A is a registration bug and mustnt spin
        for (int step = 0; step < 8; step++)
        {
            if (!TypeMigrations.TryGetEntries(name, out var candidates))
                break;

            if (savedVersion < 0)
                savedVersion = control?.GetSavedTypeVersion(savedTypeName) ?? 0;

            if (!TypeMigrations.TryPick(candidates, savedVersion, out var migration))
                break;

            if (migration.TransformData != null)
                node = migration.TransformData(node) ?? node;

            if (migration.ReplacementTypeName == null || migration.ReplacementTypeName == name)
                break;

            // version stays the file's stamp for the name it wrote, later links in the chain were never in the file
            name = migration.ReplacementTypeName;
        }

        WorkerManager.TryGetType(name, out var type);
        return new ResolvedWorkerType(type, node);
    }

    // runs after the full tree loads, lower order first
    public void OnLoaded(Action action, int order = 0) => _onLoaded.Add((order, action));

    // keepWaiting leaves the references still waiting in the translator, for a load that shares it with others still
    // to come
    internal void FinishLoad(bool keepWaiting = false)
    {
        foreach (var (_, action) in _onLoaded.OrderBy(entry => entry.order))
        {
            try { action(); }
            catch (Exception ex) { LumoraLogger.Error($"LoadControl: post-load action failed: {ex.Message}"); }
        }

        if (keepWaiting)
            return;
        var unresolved = ReferenceTranslator.TakeUnresolved();
        if (unresolved.Count > 0)
        {
            int total = unresolved.Sum(entry => entry.Value.Count);
            foreach (var (id, waiting) in unresolved)
            {
                foreach (var reference in waiting)
                    (reference as IUnresolvedReference)?.KeepUnresolved(id);
            }
            LumoraLogger.Warn($"LoadControl: {total} reference(s) across {unresolved.Count} target(s) never resolved; their ids are kept for the next save.");
        }
    }
}
