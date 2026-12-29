// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Lumora.Core.Assets.Interop.Scripts;

namespace Lumora.Core.Assets.Interop.Unity;

// graph programs use the same script lowerer and unsupported nodes are reported - xlinka
internal static class UnityGraphSource
{
    public sealed class Written
    {
        public string Text = string.Empty;
        public int Nodes, Events, LeftOut;
    }

    private sealed class GraphNode
    {
        public string Kind = string.Empty;
        public string Uid = string.Empty;
        public readonly List<string> Inputs = new();
        public readonly List<string> Flows = new();
        public readonly List<(string Text, UnityRef Object)> Values = new();
    }

    private sealed class Variable
    {
        public string Name = string.Empty;
        public string Type = string.Empty;
        public string Extern = string.Empty;
        public bool Public;
        public string? Start;
    }

    private static readonly HashSet<string> PersonEvents = new(StringComparer.Ordinal)
    {
        "OnPlayerTriggerEnter", "OnPlayerTriggerExit", "OnPlayerTriggerStay", "OnPlayerCollisionEnter", "OnPlayerCollisionExit",
        "OnPlayerCollisionStay", "OnPlayerJoined", "OnPlayerLeft", "OnPlayerRespawn", "OnPlayerRestored",
    };

    private static readonly HashSet<string> ColliderEvents = new(StringComparer.Ordinal) { "OnTriggerEnter", "OnTriggerExit", "OnTriggerStay" };

    private const string PlayerExtern = "VRCSDKBaseVRCPlayerApi";
    private const string ColliderExtern = "UnityEngineCollider";
    private const string SelfBehaviourExtern = "VRCUdonUdonBehaviour";
    private const string ReceiverExtern = "VRCUdonCommonInterfacesIUdonEventReceiver";
    private const string ObjectExtern = "UnityEngineGameObject";
    private const string TransformExtern = "UnityEngineTransform";
    private const int MaxFlowSteps = 4096;

    public static Written? Write(UnityDocument asset, PackageScriptApi api, string className)
    {
        if (asset["graphData"]?["nodes"] is not UnitySeq list)
            return null;
        var nodes = new List<GraphNode>();
        foreach (var item in list.Items)
        {
            var node = new GraphNode { Kind = item["fullName"]?.Text ?? string.Empty, Uid = item["uid"]?.Text ?? string.Empty };
            if (item["nodeUIDs"] is UnitySeq inputs)
                node.Inputs.AddRange(inputs.Items.Select(i => i.Text ?? string.Empty));
            if (item["flowUIDs"] is UnitySeq flows)
                node.Flows.AddRange(flows.Items.Select(i => i.Text ?? string.Empty));
            if (item["nodeValues"] is UnitySeq values)
                node.Values.AddRange(values.Items.Select(v => (v["stringValue"]?.Text ?? string.Empty, v["unityObjectValue"]?.Ref ?? default)));
            if (node.Uid.Length > 0)
                nodes.Add(node);
        }
        return new Writer(api, nodes).Run(className);
    }

    private sealed class Writer
    {
        private readonly PackageScriptApi _api;
        private readonly List<GraphNode> _nodes;
        private readonly Dictionary<string, GraphNode> _byUid = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Variable> _variables = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _parameters = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);
        private readonly HashSet<string> _read = new(StringComparer.Ordinal);
        private int _temp, _leftOut;

        public Writer(PackageScriptApi api, List<GraphNode> nodes)
        {
            _api = api;
            _nodes = nodes;
            foreach (var node in nodes)
            {
                _byUid.TryAdd(node.Uid, node);
                foreach (var input in node.Inputs)
                    if (input.Length > 0)
                        _read.Add(input.Split('|')[0]);
            }
        }

