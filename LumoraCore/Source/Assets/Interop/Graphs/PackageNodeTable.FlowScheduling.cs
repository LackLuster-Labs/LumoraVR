// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void RestFlow()
    {
        // empty entries still count toward the pick and end flow when selected - xlinka
        On("PulseRandom", s =>
        {
            var targets = s.Node.Refs("Impulses");
            if (targets.Count == 0)
            {
                s.OpEnds("");
                return;
            }
            if (targets.Count == 1)
            {
                if (targets[0] is not { } only)
                {
                    s.OpEnds("");
                    return;
                }
                string relay = s.Add("FlowRelay");
                s.Op("", relay);
                s.Writer.Exit(relay, "next", s.Node, only);
                return;
            }
            if (targets.Count <= Rest.MostExits)
            {
                string pick = s.Add("PulseRandom", Rest.Count(targets.Count));
                s.Op("", pick);
                Rest.ExitsTo(s, pick, "out", targets);
                return;
            }
            string index = s.Add("RandomFloat", "int,int");
            s.Set(index, "min", 0d);
            s.Set(index, "max", (double)targets.Count);
            Rest.ByIndex(s, null, index, "result", targets);
        });

        // a runtime index picks through our Switch. a constant index, a demultiplexer's bypass and lists longer than
        // our longest exit run keep the existing handler
        if (TryGet("ImpulseMultiplexer", out var multiplex))
        {
            On("ImpulseMultiplexer", s =>
            {
                var targets = s.Node.Refs("Impulses");
                if (!s.Wired("Index") || Rest.IsConstant(s, "Index") || targets.Count < 2 || targets.Count > Rest.MostExits
                    || Rest.CalledByDemultiplexer(s))
                {
                    multiplex(s);
                    return;
                }
                string pick = s.Add("Switch", Rest.Count(targets.Count));
                s.In("Index", pick, "index");
                s.Op("", pick);
                Rest.ExitsTo(s, pick, "case", targets);
            });
        }

        On("OnePerFrame", s =>
        {
            string gate = s.Add("OncePerFrame");
            s.Op("", gate);
            s.Exit("Next", gate, "next");
        });

        // one wait for any count, runtime counts too
        On("DelayUpdates", s =>
        {
            string wait = Rest.FrameWait(s);
            Start(s, wait);
            s.Exit("Next", wait, "then");
        });
        Same(s =>
        {
            string? type = s.Node.Class == "DelayUpdatesWithValue" ? s.Arg(0) : ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null);
            if (type == null)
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
            string wait = Rest.FrameWait(s);
            // store the value before running the trigger chain - xlinka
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
        }, "DelayUpdatesWithValue", "DelayUpdatesWithObject");

        // an empty Only For User excludes the user owning the node - xlinka
        foreach (var cls in new[] { "FireOnValueChange", "FireOnObjectValueChange", "FireOnRefChange" })
        {
            if (!TryGet(cls, out var watched))
                continue;
            On(cls, s =>
            {
                string? raw = s.Node.Args.Count > 0 ? s.Node.Args[0] : null;
                string? type = s.Node.Class == "FireOnValueChange" ? s.Arg(0) ?? FamilyC.EnumOf(raw) : ObjectType(raw);
                if (type == null || !Rest.Resolves("FireOnChange", type))
                {
                    watched(s);
                    return;
                }
                string fire = s.Add("FireOnChange", type);
                if (FamilyC.EnumOf(raw) != null && s.Feeder("Value") is { Class: "ValueInput" or "GlobalValue" } constant
                    && constant.Value("Value") is string name)
                    s.Set(fire, "value", name);
                else
                    s.In("Value", fire, "value");
                s.In("OnlyForUser", fire, "onlyForUser");
                s.Exit("OnChanged", fire, "next");
            });
        }

        // runs on every machine locally while its object is active. our Fire While True sticks to the owning user's
        // machine for things under a user, so the frame tick and the test stay separate
        On("LocalFireWhileTrue", s =>
        {
            string tick = s.Add("OnLocalUpdate");
            string check = s.Add("If");
            s.Flow(tick, "next", check);
            s.In("Condition", check, "condition", false);
            s.Exit("OnUpdate", check, "true");
        });

        // fires every Interval frames of the updating user, first frame included
        On("UpdatesTimer", s =>
        {
            string tick = s.Add("OnUpdate");
            s.In("UpdatingUser", tick, "updatingUser");
            s.In("SkipIfNull", tick, "skipIfNull");
            string since = s.Add("StoredValue", "int");
            s.Set(since, "initial", (double)(1 << 30));
            string count = s.Add("IncrementValue", "int");
            s.Set(count, "var", since);
            s.Flow(tick, "next", count);
            string due = s.Add("GreaterOrEqual", "int,int");
            s.Wire(since, "value", due, "a");
            s.In("Interval", due, "b", 0d);
            string check = s.Add("If");
            s.Wire(due, "result", check, "condition");
            s.Flow(count, "next", check);
            string restart = s.Add("WriteValue", "int");
            s.Set(restart, "var", since);
            s.Set(restart, "value", 0d);
            s.Flow(check, "true", restart);
            s.Exit("OnUpdate", restart, "next");
        });
    }

    private static partial class Rest
    {
        public const int MostExits = 32;

        public static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);

        // our exit i goes where the package's entry i went, an empty entry goes nowhere
        public static void ExitsTo(PackageNodeScope s, string node, string run, IReadOnlyList<string?> targets)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] is { } target)
                    s.Writer.Exit(node, run + i.ToString(CultureInfo.InvariantCulture), s.Node, target);
            }
        }

        // index flow past our longest exit run, one test per entry, none true past the end
        public static void ByIndex(PackageNodeScope s, string? input, string? indexNode, string indexPort, IReadOnlyList<string?> targets)
        {
            string? previous = null;
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] is not { } target)
                    continue;
                string same = s.Add("IsEqual", "int,int");
                if (input != null)
                    s.In(input, same, "a");
                else
                    s.Wire(indexNode!, indexPort, same, "a");
                s.Set(same, "b", (double)i);
                string pick = s.Add("If");
                s.Wire(same, "result", pick, "condition");
                if (previous == null)
                    s.Op("", pick);
                else
                    s.Flow(previous, "false", pick);
                s.Writer.Exit(pick, "true", s.Node, target);
                previous = pick;
            }
            if (previous == null)
                s.OpEnds("");
        }

        public static bool IsConstant(PackageNodeScope s, string input)
            => s.Feeder(input) is { Class: "ValueInput" or "GlobalValue" or "ValueObjectInput" };

        // a demultiplexer triggering this node can pass its flow through to the entry it came in by, the earlier
        // handler covers that
        public static bool CalledByDemultiplexer(PackageNodeScope s)
        {
            foreach (var node in s.Index.Nodes.Values)
            {
                if (node.Class == "ImpulseDemultiplexer" && s.Index.TryNode(node.Ref("OnTriggered"), out var called, out _)
                    && ReferenceEquals(called, s.Node))
                    return true;
            }
            return false;
        }

        // the package's Updates, 1 when unwired. our wait treats anything below 1 as next frame
        public static string FrameWait(PackageNodeScope s)
        {
            string wait = s.Add("DelayFrames");
            s.In("Updates", wait, "frames", 1d);
            return wait;
        }

        public static bool Resolves(string ours, string? signature)
            => Lumora.Core.Scripting.ScriptEnvironment.Registry.TryResolveSaved(ours, signature, out _, out _);
    }
}
