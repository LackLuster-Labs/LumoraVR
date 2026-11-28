// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Script;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// unsupported operations become disconnected placeholders so remaining statements can run - xlinka
public sealed partial class PackageScriptLowerer
{
    private sealed class FieldSlot
    {
        public PackageScriptMember Member = null!;
        public PackageScriptType Type = PackageScriptType.Unknown;
        public LoomExpression? Constant;
        public string? Stored;
        public Dictionary<string, string>? Parts;
        public string? Binding;
        public bool Unsupported;

        // a bool beside a field given an object nothing here can make, true while the field stands for that object.
        // its null test reads it, or a set up done once runs again every time it is checked -xlinka
        public string? Made;
    }

    // Kind is method, get or set for what the script declares, field get and field set for a field another script
    // reaches, named for the by-name entry
    private sealed class FunctionSlot
    {
        public PackageScriptMember Member = null!;
        public string Alias = string.Empty;
        public string Name = string.Empty;
        public string Kind = "method";
        public readonly List<string> Dropped = new();
        public readonly List<(string CSharp, string Port, PackageScriptType Type, string? Modifier, PackageScriptExpression? Default)> Parameters = new();
        public readonly List<(string Port, PackageScriptType Type)> Results = new();
        public PackageScriptType Returns = PackageScriptType.Void;
        public bool? Pure;
        public bool Lowered;
        public int Placeholders;
        public bool Unsupported;
        public LoomFunctionItem? Item;
    }

    private readonly PackageScriptProgram _program;
    private readonly PackageScriptApi _api;
    private readonly NodeRegistry _registry;
    private readonly PackageScriptClass _class;
    private readonly PackageScriptInstance _instance;
    private readonly PackageScriptReport _report = new();
    private readonly PackageScriptConversion _result;

    private readonly List<LoomItem> _refs = new(), _declarations = new(), _lets = new(), _functionItems = new(), _events = new(), _raws = new();
    private readonly HashSet<string> _symbols = new(StringComparer.Ordinal);
    private readonly HashSet<string> _functionNames = new(StringComparer.Ordinal);
    private readonly Dictionary<object, string> _bindingAliases = new();
    private readonly Dictionary<string, FieldSlot> _fields = new(StringComparer.Ordinal);
    private readonly Dictionary<FunctionSlot, FunctionSlot> _functions = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _assignedFields = new(StringComparer.Ordinal);
    private readonly HashSet<string> _newFields = new(StringComparer.Ordinal);
    // a field's Stored Value to the bool saying it holds an object made by a placeholder
    private readonly Dictionary<string, string> _madeOf = new(StringComparer.Ordinal);
    private readonly LoomBlock _init = new();
    private int _temp;
    private string? _selfAlias, _rootAlias;
    private FunctionSlot? _initFunction;

    private PackageScriptLowerer(PackageScriptProgram program, PackageScriptApi api, NodeRegistry registry, PackageScriptClass owner, PackageScriptInstance instance)
    {
        _program = program;
        _api = api;
        _registry = registry;
        _class = owner;
        _instance = instance;
        _result = new PackageScriptConversion { ClassName = owner.FullName, Unit = new LoomUnit(), Report = _report };
        foreach (var keyword in new[] { "self", "root" })
            _symbols.Add(keyword);
    }

    public static PackageScriptConversion Convert(PackageScriptProgram program, PackageScriptApi api, NodeRegistry registry,
        PackageScriptClass owner, PackageScriptInstance instance)
    {
        var lowerer = new PackageScriptLowerer(program, api, registry, owner, instance);
        var result = lowerer._result;
        try
        {
            lowerer.Run();
        }
        catch (PackageScriptException ex)
        {
            result.Problems.Add(ex.ToString());
        }
        var unit = result.Unit;
        lowerer.CarryOn();
        lowerer.DropUnreadLets();
        unit.Items.AddRange(lowerer._refs);
        unit.Items.AddRange(lowerer._declarations);
        unit.Items.AddRange(lowerer._lets);
        unit.Items.AddRange(lowerer._functionItems);
        unit.Items.AddRange(lowerer._events);
        unit.Items.AddRange(lowerer._raws);
        string text;
        try
        {
            text = LoomText.Write(unit);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            result.Problems.Add("the text did not write: " + ex.Message);
            return result;
        }
        var converted = new PackageScriptConversion
        {
            ClassName = result.ClassName,
            Unit = unit,
            Text = text,
            Report = result.Report,
            UsesTriggers = result.UsesTriggers,
            UsesInteract = result.UsesInteract,
            UsesPickup = result.UsesPickup,
        };
        converted.Bindings.AddRange(result.Bindings);
        converted.Problems.AddRange(result.Problems);
        converted.Entries.AddRange(result.Entries);
        var parsed = LoomText.Parse(text, registry);
        if (parsed.Success)
            converted.Graph = parsed.Graph;
        else
            converted.Problems.AddRange(parsed.Diagnostics.Take(6).Select(d => "the text did not read: " + d));
        return converted;
    }

