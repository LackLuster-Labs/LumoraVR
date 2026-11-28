// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Lumora.Core.Components.Utility;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void WorldB()
    {
        // guest, ours reads empty and the package reads null. a fallback after it separates the two
        On("UserUserID", s =>
        {
            string id = s.Add("UserIdentity");
            s.In("User", id, "user");
            string empty = s.Add("IsSame", "string");
            s.Wire(id, "id", empty, "a");
            s.Set(empty, "b", string.Empty);
            string none = s.Add("Conditional", "string");
            s.Wire(empty, "same", none, "condition");
            s.Wire(id, "id", none, "whenFalse");
            s.Out("", none, "result");
        });

        // ours never exposes the real machine id, gives a key derived from it for this session only
        On("UserMachineID", s =>
        {
            string id = s.Add("UserMachineId");
            s.In("User", id, "user");
            s.Out("", id, "id");
        });

        On("UserLeft", s =>
        {
            if (!s.Wired("OnLeft"))
            {
                s.OutConstant("LeftUser", null);
                return;
            }
            string left = s.Add("OnUserLeft");
            string after = left;
            string afterExit = "next";
            s.In("OnlyHost", left, "onlyHost");
            if (!s.IsRead("LeftUser"))
            {
                s.Exit("OnLeft", after, afterExit);
                return;
            }
            string kept = s.Add("StoredValue", "user");
            string keep = s.Add("WriteValue", "user");
            s.Set(keep, "var", kept);
            s.Wire(left, "user", keep, "value");
            s.Flow(after, afterExit, keep);
            string both = s.Add("Sequence");
            s.Flow(keep, "next", both);
            s.Exit("OnLeft", both, "out0");
            string clear = s.Add("WriteValue", "user");
            s.Set(clear, "var", kept);
            s.Flow(both, "out1", clear);
            s.Out("LeftUser", kept, "value");
        });
        Same(_ => { }, "UserLeft+Proxy", "Stopwatch+Proxy");

        On("SecondsTimer", s =>
        {
            if (!s.Wired("OnUpdate"))
                return;
            string tick = s.Add("OnUpdate");
            s.In("UpdatingUser", tick, "updatingUser");
            s.In("SkipIfNull", tick, "skipIfNull");

            string last = s.Add("StoredValue", "double");
            string clock = s.Add("WorldTime");
            string since = s.Add("Subtract", "double,double");
            s.Wire(clock, "seconds", since, "a");
            s.Wire(last, "value", since, "b");
            string due = s.Add("GreaterOrEqual", "double,double");
            s.Wire(since, "result", due, "a");
            if (s.Wired("Interval"))
            {
                string wide = s.Add("ToDouble", "float");
                s.In("Interval", wide, "value", 0d);
                s.Wire(wide, "result", due, "b");
            }
            else
                s.Set(due, "b", 0d);
            string check = s.Add("If");
            s.Flow(tick, "next", check);
            s.Wire(due, "result", check, "condition");
            string mark = s.Add("WriteValue", "double");
            s.Set(mark, "var", last);
            s.Wire(clock, "seconds", mark, "value");
            s.Flow(check, "true", mark);
            s.Exit("OnUpdate", mark, "next");
        });

        On("Stopwatch", s =>
        {
            var saved = s.Helper("Stopwatch+Proxy")?.Stored("Stopwatch") as DataTreeDictionary;
            bool play = (saved?.TryGetNode("Play") as DataTreeValue)?.Value is IConvertible p && Convert.ToBoolean(p, CultureInfo.InvariantCulture);
            double position = (saved?.TryGetNode("RawPosition") as DataTreeValue)?.Value is IConvertible r
                ? Convert.ToDouble(r, CultureInfo.InvariantCulture) : 0d;
            if (!double.IsFinite(position))
                position = 0d;
            var runningHolder = s.Home.AttachComponent<ValueHolder<bool>>();
            var startHolder = s.Home.AttachComponent<ValueHolder<double>>();
            var heldHolder = s.Home.AttachComponent<ValueHolder<double>>();
            runningHolder.Value.Value = play;
            heldHolder.Value.Value = position;
            startHolder.Value.Value = play ? s.Home.World.SessionSeconds - position : 0d;
            var running = PackageNodeIndex.MemberOf(runningHolder, "Value", -1)!;
            var start = PackageNodeIndex.MemberOf(startHolder, "Value", -1)!;
            var held = PackageNodeIndex.MemberOf(heldHolder, "Value", -1)!;

            string isRunning = s.Add("GetField", "bool");
            s.Bind(isRunning, "field", running, "field<bool>");
            string startAt = s.Add("GetField", "double");
            s.Bind(startAt, "field", start, "field<double>");
            string heldAt = s.Add("GetField", "double");
            s.Bind(heldAt, "field", held, "field<double>");
            string clock = s.Add("SessionTime");
            string since = s.Add("Subtract", "double,double");
            s.Wire(clock, "seconds", since, "a");
            s.Wire(startAt, "result", since, "b");

            s.Out("IsRunning", isRunning, "result");
            if (s.IsRead("Time"))
            {
                string now = s.Add("Conditional", "double");
                s.Wire(isRunning, "result", now, "condition");
                s.Wire(since, "result", now, "whenTrue");
                s.Wire(heldAt, "result", now, "whenFalse");
                string time = s.Add("ToFloat", "double");
                s.Wire(now, "result", time, "value");
                s.Out("Time", time, "result");
            }

            string SetDouble(IWorldElement field, string from, string port)
            {
                string write = s.Add("SetField", "double");
                s.Bind(write, "field", field, "field<double>");
                s.Wire(from, port, write, "value");
                return write;
            }
            string SetRunning(bool value)
            {
                string write = s.Add("SetField", "bool");
                s.Bind(write, "field", running, "field<bool>");
                s.Set(write, "value", value);
                return write;
            }

            // Start resumes from what it read, a running one is left alone
            string resume = s.Add("If");
            s.Wire(isRunning, "result", resume, "condition");
            s.Op("Start", resume);
            s.Exit("OnStart", resume, "true");
            string back = s.Add("Subtract", "double,double");
            s.Wire(clock, "seconds", back, "a");
            s.Wire(heldAt, "result", back, "b");
            string anchor = SetDouble(start, back, "result");
            s.Flow(resume, "false", anchor);
            string on = SetRunning(true);
            s.Flow(anchor, "next", on);
            s.Exit("OnStart", on, "next");

            string pause = s.Add("If");
            s.Wire(isRunning, "result", pause, "condition");
            s.Op("Stop", pause);
            s.Exit("OnStop", pause, "false");
            string keep = SetDouble(held, since, "result");
            s.Flow(pause, "true", keep);
            string off = SetRunning(false);
            s.Flow(keep, "next", off);
            s.Exit("OnStop", off, "next");

            string zero = s.Add("SetField", "double");
            s.Bind(zero, "field", held, "field<double>");
            s.Set(zero, "value", 0d);
            s.Op("Reset", zero);
            string restart = SetDouble(start, clock, "seconds");
            s.Flow(zero, "next", restart);
            s.Exit("OnReset", restart, "next");
        });

        // UTC, local time with IsLocal. past either end ours clamps to the min or max date, the package gives the empty date
        On("FromUnixMilliseconds", s =>
        {
            bool? local = Flag(s, "IsLocal", false);
            if (local == null)
            {
                s.Fail("picks UTC or local time as it runs, which is not carried");
                return;
            }
            string date = s.Add("DateFromUnixMilliseconds");
            s.In("UnixMiliseconds", date, "milliseconds");
            if (local == false)
            {
                s.Out("", date, "date");
                return;
            }
            // zone is per machine so converting puts the flow on machines
            string here = s.Add("DateToLocal");
            s.Wire(date, "date", here, "date");
            s.Out("", here, "local");
        });

        // the local user's body space, else the world root
        On("LocalUserSpace", s =>
        {
            string root = s.Add("UserBodyRoot");
            s.Wire(s.Add("MachineUser"), "user", root, "user");
            string parent = s.Add("ParentSlot");
            s.Wire(root, "slot", parent, "slot");
            string space = s.Add("Fallback", "slot");
            s.Wire(parent, "parent", space, "value");
            s.Wire(s.Add("WorldRootSlot"), "root", space, "fallback");
            s.Out("", space, "result");
        });

        // user wall clock time. no time zones are stored here, so every user reads UTC, kind unspecified like the
        // package. the package adds the user's own offset
        On("UserTime", s =>
        {
            string now = s.Add("DateNow");
            string plain = s.Add("SetDateKind");
            s.Wire(now, "date", plain, "date");
            s.Set(plain, "kind", 0d);
            s.Out("", plain, "result");
        });

        // random entry, re-rolled on each read, null with no entries
        On("PickRandomObject", s =>
        {
            int count = s.Node.Refs("Operands").Count;
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            if (count == 0)
            {
                s.OutConstant("", null);
                return;
            }
            if (count > 16)
            {
                s.Fail("picks from more than 16 entries, which is not carried");
                return;
            }
            string roll = s.Add("RandomFloat", "int,int");
            s.Set(roll, "min", 0d);
            s.Set(roll, "max", (double)count);
            if (count <= 4)
            {
                string pick = s.Add("Select", type);
                s.Wire(roll, "result", pick, "index");
                for (int i = 0; i < count; i++)
                    s.InAt("Operands", i, pick, Lettered(i));
                s.Out("", pick, "result");
                return;
            }
            string within = s.Add("Remainder", "int,int");
            s.Wire(roll, "result", within, "a");
            s.Set(within, "b", 4d);
            string group = s.Add("Divide", "int,int");
            s.Wire(roll, "result", group, "a");
            s.Set(group, "b", 4d);
            string outer = s.Add("Select", type);
            s.Wire(group, "result", outer, "index");
            for (int g = 0; g * 4 < count; g++)
            {
                string inner = s.Add("Select", type);
                s.Wire(within, "result", inner, "index");
                for (int i = 0; i < 4 && g * 4 + i < count; i++)
                    s.InAt("Operands", g * 4 + i, inner, Lettered(i));
                s.Wire(inner, "result", outer, Lettered(g));
            }
            s.Out("", outer, "result");
        });

        // invariant culture where the package used the machine's. alignment like {0,8} is not carried -xlinka
        On("FormatString", s =>
        {
            if (!PatternText(s, s.Node, "Format", out var single))
            {
                var choice = s.Feeder("Format");
                if (choice is not { Class: "ObjectConditional" } || !PatternText(s, choice, "OnTrue", out var whenTrue)
                    || !PatternText(s, choice, "OnFalse", out var whenFalse))
                {
                    s.Fail("formats with a pattern worked out as it runs, which is not carried");
                    return;
                }
                string pick = s.Add("Conditional", "string");
                s.InFrom(choice, "Condition", pick, "condition");
                Fill(s, whenTrue, pick, "whenTrue");
                Fill(s, whenFalse, pick, "whenFalse");
                s.Out("", pick, "result");
                return;
            }
            var (node, literal) = Pattern(s, single);
            if (node != null)
                s.Out("", node, "result");
            else
                s.OutConstant("", literal);
        });

        static void Fill(PackageNodeScope s, string? pattern, string node, string port)
        {
            var (built, literal) = Pattern(s, pattern);
            if (built != null)
                s.Wire(built, "result", node, port);
            else if (literal != null)
                s.Set(node, port, literal);
        }

        // bool input as a constant, the given default when unwired, its value, or null when its computed at runtime
        static bool? Flag(PackageNodeScope s, string input, bool unwired)
        {
            if (!s.Wired(input))
                return unwired;
            if (s.Feeder(input) is { Class: "ValueInput" or "GlobalValue" } constant)
                return constant.Value("Value") is IConvertible value && Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            return null;
        }

        // constant pattern input through relays, false when it's computed at runtime
        static bool PatternText(PackageNodeScope s, PackageNode node, string input, out string? text)
        {
            text = null;
            string? id = node.Ref(input);
            for (int depth = 0; depth < 32 && id != null; depth++)
            {
                if (!s.Index.TryNode(id, out var feeder, out _))
                    return false;
                if (feeder.Class is "ValueObjectInput" or "GlobalValue")
                {
                    text = feeder.Value("Value") as string;
                    return true;
                }
                if (feeder.Class is not ("ObjectRelay" or "ValueRelay" or "ObjectCast"))
                    return false;
                id = feeder.Ref("Input");
            }
            return id == null;
        }

        // a Concat building a constant pattern, or the plain text when it has no values
        // the package returns an empty or missing pattern as is
        static (string? Node, string? Literal) Pattern(PackageNodeScope s, string? format)
        {
            if (string.IsNullOrEmpty(format))
                return (null, format);
            var pieces = new List<Action<string, string>>();
            var literal = new StringBuilder();
            bool values = false;
            void Flush()
            {
                if (literal.Length == 0)
                    return;
                string text = literal.ToString();
                literal.Clear();
                pieces.Add((node, port) => s.Set(node, port, text));
            }
            for (int i = 0; i < format.Length; i++)
            {
                char c = format[i];
                if ((c == '{' || c == '}') && i + 1 < format.Length && format[i + 1] == c)
                {
                    literal.Append(c);
                    i++;
                    continue;
                }
                int close = c == '{' ? format.IndexOf('}', i + 1) : -1;
                if (close < 0)
                {
                    literal.Append(c);
                    continue;
                }
                string inside = format[(i + 1)..close];
                int colon = inside.IndexOf(':');
                string head = colon >= 0 ? inside[..colon] : inside;
                int comma = head.IndexOf(',');
                if (!int.TryParse(comma >= 0 ? head[..comma] : head, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                {
                    literal.Append(c);
                    continue;
                }
                string spec = colon >= 0 ? inside[(colon + 1)..] : string.Empty;
                Flush();
                values = true;
                pieces.Add((node, port) => Piece(s, index, spec, node, port));
                i = close;
            }
            if (!values)
                return (null, literal.ToString());
            Flush();
            if (pieces.Count == 1)
                pieces.Add((node, port) => s.Set(node, port, string.Empty));
            var parts = new string[pieces.Count];
            Array.Fill(parts, "string");
            string joined = s.Add("Concat", string.Join(",", parts));
            for (int i = 0; i < pieces.Count; i++)
                pieces[i](joined, Lettered(i));
            return (joined, null);
        }

        static void Piece(PackageNodeScope s, int index, string spec, string node, string port)
        {
            string? type = ParameterType(s, index);
            if (type is null or "string")
            {
                s.InAt("Parameters", index, node, port);
                return;
            }
            if (type == "datetime")
            {
                string date = s.Add("FormatDate");
                s.InAt("Parameters", index, date, "date");
                s.Set(date, "format", spec.Length > 0 ? spec : "G");
                s.Wire(date, "text", node, port);
                return;
            }
            // timespan formats use their own pattern - xlinka
            if (type == "timespan")
            {
                string duration = s.Add("FormatDuration", "timespan,string");
                s.InAt("Parameters", index, duration, "span");
                s.Set(duration, "format", spec);
                s.Wire(duration, "text", node, port);
                return;
            }
            if (Decimals(spec) is { } decimals && type is "float" or "double")
            {
                string number = s.Add("FormatNumber", $"{type},int");
                s.InAt("Parameters", index, number, "value");
                s.Set(number, "decimals", (double)decimals);
                s.Wire(number, "result", node, port);
                return;
            }
            string text = s.Add("ToText", type);
            s.InAt("Parameters", index, text, "value");
            s.Wire(text, "result", node, port);
        }

        // type of parameter i, the type it was cast from on the way in, else the feeding nodes type
        static string? ParameterType(PackageNodeScope s, int index)
        {
            var ids = s.Node.Refs("Parameters");
            string? id = index < ids.Count ? ids[index] : null;
            string? cast = null;
            for (int depth = 0; depth < 32 && s.Index.TryNode(id, out var node, out _); depth++)
            {
                if (node.Class is "ValueToObjectCast" or "ObjectCast")
                    cast ??= node.Arg(0);
                else if (node.Class is not ("ValueRelay" or "ObjectRelay" or "ContinuouslyChangingValueRelay" or "ContinuouslyChangingObjectRelay"))
                    return cast ?? ValueTypeOf(node);
                id = node.Ref("Input");
            }
            return cast;
        }
    }
}
