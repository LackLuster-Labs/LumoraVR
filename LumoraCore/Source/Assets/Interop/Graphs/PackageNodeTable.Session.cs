// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;

namespace Lumora.Core.Assets.Interop;

// external record addresses do not resolve to local worlds - xlinka
internal static partial class PackageNodeTable
{
    private static void Session()
    {
        On("UserJoined", s => UserArrives(s, "OnUserJoined", "OnJoined", "JoinedUser"));
        On("UserSpawn", s => UserArrives(s, "OnUserSpawned", "OnSpawn", "SpawnedUser"));
        Same(_ => { }, "UserJoined+Proxy", "UserSpawn+Proxy");

        // only the current session address resolves and focus changes apply to the local user - xlinka
        On("FocusWorld", s =>
        {
            if (!NamesThisWorld(s))
            {
                s.Problem("focuses a world by the package's own address, which names no world here; it goes on as not found");
                s.OpThrough("", "OnNotFound");
                return;
            }
            // closing the current one after focusing it would close the very world it just focused
            if (ConstantFlag(s, "CloseCurrent", unwired: false) != false)
                s.Problem("Close Current on a focus of its own world would close that world, it is left out");
            string here = s.Add("ThisWorld");
            string focus = s.Add("FocusWorld");
            s.Wire(here, "world", focus, "world");
            s.Op("", focus);
            s.Exit("OnFocused", focus, "next");
            s.Exit("OnFail", focus, "failed");
        });
        On("OpenWorld", s =>
        {
            // creating another world instance requires a record that was not imported - xlinka
            if (!NamesThisWorld(s) || ConstantFlag(s, "GetExisting", unwired: true) != true)
            {
                s.Problem("opens a world by the package's own address, which names no world here; it goes on as having failed");
                s.OutConstant("SessionID", null);
                s.OutConstant("SessionURL", null);
                s.OpThrough("", "OnOpenFail");
                return;
            }
            string id = s.Add("SessionIdentity");
            string open = s.Add("OpenWorld");
            s.Wire(id, "id", open, "session");
            s.In("AutoFocus", open, "focusWhenReady", true);
            s.Op("", open);
            s.Exit("OnOpenStart", open, "next");
            // done runs before ready, both only mean its open here
            if (s.Wired("OnOpenDone") && s.Wired("OnWorldReady"))
            {
                string both = s.Add("Sequence");
                s.Flow(open, "opened", both);
                s.Exit("OnOpenDone", both, "out0");
                s.Exit("OnWorldReady", both, "out1");
            }
            else
            {
                s.Exit("OnOpenDone", open, "opened");
                s.Exit("OnWorldReady", open, "opened");
            }
            s.Exit("OnOpenFail", open, "failed");
            s.Out("SessionID", id, "id");
            string link = s.Add("SessionJoinLink");
            string text = s.Add("UrlToText");
            s.Wire(link, "url", text, "url");
            s.Out("SessionURL", text, "text");
        });

        // a graph node exists as long as its script does
        if (TryGet("ElementExists", out var exists))
        {
            On("ElementExists", s =>
            {
                if (NodeNamedBy(s, "Element") != null)
                    s.OutConstant("", true);
                else
                    exists(s);
            });
        }

        Map("IndexOfChild", "SlotChildIndex", null, ins: "Instance=slot", outs: "=index");
        Map("SetTag", "SetSlotTag", null, ins: "Instance=slot Tag=tag", ops: "=in", exits: "Next=next");

        // no depth = every level, same as negative. ours counts the first level as 1
        On("FindChildByTag", s =>
        {
            string find = s.Add("FindChildByTag");
            s.In("Instance", find, "slot");
            s.In("Tag", find, "tag");
            if (!s.Wired("SearchDepth"))
                s.Set(find, "maxDepth", 0d);
            else if (s.Feeder("SearchDepth") is { Class: "ValueInput" } depth && depth.Value("Value") is IConvertible d)
            {
                int levels = Convert.ToInt32(d, CultureInfo.InvariantCulture);
                s.Set(find, "maxDepth", (double)(levels < 0 ? 0 : levels + 1));
            }
            else
            {
                string add = s.Add("Add", "int,int");
                s.In("SearchDepth", add, "a");
                s.Set(add, "b", 1d);
                string floor = s.Add("Max", "int,int");
                s.Wire(add, "result", floor, "a");
                s.Set(floor, "b", 0d);
                s.Wire(floor, "result", find, "maxDepth");
            }
            s.Out("", find, "child");
        });

        if (TryGet("FireOnValueChange", out var changed))
            On("FireOnObjectValueChange", changed);

        On("VerifyJoinRequest", VerifyJoin);
        Same(_ => { }, "VerifyJoinRequest+Proxy");
        Map("AllowJoin", "AllowJoin", null, ins: "Handle=request", ops: "=in", exits: "Next=next");
        Map("DenyJoin", "RefuseJoin", null, ins: "Handle=request DenyReason=reason", ops: "=in", exits: "Next=next");
        Map("AssignRole", "SetJoinRole", null, ins: "Handle=request RoleName=role", ops: "=in", exits: "Next=next");
    }