        public Written Run(string className)
        {
            foreach (var node in _nodes.Where(n => n.Kind.StartsWith("Variable_", StringComparison.Ordinal)))
                DeclareVariable(node);
            var methods = new Dictionary<string, (string Head, StringBuilder Body)>(StringComparer.Ordinal);
            int events = 0;
            foreach (var node in _nodes.Where(n => n.Kind.StartsWith("Event_", StringComparison.Ordinal)))
            {
                var name = node.Kind == "Event_Custom" ? Identifier(Value(node, 0)) : node.Kind["Event_".Length..];
                if (name.Length == 0)
                {
                    _leftOut++;
                    continue;
                }
                string head;
                if (PersonEvents.Contains(name))
                {
                    _parameters[node.Uid] = "player";
                    head = $"public void {name}({TypeName(PlayerExtern)} player)";
                }
                else if (ColliderEvents.Contains(name))
                {
                    _parameters[node.Uid] = "other";
                    head = $"public void {name}({TypeName(ColliderExtern)} other)";
                }
                else
                {
                    head = $"public void {name}()";
                }
                if (!methods.TryGetValue(name, out var method))
                    methods[name] = method = (head, new StringBuilder());
                foreach (var flow in node.Flows)
                    Flow(flow, method.Body, 2, new HashSet<string>(StringComparer.Ordinal));
                events++;
            }
            var text = new StringBuilder();
            text.Append("public class ").Append(className).Append(" : ").Append(PackageScriptProgram.BehaviourBase).Append("\n{\n");
            foreach (var variable in _variables.Values)
            {
                text.Append("    ").Append(variable.Public ? "public " : "private ").Append(variable.Type).Append(' ').Append(variable.Name);
                if (variable.Start != null)
                    text.Append(" = ").Append(variable.Start);
                text.Append(";\n");
            }
            foreach (var (_, (head, body)) in methods)
                text.Append("\n    ").Append(head).Append("\n    {\n").Append(body).Append("    }\n");
            text.Append("}\n");
            return new Written { Text = text.ToString(), Nodes = _nodes.Count, Events = events, LeftOut = _leftOut };
        }

        // default, name, public, synced, sync kind
        private void DeclareVariable(GraphNode node)
        {
            var udon = node.Kind["Variable_".Length..];
            var name = Identifier(Value(node, 1));
            var type = TypeName(udon);
            if (name.Length == 0 || type == null)
            {
                _leftOut++;
                return;
            }
            var variable = new Variable { Name = name, Type = type, Extern = udon, Public = Value(node, 2) == "True" };
            variable.Start = Constant(node, 0, udon, allowNull: false);
            _variables[node.Uid] = variable;
        }

        // ---------------------------------------------------------------- flow

        private void Flow(string uid, StringBuilder body, int indent, HashSet<string> path)
        {
            int steps = 0;
            while (uid.Length > 0 && steps++ < MaxFlowSteps)
            {
                // a loop back in the wires has no form here, the chain stops where it would go round again
                if (!path.Add(uid) || !_byUid.TryGetValue(uid, out var node))
                    return;
                var pad = new string(' ', indent * 4);
                switch (node.Kind)
                {
                    case "Branch":
                        {
                            body.Append(pad).Append("if (").Append(Input(node, 0, "SystemBoolean")).Append(")\n").Append(pad).Append("{\n");
                            if (node.Flows.Count > 0)
                                Flow(node.Flows[0], body, indent + 1, new HashSet<string>(path, StringComparer.Ordinal));
                            body.Append(pad).Append("}\n");
                            if (node.Flows.Count > 1 && node.Flows[1].Length > 0)
                            {
                                body.Append(pad).Append("else\n").Append(pad).Append("{\n");
                                Flow(node.Flows[1], body, indent + 1, new HashSet<string>(path, StringComparer.Ordinal));
                                body.Append(pad).Append("}\n");
                            }
                            return;
                        }
                    case "Block":
                        foreach (var flow in node.Flows)
                            Flow(flow, body, indent, new HashSet<string>(path, StringComparer.Ordinal));
                        return;
                    case "Set_Variable":
                        {
                            if (_variables.TryGetValue(Value(node, 0), out var variable))
                                body.Append(pad).Append(variable.Name).Append(" = ").Append(Input(node, 1, variable.Extern)).Append(";\n");
                            else
                                _leftOut++;
                            break;
                        }
                    default:
                        {
                            if (!IsCall(node.Kind))
                            {
                                _leftOut++;
                                return;
                            }
                            var call = Call(node, out bool statement, out bool returns);
                            if (call == null)
                                _leftOut++;
                            else if (statement || !returns || !_read.Contains(node.Uid))
                                body.Append(pad).Append(call).Append(";\n");
                            else
                            {
                                // a step whose answer is read later is held, read where it is wired
                                var held = "graph_t" + (++_temp).ToString(CultureInfo.InvariantCulture);
                                body.Append(pad).Append("var ").Append(held).Append(" = ").Append(call).Append(";\n");
                                _held[node.Uid] = held;
                            }
                            break;
                        }
                }
                uid = node.Flows.Count > 0 ? node.Flows[0] : string.Empty;
            }
        }

