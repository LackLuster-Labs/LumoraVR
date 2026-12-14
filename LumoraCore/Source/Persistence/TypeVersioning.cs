// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Reflection;

namespace Lumora.Core.Persistence;

// bump when the MEANING of existing member data changes
// adding or removing a member needs no bump, Worker.Load tolerates both. unstamped types read as 0 -xlinka
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class SaveTypeVersionAttribute : Attribute
{
    public int Version { get; }

    public SaveTypeVersionAttribute(int version)
    {
        if (version <= 0)
            throw new ArgumentOutOfRangeException(nameof(version), "A save type version starts at 1; 0 means unversioned.");
        Version = version;
    }
}

public static class TypeVersioning
{
    private static readonly ConcurrentDictionary<Type, int> _versions = new();

    public static int GetDeclaredVersion(Type type)
    {
        if (type == null)
            return 0;
        if (_versions.TryGetValue(type, out var version))
            return version;
        version = type.GetCustomAttribute<SaveTypeVersionAttribute>(inherit: false)?.Version ?? 0;
        _versions[type] = version;
        return version;
    }

    public static int GetDeclaredVersion<T>() => GetDeclaredVersion(typeof(T));
}