    // joiner values captured at flow start, package check reads those after a web wait when event outputs are gone
    // platform mute = both package bans, arrive silenced
    private static void VerifyJoin(PackageNodeScope s)
    {
        if (!s.Wired("Verify"))
            return;
        string heard = s.Add("OnJoinRequest");
        foreach (var (theirs, value) in new (string, object?)[]
                 {
                     ("UserSessionId", string.Empty), ("IsInvited", false), ("IsInKioskMode", false), ("HeadOutputDevice", null),
                     ("Platform", null),
                 })
            s.OutConstant(theirs, value);
        string from = heard;
        foreach (var (theirs, ours, type) in new[]
                 {
                     ("Handle", "request", "joinrequest"), ("UserId", "userId", "string"), ("MachineId", "machineId", "string"),
                     ("Username", "name", "string"), ("IsContact", "friend", "bool"), ("IsSpectatorBanned", "silenced", "bool"),
                     ("IsMuteBanned", "silenced", "bool"),
                 })
        {
            if (!s.IsRead(theirs))
                continue;
            string kept = s.Add("StoredValue", type);
            string keep = s.Add("WriteValue", type);
            s.Set(keep, "var", kept);
            s.Wire(heard, ours, keep, "value");
            s.Flow(from, "next", keep);
            from = keep;
            s.Out(theirs, kept, "value");
        }
        s.Exit("Verify", from, "next");
    }

    private static void UserArrives(PackageNodeScope s, string ours, string call, string output)
    {
        if (!s.Wired(call))
        {
            s.OutConstant(output, null);
            return;
        }
        string heard = s.Add(ours);
        string after = heard;
        string afterExit = "next";
        s.In("OnlyHost", heard, "onlyHost");
        if (!s.IsRead(output))
        {
            s.Exit(call, after, afterExit);
            return;
        }
        string kept = s.Add("StoredValue", "user");
        string keep = s.Add("WriteValue", "user");
        s.Set(keep, "var", kept);
        s.Wire(heard, "user", keep, "value");
        s.Flow(after, afterExit, keep);
        string both = s.Add("Sequence");
        s.Flow(keep, "next", both);
        s.Exit(call, both, "out0");
        string clear = s.Add("WriteValue", "user");
        s.Set(clear, "var", kept);
        s.Flow(both, "out1", clear);
        s.Out(output, kept, "value");
    }

    // only session URLs resolve here and other record addresses have no target - xlinka
    private static bool NamesThisWorld(PackageNodeScope s)
        => !s.Wired("WorldLink") && s.Feeder("URL")?.Class is "WorldSessionURL" or "WorldSessionWebURL";

    // flag input as a constant, the unwired meaning, its value when a constant feeds it, else null
    private static bool? ConstantFlag(PackageNodeScope s, string input, bool unwired)
    {
        if (!s.Wired(input))
            return unwired;
        if (s.Feeder(input) is { Class: "ValueInput" or "GlobalValue" } constant)
            return constant.Value("Value") is IConvertible value && Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        return null;
    }

    // package node an input names as an object, through casts, relays, sources and globals
    private static PackageNode? NodeNamedBy(PackageNodeScope s, string input)
    {
        string? id = s.Node.Ref(input);
        for (int depth = 0; depth < 16 && s.Index.TryNode(id, out var node, out var member); depth++)
        {
            if (member.Length > 0)
                return null;
            switch (node.Class)
            {
                case "ObjectCast" or "ObjectRelay":
                    id = node.Ref("Input");
                    break;
                case "ElementSource":
                    id = node.Ref("Source");
                    break;
                case "GlobalReference":
                    id = node.Ref("Reference");
                    if (s.Index.Nodes.TryGetValue(id ?? string.Empty, out var named))
                        return named;
                    break;
                default:
                    return null;
            }
        }
        return null;
    }
}