        private static bool IsCall(string kind) => kind.Contains(".__", StringComparison.Ordinal);

        // ---------------------------------------------------------------- values

        private string Input(GraphNode node, int index, string? type)
        {
            var wire = index < node.Inputs.Count ? node.Inputs[index] : string.Empty;
            if (wire.Length > 0)
                return Output(wire);
            return Constant(node, index, type, allowNull: true) ?? "null";
        }

        private string Output(string wire)
        {
            int bar = wire.IndexOf('|');
            var uid = bar < 0 ? wire : wire[..bar];
            if (_held.TryGetValue(uid, out var held))
                return held;
            if (!_byUid.TryGetValue(uid, out var source))
            {
                _leftOut++;
                return "null";
            }
            switch (source.Kind)
            {
                case "Get_Variable":
                    if (_variables.TryGetValue(Value(source, 0), out var variable))
                        return variable.Name;
                    _leftOut++;
                    return "null";
                case "Const_Null":
                    return "null";
                case "Branch" or "Block" or "Set_Variable":
                    _leftOut++;
                    return "null";
            }
            if (source.Kind.StartsWith("Const_", StringComparison.Ordinal))
                return Constant(source, 0, source.Kind["Const_".Length..], allowNull: true) ?? "null";
            if (source.Kind.StartsWith("Type_", StringComparison.Ordinal))
                return TypeName(source.Kind["Type_".Length..]) is { } type ? "typeof(" + type + ")" : "null";
            if (source.Kind.StartsWith("Event_", StringComparison.Ordinal))
                return _parameters.GetValueOrDefault(source.Uid) ?? "null";
            if (source.Kind.StartsWith("Variable_", StringComparison.Ordinal))
                return _variables.TryGetValue(source.Uid, out var own) ? own.Name : "null";
            if (IsCall(source.Kind) && Call(source, out bool statement, out _) is { } call && !statement)
                return "(" + call + ")";
            _leftOut++;
            return "null";
        }

        // an engine call by the signature the node carries: a property read or write, an operator, a constructor or a
        // method, on the instance wired into its first input or, with nothing there, on this behaviour's own object
        private string? Call(GraphNode node, out bool statement, out bool returns)
        {
            statement = false;
            returns = false;
            int dot = node.Kind.IndexOf(".__", StringComparison.Ordinal);
            var module = node.Kind[..dot];
            var pieces = node.Kind[(dot + 3)..].Split("__");
            if (pieces.Length is not (2 or 3))
                return null;
            var name = pieces[0];
            var parameters = pieces.Length == 3 ? _api.ParametersOf(pieces[1]) : Array.Empty<string>();
            var ret = pieces[^1];
            if (pieces.Length == 2 && name.StartsWith("set_", StringComparison.Ordinal))
            {
                parameters = new[] { pieces[1] };
                ret = "SystemVoid";
            }
            returns = ret != "SystemVoid";
            bool isStatic = name == "ctor" || node.Inputs.Count <= parameters.Count;
            int first = isStatic ? 0 : 1;
            var args = new List<string>();
            for (int i = 0; i < parameters.Count; i++)
                args.Add(Input(node, i + first, parameters[i]));
            var receiver = isStatic ? TypeName(module) : Instance(node, module);
            if (receiver == null)
                return null;
            // a component looked up by a type node is the typed lookup, so what is done to it next reads as that type
            if (name is "GetComponent" or "GetComponentInChildren" or "GetComponentInParent" && parameters.Count == 1 && parameters[0] == "SystemType"
                && first < node.Inputs.Count && node.Inputs[first] is { Length: > 0 } typeWire && _byUid.TryGetValue(typeWire.Split('|')[0], out var typeNode)
                && typeNode.Kind.StartsWith("Type_", StringComparison.Ordinal) && TypeName(typeNode.Kind["Type_".Length..]) is { } wanted)
                return receiver + "." + name + "<" + wanted + ">()";
            if (name.StartsWith("op_", StringComparison.Ordinal))
                return Operator(name, args, ret);
            if (name == "ctor")
                return "new " + receiver + "(" + string.Join(", ", args) + ")";
            if (name.StartsWith("get_", StringComparison.Ordinal) && args.Count == 0)
                return receiver + "." + name[4..];
            if (name.StartsWith("set_", StringComparison.Ordinal) && args.Count == 1)
            {
                statement = true;
                return receiver + "." + name[4..] + " = " + args[0];
            }
            return receiver + "." + name + "(" + string.Join(", ", args) + ")";
        }

