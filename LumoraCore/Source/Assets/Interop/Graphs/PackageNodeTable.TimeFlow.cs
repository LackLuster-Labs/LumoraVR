// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void DataFlow()
    {
        // same shapes as nodes already handled, other number types get converted on the wire by the writer
        foreach (var (cls, like) in new[]
                 {
                     ("DelaySecondsDouble", "DelaySecondsFloat"),
                     ("DelayWithObjectSecondsFloat", "DelayWithValueSecondsFloat"),
                     ("DelayWithObjectSecondsDouble", "DelayWithValueSecondsFloat"),
                     ("DelayWithObjectSecondsInt", "DelayWithValueSecondsFloat"),
                     ("ObjectDemultiplex", "ValueDemultiplex"),
                 })
        {
            if (TryGet(like, out var handler))
                On(cls, handler);
        }

        // TimeSpan as wait seconds
        On("DelayTimeSpan", s =>
        {
            string wait = s.Add("Delay");
            s.Wire(SpanSeconds(s, "Duration"), "seconds", wait, "seconds");
            Start(s, wait);
            s.Exit("Next", wait, "then");
        });
        Same(s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its value's type has no counterpart here");
                return;
            }
            string kept = s.Add("StoredValue", type);
            string keep = s.Add("WriteValue", type);
            s.Set(keep, "var", kept);
            s.In("Value", keep, "value");
            s.Out("DelayedValue", kept, "value");
            s.Op("", keep);
            string wait = s.Add("Delay");
            s.Wire(SpanSeconds(s, "Duration"), "seconds", wait, "seconds");
            if (s.Wired("OnTriggered"))
            {
                string both = s.Add("Sequence");
                s.Flow(keep, "next", both);
                s.Exit("OnTriggered", both, "out0");
                s.Flow(both, "out1", wait);
            }
            else
            {
                s.Flow(keep, "next", wait);
            }
            s.Exit("Next", wait, "then");
        }, "DelayWithValueTimeSpan", "DelayWithObjectTimeSpan");
        On("LocalImpulseTimeoutTimeSpan", s => ImpulseTimeout(s, (node, port) => s.Wire(SpanSeconds(s, "Timeout"), "seconds", node, port)));

        // flow passes straight on, it's a continuation relay
        Same(s => s.OpThrough("", "OnTriggered"), "CallRelay", "AsyncCallRelay");

        // graph constants, packages keep theirs as inputs, these read the same
        Same(s => s.OutConstant("", s.Node.Stored("Value")), "ValueConstant", "ObjectConstant");
        Same(_ => { }, "GenericValueDisplay");

        // package counts down by itself when Start is past End, nothing for a step <= 0
        // ours steps by the sign it's given, so the step is negated for counting down and guarded -xlinka
        Same(s =>
        {
            string down = s.Add("GreaterThan", "int,int");
            s.In("Start", down, "a", 0d);
            s.In("End", down, "b", 0d);
            string back = s.Add("Subtract", "int,int");
            s.Set(back, "a", 0d);
            s.In("StepSize", back, "b", 1d);
            string step = s.Add("Conditional", "int");
            s.Wire(down, "result", step, "condition");
            s.Wire(back, "result", step, "whenTrue");
            s.In("StepSize", step, "whenFalse", 1d);
            string loop = s.Add("RangeLoop");
            if (s.Node.Class == "AsyncRangeLoopInt")
                s.Set(loop, "waits", true);
            s.In("Start", loop, "start", 0d);
            s.In("End", loop, "end", 0d);
            s.Wire(step, "result", loop, "step");
            string moves = s.Add("GreaterThan", "int,int");
            s.In("StepSize", moves, "a", 1d);
            s.Set(moves, "b", 0d);
            string guard = s.Add("If");
            s.Wire(moves, "result", guard, "condition");
            s.Flow(guard, "true", loop);
            s.Exit("LoopEnd", guard, "false");
            string from = loop, exit = "body";
            if (s.IsRead("Current"))
            {
                string kept = s.Add("StoredValue", "int");
                string keep = s.Add("WriteValue", "int");
                s.Set(keep, "var", kept);
                s.Wire(loop, "index", keep, "value");
                s.Flow(loop, "body", keep);
                (from, exit) = (keep, ActionNode.NextExit);
                s.Out("Current", kept, "value");
            }
            s.Exit("LoopIteration", from, exit);
            s.Exit("LoopEnd", loop, "completed");
            if (!s.Wired("LoopStart"))
            {
                s.Op("", guard);
                return;
            }
            string first = s.Add("Sequence");
            s.Op("", first);
            s.Exit("LoopStart", first, "out0");
            s.Flow(first, "out1", guard);
        }, "RangeLoopInt", "AsyncRangeLoopInt");

        // text order by char code here, the package's by culture unless told otherwise
        foreach (var (cls, ours) in new[] { ("LessThan_String", "LessThan"), ("LessOrEqual_String", "LessOrEqual"), ("GreaterThan_String", "GreaterThan"), ("GreaterOrEqual_String", "GreaterOrEqual") })
        {
            On(cls, s =>
            {
                string test = s.Add(ours, "int,int");
                s.Wire(TextOrder(s), "order", test, "a");
                s.Set(test, "b", 0d);
                s.Out("", test, "result");
            });
        }

        // the same tests of one character, invariant where the package's follow the culture for some letters
        foreach (var cls in new[] { "IsControl", "IsDigit", "IsLetter", "IsLetterOrDigit", "IsLower", "IsNumber", "IsPunctuation", "IsSeparator", "IsSurrogate", "IsSymbol", "IsUpper", "IsWhiteSpace" })
            Map(cls, cls, null, ins: "Character=character", outs: "=result");

        // day of the week and the kind are enums in the package, numbers here, with the same numbers
        Map("DateTimeDayOfWeek", "SplitDate", null, ins: "DateTime=date", outs: "=dayOfWeek");
        Map("DateTimeMonth", "SplitDate", null, ins: "DateTime=date", outs: "=month");
        Map("DateTimeTicks", "DateTicks", null, ins: "DateTime=date", outs: "=ticks");
        Map("DateTimeKind", "DateKind", null, ins: "DateTime=date", outs: "=kind");
        Map("ToUniversalTime", "DateToUniversal", null, ins: "DateTime=date", outs: "=utc");
        // a date too far out for the offset gives -1 in the package, an answer all the same here
        Map("ToUnixMilliseconds", "DateToUnixMilliseconds", null, ins: "DateTime=date", outs: "=milliseconds");
        foreach (var (cls, ours, port) in new[]
                 {
                     ("TimeSpanFromDays", "SpanFromDays", "days"), ("TimeSpanFromHours", "SpanFromHours", "hours"),
                     ("TimeSpanFromMilliseconds", "SpanFromMilliseconds", "milliseconds"), ("TimeSpanFromMinutes", "SpanFromMinutes", "minutes"),
                 })
            Map(cls, ours, null, ins: $"Value={port}", outs: "=span");
        foreach (var (cls, port) in new[] { ("TimeSpanHours", "hours"), ("TimeSpanMinutes", "minutes"), ("TimeSpanSeconds", "seconds"), ("TimeSpanMilliseconds", "milliseconds") })
            Map(cls, "SplitSpan", null, ins: "TimeSpan=span", outs: $"={port}");
        foreach (var (cls, ours, port) in new[]
                 {
                     ("TimeSpanTotalDays", "SpanTotalDays", "days"), ("TimeSpanTotalMinutes", "SpanTotalMinutes", "minutes"),
                     ("TimeSpanTotalSeconds", "SpanTotalSeconds", "seconds"), ("TimeSpanTotalMilliseconds", "SpanTotalMilliseconds", "milliseconds"),
                 })
            Map(cls, ours, null, ins: "TimeSpan=span", outs: $"={port}");
    }

    // span input as seconds for a wait, a node with a "seconds" output
    private static string SpanSeconds(PackageNodeScope s, string theirInput)
    {
        string seconds = s.Add("SpanTotalSeconds");
        s.In(theirInput, seconds, "span");
        return seconds;
    }
}
