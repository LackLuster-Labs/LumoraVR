// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void SendImpulse(PackageNodeScope s)
    {
        var index = s.Index;
        var (reach, _) = index.ImpulseTargetOf(s.Node);
        if (reach == ImpulseReach.Nowhere)
        {
            // null target, package runs no receiver and flow stops
            s.OutConstant("TriggeredCount", 0d);
            s.OpEnds("");
            return;
        }
        var (kind, tag) = index.SentTag(s.Node);
        if (kind == ImpulseTag.Worked && reach == ImpulseReach.Unknown)
        {
            s.Fail("sends to a tag worked out as it runs, under a slot worked out as it runs, which is not carried");
            return;
        }
        string? type = null;
        if (s.Node.Class is not ("DynamicImpulseTrigger" or "AsyncDynamicImpulseTrigger"))
        {
            type = s.Node.Class.EndsWith("WithValue", StringComparison.Ordinal) ? s.Arg(0) : ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null);
            if (type == null)
            {
                s.Fail("its value's type has no counterpart here");
                return;
            }
        }
        bool underTarget = reach == ImpulseReach.Unknown;
        var receivers = kind == ImpulseTag.Blank ? Array.Empty<PackageNode>() : index.ImpulseReceivers(s.Node, tag);
        var skip = index.SkipOf(s.Node);
        if (receivers.Count > 0 && (kind == ImpulseTag.Worked || skip != ImpulseSkip.None || underTarget) && s.IsRead("TriggeredCount"))
            s.Problem("counts every receiver it may reach, switched off or listening for another tag");
        s.OutConstant("TriggeredCount", (double)receivers.Count);

        // the sent value is kept before any receiver runs
        string? last = null;
        void Then(string node)
        {
            if (last == null)
                s.Op("", node);
            else
                s.Flow(last, "next", node);
            last = node;
        }
        if (type != null && receivers.Count > 0)
        {
            foreach (var store in ImpulseStores(s, type, receivers))
            {
                string write = s.Add("WriteValue", type);
                s.Set(write, "var", store);
                s.In("Value", write, "value");
                Then(write);
            }
        }
        string? sentTag = null;
        if (kind == ImpulseTag.Worked && receivers.Count > 0)
        {
            sentTag = s.Add("StoredValue", "string");
            string write = s.Add("WriteValue", "string");
            s.Set(write, "var", sentTag);
            s.In("Tag", write, "value");
            Then(write);
        }

        var steps = new List<Action<string, string>>();
        foreach (var receiver in receivers)
            steps.Add(ReceiverStep(s, receiver, skip, sentTag, underTarget));
        steps.Add((node, exit) => s.Exit("Next", node, exit));
        if (last == null && steps.Count == 1)
        {
            s.OpThrough("", "Next");
            return;
        }
        // the receivers' flows run in place of the send, a waiting one runs each once the one before it has done its waits
        // and next once they all have, what Send Impulse with Wait on does
        InTurn(s, last, "next", steps, s.Node.Class.StartsWith("Async", StringComparison.Ordinal) ? "WaitingSequence" : "Sequence");
    }

    private static void ReceiveImpulse(PackageNodeScope s)
    {
        if (s.Index.ConstantText(s.Node.Ref("Tag")) == null)
        {
            s.Fail("listens for a tag worked out as it runs, which is not carried");
            return;
        }
        if (s.Node.Class is not ("DynamicImpulseReceiver" or "AsyncDynamicImpulseReceiver") && !s.Index.IsHeard(s.Node))
            s.OutConstant("Value", null);
    }

    // one receivers flow from one exit, through the tag test for a run-time tag then the slot-active test for a
    // sender that skips switched-off receivers
    private static Action<string, string> ReceiverStep(PackageNodeScope s, PackageNode receiver, ImpulseSkip skip, string? sentTag, bool underTarget = false)
        => (node, exit) =>
        {
            if (underTarget && UnderTarget(s, receiver) is { } inside)
            {
                s.Flow(node, exit, inside);
                (node, exit) = (inside, "true");
            }
            if (sentTag != null)
            {
                string same = s.Add("IsSame", "string");
                s.Wire(sentTag, "value", same, "a");
                s.Set(same, "b", s.Index.ConstantText(receiver.Ref("Tag"))!);
                string match = s.Add("If");
                s.Flow(node, exit, match);
                s.Wire(same, "same", match, "condition");
                (node, exit) = (match, "true");
            }
            if (SwitchedOn(s, receiver, skip) is { } gate)
            {
                s.Flow(node, exit, gate);
                (node, exit) = (gate, "true");
            }
            s.ExitFrom(receiver, "OnTriggered", node, exit);
        };

    // the target slot is only known as it runs, so each receiver checks it sits at or under it when sent
    // a receiver with no imported slot left above it cant be checked and runs every time - xlinka
    private static string? UnderTarget(PackageNodeScope s, PackageNode receiver)
    {
        var slot = s.Index.LiveSlot(receiver.SlotId, out _);
        if (slot == null)
        {
            s.Problem("sends under a slot worked out as it runs; a receiver with no slot left here runs on every send");
            return null;
        }
        string under = s.Add("SlotIsChildOf");
        s.Bind(under, "slot", slot, "slot");
        s.In("TargetHierarchy", under, "parent");
        s.Set(under, "includeSelf", true);
        string gate = s.Add("If");
        s.Wire(under, "under", gate, "condition");
        return gate;
    }

    private static string? SwitchedOn(PackageNodeScope s, PackageNode receiver, ImpulseSkip skip)
    {
        if (skip == ImpulseSkip.None)
            return null;
        var slot = s.Index.LiveSlot(receiver.SlotId, out bool offForGood);
        string? on = null;
        if (slot != null && !offForGood)
        {
            on = s.Add("SlotActive");
            s.Bind(on, "slot", slot, "slot");
        }
        if (skip == ImpulseSkip.Off && on == null)
            return null;
        string gate = s.Add("If");
        if (skip == ImpulseSkip.Off)
        {
            s.Wire(on!, "active", gate, "condition");
            return gate;
        }
        string keeps = s.Add("Not", "bool");
        s.In("ExcludeDisabled", keeps, "value");
        if (on == null)
        {
            s.Wire(keeps, "result", gate, "condition");
            return gate;
        }
        string either = s.Add("Or", "bool,bool");
        s.Wire(keeps, "result", either, "a");
        s.Wire(on, "active", either, "b");
        s.Wire(either, "result", gate, "condition");
        return gate;
    }

    // steps in order from one exit, or from the package nodes flow in when theres none
    // Sequence branches = three per Sequence with the last branch chaining to the next, four in the last
    private static void InTurn(PackageNodeScope s, string? from, string exit, List<Action<string, string>> steps, string type = "Sequence")
    {
        if (from != null && steps.Count == 1)
        {
            steps[0](from, exit);
            return;
        }
        int at = 0;
        while (at < steps.Count)
        {
            string sequence = s.Add(type);
            if (from == null)
                s.Op("", sequence);
            else
                s.Flow(from, exit, sequence);
            int here = steps.Count - at <= 4 ? steps.Count - at : 3;
            for (int k = 0; k < here; k++)
                steps[at + k](sequence, "out" + k.ToString(CultureInfo.InvariantCulture));
            at += here;
            from = sequence;
            exit = "out3";
        }
    }

    // Stored Values a sent value goes into, each one a receiver already reads, and for receivers reading none the
    // first of those or a new one
    private static List<string> ImpulseStores(PackageNodeScope s, string type, IReadOnlyList<PackageNode> receivers)
    {
        var stores = new List<string>();
        foreach (var receiver in receivers)
        {
            if (s.Writer.OutputOf(receiver, "Value") is PackageGraphWriter.Port port && !stores.Contains(port.Node))
                stores.Add(port.Node);
        }
        string? shared = stores.Count > 0 ? stores[0] : null;
        foreach (var receiver in receivers)
        {
            if (s.Writer.HasOutput(receiver, "Value"))
                continue;
            if (shared == null)
            {
                shared = s.Add("StoredValue", type);
                stores.Add(shared);
            }
            s.Writer.Output(receiver, "Value", new PackageGraphWriter.Port(shared, "value"));
        }
        return stores;
    }
}
