// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageProgramLifter
{
    private readonly PackageProgram _program;
    private readonly PackageScriptApi _api;
    private readonly PackageProgramLifted _result;
    private readonly string _namespace;
    private readonly string _className;

    private readonly Dictionary<string, string> _externNames = new(StringComparer.Ordinal);
    private readonly HashSet<uint> _written = new();
    private readonly HashSet<uint> _referenced = new();
    private readonly HashSet<uint> _locals = new();
    private readonly HashSet<uint> _fields = new();
    private readonly Dictionary<uint, string> _names = new();
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, HashSet<Function>> _users = new();

    private PackageProgramLifter(PackageProgram program, PackageScriptApi api, string fullName)
    {
        _program = program;
        _api = api;
        int dot = fullName.LastIndexOf('.');
        _namespace = dot > 0 ? fullName[..dot] : string.Empty;
        _className = Identifier(dot > 0 ? fullName[(dot + 1)..] : fullName);
        if (_className.Length == 0)
            _className = "Lifted";
        _result = new PackageProgramLifted { ClassName = _className, FullName = _namespace.Length > 0 ? _namespace + "." + _className : _className };
    }

    public static string ClassNameOf(PackageProgram program, string fallback)
    {
        var named = program.ClassName;
        if (named != null)
        {
            var parts = named.Split('.').Select(Identifier).Where(p => p.Length > 0).ToArray();
            if (parts.Length > 0)
                return string.Join(".", parts);
        }
        var plain = Identifier(fallback);
        return plain.Length > 0 ? plain : "LiftedProgram";
    }

    // classes, when given, names the classes of the package by the number each was compiled with, for lookups by class
    public static PackageProgramLifted Lift(PackageProgram program, PackageScriptApi api, string fullName, IReadOnlyDictionary<long, string>? classes = null,
        IReadOnlyDictionary<string, string>? fieldTypes = null)
    {
        var lifter = new PackageProgramLifter(program, api, fullName) { _classes = classes, _fieldTypes = fieldTypes };
        try
        {
            lifter.Run();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            lifter._result.Problems.Add("the lift fell over: " + ex);
            lifter._result.Text = string.Empty;
        }
        return lifter._result;
    }

    private void Run()
    {
        CollectTypes();
        if (!Decode())
            return;
        FindFunctions();
        foreach (var function in _functions.Values)
            Link(function);
        NameFunctions();
        Classify();
        FindLookups();
        var bodies = new Dictionary<Function, List<Statement>>();
        foreach (var function in _functions.Values.OrderBy(f => f.Start))
        {
            _result.Functions++;
            if (_replaced.TryGetValue(function, out var replaced))
            {
                bodies[function] = replaced;
                _result.Structured++;
                continue;
            }
            if (function.Problem != null || function.Entry == null)
            {
                _result.Failed++;
                _result.Problems.Add($"{function.Name}: {function.Problem ?? "no start"}");
                continue;
            }
            Build(function);
            var body = Structure(function, out var why);
            if (body != null)
                _result.Structured++;
            else
            {
                _result.Stepped++;
                _result.Problems.Add($"{function.Name} runs as steps: {why}");
                body = Stepped(function);
            }
            foreach (var block in function.Order)
            {
                if (block.Problem != null && block.Exit != Exit.Fail)
                    _result.Problems.Add($"{function.Name}: {block.Problem}");
            }
            bodies[function] = body;
        }
        _result.Text = Write(bodies);
    }

    // ---------------------------------------------------------------- types

    private static readonly Dictionary<string, string> Primitives = new(StringComparer.Ordinal)
    {
        ["SystemInt32"] = "System.Int32",
        ["SystemUInt32"] = "System.UInt32",
        ["SystemInt16"] = "System.Int16",
        ["SystemUInt16"] = "System.UInt16",
        ["SystemByte"] = "System.Byte",
        ["SystemSByte"] = "System.SByte",
        ["SystemInt64"] = "System.Int64",
        ["SystemUInt64"] = "System.UInt64",
        ["SystemSingle"] = "System.Single",
        ["SystemDouble"] = "System.Double",
        ["SystemBoolean"] = "System.Boolean",
        ["SystemString"] = "System.String",
        ["SystemChar"] = "System.Char",
        ["SystemObject"] = "System.Object",
        ["SystemVoid"] = "System.Void",
        ["SystemType"] = "System.Type",
    };

    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["System.Int32"] = "int",
        ["System.UInt32"] = "uint",
        ["System.Int16"] = "short",
        ["System.UInt16"] = "ushort",
        ["System.Byte"] = "byte",
        ["System.SByte"] = "sbyte",
        ["System.Int64"] = "long",
        ["System.UInt64"] = "ulong",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.Boolean"] = "bool",
        ["System.String"] = "string",
        ["System.Char"] = "char",
        ["System.Object"] = "object",
        ["System.Void"] = "void",
    };

    private static string Externize(string dotnet) => dotnet.Replace("[]", "Array").Replace(".", string.Empty).Replace("+", string.Empty);

    // every type the program's slots are made with, by the name signatures give it
    private void CollectTypes()
    {
        void Add(string? name)
        {
            if (string.IsNullOrEmpty(name) || name.Contains('`'))
                return;
            while (name.EndsWith("[]", StringComparison.Ordinal))
            {
                _externNames.TryAdd(Externize(name), name);
                name = name[..^2];
            }
            _externNames.TryAdd(Externize(name), name);
        }
        foreach (var slot in _program.Heap.Values)
        {
            Add(slot.Type);
            if (slot.Value.Kind is PackageProgramValueKind.Type or PackageProgramValueKind.Self)
                Add(slot.Value.Text);
        }
    }

    private string? DotnetOfExtern(string externName)
    {
        if (Primitives.TryGetValue(externName, out var primitive))
            return primitive;
        if (_externNames.TryGetValue(externName, out var known))
            return known;
        if (_api.ByExtern(externName) is { } api)
            return api.Name;
        if (externName.EndsWith("Array", StringComparison.Ordinal) && externName.Length > 5 && DotnetOfExtern(externName[..^5]) is { } element)
            return element + "[]";
        if (externName.EndsWith("Ref", StringComparison.Ordinal) && externName.Length > 3)
            return DotnetOfExtern(externName[..^3]);
        return null;
    }

    private PackageScriptApiType? ApiType(string dotnet)
    {
        if (dotnet.Length == 0)
            return null;
        if (_api.Find(dotnet) is { } found && found.Name == dotnet)
            return found;
        return _api.ByExtern(Externize(dotnet));
    }

    private string TypeText(string dotnet)
    {
        if (Keywords.TryGetValue(dotnet, out var keyword))
            return keyword;
        if (dotnet.EndsWith("[]", StringComparison.Ordinal))
            return TypeText(dotnet[..^2]) + "[]";
        if (ApiType(dotnet) is { } api)
            return api.Name;
        return dotnet.Replace('+', '.');
    }

    private string TypeOfModule(string module) => DotnetOfExtern(module) is { } dotnet ? TypeText(dotnet) : module;

    private string ArrayElementText(string module) => DotnetOfExtern(module[..^5]) is { } element ? TypeText(element) : "object";

    private string SlotType(uint slot) => _program.Slot(slot)?.Type ?? string.Empty;

    // ---------------------------------------------------------------- what each slot is

    private bool IsSelf(uint slot) => !_written.Contains(slot) && _program.Slot(slot) is { Value.Kind: PackageProgramValueKind.Self };

    private bool IsConstant(uint slot)
    {
        if (_written.Contains(slot) || _program.Slot(slot) is not { } held)
            return false;
        if (held.Exported || held.Name != null && !held.Name.StartsWith("__", StringComparison.Ordinal) || IsInterfaceName(held.Name))
            return false;
        return held.Value.Kind is PackageProgramValueKind.Null or PackageProgramValueKind.Bool or PackageProgramValueKind.Integer or PackageProgramValueKind.Float
            or PackageProgramValueKind.Double or PackageProgramValueKind.String or PackageProgramValueKind.Type or PackageProgramValueKind.Lanes
            || held.Value.Kind == PackageProgramValueKind.Struct && Literal(held, out bool plain) != "default" && plain;
    }

    // a method's own scratch value: the compiler's names for its temporaries and locals, which it never leaves holding
    // anything a later run reads -xlinka
    private static bool IsScratchName(string? name) => name != null
        && (name.StartsWith("__intnl_", StringComparison.Ordinal) && !name.StartsWith("__intnl_returnJump", StringComparison.Ordinal) || name.StartsWith("__lcl_", StringComparison.Ordinal));

    // names other behaviours reach by text, the method parameters and results among them
    private static bool IsInterfaceName(string? name)
    {
        if (name == null)
            return false;
        if (!name.StartsWith("__", StringComparison.Ordinal) || name == "__returnValue")
            return true;
        return name.Length > 2 && char.IsDigit(name[2]) && (name.EndsWith("__param", StringComparison.Ordinal) || name.EndsWith("__ret", StringComparison.Ordinal));
    }

    private void Classify()
    {
        foreach (var function in _functions.Values)
        {
            foreach (var block in function.Order)
            {
                foreach (var step in block.Steps)
                {
                    foreach (uint w in Access(step).Writes)
                        _written.Add(w);
                    foreach (uint slot in StepSlots(step))
                        Use(slot, function);
                }
                if (block.Exit is Exit.Branch or Exit.Switch)
                    Use(block.Test, function);
            }
        }
        foreach (uint slot in _referenced)
        {
            if (IsSelf(slot) || IsConstant(slot))
                continue;
            var held = _program.Slot(slot);
            var name = held?.Name;
            bool scratch = held != null && !held.Exported && !IsInterfaceName(name) && held.Sync < 0
                && (IsScratchName(name) || (name == null || name.StartsWith("__", StringComparison.Ordinal)) && _users[slot].Count == 1);
            // an array is an object a run can hand on, so it stays with the class; a struct is only its value
            if (scratch && held!.Value.Kind != PackageProgramValueKind.Array)
                _locals.Add(slot);
            else
                _fields.Add(slot);
        }
        // a scratch value a run reads before it writes it holds something over from before, so it stays with the class
        for (int round = 0; round < 8; round++)
        {
            var demoted = new List<uint>();
            foreach (var function in _functions.Values)
            {
                if (function.Entry == null || function.Problem != null)
                    continue;
                var live = Live(function);
                var entry = live.In[function.Entry];
                foreach (var (slot, index) in live.Index)
                {
                    if (entry[index])
                        demoted.Add(slot);
                }
            }
            if (demoted.Count == 0)
                break;
            foreach (uint slot in demoted)
            {
                _locals.Remove(slot);
                _fields.Add(slot);
            }
        }
        foreach (var slot in _program.Heap.Values)
        {
            if (slot.Name != null && (slot.Exported || IsInterfaceName(slot.Name)) && !_locals.Contains(slot.Address) && !IsSelf(slot.Address) && !IsConstant(slot.Address))
                _fields.Add(slot.Address);
        }
        foreach (uint slot in _fields.OrderBy(s => s))
            NameField(slot);
        foreach (uint slot in _locals.OrderBy(s => s))
            NameLocal(slot);
        _result.Fields = _fields.Count;
        _result.Locals = _locals.Count;
    }

    private void Use(uint slot, Function function)
    {
        _referenced.Add(slot);
        if (!_users.TryGetValue(slot, out var users))
            _users[slot] = users = new HashSet<Function>();
        users.Add(function);
    }

    // ---------------------------------------------------------------- names

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if",
        "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void",
        "volatile", "while", "var", "nameof", "gameObject", "transform",
    };

    private static string Identifier(string name)
    {
        var text = new StringBuilder();
        foreach (char c in name)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '_')
                text.Append(c);
        }
        if (text.Length > 0 && char.IsDigit(text[0]))
            text.Insert(0, '_');
        var result = text.ToString();
        return Reserved.Contains(result) ? result + "_" : result;
    }

    private string Unique(string wanted)
    {
        var name = wanted.Length == 0 ? "value" : wanted;
        var candidate = name;
        for (int n = 2; !_taken.Add(candidate); n++)
            candidate = name + "_" + n.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    // a field keeps the slot's own name, which is what saved values and other scripts know it by
    private void NameField(uint slot)
    {
        var name = _program.Slot(slot)?.Name;
        _names[slot] = Unique(name != null ? Identifier(name) : "heap" + slot.ToString(CultureInfo.InvariantCulture));
    }

    private void NameLocal(uint slot)
    {
        var name = _program.Slot(slot)?.Name ?? string.Empty;
        string wanted;
        if (name.StartsWith("__lcl_", StringComparison.Ordinal))
        {
            var rest = name["__lcl_".Length..];
            int cut = rest.IndexOf('_');
            wanted = Identifier(cut > 0 ? rest[..cut] : rest);
            if (wanted.Length == 0 || wanted.StartsWith("__", StringComparison.Ordinal))
                wanted = "local";
        }
        else
        {
            wanted = "t" + slot.ToString(CultureInfo.InvariantCulture);
        }
        _names[slot] = Unique(wanted);
    }

    private string Name(uint slot) => _names.TryGetValue(slot, out var name) ? name : "heap" + slot.ToString(CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- methods

    // the events the world sends a behaviour, by the name the program exports them under, the method that takes them
    // and its parameters with the slot each one lands in
    private static readonly Dictionary<string, (string Method, (string Name, string Type, string Slot)[] Parameters)> Events = BuildEvents();

    private static Dictionary<string, (string, (string, string, string)[])> BuildEvents()
    {
        var events = new Dictionary<string, (string, (string, string, string)[])>(StringComparer.Ordinal);
        const string player = "VRC.SDKBase.VRCPlayerApi";
        void Plain(params string[] names)
        {
            foreach (var name in names)
                events["_" + char.ToLowerInvariant(name[0]) + name[1..]] = (name, Array.Empty<(string, string, string)>());
        }
        void With(string name, params (string, string, string)[] parameters) => events["_" + char.ToLowerInvariant(name[0]) + name[1..]] = (name, parameters);
        Plain("Start", "Update", "LateUpdate", "FixedUpdate", "PostLateUpdate", "OnEnable", "OnDisable", "OnDestroy", "Interact", "OnPickup", "OnDrop",
            "OnPickupUseDown", "OnPickupUseUp", "OnPreSerialization", "OnDeserialization", "OnVideoStart", "OnVideoEnd", "OnVideoReady", "OnVideoPause",
            "OnVideoPlay", "OnVideoLoop", "OnPersistenceUsageUpdated", "OnBecameVisible", "OnBecameInvisible", "OnMouseDown", "OnMouseUp",
            "OnMouseEnter", "OnMouseExit", "OnTransformParentChanged", "OnTransformChildrenChanged", "OnVRCQualitySettingsChanged");
        foreach (var name in new[] { "OnPlayerJoined", "OnPlayerLeft", "OnPlayerRespawn", "OnPlayerTriggerEnter", "OnPlayerTriggerStay", "OnPlayerTriggerExit",
            "OnPlayerCollisionEnter", "OnPlayerCollisionStay", "OnPlayerCollisionExit", "OnPlayerParticleCollision", "OnOwnershipTransferred",
            "OnMasterTransferred", "OnStationEntered", "OnStationExited", "OnAvatarChanged", "OnPlayerRestored", "OnPlayerSuspendChanged",
            "OnPlayerDataStorageWarning", "OnPlayerDataStorageExceeded", "OnPlayerObjectStorageWarning", "OnPlayerObjectStorageExceeded" })
            With(name, ("player", player, "Player"));
        foreach (var name in new[] { "OnTriggerEnter", "OnTriggerStay", "OnTriggerExit" })
            With(name, ("other", "UnityEngine.Collider", "Other"));
        foreach (var name in new[] { "OnCollisionEnter", "OnCollisionStay", "OnCollisionExit" })
            With(name, ("other", "UnityEngine.Collision", "Other"));
        With("OnOwnershipRequest", ("requester", player, "Requester"), ("newOwner", player, "NewOwner"));
        With("OnAvatarEyeHeightChanged", ("player", player, "Player"), ("prevEyeHeightAsMeters", "System.Single", "PrevEyeHeightAsMeters"));
        With("OnPostSerialization", ("result", "VRC.Udon.Common.SerializationResult", "Result"));
        With("OnVideoError", ("videoError", "VRC.SDK3.Components.Video.VideoError", "VideoError"));
        foreach (var name in new[] { "OnStringLoadSuccess", "OnStringLoadError" })
            With(name, ("result", "VRC.SDK3.StringLoading.IVRCStringDownload", "IVRCStringDownload"));
        foreach (var name in new[] { "OnImageLoadSuccess", "OnImageLoadError" })
            With(name, ("result", "VRC.SDK3.Image.IVRCImageDownload", "IVRCImageDownload"));
        With("OnContactEnter", ("info", "VRC.Dynamics.ContactEnterInfo", "ContactInfo"));
        With("OnContactExit", ("info", "VRC.Dynamics.ContactExitInfo", "ContactInfo"));
        foreach (var name in new[] { "InputJump", "InputUse", "InputGrab", "InputDrop" })
            With(name, ("value", "System.Boolean", "BoolValue"), ("args", "VRC.Udon.Common.UdonInputEventArgs", "Args"));
        foreach (var name in new[] { "InputMoveHorizontal", "InputMoveVertical", "InputLookHorizontal", "InputLookVertical" })
            With(name, ("value", "System.Single", "FloatValue"), ("args", "VRC.Udon.Common.UdonInputEventArgs", "Args"));
        foreach (var name in new[] { "MidiNoteOn", "MidiNoteOff" })
            With(name, ("channel", "System.Int32", "Channel"), ("number", "System.Int32", "Number"), ("velocity", "System.Int32", "Velocity"));
        With("MidiControlChange", ("channel", "System.Int32", "Channel"), ("number", "System.Int32", "Number"), ("value", "System.Int32", "Value"));
        With("OnLanguageChanged", ("language", "System.String", "Language"));
        With("OnInputMethodChanged", ("inputMethod", "VRC.SDKBase.VRCInputMethod", "InputMethod"));
        return events;
    }

    private readonly Dictionary<Function, (string Name, string Type, string? Slot)[]> _parameters = new();
    private readonly Dictionary<Function, string> _primary = new();

    private void NameFunctions()
    {
        foreach (var slot in _program.Heap.Values)
        {
            if (slot.Name != null)
                _taken.Add(slot.Name);
        }
        _taken.Add(_className);
        foreach (var function in _functions.Values.OrderBy(f => f.Start))
        {
            if (function.Exports.Count == 0)
            {
                function.Name = Unique("Lifted" + function.Start.ToString("X4", CultureInfo.InvariantCulture));
                continue;
            }
            var export = function.Exports.FirstOrDefault(Events.ContainsKey) ?? function.Exports[0];
            _primary[function] = export;
            if (Events.TryGetValue(export, out var known))
            {
                function.Name = Unique(known.Method);
                var parameters = new List<(string, string, string?)>();
                var prefix = export[1..];
                foreach (var (name, type, suffix) in known.Parameters)
                {
                    var slotName = prefix + suffix;
                    var held = _program.ByName.GetValueOrDefault(slotName);
                    parameters.Add((name, held != null && held.Type.Length > 0 ? held.Type : type, held != null ? slotName : null));
                }
                _parameters[function] = parameters.ToArray();
            }
            else
            {
                function.Name = Unique(Identifier(export));
            }
        }
        // a slot that is a field gets the slot's name, so the names taken so far are the methods' and the heap's
        _taken.Clear();
        foreach (var function in _functions.Values)
            _taken.Add(function.Name);
        _taken.Add(_className);
    }

    // ---------------------------------------------------------------- the class

    private string Write(Dictionary<Function, List<Statement>> bodies)
    {
        var text = new StringBuilder();
        text.Append("// lifted from its compiled program\n");
        int indent = 0;
        if (_namespace.Length > 0)
        {
            text.Append("namespace ").Append(_namespace).Append("\n{\n");
            indent = 1;
        }
        var pad = new string(' ', indent * 4);
        text.Append(pad).Append("public class ").Append(_className).Append(" : ").Append(ClassBase()).Append('\n').Append(pad).Append("{\n");
        var inner = pad + "    ";
        var methods = Methods(bodies, indent, inner);
        // a slot the compiler made for itself that no method reads or writes any more, an argument list a format took
        // over among them, is left out with its start value. one other behaviours reach by name stays -xlinka
        var mentioned = new HashSet<string>(System.Text.RegularExpressions.Regex.Matches(methods, @"[A-Za-z_][A-Za-z0-9_]*").Select(m => m.Value), StringComparer.Ordinal);
        foreach (uint slot in _fields.OrderBy(s => s))
        {
            var held = _program.Slot(slot);
            if (held is { Exported: false, Sync: < 0, Name: { } own } && own.StartsWith("__", StringComparison.Ordinal) && !IsInterfaceName(own)
                && !own.StartsWith("__refl_", StringComparison.Ordinal) && !mentioned.Contains(Name(slot)))
            {
                _result.Fields--;
                continue;
            }
            var type = held?.Type is { Length: > 0 } t ? TypeText(t) : "object";
            text.Append(inner);
            if (held is { Sync: >= 0 })
                text.Append(held.Sync switch { 1 => "[UdonSynced(UdonSyncMode.Linear)] ", 2 => "[UdonSynced(UdonSyncMode.Smooth)] ", _ => "[UdonSynced] " });
            // a behaviour field that starts empty in the program stays empty where the saved values leave it so, it
            // never stands for this behaviour itself the way one that starts as this behaviour does
            if (held is { Type: "VRC.Udon.UdonBehaviour", Value.Kind: PackageProgramValueKind.Null })
                text.Append('[').Append(PackageScriptLowerer.NoSelfDefault).Append("] ");
            text.Append(held is { Exported: true } ? "public " : "private ").Append(type).Append(' ').Append(Name(slot));
            if (held != null && Initializer(held) is { } start)
                text.Append(" = ").Append(start);
            text.Append(";\n");
        }
        text.Append(methods);
        text.Append(pad).Append("}\n");
        if (_namespace.Length > 0)
            text.Append("}\n");
        return text.ToString();
    }

    private string Methods(Dictionary<Function, List<Statement>> bodies, int indent, string inner)
    {
        var text = new StringBuilder();
        foreach (var function in _functions.Values.OrderBy(f => f.Start))
        {
            _result.Entries.AddRange(function.Exports);
            text.Append('\n');
            var parameters = _parameters.GetValueOrDefault(function) ?? Array.Empty<(string, string, string?)>();
            bool open = function.Exports.Count > 0;
            text.Append(inner).Append(open ? "public void " : "private void ").Append(function.Name).Append('(');
            var taken = new HashSet<string>(_taken, StringComparer.Ordinal);
            foreach (uint slot in _fields)
                taken.Add(Name(slot));
            var names = new List<string>();
            for (int i = 0; i < parameters.Length; i++)
            {
                var (name, type, _) = parameters[i];
                var unique = name;
                for (int n = 2; !taken.Add(unique); n++)
                    unique = name + n.ToString(CultureInfo.InvariantCulture);
                names.Add(unique);
                if (i > 0)
                    text.Append(", ");
                text.Append(TypeText(type)).Append(' ').Append(unique);
            }
            text.Append(")\n").Append(inner).Append("{\n");
            var body = inner + "    ";
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].Slot is { } slotName && _program.ByName.TryGetValue(slotName, out var held) && _fields.Contains(held.Address)
                    && (Keywords.ContainsKey(held.Type) || ApiType(held.Type) != null))
                    text.Append(body).Append(Name(held.Address)).Append(" = ").Append(names[i]).Append(";\n");
            }
            foreach (var (extraType, extraName) in function.Extra)
                text.Append(body).Append(extraType).Append(' ').Append(extraName).Append(";\n");
            foreach (uint local in LocalsOf(function))
            {
                var type = SlotType(local);
                text.Append(body).Append(type.Length > 0 ? TypeText(type) : "object").Append(' ').Append(Name(local)).Append(";\n");
            }
            if (bodies.TryGetValue(function, out var statements))
                Print(text, statements, indent + 2);
            else
                text.Append(body).Append("// ").Append(function.Problem ?? "this method does not read").Append('\n');
            text.Append(inner).Append("}\n");
            // further names the same method is exported under call it
            foreach (var alias in function.Exports)
            {
                if (alias == _primary.GetValueOrDefault(function))
                    continue;
                var aliasName = Identifier(alias);
                if (aliasName == function.Name || !_taken.Add(aliasName))
                    continue;
                var passed = string.Join(", ", parameters.Select(p => p.Slot != null && _program.ByName.TryGetValue(p.Slot, out var h) && _fields.Contains(h.Address) ? Name(h.Address) : "default"));
                text.Append('\n').Append(inner).Append("public void ").Append(aliasName).Append("()\n").Append(inner).Append("{\n")
                    .Append(body).Append(function.Name).Append('(').Append(passed).Append(");\n").Append(inner).Append("}\n");
            }
        }
        return text.ToString();
    }

    private IEnumerable<uint> LocalsOf(Function function) => function.UsedLocals.OrderBy(s => s);

    // ---------------------------------------------------------------- values as text

    private string? Initializer(PackageProgramSlot slot)
    {
        var value = slot.Value;
        switch (value.Kind)
        {
            case PackageProgramValueKind.Null:
            case PackageProgramValueKind.Self:
            case PackageProgramValueKind.Unknown:
                return null;
            case PackageProgramValueKind.Bool when !value.Bool:
                return null;
            case PackageProgramValueKind.Integer when value.Integer == 0 && !IsEnum(slot.Type):
                return null;
            case PackageProgramValueKind.Float or PackageProgramValueKind.Double when value.Number == 0 && !double.IsNegative(value.Number):
                return null;
            case PackageProgramValueKind.Array:
                return ArrayLiteral(slot.Type, value);
            // all zeros is where a vector or colour starts anyway. a rotation starts as no turn here, so only one the
            // compiler made to pass or hold a value, always written before it is read, drops its zeros -xlinka
            case PackageProgramValueKind.Lanes when value.Lanes.All(l => l == 0 && !double.IsNegative(l))
                && (!(value.Text is { Length: > 0 } own ? own : slot.Type).EndsWith("Quaternion", StringComparison.Ordinal) || IsPassingName(slot)):
                return null;
        }
        var literal = Literal(slot, out bool plain);
        return plain && literal != "default" ? literal : null;
    }

    private bool IsEnum(string type) => ApiType(type) is { EnumValues: not null };

    // a slot the compiler made to hand a value into or out of a method, or to hold one for a moment
    private static bool IsPassingName(PackageProgramSlot slot) => !slot.Exported && slot.Name is { } name && name.StartsWith("__", StringComparison.Ordinal)
        && (IsScratchName(name) || name.EndsWith("__intnlparam", StringComparison.Ordinal) || name.EndsWith("__param", StringComparison.Ordinal) || name.EndsWith("__ret", StringComparison.Ordinal));

    private string? ArrayLiteral(string type, PackageProgramValue value)
    {
        if (!type.EndsWith("[]", StringComparison.Ordinal) || value.Items.Count > 4096)
            return null;
        var element = type[..^2];
        // an array of nothing but where each item starts anyway is made by its length, one card, not one per item.
        // text and rotations start otherwise here, they keep their items -xlinka
        bool blank = element != "System.String" && !element.EndsWith("Quaternion", StringComparison.Ordinal) && value.Items.All(item => item.Kind switch
        {
            PackageProgramValueKind.Null => true,
            PackageProgramValueKind.Bool => !item.Bool,
            PackageProgramValueKind.Integer => item.Integer == 0 && !IsEnum(element),
            PackageProgramValueKind.Float or PackageProgramValueKind.Double => item.Number == 0 && !double.IsNegative(item.Number),
            PackageProgramValueKind.Lanes => item.Lanes.All(l => l == 0 && !double.IsNegative(l)),
            _ => false,
        });
        if (blank && value.Items.Count > 0)
            return "new " + TypeText(element) + "[" + value.Items.Count.ToString(CultureInfo.InvariantCulture) + "]";
        var items = new List<string>();
        foreach (var item in value.Items)
        {
            var text = ValueText(element, item, out bool plain);
            if (!plain)
                return "new " + TypeText(element) + "[" + value.Items.Count.ToString(CultureInfo.InvariantCulture) + "]";
            items.Add(text);
        }
        return "new " + TypeText(element) + "[] { " + string.Join(", ", items) + " }";
    }

    private string Literal(PackageProgramSlot slot, out bool plain) => ValueText(slot.Type, slot.Value, out plain);

    // plain distinguishes a literal value from a placeholder expression - xlinka
    private string ValueText(string type, PackageProgramValue value, out bool plain)
    {
        plain = true;
        switch (value.Kind)
        {
            case PackageProgramValueKind.Bool:
                return value.Bool ? "true" : "false";
            case PackageProgramValueKind.Integer:
                return IntegerText(type, value.Integer);
            case PackageProgramValueKind.Float:
                return type == "System.Double" ? DoubleText(value.Number) : FloatText(value.Number);
            case PackageProgramValueKind.Double:
                return type == "System.Single" ? FloatText(value.Number) : DoubleText(value.Number);
            case PackageProgramValueKind.String:
                return type == "System.Char" && value.Text is { Length: 1 } single ? "'" + Escape(single, '\'') + "'" : "\"" + Escape(value.Text ?? string.Empty, '"') + "\"";
            case PackageProgramValueKind.Type:
                return value.Text != null ? "typeof(" + TypeText(value.Text) + ")" : "null";
            case PackageProgramValueKind.Self:
                return SelfText(value.Text);
            case PackageProgramValueKind.Null:
                return DefaultText(type);
            case PackageProgramValueKind.Lanes:
                {
                    var of = value.Text is { Length: > 0 } own ? own : type;
                    if (of == "UnityEngine.Color32")
                        return "new UnityEngine.Color32(" + string.Join(", ", value.Lanes.Select(l => ((int)l).ToString(CultureInfo.InvariantCulture))) + ")";
                    if (of is "UnityEngine.Vector2Int" or "UnityEngine.Vector3Int")
                        return "new " + of + "(" + string.Join(", ", value.Lanes.Select(l => ((int)l).ToString(CultureInfo.InvariantCulture))) + ")";
                    return "new " + TypeText(of) + "(" + string.Join(", ", value.Lanes.Select(FloatText)) + ")";
                }
            case PackageProgramValueKind.Struct when value.Text == "VRC.SDKBase.VRCUrl" && value.Members.TryGetValue("url", out var url) && url.Kind is PackageProgramValueKind.String or PackageProgramValueKind.Null:
                return "new VRC.SDKBase.VRCUrl(\"" + Escape(url.Text ?? string.Empty, '"') + "\")";
        }
        plain = false;
        return "default";
    }

    private string IntegerText(string type, long value)
    {
        if (ApiType(type) is { EnumValues: { } values } api)
        {
            foreach (var (name, number) in values)
            {
                if (number == value)
                    return api.Name + "." + name;
            }
            return "((" + api.Name + ")" + value.ToString(CultureInfo.InvariantCulture) + ")";
        }
        return type switch
        {
            "System.Int64" or "System.UInt64" => value.ToString(CultureInfo.InvariantCulture) + "L",
            "System.Single" => FloatText(value),
            "System.Double" => DoubleText(value),
            "System.Boolean" => value != 0 ? "true" : "false",
            "System.UInt32" or "System.Int32" when value > int.MaxValue || value <= int.MinValue => unchecked((int)value) == int.MinValue ? "(-2147483647 - 1)" : unchecked((int)value).ToString(CultureInfo.InvariantCulture),
            _ => value == int.MinValue ? "(-2147483647 - 1)" : value.ToString(CultureInfo.InvariantCulture),
        };
    }

    private static string FloatText(double value)
    {
        float single = (float)value;
        if (float.IsNaN(single))
            return "float.NaN";
        if (float.IsPositiveInfinity(single))
            return "float.PositiveInfinity";
        if (float.IsNegativeInfinity(single))
            return "float.NegativeInfinity";
        return single.ToString("R", CultureInfo.InvariantCulture) + "f";
    }

    private static string DoubleText(double value)
    {
        if (double.IsNaN(value))
            return "double.NaN";
        if (double.IsPositiveInfinity(value))
            return "double.PositiveInfinity";
        if (double.IsNegativeInfinity(value))
            return "double.NegativeInfinity";
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    private string DefaultText(string type) => type switch
    {
        "System.Boolean" => "false",
        "System.Single" => "0f",
        "System.Double" => "0.0",
        "System.Int64" or "System.UInt64" => "0L",
        "System.Int32" or "System.UInt32" or "System.Int16" or "System.UInt16" or "System.Byte" or "System.SByte" => "0",
        "System.String" => "null",
        "UnityEngine.Vector2" or "UnityEngine.Vector3" or "UnityEngine.Vector4" or "UnityEngine.Quaternion" or "UnityEngine.Color" => "new " + type + "()",
        _ => "null",
    };

    private static string Escape(string text, char quote)
    {
        var result = new StringBuilder();
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': result.Append("\\\\"); break;
                case '\n': result.Append("\\n"); break;
                case '\r': result.Append("\\r"); break;
                case '\t': result.Append("\\t"); break;
                case '\0': result.Append("\\0"); break;
                default:
                    if (c == quote)
                        result.Append('\\').Append(c);
                    else if (c < ' ')
                        result.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else
                        result.Append(c);
                    break;
            }
        }
        return result.ToString();
    }
}
