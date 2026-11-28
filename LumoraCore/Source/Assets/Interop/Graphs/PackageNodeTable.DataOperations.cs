// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void RestData()
    {
        Map("Add_DateTime_TimeSpan", "Add", "datetime,timespan", ins: "A=a B=b", outs: "=result");
        Map("Sub_DateTime_TimeSpan", "Subtract", "datetime,timespan", ins: "A=a B=b", outs: "=result");

        // no dictionary or no key goes out the packages fail exit, ours would fault and stop the flow
        foreach (var key in new[] { "ObjectKey", "ValueKey" })
        {
            foreach (var value in new[] { "Object", "Value" })
            {
                On($"Add{value}With{key}", s => Rest.Keyed(s, "Dictionary", "OnFail", (dict, k, v) =>
                {
                    string add = s.Add("DictAddKey", k + "," + v);
                    s.Wire(dict, "result", add, "dictionary");
                    s.In("Key", add, "key");
                    s.In("Value", add, "value");
                    string added = s.Add("If");
                    s.Wire(add, "added", added, "condition");
                    s.Flow(add, "next", added);
                    s.Exit("OnAdded", added, "true");
                    s.Exit("OnAlreadyExists", added, "false");
                    return add;
                }));
                On($"Set{value}With{key}", s => Rest.Keyed(s, "Dictionary", "OnFail", (dict, k, v) =>
                {
                    string set = s.Add("DictSetKey", k + "," + v);
                    s.Wire(dict, "result", set, "dictionary");
                    s.In("Key", set, "key");
                    s.In("Value", set, "value");
                    s.Exit("OnSet", set, "next");
                    return set;
                }));
                On($"Get{value}With{key}", s => Rest.KeyedRead(s, (dict, k, v) =>
                {
                    string get = s.Add("DictGetKey", k + "," + v);
                    s.Wire(dict, "result", get, "dictionary");
                    s.In("Key", get, "key");
                    return (get, "value", v);
                }));
            }
            string keyKind = key;
            On($"Remove{key}", s => Rest.Keyed(s, "Collection", "OnFail", (dict, k, v) =>
            {
                string remove = s.Add("DictRemoveKey", k + "," + v);
                s.Wire(dict, "result", remove, "dictionary");
                s.In("Key", remove, "key");
                string removed = s.Add("If");
                s.Wire(remove, "removed", removed, "condition");
                s.Flow(remove, "next", removed);
                s.Exit("OnRemoved", removed, "true");
                s.Exit("OnDoesNotExist", removed, "false");
                return remove;
            }));
            On($"Contains{key}", s => Rest.KeyedRead(s, (dict, k, v) =>
            {
                string has = s.Add("DictContainsKey", k + "," + v);
                s.Wire(dict, "result", has, "dictionary");
                s.In("Key", has, "key");
                return (has, "found", "bool");
            }));
        }

        // nothing in the package makes a key value pair, so these always read the empty pair
        Same(s =>
        {
            s.OutConstant("Key", null);
            s.OutConstant("Value", null);
        }, "UnpackObjectKeyObjectValuePair", "UnpackObjectKeyValueValuePair", "UnpackValueKeyObjectValuePair", "UnpackValueKeyValueValuePair");

        // pattern special chars get a backslash, tab, LF, form feed and CR are written as escapes
        On("EscapeString", s =>
        {
            var pairs = new List<(string, string)> { ("\\", "\\\\"), ("\t", "\\t"), ("\n", "\\n"), ("\f", "\\f"), ("\r", "\\r") };
            foreach (char c in " #$()*+.?[^{|")
                pairs.Add((c.ToString(), "\\" + c));
            Rest.Replaced(s, "String", pairs);
        });

        // unknown escapes and malformed sequences stay as written - xlinka
        On("UnescapeString", s =>
        {
            var pairs = new List<(string, string)> { ("\\\\", Rest.Held) };
            foreach (var (letter, ch) in new[] { ('t', '\t'), ('n', '\n'), ('f', '\f'), ('r', '\r'), ('v', '\v'), ('a', '\a'), ('b', '\b'), ('e', '\u001b') })
                pairs.Add(("\\" + letter, ch.ToString()));
            foreach (char c in " #$()*+.?[]^{}|/-,:;!\"'%&<>=@~`")
                pairs.Add(("\\" + c, c.ToString()));
            pairs.Add((Rest.Held, "\\"));
            Rest.Replaced(s, "String", pairs);
        });

        // unboxing only accepts the exact stored type and otherwise returns the target default - xlinka
        On("Box", s => s.OutThrough("", "Input"));
        On("Unbox", s =>
        {
            if (!s.Wired("Input"))
            {
                s.OutConstant("", null);
                return;
            }
            if (s.Feeder("Input") is not { Class: "Box" } box)
            {
                s.Fail("unboxes a value of any type, which has no counterpart here");
                return;
            }
            if (box.Args.Count > 0 && s.Node.Args.Count > 0 && box.Args[0] == s.Node.Args[0])
                s.OutFrom("", box, "Input");
            else
                s.OutConstant("", null);
        });

        // node language markers, an editor link between cards or a value evaluation point, neither runs anything
        Same(_ => { }, "Link", "ValueEvaluationPoint", "ObjectEvaluationPoint");

        // a node handed on as a value, for the nodes that pack nodes, ours are packed already
        On("ReferenceToOutput", s =>
        {
            foreach (var (reader, _) in s.Index.Readers(s.Node))
            {
                if (reader.Class is not ("PackProtoFluxInPlace" or "PackProtoFluxFromNode"))
                {
                    s.Fail("hands on a node as a value, which has no counterpart here");
                    return;
                }
            }
        });
    }

    private static partial class Rest
    {
        // private use area placeholder for an escaped backslash while the rest is unescaped
        public const string Held = "";

        public static string? KeyType(PackageNodeScope s) => s.Node.Class.Contains("ObjectKey", StringComparison.Ordinal)
            ? ObjectType(s.Node.Args.Count > 1 ? s.Node.Args[1] : null) : s.Arg(1);

        public static string? ValueType(PackageNodeScope s)
        {
            if (s.Node.Args.Count < 3)
                return null;
            return s.Node.Class.StartsWith("AddObject", StringComparison.Ordinal) || s.Node.Class.StartsWith("SetObject", StringComparison.Ordinal)
                || s.Node.Class.StartsWith("GetObject", StringComparison.Ordinal) ? ObjectType(s.Node.Args[2]) : s.Arg(2);
        }

        // keyed collection write, dictionary and any object key checked first, null goes out the fail exit
        public static void Keyed(PackageNodeScope s, string input, string fail, Func<string, string, string, string> act)
        {
            if (KeyType(s) is not { } k || (ValueType(s) ?? (s.Node.Args.Count > 2 ? PackageNode.OurType(s.Node.Args[2]) : null)) is not { } v
                || !Resolves("DictSetKey", k + "," + v))
            {
                s.Fail("its keys or values have a type that has no counterpart here");
                return;
            }
            string dictType = $"dict<{k},{v}>";
            string dict = s.Add("Relay", dictType);
            s.In(input, dict, "value");
            string missing = s.Add("IsNull", dictType);
            s.Wire(dict, "result", missing, "value");
            string check = s.Add("If");
            s.Wire(missing, "null", check, "condition");
            s.Op("", check);
            s.Exit(fail, check, "true");
            string from = check;
            if (s.Node.Class.Contains("ObjectKey", StringComparison.Ordinal))
            {
                string noKey = s.Add("IsNull", k);
                s.In("Key", noKey, "value");
                string keyCheck = s.Add("If");
                s.Wire(noKey, "null", keyCheck, "condition");
                s.Flow(check, "false", keyCheck);
                s.Exit(fail, keyCheck, "true");
                s.Flow(keyCheck, "false", act(dict, k, v));
                return;
            }
            s.Flow(from, "false", act(dict, k, v));
        }

        // a null object key reads the value types default - xlinka
        public static void KeyedRead(PackageNodeScope s, Func<string, string, string, (string Node, string Port, string Type)> read)
        {
            if (KeyType(s) is not { } k || (s.Node.Args.Count > 2 ? ValueType(s) ?? PackageNode.OurType(s.Node.Args[2]) : null) is not { } v
                || !Resolves("DictGetKey", k + "," + v))
            {
                s.Fail("its keys or values have a type that has no counterpart here");
                return;
            }
            string dict = s.Add("Relay", $"dict<{k},{v}>");
            s.In("Dictionary", dict, "value");
            var (node, port, type) = read(dict, k, v);
            if (!s.Node.Class.Contains("ObjectKey", StringComparison.Ordinal))
            {
                s.Out("", node, port);
                return;
            }
            string noKey = s.Add("IsNull", k);
            s.In("Key", noKey, "value");
            string pick = s.Add("Conditional", type);
            s.Wire(noKey, "null", pick, "condition");
            s.Wire(node, port, pick, "whenFalse");
            s.Out("", pick, "result");
        }

        public static void Replaced(PackageNodeScope s, string input, IReadOnlyList<(string Find, string With)> pairs)
        {
            string? last = null;
            foreach (var (find, with) in pairs)
            {
                string swap = s.Add("Replace");
                if (last == null)
                    s.In(input, swap, "text");
                else
                    s.Wire(last, "result", swap, "text");
                s.Set(swap, "find", find);
                s.Set(swap, "with", with);
                last = swap;
            }
            s.Out("", last!, "result");
        }
    }
}
