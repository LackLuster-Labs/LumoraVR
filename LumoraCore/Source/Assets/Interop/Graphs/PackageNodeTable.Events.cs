// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void Events()
    {
        On("Update", s =>
        {
            string tick = s.Add("OnFrame");
            s.In("UpdatingUser", tick, "runner");
            s.In("SkipIfNull", tick, "needsRunner");
            s.Exit("OnUpdate", tick, "next");
        });

        On("LocalUpdate", s =>
        {
            string tick = s.Add("OnLocalFrame");
            s.Exit("OnUpdate", tick, "next");
        });

        // an update of the updating users, same as Update, only their machine looks, the hosts with nobody set
        On("FireWhileTrue", s =>
        {
            string tick = s.Add("OnFrame");
            s.In("UpdatingUser", tick, "runner");
            s.In("SkipIfNull", tick, "needsRunner");
            string check = s.Add("If");
            s.Flow(tick, "next", check);
            s.In("Condition", check, "condition");
            s.Exit("OnUpdate", check, "true");
        });

        Same(s =>
        {
            string edge = s.Add(s.Node.Class == "FireOnTrue" ? "WhenTrue" : "WhenFalse");
            s.In("Condition", edge, "condition");
            s.In("OnlyForUser", edge, "runner");
            s.Exit("OnChanged", edge, "next");
        }, "FireOnTrue", "FireOnFalse");

        // changed = became another element, or none once it left the world
        Same(s =>
        {
            if (ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string tick = s.Add("OnLocalFrame");
            string watch = s.Add("Watch", type);
            s.Flow(tick, "next", watch);
            s.In("Value", watch, "value");
            s.Exit("OnChanged", watch, "changed");
        }, "FireOnValueChange", "FireOnRefChange");

        On("OnLoaded", s =>
        {
            string start = s.Add("OnStart");
            s.In("OnlyHost", start, "onlyHost");
            s.Exit("Trigger", start, "next");
        });
        On("OnStart", s =>
        {
            string start = s.Add("OnStart");
            s.In("OnlyHost", start, "onlyHost");
            s.Exit("Trigger", start, "next");
        });
        On("OnDuplicate", s =>
        {
            string copied = s.Add("OnDuplicated");
            s.Exit("Trigger", copied, "next");
        });
        // package OnActivated/OnDeactivated follow the node's own slot, same as ours
        On("OnActivated", s =>
        {
            string on = s.Add("OnActivated");
            s.In("OnlyHost", on, "onlyHost");
            s.Exit("Trigger", on, "next");
        });
        On("OnDeactivated", s =>
        {
            string off = s.Add("OnDeactivated");
            s.In("OnlyHost", off, "onlyHost");
            s.Exit("Trigger", off, "next");
        });
        On("OnDestroying", s =>
        {
            string going = s.Add("OnBeforeDestroy");
            s.Exit("Trigger", going, "next");
        });
        Same(_ => { }, "OnActivated+Proxy", "OnDeactivated+Proxy", "OnDestroying+Proxy");

        On("ButtonEvents", s =>
        {
            var button = s.WorldOf("Button");
            var slot = button switch
            {
                Slot direct => direct,
                Component component => component.Slot,
                _ => null,
            };
            if (slot == null)
            {
                string? id = s.Node.Ref("Button");
                if (s.Index.TryNode(id, out var global, out _))
                    id = global.Ref("Reference");
                // a non-imported button, or none, never fires, no flow out and press point reads null. the rest of
                // the
                // graph still runs
                s.Problem(id != null ? $"listens to {s.Index.Describe(id)}, so it never fires" : "listens to no button, so it never fires");
                s.OutConstant("GlobalPoint", null);
                s.OutConstant("LocalPoint", null);
                s.OutConstant("NormalizedPoint", null);
                return;
            }
            ButtonEvents(s, slot);
        });
    }

    private static void ButtonEvents(PackageNodeScope s, Slot slot)
    {
        // a ring entry has no panel to land a point on, only where the press came from - xlinka
        bool ring = IsRingEntry(slot);
        var points = new List<(string Theirs, string Ours, string Type)>();
        foreach (var point in new[] { ("GlobalPoint", "point", "float3"), ("LocalPoint", "localPoint", "float2"), ("NormalizedPoint", "normalizedPoint", "float2") })
        {
            if (!s.IsRead(point.Item1))
                continue;
            if (ring && point.Item1 != "GlobalPoint")
                s.OutConstant(point.Item1, null);
            else
                points.Add(point);
        }
        var steps = new List<(string Call, string Heard)>();
        foreach (var (call, ours) in new[]
                 {
                     ("Pressed", "OnPressBegin"), ("Pressing", "OnPressHold"), ("Released", "OnPressEnd"),
                     ("HoverEnter", "OnHoverEnter"), ("HoverStay", "OnHoverStay"), ("HoverLeave", "OnHoverExit"),
                 })
        {
            if (!s.Wired(call))
                continue;
            string heard = s.Add(ring ? RingStep(call, ours) : ours);
            s.Bind(heard, "source", slot, "slot");
            if (call is "Pressed" or "Pressing" or "Released")
                steps.Add((call, heard));
            else
                s.Exit(call, heard, "next");
        }
        if (s.IsRead("Source"))
        {
            s.Problem("its press source is not carried, so what reads it reads nothing");
            s.OutConstant("Source", null);
        }
        if (steps.Count == 0)
        {
            if (points.Count > 0)
                s.Problem("its hover points are not carried, so what reads them reads nothing");
            foreach (var (theirs, _, _) in points)
                s.OutConstant(theirs, null);
            return;
        }
        if (steps.Count == 1 && points.Count == 0)
        {
            s.Exit(steps[0].Call, steps[0].Heard, "next");
            return;
        }
        var kept = new List<string>();
        foreach (var (theirs, _, type) in points)
        {
            string keep = s.Add("StoredValue", type);
            s.Out(theirs, keep, "value");
            kept.Add(keep);
        }
        foreach (var (call, heard) in steps)
        {
            string from = heard;
            for (int i = 0; i < points.Count; i++)
            {
                string write = s.Add("WriteValue", points[i].Type);
                s.Set(write, "var", kept[i]);
                s.Wire(heard, points[i].Ours, write, "value");
                s.Flow(from, "next", write);
                from = write;
            }
            s.Exit(call, from, "next");
        }
    }
}
