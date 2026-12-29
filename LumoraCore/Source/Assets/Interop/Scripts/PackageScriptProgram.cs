// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Scripts;

// resolve against all package scripts because behaviours can reference declarations in other files - xlinka
public sealed class PackageScriptProgram
{
    // per-person value storage uses the original world name - xlinka
    public string? StoreKey { get; set; }
    public bool CreateCloudVariables { get; init; } = EngineSettings.CreateCloudVariablesOnImport;

    internal const string BehaviourBase = "UdonSharpBehaviour";

    private readonly Dictionary<string, PackageScriptClass> _classes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<PackageScriptClass>> _byShort = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _enums = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _enumsByShort = new(StringComparer.Ordinal);

    public List<PackageScriptFile> Files { get; } = new();
    public List<(string Path, string Problem)> Failures { get; } = new();
    public int DroppedLines { get; private set; }

    public IEnumerable<PackageScriptClass> Classes => _classes.Values;

    // read off the whole program the first time a conversion asks, after Build
    public PackageScriptReach Reach
    {
        get
        {
            lock (_classes)
                return _reach ??= PackageScriptReach.Of(this);
        }
    }

    private PackageScriptReach? _reach;

    // the converted graphs of each class as other scripts see them, kept by whoever converts
    internal Dictionary<PackageScriptClass, object> Faces { get; } = new(ReferenceEqualityComparer.Instance);

    public bool Add(string path, string text)
    {
        try
        {
            var file = PackageScriptParser.Parse(path, text);
            Files.Add(file);
            DroppedLines += file.DroppedLines;
            return true;
        }
        catch (PackageScriptException ex)
        {
            Failures.Add((path, ex.ToString()));
            return false;
        }
    }

    public void Build()
    {
        foreach (var file in Files)
        {
            foreach (var type in file.Types)
                Index(type);
        }
        foreach (var owner in _classes.Values)
        {
            // a class base comes first in the list, and these scripts implement no interfaces
            var baseName = owner.Parts.SelectMany(p => p.BaseTypes).Select(b => b.Name).FirstOrDefault();
            owner.BaseName = baseName;
            if (baseName != null && !IsBehaviourBase(baseName))
                owner.Base = Find(baseName, owner.Namespace, owner.Parts[0].Source);
        }
        foreach (var owner in _classes.Values)
        {
            int guard = 0;
            for (var at = owner; at != null && guard++ < 32; at = at.Base)
            {
                if (at.BaseName != null && IsBehaviourBase(at.BaseName))
                {
                    owner.IsBehaviour = true;
                    break;
                }
            }
        }
    }

    private static bool IsBehaviourBase(string name) => name == BehaviourBase || name.EndsWith("." + BehaviourBase, StringComparison.Ordinal);

    private void Index(PackageScriptTypeDeclaration type)
    {
        if (type.Kind == "enum")
        {
            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            int next = 0;
            foreach (var (name, value) in type.EnumValues)
            {
                if (value != null && EnumConstant(value, values) is { } fixedValue)
                    next = fixedValue;
                values[name] = next;
                next++;
            }
            _enums[type.FullName] = values;
            if (!_enumsByShort.TryGetValue(type.Name, out var list))
                _enumsByShort[type.Name] = list = new List<string>();
            list.Add(type.FullName);
            if (type.Outer != null)
            {
                var dotted = type.Outer.Name + "." + type.Name;
                if (!_enumsByShort.TryGetValue(dotted, out var nested))
                    _enumsByShort[dotted] = nested = new List<string>();
                nested.Add(type.FullName);
            }
            return;
        }
        if (type.Kind is "class" or "struct")
        {
            if (!_classes.TryGetValue(type.FullName, out var owner))
            {
                owner = new PackageScriptClass { Name = type.Name, FullName = type.FullName, Namespace = type.Namespace };
                _classes[type.FullName] = owner;
                if (!_byShort.TryGetValue(type.Name, out var list))
                    _byShort[type.Name] = list = new List<PackageScriptClass>();
                list.Add(owner);
            }
            owner.Parts.Add(type);
        }
        foreach (var nested in type.Nested)
            Index(nested);
    }

