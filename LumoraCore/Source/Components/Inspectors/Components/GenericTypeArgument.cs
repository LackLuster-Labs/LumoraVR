// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Value arguments require types supported by both coders; references require world-element types. Other generics use their listed types.
public static class GenericTypeArgument
{
    public static readonly LocaleText Label = "Inspector.Selector.TypeArgument".AsLocale("Type:");
    public static readonly LocaleText Hint = "Inspector.Selector.TypeArgumentHint".AsLocale("a type by name, like float3 or MeshRenderer");
    public static readonly LocaleText Unknown = "Inspector.Selector.TypeUnknown".AsLocale("no type is called {0}");
    public static readonly LocaleText Ambiguous = "Inspector.Selector.TypeAmbiguous".AsLocale("{0} types are called {1}; write the namespace too");
    public static readonly LocaleText NoFit = "Inspector.Selector.TypeNoFit".AsLocale("{0} does not fit {1}");
    public static readonly LocaleText NotAllowed = "Inspector.Selector.TypeNotAllowed".AsLocale("{1} does not take {0}");

    private static readonly Dictionary<string, Type> Keywords = new(StringComparer.Ordinal)
    {
        ["bool"] = typeof(bool),
        ["byte"] = typeof(byte),
        ["sbyte"] = typeof(sbyte),
        ["short"] = typeof(short),
        ["ushort"] = typeof(ushort),
        ["int"] = typeof(int),
        ["uint"] = typeof(uint),
        ["long"] = typeof(long),
        ["ulong"] = typeof(ulong),
        ["float"] = typeof(float),
        ["double"] = typeof(double),
        ["decimal"] = typeof(decimal),
        ["char"] = typeof(char),
        ["string"] = typeof(string),
        ["Uri"] = typeof(Uri),
        ["DateTime"] = typeof(DateTime),
        // the browser's name for the list type -xlinka
        ["SyncList"] = typeof(Networking.Sync.ISyncList),
    };

    private static Dictionary<string, List<Type>>? _byName;
    private static int _scannedAssemblies;

    public static bool TryClose(Type? definition, string? text, out Type? closed, out LocaleText refusal)
    {
        closed = null;
        refusal = LocaleText.Empty;
        if (definition == null || !definition.IsGenericTypeDefinition || definition.GetGenericArguments().Length != 1)
            return false;
        if (!TryParse((text ?? "").Trim(), out var argument, out refusal) || argument == null)
            return false;
        string kind = ComponentLibrary.DisplayName(definition).Split('<')[0];
        try
        {
            closed = definition.MakeGenericType(argument);
        }
        catch (ArgumentException)
        {
            refusal = NoFit.WithArgs(ComponentLibrary.DisplayName(argument), kind);
            return false;
        }
        if (!Allowed(definition, argument) || !DeclaredValid(closed))
        {
            refusal = NotAllowed.WithArgs(ComponentLibrary.DisplayName(argument), kind);
            closed = null;
            return false;
        }
        return true;
    }

    private static bool Allowed(Type definition, Type argument)
    {
        var declaration = definition.GetCustomAttribute<ComponentGenericTypesAttribute>(inherit: false);
        if (declaration != null && Array.IndexOf(declaration.ExtraTypes, argument) >= 0)
            return true;
        bool value = Array.IndexOf(GenericComponentTypes.ValueTypes, argument) >= 0 || argument.IsEnum;
        bool element = !argument.IsValueType && typeof(IWorldElement).IsAssignableFrom(argument);
        return declaration?.Group switch
        {
            GenericTypeGroup.Values => value,
            GenericTypeGroup.Enums => argument.IsEnum,
            GenericTypeGroup.WorldElements => element,
            GenericTypeGroup.Explicit => false,
            _ => value || element,
        };
    }

    private static bool DeclaredValid(Type closed)
    {
        var property = closed.GetProperty("IsValidGenericType", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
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

    // Name or Name<Arg, Arg>, as the browser shows them or with their namespace
    public static bool TryParse(string text, out Type? type, out LocaleText refusal)
    {
        type = null;
        refusal = LocaleText.Empty;
        if (text.Length == 0)
            return false;
        int open = text.IndexOf('<');
        if (open < 0)
            return TryName(text, 0, out type, out refusal);
        if (!text.EndsWith(">", StringComparison.Ordinal) || open == 0)
        {
            refusal = Unknown.WithArgs(text);
            return false;
        }
        var arguments = SplitArguments(text[(open + 1)..^1]);
        var parsed = new Type[arguments.Count];
        for (int i = 0; i < arguments.Count; i++)
        {
            if (!TryParse(arguments[i], out var inner, out refusal) || inner == null)
                return false;
            parsed[i] = inner;
        }
        if (!TryName(text[..open].Trim(), parsed.Length, out var definition, out refusal) || definition == null)
            return false;
        try
        {
            type = definition.MakeGenericType(parsed);
            return true;
        }
        catch (ArgumentException)
        {
            refusal = NoFit.WithArgs(string.Join(", ", parsed.Select(p => ComponentLibrary.DisplayName(p))), ComponentLibrary.DisplayName(definition).Split('<')[0]);
            return false;
        }
    }

    private static List<string> SplitArguments(string text)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>') depth--;
            else if (text[i] == ',' && depth == 0)
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }
        parts.Add(text[start..].Trim());
        return parts;
    }

    // arity 0 finds a plain type, n a generic definition with n arguments
    private static bool TryName(string name, int arity, out Type? type, out LocaleText refusal)
    {
        type = null;
        refusal = LocaleText.Empty;
        if (arity == 0 && Keywords.TryGetValue(name, out var keyword))
        {
            type = keyword;
            return true;
        }
        var index = Index();
        if (!index.TryGetValue(name, out var found))
        {
            refusal = Unknown.WithArgs(name);
            return false;
        }
        var fitting = found.Where(t => (t.IsGenericTypeDefinition ? t.GetGenericArguments().Length : 0) == arity).ToList();
        if (fitting.Count > 1)
        {
            var exact = fitting.Where(t => Bare(t.Name) == name || t.FullName == name).ToList();
            if (exact.Count > 0)
                fitting = exact;
        }
        if (fitting.Count == 1)
        {
            type = fitting[0];
            return true;
        }
        refusal = fitting.Count == 0 ? Unknown.WithArgs(name) : Ambiguous.WithArgs(fitting.Count, name);
        return false;
    }

    private static string Bare(string name) => name.IndexOf('`') is var tick and >= 0 ? name[..tick] : name;

    private static Dictionary<string, List<Type>> Index()
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        if (_byName != null && assemblies.Length == _scannedAssemblies)
            return _byName;
        var byName = new Dictionary<string, List<Type>>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in assemblies)
        {
            var assemblyName = assembly.GetName().Name ?? "";
            if (!assemblyName.StartsWith("Lumora", StringComparison.Ordinal))
                continue;
            Type[] types;
            try
            {
                types = assembly.GetExportedTypes();
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var type in types)
            {
                if (type.IsNested && !type.IsNestedPublic)
                    continue;
                Add(byName, Bare(type.Name), type);
                if (type.FullName != null)
                    Add(byName, Bare(type.FullName), type);
            }
        }
        _scannedAssemblies = assemblies.Length;
        _byName = byName;
        return byName;
    }

    private static void Add(Dictionary<string, List<Type>> index, string key, Type type)
    {
        if (!index.TryGetValue(key, out var list))
            index[key] = list = new List<Type>();
        if (!list.Contains(type))
            list.Add(type);
    }
}
