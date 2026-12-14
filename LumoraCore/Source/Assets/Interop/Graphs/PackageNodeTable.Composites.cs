// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void Composites()
    {
        On("NotNull", s =>
        {
            // text with anything in it, the same empty-for-null reading as Is Null - xlinka
            if (s.Node.Args.Count > 0 && s.Node.Args[0] == "string")
            {
                string count = s.Add("TextLength");
                s.In("Instance", count, "text");
                string some = s.Add("LessThan", "int,int");
                s.Set(some, "a", 0d);
                s.Wire(count, "result", some, "b");
                s.Out("", some, "result");
                return;
            }
            var type = ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null) ?? "slot";
            string none = s.Add("IsNull", type);
            s.In("Instance", none, "value");
            string there = s.Add("Not", "bool");
            s.Wire(none, "null", there, "value");
            s.Out("", there, "result");
        });

        // package node reads frame time implicitly
        Same(s =>
        {
            bool divide = s.Node.Class == "DivDeltaTime";
            var type = s.Arg(0) ?? "float";
            string time = s.Add("FrameDelta");
            string math = s.Add(divide ? "Divide" : "Multiply", $"{type},float");
            s.In("A", math, "a");
            s.Wire(time, "seconds", math, "b");
            s.Out("", math, "result");
        }, "DivDeltaTime", "MulDeltaTime");
        On("InvertedDeltaTime", s =>
        {
            string time = s.Add("FrameDelta");
            string divide = s.Add("Divide", "float,float");
            s.Set(divide, "a", 1d);
            s.Wire(time, "seconds", divide, "b");
            s.Out("", divide, "result");
        });

        // world time in seconds, tenths or tens, as a float
        Same(s =>
        {
            string time = s.Add("WorldTime");
            string single = s.Add("ToFloat", "double");
            s.Wire(time, "seconds", single, "value");
            double scale = s.Node.Class switch { "WorldTimeTenthFloat" => 0.1, "WorldTime10Float" => 10, _ => 1 };
            if (scale == 1)
            {
                s.Out("", single, "result");
                return;
            }
            string scaled = s.Add("Multiply", "float,float");
            s.Wire(single, "result", scaled, "a");
            s.Set(scaled, "b", scale);
            s.Out("", scaled, "result");
        }, "WorldTimeFloat", "WorldTimeTenthFloat", "WorldTime10Float");

        // package lerp clamps t between the ends
        On("ValueLerp", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string lerp = s.Add("Lerp", type == "double" ? "double,double,double" : $"{type},{type},float");
            s.In("From", lerp, "a");
            s.In("To", lerp, "b");
            string held = s.Add("Clamp", type == "double" ? "double,double,double" : "float,float,float");
            s.In("Lerp", held, "value");
            s.Set(held, "min", 0d);
            s.Set(held, "max", 1d);
            s.Wire(held, "result", lerp, "t");
            s.Out("", lerp, "result");
        });

        // package repeat wraps into 0..length, both ends included
        On("ValueRepeat", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string repeat = s.Add("Repeat", $"{type},{type}");
            s.In("N", repeat, "value");
            string wider = s.Add("Add", $"{type},{type}");
            s.In("Length", wider, "a");
            s.Set(wider, "b", 1d);
            s.Wire(wider, "result", repeat, "length");
            s.Out("", repeat, "result");
        });

        // package mod by zero is 0, ours would stop the call
        On("ValueMod", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            if (type is "float" or "double")
            {
                string plain = s.Add("Remainder", $"{type},{type}");
                s.In("A", plain, "a");
                s.In("B", plain, "b");
                s.Out("", plain, "result");
                return;
            }
            string zero = s.Add("IsEqual", $"{type},{type}");
            s.In("B", zero, "a");
            s.Set(zero, "b", 0d);
            string safe = s.Add("Conditional", type);
            s.Wire(zero, "result", safe, "condition");
            s.Set(safe, "whenTrue", 1d);
            s.In("B", safe, "whenFalse");
            string remainder = s.Add("Remainder", $"{type},{type}");
            s.In("A", remainder, "a");
            s.Wire(safe, "result", remainder, "b");
            string result = s.Add("Conditional", type);
            s.Wire(zero, "result", result, "condition");
            s.Set(result, "whenTrue", 0d);
            s.Wire(remainder, "result", result, "whenFalse");
            s.Out("", result, "result");
        });

        On("AvgMulti_Float", s =>
        {
            int count = s.Node.Refs("Operands").Count;
            if (count == 0)
            {
                s.OutConstant("", 0d);
                return;
            }
            if (count == 1)
            {
                s.OutThrough("", "Operands");
                return;
            }
            string sum = ChainedList(s, "Add", "float", "Operands");
            string mean = s.Add("Divide", "float,float");
            s.Wire(sum, "result", mean, "a");
            s.Set(mean, "b", (double)count);
            s.Out("", mean, "result");
        });

        // a different entry every read
        On("PickRandomValue", s =>
        {
            if (s.Arg(0) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            int count = System.Math.Min(s.Node.Refs("Operands").Count, 4);
            if (count == 0)
            {
                s.OutConstant("", null);
                return;
            }
            string pick = s.Add("RandomFloat", "int,int");
            s.Set(pick, "min", 0d);
            s.Set(pick, "max", (double)count);
            string select = s.Add("Select", type);
            s.Wire(pick, "result", select, "index");
            for (int i = 0; i < count; i++)
                s.InAt("Operands", i, select, Lettered(i));
            if (s.Node.Refs("Operands").Count > 4)
                s.Problem("picks from more than four; only the first four are carried");
            s.Out("", select, "result");
        });

        // the loop's start runs ahead of it
        Same(s =>
        {
            string loop = s.Add("For");
            s.In("Count", loop, "count");
            s.In("Reverse", loop, "reverse");
            // the package's waiting loop is ours with its turns waiting, the plain one runs them back to back
            if (s.Node.Class == "AsyncFor")
                s.Set(loop, "waits", true);
            if (s.IsRead("Iteration"))
            {
                // stored, so an iteration that waits still reads its own index afterwards
                string turn = s.Add("StoredValue", "int");
                string keep = s.Add("WriteValue", "int");
                s.Set(keep, "var", turn);
                s.Wire(loop, "index", keep, "value");
                s.Flow(loop, "body", keep);
                s.Exit("LoopIteration", keep, "next");
                s.Out("Iteration", turn, "value");
            }
            else
                s.Exit("LoopIteration", loop, "body");
            s.Exit("LoopEnd", loop, "completed");
            if (!s.Wired("LoopStart"))
            {
                s.Op("", loop);
                return;
            }
            string first = s.Add("Sequence");
            s.Op("", first);
            s.Exit("LoopStart", first, "out0");
            s.Flow(first, "out1", loop);
        }, "For", "AsyncFor");

        Same(s =>
        {
            var collider = s.WorldOf("Collider") as Component;
            if (collider == null)
            {
                s.Fail($"listens to {s.Index.Describe(s.Node.Ref("Collider"))}");
                return;
            }
            bool trigger = collider.GetType().GetField("Type")?.GetValue(collider) is ISyncMember { } type
                && (type as IField)?.BoxedValue?.ToString() == "Trigger";
            bool start = s.Node.Class == "OnContactStart";
            string heard = s.Add(trigger ? start ? "OnTriggerEnter" : "OnTriggerExit" : start ? "OnCollisionEnter" : "OnCollisionExit");
            s.Bind(heard, "source", collider.Slot, "slot");
            s.Out("Other", heard, "other");
            s.Exit("OnEvent", heard, "next");
        }, "OnContactStart", "OnContactEnd");
    }
}