    // a shared read a mapping set up, or a field, that nothing ended up reading, a card left over on its own
    private void DropUnreadLets()
    {
        while (true)
        {
            var read = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in _lets.Concat(_functionItems).Concat(_events).Concat(_raws))
                PackageScriptNames.Collect(item, read);
            int before = _lets.Count + _declarations.Count;
            _lets.RemoveAll(l => l is LoomLetItem let && !read.Contains(let.Name));
            // a field or local nothing reads or writes would be a card on its own
            _declarations.RemoveAll(d => d is LoomDeclarationItem declaration && !read.Contains(declaration.Alias ?? declaration.Name!));
            if (_lets.Count + _declarations.Count == before)
                return;
        }
    }

    // Functions are named before fields so a Function's name hangs on the class alone, the name another script calls it
    // by -xlinka
    private void Run()
    {
        ScanAssignedFields();
        DeclareFunctions();
        foreach (var field in _class.AllFields())
            DeclareField(field);
        foreach (var slot in _functions.Values.ToList())
            LowerFunction(slot);
        Events();
    }

    private void DeclareFunctions()
    {
        foreach (var method in _class.AllMethods())
            DeclareFunction(method);
        foreach (var field in _class.AllFields())
            DeclareAccessors(field);
        DeclareNamedEvent();
        DeclareSyncRequest();
    }

    private PackageScriptException Fail(int line, string message) => new(line, message);

    // ---------------------------------------------------------------- names

    private static readonly HashSet<string> ReservedPorts = new(StringComparer.Ordinal) { "name", "fn", "target", "function", "reason" };

    // a symbol the text can use bare, kept apart from every other one in the script
    private string Symbol(string wanted)
    {
        var clean = new System.Text.StringBuilder();
        foreach (char c in wanted)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '_')
                clean.Append(c);
        }
        var name = clean.ToString().TrimStart('_');
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]))
            name = "v" + name;
        if (name.Length > 56)
            name = name[..56];
        if (LoomSpelling.IsKeyword(name))
            name += "_";
        var candidate = name;
        for (int n = 2; !_symbols.Add(candidate); n++)
            candidate = name + "_" + n.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    private static string PortName(string wanted, HashSet<string> taken)
    {
        var clean = new System.Text.StringBuilder();
        foreach (char c in wanted)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '_')
                clean.Append(c);
        }
        var name = clean.ToString().TrimStart('_');
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]))
            name = "p" + name;
        if (name.Length > 60)
            name = name[..60];
        if (ReservedPorts.Contains(name))
            name += "_";
        var candidate = name;
        for (int n = 2; !taken.Add(candidate); n++)
            candidate = name + n.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    private string Temp(string hint) => Symbol(hint + "_t" + (++_temp).ToString(CultureInfo.InvariantCulture));

    // ---------------------------------------------------------------- bindings

    private string SelfBinding()
    {
        if (_selfAlias != null)
            return _selfAlias;
        _selfAlias = "self";
        _refs.Insert(0, new LoomRefItem { Type = "slot", Name = "self", Path = _instance.ObjectName.Length > 0 ? _instance.ObjectName : null });
        _result.Bindings.Insert(0, new PackageScriptBinding { Name = "self", Key = PackageScriptBinding.Self });
        return _selfAlias;
    }

    private string RootBinding()
    {
        if (_rootAlias != null)
            return _rootAlias;
        SelfBinding();
        _rootAlias = "root";
        _refs.Insert(1, new LoomRefItem { Type = "slot", Name = "root" });
        _result.Bindings.Insert(1, new PackageScriptBinding { Name = "root", Key = PackageScriptBinding.Root });
        return _rootAlias;
    }

    // one binding per object the instance's fields point at, shared by every field that points there
    private string ReferenceBinding(object key, string hint, string type)
    {
        if (_bindingAliases.TryGetValue(key, out var known))
            return known;
        SelfBinding();
        var alias = Symbol(hint);
        _bindingAliases[key] = alias;
        _refs.Add(new LoomRefItem { Type = type, Name = alias, Path = key.ToString() });
        _result.Bindings.Add(new PackageScriptBinding { Name = alias, Type = type, Key = key });
        return alias;
    }

    // ---------------------------------------------------------------- fields

    private void ScanAssignedFields()
    {
        // a field another script writes is written here too
        foreach (var field in _class.AllFields())
        {
            if (_program.Reach.Written.Contains(field.Name))
                _assignedFields.Add(field.Name);
        }
        foreach (var method in _class.AllMethods())
        {
            foreach (var body in new[] { method.Body, method.Getter, method.Setter })
            {
                if (body != null)
                {
                    PackageScriptWalk.Assigned(body, _assignedFields);
                    PackageScriptWalk.MadeByNew(body, _newFields);
                }
            }
            foreach (var expression in new[] { method.ExpressionBody, method.GetterExpression, method.SetterExpression })
            {
                if (expression != null)
                {
                    PackageScriptWalk.Assigned(expression, _assignedFields);
                    PackageScriptWalk.MadeByNew(expression, _newFields);
                }
            }
        }
    }

    // an engine type the table has no member for, so a placeholder object of it is only ever stored, tested and
    // handed on, never asked to do anything a real node would refuse
    private static bool NothingActsOn(PackageScriptType type)
    {
        if (type.Kind != PackageScriptTypeKind.Api || type.Api == null)
            return false;
        for (var at = type.Api; at != null; at = at.Base)
        {
            foreach (var members in at.Members.Values)
            {
                foreach (var member in members)
                {
                    if (member.Mapping != null)
                        return false;
                }
            }
        }
        return true;
    }

    private static bool IsSerialized(PackageScriptMember field)
    {
        if (field.Is("static") || field.Is("const") || field.Is("readonly") || field.HasAttribute("NonSerialized") || field.HasAttribute("System.NonSerialized"))
            return field.HasAttribute("OdinSerialize");
        return field.Is("public") || field.HasAttribute("SerializeField") || field.HasAttribute("SerializeReference") || field.HasAttribute("OdinSerialize");
    }

    private void DeclareField(PackageScriptMember field)
    {
        if (_fields.ContainsKey(field.Name))
            return;
        var slot = new FieldSlot { Member = field, Type = ResolveType(field.Type, field.Owner) };
        if (FieldCollection(field.Name, slot.Type) is { } collection)
            slot.Type = collection;
        _fields[field.Name] = slot;
        // a shader property's number is only ever handed back to a material, which finds the property by its name
        // here, so the field holds the name the number was made from
        if (slot.Type.Loom == "int" && field.Initializer is { Kind: PackageScriptExpressionKind.Invoke, Target: { Kind: PackageScriptExpressionKind.Member, Text: "PropertyToID" } })
            slot.Type = PackageScriptType.String;
        if (field.Kind == PackageScriptMemberKind.Const || (field.Is("static") && field.Is("readonly")))
        {
            if (field.Initializer != null && ConstantOf(field.Initializer, slot.Type) is { } constant)
            {
                slot.Constant = constant;
                return;
            }
        }
        var type = slot.Type;
        if (type.IsComposite)
        {
            slot.Parts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (part, loom) in type.Parts!)
            {
                var alias = Symbol(field.Name + "_" + part);
                _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = loom, Name = alias });
                slot.Parts[part] = alias;
            }
            return;
        }
        if (type.Loom == null)
        {
            slot.Unsupported = true;
            return;
        }
        _instance.Values.TryGetValue(field.Name, out var saved);
        if (!IsSerialized(field))
            saved = null;

        // a world reference nothing reassigns reads its binding straight, one the script writes gets a Stored Value
        // set from it at start
        if (type.IsHandle && type.Kind != PackageScriptTypeKind.Array)
        {
            string? binding = null;
            LoomExpression? own = null;
            if (saved?.Kind == PackageScriptValueKind.Reference)
                binding = saved.Reference != null ? ReferenceBinding(saved.Reference, field.Name, type.Loom) : null;
            // a lifted field marked so held nothing where it was left empty, the way the program it came from ran -xlinka
            if (binding == null && IsSerialized(field) && SelfWhenEmpty(type) && !field.HasAttribute(NoSelfDefault))
            {
                // empty behaviour references bind to self only when the declared type accepts this class - xlinka
                if (!IsBehaviourType(type))
                    binding = SelfBinding();
                else if (type.Kind != PackageScriptTypeKind.Behaviour || _class.DerivesFrom(type.Class!))
                    own = Node("SelfSlot", null);
            }
            if (!_assignedFields.Contains(field.Name) && (binding != null || own != null))
            {
                if (own != null)
                    slot.Constant = own;
                else
                    slot.Binding = binding;
                return;
            }
            slot.Stored = Symbol(field.Name);
            _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = type.Loom, Name = slot.Stored });
            if (binding != null)
                _init.Statements.Add(Write(slot.Stored, new LoomNameExpression { Name = binding }));
            else if (own != null)
                _init.Statements.Add(Write(slot.Stored, own));
            if (_newFields.Contains(field.Name) && !_program.Reach.Written.Contains(field.Name) && NothingActsOn(type))
            {
                slot.Made = Symbol(field.Name + "Made");
                _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "bool", Name = slot.Made });
                _madeOf[slot.Stored] = slot.Made;
            }
            return;
        }

        slot.Stored = Symbol(field.Name);
        var declaration = new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = type.Loom, Name = slot.Stored };
        _declarations.Add(declaration);
        if (type.Kind == PackageScriptTypeKind.Array)
        {
            var list = saved != null ? ListFromSaved(saved, type, field.Name) : null;
            if (list != null)
            {
                _init.Statements.AddRange(list.Value.Statements);
                _init.Statements.Add(Write(slot.Stored, list.Value.Value));
            }
            else if (field.Initializer != null)
            {
                _pendingInits.Add((slot, field.Initializer));
            }
            else if (IsSerialized(field))
            {
                // a saved array the file left out starts empty, never null
                var alias = Temp(field.Name + "_list");
                _init.Statements.Add(new LoomNodeStatement { Call = (LoomCall)NewList(type.Element!), Alias = alias, UsesVar = true });
                _init.Statements.Add(Write(slot.Stored, Port(new LoomNameExpression { Name = alias }, "list")));
            }
            return;
        }
        LoomExpression? initial = saved != null ? LiteralFromSaved(saved, type) : null;
        if (initial == null && field.Initializer != null)
        {
            initial = ConstantOf(field.Initializer, type);
            if (initial == null)
                _pendingInits.Add((slot, field.Initializer));
        }
        if (initial == null && type.Kind == PackageScriptTypeKind.String && IsSerialized(field) && field.Initializer == null)
            initial = new LoomLiteral { Kind = LoomLiteralKind.String, Text = string.Empty };
        if (initial is LoomLiteral literal && !IsDefaultLiteral(literal, type))
            declaration.Initial = literal;
    }

    private readonly List<(FieldSlot Slot, PackageScriptExpression Value)> _pendingInits = new();

    internal const string NoSelfDefault = "NoSelfDefault";

    // the field kinds a running behaviour fills with its own object when the file left them empty
    private static bool SelfWhenEmpty(PackageScriptType type)
        => type.Kind == PackageScriptTypeKind.Behaviour
            || type.Api?.Name is "UnityEngine.GameObject" or "UnityEngine.Transform" or "VRC.Udon.UdonBehaviour" or "UdonSharp.UdonSharpBehaviour";

    private static bool IsDefaultLiteral(LoomLiteral literal, PackageScriptType type) => literal.Kind switch
    {
        LoomLiteralKind.Bool => !literal.Bool,
        LoomLiteralKind.Number => literal.Number == 0 && !double.IsNegative(literal.Number),
        LoomLiteralKind.String => string.IsNullOrEmpty(literal.Text) && type.Kind != PackageScriptTypeKind.String,
        LoomLiteralKind.Numbers => type.Loom != "floatQ" && literal.Numbers.All(n => n == 0 && !double.IsNegative(n)),
        _ => false,
    };

    private LoomExpression? LiteralFromSaved(PackageScriptValue saved, PackageScriptType type)
    {
        if (saved.Kind == PackageScriptValueKind.String && type.Kind != PackageScriptTypeKind.String && type.Loom != "string")
        {
            var text = saved.Text ?? string.Empty;
            if (type.Kind == PackageScriptTypeKind.Bool)
                return Lit(text is "1" or "true" or "True");
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                return null;
            saved = PackageScriptValue.Of(parsed);
        }
        switch (type.Kind)
        {
            case PackageScriptTypeKind.Bool:
                return saved.Kind switch
                {
                    PackageScriptValueKind.Bool => Lit(saved.Bool),
                    PackageScriptValueKind.Number => Lit(saved.Number != 0),
                    _ => null,
                };
            case PackageScriptTypeKind.Int:
            case PackageScriptTypeKind.Enum:
                return saved.Kind == PackageScriptValueKind.Number ? Lit((int)saved.Number) : saved.Kind == PackageScriptValueKind.Bool ? Lit(saved.Bool ? 1 : 0) : null;
            case PackageScriptTypeKind.Long:
                return saved.Kind == PackageScriptValueKind.Number ? new LoomLiteral { Kind = LoomLiteralKind.Number, Number = System.Math.Truncate(saved.Number), NumberType = "long" } : null;
            case PackageScriptTypeKind.Float:
                return saved.Kind == PackageScriptValueKind.Number ? Lit((float)saved.Number) : null;
            case PackageScriptTypeKind.Double:
                return saved.Kind == PackageScriptValueKind.Number ? LitDouble(saved.Number) : null;
            case PackageScriptTypeKind.String:
                return saved.Kind == PackageScriptValueKind.String ? Lit(saved.Text ?? string.Empty) : saved.Kind == PackageScriptValueKind.Null ? Lit(string.Empty) : null;
            case PackageScriptTypeKind.Api when saved.Kind == PackageScriptValueKind.Numbers:
                return LanesLiteral(saved.Numbers, type);
            case PackageScriptTypeKind.Api when type.Loom == "string" && saved.Kind == PackageScriptValueKind.String:
                return Lit(saved.Text ?? string.Empty);
            case PackageScriptTypeKind.Api when type.Loom == "int" && saved.Kind == PackageScriptValueKind.Number:
                return Lit((int)saved.Number);
        }
        return null;
    }

    private static LoomExpression? LanesLiteral(double[] lanes, PackageScriptType type)
    {
        int want = type.Loom switch
        {
            "float2" => 2,
            "float3" => 3,
            "float4" or "floatQ" or "color" or "colorHDR" => 4,
            _ => 0,
        };
        if (want == 0 || lanes.Length < want)
            return null;
        var values = new double[want];
        for (int i = 0; i < want; i++)
            values[i] = (float)lanes[i];
        return new LoomLiteral { Kind = LoomLiteralKind.Numbers, Numbers = values };
    }

    // an array the instance was saved with, as statements that build the list and the list's name
    private (List<LoomStatement> Statements, LoomExpression Value)? ListFromSaved(PackageScriptValue saved, PackageScriptType type, string hint)
    {
        if (saved.Kind != PackageScriptValueKind.List)
            return null;
        var element = type.Element!;
        var statements = new List<LoomStatement>();
        var alias = Temp(hint + "_list");
        var list = new LoomNodeStatement { Call = NewList(element) as LoomCall, Alias = alias, UsesVar = true };
        statements.Add(list);
        foreach (var item in saved.Items)
        {
            LoomExpression? value;
            if (item.Kind == PackageScriptValueKind.Reference)
                value = item.Reference != null ? new LoomNameExpression { Name = ReferenceBinding(item.Reference, hint, element.Loom ?? "slot") } : null;
            else
                value = LiteralFromSaved(item, element);
            var add = Node("ListAdd", element.Loom!, ("list", Port(new LoomNameExpression { Name = alias }, "list")), ("item", value));
            statements.Add(new LoomNodeStatement { Call = add });
        }
        return (statements, Port(new LoomNameExpression { Name = alias }, "list"));
    }

    // ---------------------------------------------------------------- functions

    private static readonly HashSet<string> EditorOnly = new(StringComparer.Ordinal) { "OnDrawGizmos", "OnDrawGizmosSelected", "OnValidate" };

    private void DeclareFunction(PackageScriptMember member)
    {
        if (member.Kind == PackageScriptMemberKind.Method && (member.Body == null && member.ExpressionBody == null))
            return;
        if (member.Kind == PackageScriptMemberKind.Method && EditorOnly.Contains(member.Name) && member.Parameters.Count == 0)
            return;
        if (member.TypeParameters.Count > 0)
        {
            _report.Notes.Add($"{member.Name}: generic methods are not converted");
            return;
        }
        if (member.Kind == PackageScriptMemberKind.Property)
        {
            if (member.HasGetter && (member.Getter != null || member.GetterExpression != null))
                AddFunction(member, "get");
            if (member.HasSetter && (member.Setter != null || member.SetterExpression != null))
                AddFunction(member, "set");
            return;
        }
        AddFunction(member, "method");
    }

    private void AddFunction(PackageScriptMember member, string kind)
    {
        var slot = new FunctionSlot { Member = member, Kind = kind };
        var wanted = kind switch
        {
            "get" => "get_" + member.Name,
            "set" => "set_" + member.Name,
            _ => member.Name,
        };
        // a Function's name is a plain identifier and not a node's class, which a call would read as that node
        var plain = wanted.TrimStart('_');
        if (plain.Length == 0 || !char.IsAsciiLetter(plain[0]))
            plain = "m" + plain;
        if (_registry.TryGetDefinition(plain, out _))
            plain = "Do" + plain;
        var name = plain;
        for (int n = 2; !_functionNames.Add(name) || !_symbols.Add(name); n++)
            name = plain + "_" + n.ToString(CultureInfo.InvariantCulture);
        slot.Name = name;
        slot.Alias = name;
        var ports = new HashSet<string>(StringComparer.Ordinal);
        if (kind == "set")
        {
            slot.Parameters.Add(("value", PortName("value", ports), ResolveType(member.Type, member.Owner), null, null));
        }
        else if (kind == "method")
        {
            foreach (var parameter in member.Parameters)
            {
                // converted scripts do not consume device metadata - xlinka
                if (IsInputArguments(parameter.Type))
                {
                    slot.Dropped.Add(parameter.Name);
                    continue;
                }
                slot.Parameters.Add((parameter.Name, PortName(parameter.Name, ports), ResolveType(parameter.Type, member.Owner), parameter.Modifier, parameter.Default));
            }
        }
        slot.Returns = kind == "set" ? PackageScriptType.Void : ResolveType(member.Type, member.Owner);
        // a Function's ports are one set of names across what goes in and what comes out
        if (slot.Returns.Kind != PackageScriptTypeKind.Void)
            slot.Results.Add((PortName("result", ports), slot.Returns));
        for (int i = 0; i < slot.Parameters.Count; i++)
        {
            var parameter = slot.Parameters[i];
            if (parameter.Modifier == "ref")
                slot.Results.Add((PortName(parameter.Port + "Out", ports), parameter.Type));
            else if (parameter.Modifier == "out")
                slot.Results.Add((parameter.Port, parameter.Type));
        }
        slot.Unsupported = slot.Parameters.Any(p => p.Type.Loom == null && !PartsParameter(p.Type, p.Modifier)) || slot.Results.Any(r => r.Type.Loom == null)
            || slot.Parameters.Any(p => p.Modifier == "params");
        _functions[slot] = slot;
        if (kind == "method" && member.Parameters.Count == 0 && !slot.Unsupported)
            _result.Entries.Add(member.Name + "=" + name);
    }

    private FunctionSlot? FunctionOf(PackageScriptMember member, string kind)
    {
        foreach (var slot in _functions.Values)
        {
            if (ReferenceEquals(slot.Member, member) && slot.Kind == kind)
                return slot;
        }
        return null;
    }

    private void LowerFunction(FunctionSlot slot)
    {
        if (slot.Lowered)
            return;
        if (slot.Kind is "field get" or "field set" or "named" or "sync request")
        {
            LowerMade(slot);
            return;
        }
        slot.Lowered = true;
        if (slot.Unsupported)
        {
            _report.Notes.Add($"{slot.Name}: takes or gives a type that has no Loom form, its calls are placeholders");
            return;
        }
        _report.Functions++;
        var item = new LoomFunctionItem
        {
            Name = slot.Name,
            Parameters = new List<LoomParameter>(),
        };
        foreach (var parameter in slot.Parameters)
        {
            if (parameter.Modifier == "out")
                continue;
            if (PartsParameter(parameter.Type, parameter.Modifier))
            {
                foreach (var (_, loom, port) in PartPorts(parameter.Port, parameter.Type))
                    item.Parameters.Add(new LoomParameter { Type = loom, Name = port });
                continue;
            }
            item.Parameters.Add(new LoomParameter { Type = LoomTypeOf(parameter.Type, slot.Member.Line), Name = parameter.Port });
        }
        foreach (var (port, type) in slot.Results)
            item.Results.Add(new LoomParameter { Type = LoomTypeOf(type, slot.Member.Line), Name = port });
        slot.Item = item;
        _functionItems.Add(item);

        var context = new Context(this, slot, item.Body);
        var member = slot.Member;
        int raws = _raws.Count, lets = _lets.Count, declarations = _declarations.Count, functions = _functionItems.Count;
        var lowered = _functions.Values.Where(f => f.Lowered).ToHashSet();
        _lowering.Push(slot);
        try
        {
            // parameters the body writes, and out ones, live in locals for the call
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            var body = slot.Kind switch
            {
                "get" => member.Getter,
                "set" => member.Setter,
                _ => member.Body,
            };
            var expression = slot.Kind switch
            {
                "get" => member.GetterExpression,
                "set" => member.SetterExpression,
                _ => member.ExpressionBody,
            };
            if (body != null)
                PackageScriptWalk.Assigned(body, assigned);
            if (expression != null)
                PackageScriptWalk.Assigned(expression, assigned);
            context.Push();
            foreach (var dropped in slot.Dropped)
                context.Parameter(dropped, Lit(0), PackageScriptType.Unknown);
            foreach (var parameter in slot.Parameters)
            {
                var read = (LoomExpression)Port(new LoomNameExpression { Name = slot.Alias }, parameter.Port);
                if (PartsParameter(parameter.Type, parameter.Modifier))
                {
                    // a struct comes in a port per part and is held in a local per part
                    var held = context.Declare(parameter.CSharp, parameter.Type, member.Line);
                    foreach (var (part, _, port) in PartPorts(parameter.Port, parameter.Type))
                        context.Emit(Write(held.Parts![part], Port(new LoomNameExpression { Name = slot.Alias }, port)));
                    continue;
                }
                if (parameter.Modifier is "out" or "ref" || assigned.Contains(parameter.CSharp))
                {
                    // a parameter's type always has a Loom form here, a function with any other is never lowered
                    var local = context.Declare(parameter.CSharp, parameter.Type, member.Line);
                    var alias = local.Alias!;
                    if (parameter.Modifier != "out")
                        context.Emit(Write(alias, read));
                    if (parameter.Modifier is "out" or "ref")
                        context.Outs.Add((ResultPort(slot, parameter.Port), alias));
                }
                else
                {
                    context.Parameter(parameter.CSharp, read, parameter.Type);
                }
            }
            if (body != null)
            {
                Statements(body.Body, context);
            }
            else if (expression != null)
            {
                if (slot.Returns.Kind == PackageScriptTypeKind.Void)
                {
                    ExpressionStatement(expression, context);
                }
                else
                {
                    var value = Expression(expression, context, slot.Returns);
                    Return(Convert(value, slot.Returns, context, expression.Line), context);
                }
            }
            context.Pop();
        }
        catch (PackageScriptException ex)
        {
            _report.Notes.Add($"{slot.Name}: {ex}");
            _raws.RemoveRange(raws, _raws.Count - raws);
            _lets.RemoveRange(lets, _lets.Count - lets);
            _declarations.RemoveRange(declarations, _declarations.Count - declarations);
            foreach (var f in _functions.Values)
            {
                if (f.Lowered && !lowered.Contains(f) && !ReferenceEquals(f, slot))
                {
                    f.Lowered = false;
                    f.Pure = null;
                    f.Placeholders = 0;
                    if (f.Item != null)
                        _functionItems.Remove(f.Item);
                }
            }
            item.Body.Statements.Clear();
            context.Block = item.Body;
            context.Outs.Clear();
            Unsupported("method " + slot.Name, ex.Message, context);
        }
        finally
        {
            _lowering.Pop();
        }
        // a body that is one Return of values with no flow can be read as a value where it is called
        slot.Pure = slot.Results.Count == 1 && slot.Parameters.All(p => p.Modifier == null) && slot.Placeholders == 0
            && item.Body.Statements.Count == 1 && item.Body.Statements[0] is LoomReturnStatement;
        // a body that can run off its end still hands back what Loom needs, the defaults and the outs as they are
        if (slot.Results.Count > 0 && !EndsInReturn(item.Body))
            context.Block.Statements.Add(DefaultReturn(slot, context));
    }

    private static string ResultPort(FunctionSlot slot, string parameterPort)
    {
        foreach (var (port, _) in slot.Results)
        {
            if (port == parameterPort)
                return port;
        }
        foreach (var (port, _) in slot.Results)
        {
            if (port.StartsWith(parameterPort + "Out", StringComparison.Ordinal))
                return port;
        }
        return parameterPort;
    }

    private static bool EndsInReturn(LoomBlock block)
    {
        if (block.Statements.Count == 0)
            return false;
        var last = block.Statements[^1];
        if (last is LoomReturnStatement)
            return true;
        if (last is LoomNodeStatement { Keyword: "if" } branch && branch.Main != null && branch.Else != null)
            return EndsInReturn(branch.Main) && EndsInReturn(branch.Else);
        return false;
    }

    private LoomReturnStatement DefaultReturn(FunctionSlot slot, Context context)
    {
        var back = new LoomReturnStatement();
        foreach (var (port, type) in slot.Results)
        {
            var outLocal = context.Outs.FirstOrDefault(o => o.Port == port);
            if (outLocal.Local != null)
                back.Arguments.Add(new LoomArgument { Name = port, Value = new LoomNameExpression { Name = outLocal.Local } });
            else if (DefaultLiteral(type) is { } value)
                back.Arguments.Add(new LoomArgument { Name = port, Value = value });
        }
        return back;
    }

    // ---------------------------------------------------------------- events

    private void Events()
    {
        var init = new LoomBlock();
        foreach (var (slot, value) in _pendingInits)
        {
            var context = new Context(this, null, init);
            context.Push();
            try
            {
                var lowered = Expression(value, context, slot.Type);
                context.Emit(Write(slot.Stored!, Convert(lowered, slot.Type, context, value.Line).Expr ?? DefaultLiteral(slot.Type)!));
            }
            catch (PackageScriptException ex)
            {
                _report.Notes.Add($"{slot.Member.Name} start value: {ex}");
            }
            context.Pop();
        }
        init.Statements.InsertRange(0, _init.Statements);
        if (init.Statements.Count > 0)
        {
            var alias = Symbol("StartValues");
            _functionNames.Add(alias);
            var name = alias;
            // the values a behaviour starts with are there before anything asks it for anything, so they go in once,
            // from its own start or from the first call another graph makes into it, whichever comes first -xlinka
            var set = Symbol("startValuesSet");
            _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "bool", Name = set });
            var once = new LoomBlock();
            once.Statements.Add(Write(set, Lit(true)));
            once.Statements.AddRange(init.Statements);
            var body = Block(new LoomNodeStatement
            {
                Keyword = "if",
                Call = KeywordCall("if", ("condition", Node("Not", "bool", ("value", new LoomNameExpression { Name = set })))),
                Main = once,
            });
            var item = new LoomFunctionItem { Name = name, Parameters = new List<LoomParameter>(), Body = body };
            _functionItems.Insert(0, item);
            _initFunction = new FunctionSlot { Name = name, Alias = alias };
            // a field read or written by name on its own, one the start values never set, has nothing to wait for
            var started = new HashSet<string>(StringComparer.Ordinal);
            foreach (var statement in once.Statements)
            {
                if (statement is LoomAssignStatement write)
                    started.Add(write.Name);
                else
                    PackageScriptNames.Collect(new LoomBlock { Statements = { statement } }, started);
            }
            foreach (var fn in _functions.Values)
            {
                if (CalledFromOutside(fn) && fn.Item != null && fn.Pure != true && !PlainAccessor(fn, started))
                    fn.Item.Body.Statements.Insert(0, CallStatement(alias));
            }
        }

        var start = new LoomBlock();
        if (_initFunction != null)
            start.Statements.Add(CallStatement(_initFunction.Alias));
        var onEnable = Method("OnEnable");
        var onStart = Method("Start");
        if (onEnable != null)
            start.Statements.Add(CallStatement(onEnable.Alias));
        if (onStart != null)
            start.Statements.Add(CallStatement(onStart.Alias));
        if (start.Statements.Count > 0)
        {
            AddEvent(Event("OnStart"), null, start);
            _report.EventsMapped += (onEnable != null ? 1 : 0) + (onStart != null ? 1 : 0);
        }
        if (onEnable != null)
            AddEvent(Event("OnActivated"), null, Block(CallStatement(onEnable.Alias)));
        if (Method("OnDisable") is { } onDisable)
        {
            AddEvent(Event("OnDeactivated"), null, Block(CallStatement(onDisable.Alias)));
            _report.EventsMapped++;
        }
        var update = Method("Update");
        var late = Method("LateUpdate");
        // the step after the late one, where things follow a person's body once it has its pose for the frame, is
        // the end of the same frame here
        var postLate = Method("PostLateUpdate");
        var frame = new LoomBlock();
        FixedSteps(frame);
        if (update != null)
            frame.Statements.Add(CallStatement(update.Alias));
        if (late != null)
            frame.Statements.Add(CallStatement(late.Alias));
        if (postLate != null)
            frame.Statements.Add(CallStatement(postLate.Alias));
        _report.EventsMapped += (update != null ? 1 : 0) + (late != null ? 1 : 0) + (postLate != null ? 1 : 0);
        InputPolling(frame);
        NetworkEvents(start, frame);
        if (start.Statements.Count > 0 && !_events.Any(e => e is LoomEventItem { Call.Name: "OnStart" }))
        {
            AddEvent(Event("OnStart"), null, start);
            _report.EventsMapped += (onEnable != null ? 1 : 0) + (onStart != null ? 1 : 0);
        }
        if (frame.Statements.Count > 0)
            AddEvent(Event("OnLocalUpdate"), null, frame);
        if (Method("Interact") is { } interact)
        {
            AddEvent(Event("OnBeamClick", ("source", new LoomNameExpression { Name = SelfBinding() })), null, Block(CallStatement(interact.Alias)));
            _result.UsesInteract = true;
            _report.EventsMapped++;
        }
        PlayerEvent("OnPlayerTriggerEnter", "OnPersonEnter", trigger: true);
        PlayerEvent("OnPlayerTriggerExit", "OnPersonExit", trigger: true);
        PlayerEvent("OnPlayerCollisionEnter", "OnPersonEnter", trigger: false);
        PlayerEvent("OnPlayerCollisionExit", "OnPersonExit", trigger: false);
        PayloadEvent("OnPlayerJoined", Event("OnUserJoined", ("onlyHost", Lit(false))), "user");
        PayloadEvent("OnPlayerLeft", Event("OnUserLeft", ("onlyHost", Lit(false))), "user");
        PayloadEvent("OnPlayerRespawn", Event("OnUserRespawned"), "user");
        PayloadEvent("OnTriggerEnter", Event("OnTriggerEnter", ("source", new LoomNameExpression { Name = SelfBinding() }), ("everyMachine", Lit(true))), "other", trigger: true);
        PayloadEvent("OnTriggerExit", Event("OnTriggerExit", ("source", new LoomNameExpression { Name = SelfBinding() }), ("everyMachine", Lit(true))), "other", trigger: true);
        PayloadEvent("OnPickup", Event("OnGrabbed", ("source", new LoomNameExpression { Name = SelfBinding() })), null);
        PayloadEvent("OnDrop", Event("OnLetGo", ("source", new LoomNameExpression { Name = SelfBinding() })), null);
        ContactEvents();
        RestoredEvent();
        if (Method("OnPickup") != null || Method("OnDrop") != null)
            _result.UsesPickup = true;

        foreach (var (name, reason) in Unmapped)
        {
            if (Mapped(name))
                continue;
            if (_class.Methods(name).Any(m => m.Body != null || m.ExpressionBody != null))
            {
                var key = name + " (" + reason + ")";
                _report.EventsUnmapped[key] = _report.EventsUnmapped.GetValueOrDefault(key) + 1;
            }
        }
    }

    // the network events NetworkEvents turned into flow, the sync ones only where the script publishes
    private bool Mapped(string name) => name switch
    {
        "OnDeserialization" or "OnPreSerialization" => _syncSend != null,
        "OnPostSerialization" => _syncSend != null && Method(name) != null,
        "OnOwnershipTransferred" => Method(name) != null || Method(name, 1) != null,
        "OnStringLoadSuccess" or "OnStringLoadError" or "OnContactEnter" or "OnContactExit" or "OnPlayerRestored" => Method(name, 1) is { Unsupported: false },
        _ => false,
    };

    private static bool PlainAccessor(FunctionSlot fn, HashSet<string> started)
    {
        if (fn.Kind is not ("field get" or "field set") || fn.Item?.Body.Statements is not [LoomAssignStatement or LoomReturnStatement])
            return false;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        PackageScriptNames.Collect(fn.Item.Body, touched);
        return !touched.Overlaps(started);
    }

    private static bool CalledFromOutside(FunctionSlot fn) => fn.Kind switch
    {
        "field get" or "field set" or "named" or "sync request" => true,
        "method" or "get" or "set" => fn.Member.Is("public") && !fn.Member.Is("static") && !fn.Unsupported,
        _ => false,
    };

    // events a script can have that start no flow here yet, and why
    private static readonly (string Name, string Reason)[] Unmapped =
    {
        ("OnDeserialization", "sync"), ("OnPreSerialization", "sync"), ("OnPostSerialization", "sync"),
        ("OnOwnershipTransferred", "ownership"), ("OnOwnershipRequest", "ownership"),
        ("InputDrop", "no node"),
        ("OnContactEnter", "no node"), ("OnContactExit", "no node"), ("OnStringLoadSuccess", "no node"), ("OnStringLoadError", "no node"),
        ("OnPlayerRestored", "no node"), ("OnPlayerDataUpdated", "no node"), ("OnStationEntered", "no node"), ("OnStationExited", "no node"),
        ("OnPlayerTriggerStay", "no node"), ("OnAvatarEyeHeightChanged", "player"), ("OnCollisionEnter", "no node"),
        ("OnVideoReady", "no node"), ("OnVideoEnd", "no node"), ("OnVideoStart", "no node"), ("OnVideoError", "no node"),
    };

    private FunctionSlot? Method(string name, int parameters = 0)
    {
        foreach (var slot in _functions.Values)
        {
            if (slot.Kind == "method" && slot.Member.Name == name && slot.Parameters.Count == parameters)
                return slot;
        }
        return null;
    }

    private void PlayerEvent(string method, string eventType, bool trigger)
    {
        var slot = Method(method, 1);
        if (slot == null)
            return;
        var alias = Symbol("e_" + method);
        var call = new LoomCall { Name = slot.Alias };
        call.Arguments.Add(new LoomArgument { Name = slot.Parameters[0].Port, Value = Port(new LoomNameExpression { Name = alias }, "user") });
        AddEvent(Event(eventType, ("source", new LoomNameExpression { Name = SelfBinding() }), ("everyMachine", Lit(true))), alias,
            Block(new LoomNodeStatement { Call = call }));
        if (trigger)
            _result.UsesTriggers = true;
        _report.EventsMapped++;
    }

    private void PayloadEvent(string method, LoomCall eventCall, string? payload, bool trigger = false)
    {
        var slot = Method(method, payload == null ? 0 : 1);
        if (slot == null)
            return;
        var alias = payload != null ? Symbol("e_" + method) : null;
        var call = new LoomCall { Name = slot.Alias };
        if (payload != null)
            call.Arguments.Add(new LoomArgument { Name = slot.Parameters[0].Port, Value = Port(new LoomNameExpression { Name = alias! }, payload) });
        AddEvent(eventCall, alias, Block(new LoomNodeStatement { Call = call }));
        if (trigger)
            _result.UsesTriggers = true;
        _report.EventsMapped++;
    }

    private void AddEvent(LoomCall call, string? alias, LoomBlock body)
        => _events.Add(new LoomEventItem { Call = call, Alias = alias, Body = body });

    private static LoomCall Event(string type, params (string Port, LoomExpression Value)[] values)
    {
        var call = new LoomCall { Name = type };
        foreach (var (port, value) in values)
            call.Arguments.Add(new LoomArgument { Name = port, Value = value });
        return call;
    }

    private static LoomBlock Block(params LoomStatement[] statements)
    {
        var block = new LoomBlock();
        block.Statements.AddRange(statements);
        return block;
    }

    private static LoomNodeStatement CallStatement(string function) => new() { Call = new LoomCall { Name = function } };
}
