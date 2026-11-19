// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using Lumora.Core.Math;

namespace Lumora.Core;

public enum GenericTypeGroup
{
    Explicit,

    Values,

    WorldElements,

    // enums only, for components that make no sense on a number or string
    Enums,
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class ComponentGenericTypesAttribute : Attribute
{
    public GenericTypeGroup Group { get; }
    public Type[] ExtraTypes { get; }

    public ComponentGenericTypesAttribute(GenericTypeGroup group, params Type[] extraTypes)
    {
        Group = group;
        ExtraTypes = extraTypes ?? Array.Empty<Type>();
    }

    public ComponentGenericTypesAttribute(params Type[] types)
    {
        Group = GenericTypeGroup.Explicit;
        ExtraTypes = types ?? Array.Empty<Type>();
    }
}

public static class GenericComponentTypes
{
    // kept to what BOTH coders handle. a type the save coder cant write attaches fine then blows up on first save,
    // one
    // the sync coder cant encode goes over the wire as a null marker -xlinka
    public static readonly Type[] ValueTypes =
    {
        typeof(bool),
        typeof(byte),
        typeof(sbyte),
        typeof(short),
        typeof(ushort),
        typeof(int),
        typeof(uint),
        typeof(long),
        typeof(ulong),
        typeof(float),
        typeof(double),
        typeof(string),
        typeof(Uri),
        typeof(float2),
        typeof(float3),
        typeof(float4),
        typeof(floatQ),
        typeof(color),
        typeof(colorHDR),
        typeof(int4),
        typeof(BoundingBox),
        typeof(float3x3),
        typeof(int2),
        typeof(int3),
        typeof(bool2),
        typeof(bool3),
        typeof(bool4),
        typeof(float2x2),
        typeof(float4x4),
        typeof(Rect),
        typeof(SphericalHarmonicsL2),
        typeof(char),
        typeof(decimal),
        typeof(DateTime),
    };

    // SyncCoder and DataTreeCoder each branch on IsEnum so a new enum needs no coder registration -xlinka
    private static Type[]? _enumTypes;
    private static int _enumScanAssemblyCount;

    public static Type[] EnumTypes
    {
        get
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (_enumTypes == null || assemblies.Length != _enumScanAssemblyCount)
            {
                _enumScanAssemblyCount = assemblies.Length;
                _enumTypes = DiscoverSyncedEnums(assemblies);
            }
            return _enumTypes;
        }
    }

    private static Type[] DiscoverSyncedEnums(Assembly[] assemblies)
    {
        var found = new HashSet<Type>();

        foreach (var assembly in assemblies)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                // a partially loadable assembly still has usable types, take those so one bad reference doesn't lose every enum
                types = Array.FindAll(ex.Types, t => t != null)!;
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var type in types)
            {
                if (type == null || !typeof(Component).IsAssignableFrom(type))
                    continue;

                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var fieldType = field.FieldType;
                    if (!fieldType.IsGenericType)
                        continue;
                    if (fieldType.GetGenericTypeDefinition() != typeof(Sync<>))
                        continue;

                    var argument = fieldType.GetGenericArguments()[0];
                    if (argument.IsEnum)
                        found.Add(argument);
                }
            }
        }

        var result = new Type[found.Count];
        found.CopyTo(result);
        Array.Sort(result, (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return result;
    }

    public static readonly Type[] WorldElementTypes =
    {
        typeof(Slot),
        typeof(User),
    };

    // empty for a generic component with no declared set, and for args its constraints reject
    public static IEnumerable<Type> Enumerate(Type definition)
    {
        if (definition == null || !definition.IsGenericTypeDefinition)
            yield break;
        if (definition.GetGenericArguments().Length != 1)
            yield break;

        var declaration = definition.GetCustomAttribute<ComponentGenericTypesAttribute>(inherit: false);
        if (declaration == null)
            yield break;

        foreach (var argument in Candidates(declaration))
        {
            var closed = TryClose(definition, argument);
            if (closed != null)
                yield return closed;
        }
    }

    private static IEnumerable<Type> Candidates(ComponentGenericTypesAttribute declaration)
    {
        switch (declaration.Group)
        {
            case GenericTypeGroup.Values:
                foreach (var type in ValueTypes)
                    yield return type;
                foreach (var type in EnumTypes)
                    yield return type;
                break;

            case GenericTypeGroup.Enums:
                foreach (var type in EnumTypes)
                    yield return type;
                break;
            case GenericTypeGroup.WorldElements:
                foreach (var type in WorldElementTypes)
                    yield return type;
                break;
        }

        foreach (var type in declaration.ExtraTypes)
            yield return type;
    }

    private static Type? TryClose(Type definition, Type argument)
    {
        if (argument == null)
            return null;
        try
        {
            var closed = definition.MakeGenericType(argument);
            return IsDeclaredValid(closed) ? closed : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // constraints cant express arithmetic support for shit, so generic components declare a static IsValidGenericType
    // read it here or the browser offers closed forms that can never work -xlinka
    private static bool IsDeclaredValid(Type closed)
    {
        var property = closed.GetProperty("IsValidGenericType",
            BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        if (property == null || property.PropertyType != typeof(bool))
            return true;
        try
        {
            return property.GetValue(null) is not bool valid || valid;
        }
        catch (TargetInvocationException)
        {
            return false;
        }
    }
}