    // an enum member's value: a number, an earlier member, or those joined by | & << + -
    private static int? EnumConstant(PackageScriptExpression value, Dictionary<string, int> known)
    {
        switch (value.Kind)
        {
            case PackageScriptExpressionKind.Literal when value.LiteralKind == PackageScriptTokenKind.Integer:
                return ParseInt(value.Text);
            case PackageScriptExpressionKind.Name when known.TryGetValue(value.Text, out int earlier):
                return earlier;
            case PackageScriptExpressionKind.Unary when value.Text == "-" && value.Left != null:
                return -EnumConstant(value.Left, known);
            case PackageScriptExpressionKind.Unary when value.Text == "~" && value.Left != null:
                return ~EnumConstant(value.Left, known);
            case PackageScriptExpressionKind.Cast when value.Left != null:
                return EnumConstant(value.Left, known);
            case PackageScriptExpressionKind.Binary when value.Left != null && value.Right != null:
                {
                    var a = EnumConstant(value.Left, known);
                    var b = EnumConstant(value.Right, known);
                    if (a == null || b == null)
                        return null;
                    return value.Text switch
                    {
                        "|" => a | b,
                        "&" => a & b,
                        "<<" => a << b,
                        ">>" => a >> b,
                        "+" => a + b,
                        "-" => a - b,
                        "*" => a * b,
                        _ => null,
                    };
                }
        }
        return null;
    }

    public static int? ParseInt(string text)
    {
        var digits = text.TrimEnd('u', 'U', 'l', 'L');
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(digits[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex) ? unchecked((int)hex) : null;
        if (digits.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
        {
            long bits = 0;
            foreach (char c in digits[2..])
                bits = bits * 2 + (c - '0');
            return unchecked((int)bits);
        }
        return long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) ? unchecked((int)number) : null;
    }

    // a class by the name a script used, its own namespace and the file's usings first
    public PackageScriptClass? Find(string name, string space = "", PackageScriptFile? file = null)
    {
        if (_classes.TryGetValue(name, out var exact))
            return exact;
        if (space.Length > 0)
        {
            for (var at = space; at.Length > 0; at = at.Contains('.') ? at[..at.LastIndexOf('.')] : string.Empty)
            {
                if (_classes.TryGetValue(at + "." + name, out var inSpace))
                    return inSpace;
            }
        }
        var last = name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
        if (!_byShort.TryGetValue(last, out var candidates))
            return null;
        if (file == null)
            return candidates[0];
        // only a class the file can see: its namespace or one it uses. a menu's Button is the ui button, not an
        // arcade machine's Button class in some other corner of the project
        foreach (var candidate in candidates)
        {
            if (Visible(candidate, space, file) && (last == name || candidate.FullName.EndsWith("." + name, StringComparison.Ordinal)))
                return candidate;
        }
        return null;
    }

    private static bool Visible(PackageScriptClass candidate, string space, PackageScriptFile file)
    {
        var ns = candidate.Namespace;
        return ns.Length == 0 || ns == space || space.StartsWith(ns + ".", StringComparison.Ordinal) || file.Usings.Contains(ns);
    }

    public IReadOnlyDictionary<string, int>? Enum(string name, out string fullName)
    {
        fullName = name;
        if (_enums.TryGetValue(name, out var exact))
            return exact;
        if (_enumsByShort.TryGetValue(name, out var list) && list.Count > 0)
        {
            fullName = list[0];
            return _enums[list[0]];
        }
        var last = name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
        if (last != name && _enumsByShort.TryGetValue(last, out list) && list.Count > 0)
        {
            fullName = list[0];
            return _enums[list[0]];
        }
        return null;
    }

    // the class a script file is named after, the one its program stands for
    public PackageScriptClass? ClassOfFile(string path)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(path);
        foreach (var file in Files)
        {
            if (!string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var type in file.Types)
            {
                if (type.Name == stem && _classes.TryGetValue(type.FullName, out var owner))
                    return owner;
            }
            foreach (var type in file.Types)
            {
                if (_classes.TryGetValue(type.FullName, out var owner) && owner.IsBehaviour)
                    return owner;
            }
        }
        return null;
    }
}
