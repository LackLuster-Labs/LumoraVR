// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Touch;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static readonly (string Event, string Tag, string Data)[] ButtonSends =
    {
        ("Pressed", "PressedTag", "PressedData"),
        ("Pressing", "PressingTag", "PressingData"),
        ("Released", "ReleasedTag", "ReleasedData"),
        ("HoverEnter", "HoverEnterTag", "HoverEnterData"),
        ("HoverStay", "HoverStayTag", "HoverStayData"),
        ("HoverLeave", "HoverLeaveTag", "HoverLeaveData"),
    };

    internal static bool IsButtonSender(PackageNode node)
        => node.Class is "ButtonDynamicImpulseTrigger" or "ButtonDynamicImpulseTriggerWithValue" or "ButtonDynamicImpulseTriggerWithReference";

    // a menu entry from the package is a ring entry here, pressed in one go with no hold, and the ring raises the
    // press node on it, never the steps of a panel button. its press, hold and letting go all come off that one
    // press, or they never fire - xlinka
    internal static bool IsRingEntry(Slot slot) => slot.GetComponent<Components.UI.ContextMenuEntry>() != null;

    private static string RingStep(string call, string ours) => call is "Pressed" or "Pressing" or "Released" ? "OnPressed" : ours;

    private static void Buttons()
        => Same(SendFromButton, "ButtonDynamicImpulseTrigger", "ButtonDynamicImpulseTriggerWithValue", "ButtonDynamicImpulseTriggerWithReference");

    internal static IEnumerable<string> ButtonTags(PackageNode button)
    {
        foreach (var (_, tagMember, dataMember) in ButtonSends)
        {
            if (ButtonTag(button, tagMember, dataMember) is { } tag)
                yield return tag;
        }
    }

    private static void SendFromButton(PackageNodeScope s)
    {
        if (s.Index.World(s.Node.SlotId) is not Slot button)
        {
            s.Problem("sits on a slot that did not come across, so it never sends");
            return;
        }
        var skip = s.Index.SkipOf(s.Node);
        bool ring = IsRingEntry(button);
        foreach (var (evt, tagMember, dataMember) in ButtonSends)
        {
            if (ButtonTag(s.Node, tagMember, dataMember) is not { } tag)
                continue;
            var receivers = s.Index.ImpulseReceivers(s.Node, tag);
            if (receivers.Count == 0)
                continue;
            string? ours = evt switch
            {
                "Pressed" => "OnPressBegin",
                "Pressing" => "OnPressHold",
                "Released" => "OnPressEnd",
                "HoverEnter" => "OnHoverEnter",
                "HoverStay" => "OnHoverStay",
                "HoverLeave" => "OnHoverExit",
                _ => null,
            };
            if (ours == null)
            {
                s.Problem("its sends while a press is held are not carried");
                continue;
            }
            string heard = s.Add(ring ? RingStep(evt, ours) : ours);
            s.Bind(heard, "source", button, "slot");
            string? from = s.Node.Class == "ButtonDynamicImpulseTrigger" ? heard : KeepButtonValue(s, dataMember, receivers, heard);
            if (from == null)
                continue;
            var steps = new List<Action<string, string>>();
            foreach (var receiver in receivers)
                steps.Add(ReceiverStep(s, receiver, skip, null));
            InTurn(s, from, "next", steps);
        }
    }

    private static string? KeepButtonValue(PackageNodeScope s, string dataMember, IReadOnlyList<PackageNode> receivers, string heard)
    {
        bool reference = s.Node.Class == "ButtonDynamicImpulseTriggerWithReference";
        string? raw = s.Node.Args.Count > 0 ? s.Node.Args[0] : null;
        string? type = reference ? ObjectType(raw) : s.Arg(0);
        if (type == null)
        {
            s.Problem($"sends a {raw ?? "value"}, which has no counterpart here");
            return null;
        }
        var data = s.Node.Data.TryGetNode(dataMember) as DataTreeDictionary;
        IWorldElement? element = null;
        DataTreeNode? value = null;
        if (reference)
        {
            string? id = (data?.TryGetNode("Reference") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string text }
                && text.Length > 0 && !PackageMemberMapper.IsNullId(text) ? text : null;
            element = s.Index.World(id);
            if (element == null && id != null)
                s.Problem($"sends {s.Index.Describe(id)}, so its receivers read nothing");
        }
        else
        {
            value = (data?.TryGetNode("Value") as DataTreeDictionary)?.TryGetNode("Data");
        }
        string last = heard;
        foreach (var store in ImpulseStores(s, type, receivers))
        {
            string write = s.Add("WriteValue", type);
            s.Set(write, "var", store);
            if (element != null)
                s.Bind(write, "value", element, type);
            else if (value != null)
                s.Set(write, "value", value);
            s.Flow(last, "next", write);
            last = write;
        }
        return last;
    }

    private static string? ButtonTag(PackageNode button, string tagMember, string dataMember)
    {
        object? stored = button.Class == "ButtonDynamicImpulseTrigger"
            ? button.Value(tagMember)
            : ((button.Data.TryGetNode(dataMember) as DataTreeDictionary)?.TryGetNode("Tag") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue tag
                ? tag.Value
                : null;
        return stored is string text && !string.IsNullOrWhiteSpace(text) ? text : null;
    }
}