        // an instance left empty is this behaviour, its object, or a component of the type on that object
        private string? Instance(GraphNode node, string module)
        {
            if (node.Inputs.Count > 0 && node.Inputs[0].Length > 0)
                return "(" + Output(node.Inputs[0]) + ")";
            if (node.Values.Count > 0 && node.Values[0].Text.Length > 0 && Constant(node, 0, module, allowNull: true) is { } typed && typed != "null")
                return "(" + typed + ")";
            return module switch
            {
                SelfBehaviourExtern or ReceiverExtern => "this",
                ObjectExtern => "gameObject",
                TransformExtern => "transform",
                _ => TypeName(module) is { } type && _api.ByExtern(module)?.Loom == "slot" ? "GetComponent<" + type + ">()" : null,
            };
        }

        private static string? Operator(string name, List<string> args, string ret)
        {
            string? Binary(string op) => args.Count == 2 ? "(" + args[0] + " " + op + " " + args[1] + ")" : null;
            return name switch
            {
                "op_Addition" => Binary("+"),
                "op_Subtraction" => Binary("-"),
                "op_Multiply" => Binary("*"),
                "op_Division" => Binary("/"),
                "op_Modulus" or "op_Remainder" => Binary("%"),
                "op_Equality" => Binary("=="),
                "op_Inequality" => Binary("!="),
                "op_GreaterThan" => Binary(">"),
                "op_GreaterThanOrEqual" => Binary(">="),
                "op_LessThan" => Binary("<"),
                "op_LessThanOrEqual" => Binary("<="),
                "op_ConditionalAnd" => Binary("&&"),
                "op_ConditionalOr" => Binary("||"),
                "op_LogicalAnd" => Binary("&"),
                "op_LogicalOr" => Binary("|"),
                "op_LogicalXor" => Binary("^"),
                "op_UnaryNegation" when args.Count == 1 => ret == "SystemBoolean" ? "(!" + args[0] + ")" : "(-" + args[0] + ")",
                "op_LogicalNot" or "op_UnaryNot" when args.Count == 1 => "(!" + args[0] + ")",
                _ => null,
            };
        }

        // a value typed on a node, "type|value", as script text for the type the input takes
        private string? Constant(GraphNode node, int index, string? type, bool allowNull)
        {
            if (index >= node.Values.Count)
                return allowNull ? Default(type) : null;
            var (text, reference) = node.Values[index];
            if (!reference.IsNull)
            {
                // an asset typed straight on a node has no text form, its input reads empty
                _leftOut++;
                return allowNull ? "null" : null;
            }
            int bar = text.IndexOf('|');
            if (bar < 0)
                return allowNull ? Default(type) : null;
            var dotnet = text[..bar].Split(',')[0].Trim();
            var value = text[(bar + 1)..].Trim();
            switch (dotnet)
            {
                case "System.String":
                    return Quote(value);
                case "System.Boolean":
                    return value.Equals("True", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
                case "System.Int32" or "System.Int16" or "System.Byte" or "System.SByte" or "System.UInt16" or "System.UInt32" or "System.Int64" or "System.UInt64":
                    return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long whole) ? whole.ToString(CultureInfo.InvariantCulture) : Default(type);
                case "System.Single":
                    return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double single) ? Number(single) + "f" : Default(type);
                case "System.Double":
                    return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double wide) ? Number(wide) : Default(type);
                case "UnityEngine.Vector2" or "UnityEngine.Vector3" or "UnityEngine.Vector4" or "UnityEngine.Quaternion" or "UnityEngine.Color":
                    return Lanes(dotnet, value);
            }
            // an enum by its value's name, the type the table gives the input
            if (value.Length > 0 && char.IsLetter(value[0]) && value.All(ch => char.IsLetterOrDigit(ch) || ch == '_'))
            {
                var enumType = type != null && _api.ByExtern(type) is { EnumValues: not null } byInput ? byInput.Name
                    : _api.Find(dotnet.Replace('+', '.')) is { EnumValues: not null } byValue ? byValue.Name : null;
                if (enumType != null)
                    return enumType + "." + value;
            }
            return allowNull ? Default(type) : null;
        }

        private string? Lanes(string dotnet, string json)
        {
            var names = dotnet switch
            {
                "UnityEngine.Vector2" => new[] { "x", "y" },
                "UnityEngine.Vector3" => new[] { "x", "y", "z" },
                "UnityEngine.Color" => new[] { "r", "g", "b", "a" },
                _ => new[] { "x", "y", "z", "w" },
            };
            var lanes = new List<string>();
            foreach (var lane in names)
            {
                int at = json.IndexOf("\"" + lane + "\":", StringComparison.Ordinal);
                if (at < 0)
                    return null;
                int start = at + lane.Length + 3, end = start;
                while (end < json.Length && json[end] is not (',' or '}'))
                    end++;
                if (!double.TryParse(json[start..end].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                    return null;
                lanes.Add(Number(number) + "f");
            }
            return "new " + dotnet + "(" + string.Join(", ", lanes) + ")";
        }

        private static string? Default(string? type) => type switch
        {
            "SystemBoolean" => "false",
            "SystemInt32" or "SystemInt64" or "SystemInt16" or "SystemUInt32" or "SystemByte" => "0",
            "SystemSingle" => "0f",
            "SystemDouble" => "0.0",
            "SystemString" => "\"\"",
            _ => "null",
        };

        private string? TypeName(string udon)
        {
            if (udon.EndsWith("Array", StringComparison.Ordinal) && udon.Length > 5 && _api.ByExtern(udon) == null)
                return TypeName(udon[..^5]) is { } element ? element + "[]" : null;
            return udon switch
            {
                "SystemInt32" => "int",
                "SystemUInt32" => "uint",
                "SystemInt16" => "short",
                "SystemByte" => "byte",
                "SystemInt64" => "long",
                "SystemSingle" => "float",
                "SystemDouble" => "double",
                "SystemBoolean" => "bool",
                "SystemString" => "string",
                "SystemChar" => "char",
                "SystemObject" => "object",
                _ => _api.ByExtern(udon)?.Name,
            };
        }

        private static string Value(GraphNode node, int index)
        {
            if (index >= node.Values.Count)
                return string.Empty;
            var text = node.Values[index].Text;
            int bar = text.IndexOf('|');
            return (bar < 0 ? text : text[(bar + 1)..]).Trim();
        }

        private static string Identifier(string name)
        {
            var text = new StringBuilder();
            foreach (char ch in name)
                if (char.IsLetterOrDigit(ch) || ch == '_')
                    text.Append(ch);
            if (text.Length > 0 && char.IsDigit(text[0]))
                text.Insert(0, '_');
            return text.ToString();
        }

        private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static string Quote(string text)
        {
            var quoted = new StringBuilder("\"");
            foreach (char ch in text)
            {
                switch (ch)
                {
                    case '\\': quoted.Append("\\\\"); break;
                    case '"': quoted.Append("\\\""); break;
                    case '\n': quoted.Append("\\n"); break;
                    case '\r': quoted.Append("\\r"); break;
                    case '\t': quoted.Append("\\t"); break;
                    default: quoted.Append(ch); break;
                }
            }
            return quoted.Append('"').ToString();
        }
    }

    // a class name from the asset's own, letters and digits only
    public static string ClassName(string assetName)
    {
        var text = new StringBuilder();
        bool upper = true;
        foreach (char ch in assetName)
        {
            if (char.IsLetterOrDigit(ch))
            {
                text.Append(upper ? char.ToUpperInvariant(ch) : ch);
                upper = false;
            }
            else
            {
                upper = true;
            }
        }
        if (text.Length == 0 || char.IsDigit(text[0]))
            text.Insert(0, "Graph");
        return text.ToString();
    }
}
