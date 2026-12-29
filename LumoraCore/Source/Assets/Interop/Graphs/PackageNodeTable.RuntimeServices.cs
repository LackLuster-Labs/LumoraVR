// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void RestWorldSlice()
    {
        // wait for attachment before continuing and end flow if address or target is missing - xlinka
        foreach (var (cls, ours, provider) in new[]
                 {
                     ("AttachAudioClip", "AttachClipFrom", "clip"), ("AttachMesh", "AttachMeshFrom", "mesh"),
                     ("AttachSprite", "AttachSpriteFrom", "sprite"), ("AttachTexture2D", "AttachTextureFrom", "texture"),
                 })
        {
            On(cls, s =>
            {
                if (!s.Wired("Target") || !s.Wired("URL"))
                {
                    s.OpEnds("");
                    s.OutConstant("AttachedProvider", null);
                    return;
                }
                string attach = s.Add(ours);
                s.In("Target", attach, "slot");
                Rest.UrlText(s, "URL", attach, "url");
                s.In("GetExisting", attach, "reuse", true);
                s.Op("", attach);
                s.Exit("Next", attach, "attached");
                s.Out("AttachedProvider", attach, provider);
            });
        }

        // mesh bake merges everything under the root and a failed bake continues with a null root - xlinka
        On("BakeMeshes", s =>
        {
            if (!s.Wired("Root"))
            {
                s.OpEnds("");
                s.OutConstant("BakedRoot", null);
                return;
            }
            string bake = s.Add("BakeMeshesUnder");
            s.In("Root", bake, "root");
            s.In("IncludeInactive", bake, "hidden", false);
            s.Op("", bake);
            s.Exit("OnBakeStarted", bake, "next");
            s.Exit("OnBaked", bake, "baked");
            s.Exit("OnBaked", bake, "failed");
            s.Out("BakedRoot", bake, "baked");
        });

        // recaptured on every machine. ours returns no texture address, and a realtime probe continues as baked where
        // the package fails it
        On("BakeReflectionProbe", s =>
        {
            if (!s.Wired("Probe"))
            {
                s.OpEnds("");
                s.OutConstant("BakedCubemapURL", null);
                return;
            }
            string bake = s.Add("RebakeProbe");
            s.In("Probe", bake, "probe");
            s.Op("", bake);
            string both = s.Add("Sequence");
            s.Flow(bake, "next", both);
            s.Exit("OnBakeStart", both, "out0");
            s.Exit("OnBakeComplete", both, "out1");
            if (s.IsRead("BakedCubemapURL"))
                s.Problem("hands back the address of the baked picture, which ours does not give; it reads nothing");
            s.OutConstant("BakedCubemapURL", null);
        });

        // bakes every probe at once. the per-probe callbacks never run, so index and probe read their default values
        On("BakeReflectionProbes", s =>
        {
            string bake = s.Add("RebakeProbesUnder");
            if (s.Wired("Root"))
                s.In("Root", bake, "root");
            s.In("FilterWithTag", bake, "tag");
            s.In("BakeInactive", bake, "hidden", false);
            s.Op("", bake);
            string both = s.Add("Sequence");
            s.Flow(bake, "next", both);
            s.Exit("OnBakeBatchStart", both, "out0");
            s.Exit("OnBakeBatchFinished", both, "out1");
            s.Out("ProbeCount", bake, "rebaked");
            s.OutConstant("ProbeIndex", -1d);
            s.OutConstant("Probe", null);
            if (s.Wired("OnBeforeProbeBake") || s.Wired("OnProbeBaked"))
                s.Problem("runs a call per probe, which ours does not; those calls never run");
        });

        // ours requests with its own reason, for every host access route
        On("RequestHostAccessUrl", s =>
        {
            if (!s.Wired("Host"))
            {
                s.OpEnds("");
                return;
            }
            string ask = s.Add("AskWebHost");
            Rest.UrlText(s, "Host", ask, "host");
            s.Op("", ask);
            s.Exit("OnGranted", ask, "allowed");
            s.Exit("OnDenied", ask, "denied");
            s.Exit("OnIgnored", ask, "ignored");
        });

        // in the package only the editor panels listen for this. nothing here does, so only its stop on a null input is kept
        On("NotifyModified", s =>
        {
            if (!s.Wired("ModifiedComponent"))
            {
                s.OpEnds("");
                return;
            }
            string none = s.Add("IsNull", "component");
            s.In("ModifiedComponent", none, "value");
            string check = s.Add("If");
            s.Wire(none, "null", check, "condition");
            s.Op("", check);
            s.Exit("Next", check, "false");
        });

        // imported nodes are already packed in place
        Same(s =>
        {
            if (!s.Wired("StartNode") || (s.Node.Class == "PackProtoFluxFromNode" && !s.Wired("Target")))
            {
                s.OpEnds("");
                return;
            }
            if (s.Node.Class == "PackProtoFluxFromNode")
                s.Problem("packs the nodes under another slot; ours stay packed where they are");
            string relay = s.Add("FlowRelay");
            s.Op("", relay);
            s.Exit("Next", relay, "next");
        }, "PackProtoFluxInPlace", "PackProtoFluxFromNode");

        // first start after import, once on any machine, stored with the object
        On("OnPackageImported", s =>
        {
            if (!s.Wired("Trigger"))
                return;
            string start = s.Add("OnStart");
            string once = s.Add("SyncedOnce");
            s.Flow(start, "next", once);
            s.Exit("Trigger", once, "next");
        });
        Same(_ => { }, "OnPackageImported+Proxy");

        Map("AreAppFacetsOpened", "UserPresence", null, ins: "User=user", outs: "=dashOpen");
        // view not at the head, so free and third person views of a screen user
        On("UserViewReferenceActive", s =>
        {
            string device = s.Add("UserDevice");
            s.In("User", device, "user");
            string first = s.Add("IsSame", "desktopViewMode");
            s.Wire(device, "viewMode", first, "a");
            s.Set(first, "b", "FirstPerson");
            string away = s.Add("Not", "bool");
            s.Wire(first, "same", away, "value");
            s.Out("", away, "result");
        });

        // link stats by name, the two byte counts our link reports. any other name isnt reported by ours and gives
        // nothing, the package gives nothing for it either
        On("UserNumericNetworkStatistic", s =>
        {
            string? name = s.Index.ConstantText(s.Node.Ref("Name"));
            string? port = name switch { "BytesReceived" => "downloaded", "BytesSent" => "uploaded", _ => null };
            if (port == null)
            {
                if (s.Wired("Name") && name == null)
                    s.Problem("looks a link statistic up by a name worked out as it runs; it reads nothing");
                s.OutConstant("", null);
                return;
            }
            string link = s.Add("UserNetwork");
            s.In("User", link, "user");
            s.Out("", link, port);
        });
        On("UserObjectNetworkStatistic", s => s.OutConstant("", null));

        // session join address as text
        On("WorldSessionWebURL", s =>
        {
            string link = s.Add("SessionJoinLink");
            string text = s.Add("UrlToText");
            s.Wire(link, "url", text, "url");
            s.Out("", text, "text");
        });

        // the package rotates the user root by the head-to-target rotation in the root's frame, then restores the
        // head position. same here through the hips -xlinka
        On("SetHeadRotation", s =>
        {
            if (!s.Wired("UserRoot"))
            {
                s.OpEnds("");
                return;
            }
            string head = s.Add("HeadOrientation");
            s.In("UserRoot", head, "user");
            string at = s.Add("HeadPosition");
            s.In("UserRoot", at, "user");
            string pose = s.Add("UserBodyPose");
            s.In("UserRoot", pose, "user");
            string body = s.Add("UserBodyRoot");
            s.In("UserRoot", body, "user");
            string root = s.Add("SlotRotation");
            s.Wire(body, "slot", root, "slot");
            string turn = s.Add("FromToRotation", "floatQ,floatQ");
            s.Wire(head, "rotation", turn, "from");
            s.In("Rotation", turn, "to", new[] { 0d, 0d, 0d, 1d });
            string undo = s.Add("MatrixInverse", "floatQ");
            s.Wire(root, "rotation", undo, "rotation");
            string local = s.Add("CombineRotations");
            s.Wire(undo, "inverse", local, "first");
            s.Wire(turn, "rotation", local, "then");
            string world = s.Add("CombineRotations");
            s.Wire(local, "rotation", world, "first");
            s.Wire(root, "rotation", world, "then");
            string hips = s.Add("CombineRotations");
            s.Wire(pose, "hipsRotation", hips, "first");
            s.Wire(world, "rotation", hips, "then");
            string kept = s.Add("StoredValue", "float3");
            string keep = s.Add("WriteValue", "float3");
            s.Set(keep, "var", kept);
            s.Wire(at, "position", keep, "value");
            Rest.UnlessNobody(s, "UserRoot", keep);
            string spin = s.Add("TurnHips");
            s.In("UserRoot", spin, "user");
            s.Wire(hips, "rotation", spin, "rotation");
            s.Flow(keep, "next", spin);
            string back = s.Add("PlaceFeet");
            s.Set(back, "point", "Head");
            s.In("UserRoot", back, "user");
            s.Wire(kept, "value", back, "position");
            s.Flow(spin, "next", back);
            s.Exit("Next", back, "next");
        });

        // ray from the scripted tool's tip, ours has no triangle index
        On("GetRawDataToolHit", s =>
        {
            string slot = s.Add("ComponentSlot");
            s.In("Tool", slot, "component");
            string aim = s.Add("ToolAim");
            s.Wire(slot, "slot", aim, "slot");
            s.Out("HitCollider", aim, "struck");
            s.Out("HitPoint", aim, "point");
            s.Out("HitNormal", aim, "normal");
            s.Out("HitDistance", aim, "distance");
            s.OutConstant("HitTriangleIndex", -1d);
        });

        // the store's value when the package was saved. ours has no synced asset store, so writes to it are dropped
        // and readers keep this value
        On("DataModelObjectAssetRefStore", s =>
        {
            var saved = s.Helper("+Store") is { } store ? s.Index.World(store.Ref("Target")) : null;
            if (saved == null && s.Helper("+Store")?.Ref("Target") != null)
                s.Problem("held an asset that did not come across; it reads nothing");
            s.OutWorld("", saved);
        });
        Same(_ => { }, "DataModelObjectAssetRefStore+Store");

        On("RawDataToolEvents", Rest.ToolEvents);
        Same(Rest.StreamEvent, "TwitchChatMessageEvent", "TwitchRaidEvent", "TwitchRewardRedeemEvent", "TwitchSubscriptionEvent");
        On("FootstepEvents", Rest.Footsteps);

        // every collider along the ray. the hits as a list of hit values have no counterpart here
        On("RaycastAll", s =>
        {
            if (s.IsRead("Hits"))
            {
                s.Fail("hands on its hits as hit values, which have no counterpart here");
                return;
            }
            string cast = s.Add("CastRayAll");
            s.In("Origin", cast, "origin", new[] { 0d, 0d, 0d });
            s.In("Direction", cast, "direction", new[] { 0d, 0d, 0d });
            s.In("MaxDistance", cast, "range", (double)float.MaxValue);
            s.In("HitTriggers", cast, "triggers", false);
            if (s.Wired("Root"))
                s.In("Root", cast, "root");
            string any = s.Add("GreaterThan", "int,int");
            s.Wire(cast, "count", any, "a");
            s.Set(any, "b", 0d);
            string check = s.Add("If");
            s.Wire(any, "result", check, "condition");
            s.Op("", check);
            s.Exit("OnHit", check, "true");
            s.Exit("OnMiss", check, "false");
        });

        // the package renders a tiny image from the point along the direction and averages it, christ
        // ours reads the local views colour where the ray first hits, or far along it on a miss, so anything
        // between the camera and that point colours it instead -xlinka
        On("SampleColorX", s =>
        {
            string origin = s.Add("ConvertPoint");
            string direction = s.Add("ConvertDirection");
            if (s.Wired("Reference"))
            {
                s.In("Reference", origin, "from");
                s.In("Reference", direction, "from");
            }
            s.In("Point", origin, "point", new[] { 0d, 0d, 0d });
            s.In("Direction", direction, "direction", new[] { 0d, 0d, 0d });
            string cast = s.Add("CastRay");
            s.Wire(origin, "converted", cast, "origin");
            s.Wire(direction, "converted", cast, "direction");
            s.In("FarClip", cast, "range", 1024d);
            string far = s.Add("Multiply", "float3,float");
            s.Wire(direction, "converted", far, "a");
            s.In("FarClip", far, "b", 1024d);
            string end = s.Add("Add", "float3,float3");
            s.Wire(origin, "converted", end, "a");
            s.Wire(far, "result", end, "b");
            string point = s.Add("Conditional", "float3");
            s.Wire(cast, "hit", point, "condition");
            s.Wire(cast, "point", point, "whenTrue");
            s.Wire(end, "result", point, "whenFalse");
            string sample = s.Add("ViewColorAt");
            s.Wire(point, "result", sample, "point");
            s.Op("", sample);
            string kept = s.Add("StoredValue", "colorHDR");
            string keep = s.Add("WriteValue", "colorHDR");
            s.Set(keep, "var", kept);
            s.Wire(sample, "color", keep, "value");
            s.Flow(sample, "next", keep);
            string both = s.Add("Sequence");
            s.Flow(keep, "next", both);
            s.Exit("OnSampleStart", both, "out0");
            s.Exit("OnSampled", both, "out1");
            s.Out("SampledColor", kept, "value");
        });
    }

    private static partial class Rest
    {
        public static void UrlText(PackageNodeScope s, string input, string node, string port)
        {
            string text = s.Add("UrlToText");
            s.In(input, text, "url");
            s.Wire(text, "text", node, port);
        }

        // slot our event listens on, from a package member pointing at a component or slot
        // null plus a problem when the target didn't import
        public static Slot? Source(PackageNodeScope s, string member, string what)
        {
            switch (s.WorldOf(member))
            {
                case Slot slot:
                    return slot;
                case Component component:
                    return component.Slot;
            }
            s.Problem(s.Wired(member) || s.Node.Ref(member) != null
                ? $"listens to a {what} that did not come across, so it never fires" : $"listens to no {what}, so it never fires");
            return null;
        }

        // package tool calls to ours by name, pressed and released split by button, held runs each frame on this
        // machine from press to release, the tools frame callback runs while equipped here
        public static void ToolEvents(PackageNodeScope s)
        {
            if (Source(s, "Tool", "scripted tool") is not { } tool)
                return;
            foreach (var (call, ours) in new[] { ("Equipped", "OnToolEquipped"), ("Dequipped", "OnToolUnequipped") })
            {
                if (!s.Wired(call))
                    continue;
                string heard = s.Add(ours);
                s.Bind(heard, "source", tool, "slot");
                s.Exit(call, heard, "next");
            }
            foreach (var (prefix, secondary) in new[] { ("Primary", false), ("Secondary", true) })
            {
                bool held = s.Wired(prefix + "Held");
                string? down = held ? s.Add("StoredValue", "bool") : null;
                foreach (var (call, ours, value) in new[] { (prefix + "Pressed", "OnToolPressed", true), (prefix + "Released", "OnToolReleased", false) })
                {
                    if (!s.Wired(call) && !held)
                        continue;
                    string heard = s.Add(ours);
                    s.Bind(heard, "source", tool, "slot");
                    string which = s.Add("If");
                    s.Wire(heard, "secondary", which, "condition");
                    s.Flow(heard, "next", which);
                    string exit = secondary ? "true" : "false";
                    if (down == null)
                    {
                        s.Exit(call, which, exit);
                        continue;
                    }
                    string mark = s.Add("WriteValue", "bool");
                    s.Set(mark, "var", down);
                    s.Set(mark, "value", value);
                    s.Flow(which, exit, mark);
                    s.Exit(call, mark, "next");
                }
                if (down == null)
                    continue;
                string tick = s.Add("OnLocalFrame");
                string still = s.Add("If");
                s.Wire(down, "value", still, "condition");
                s.Flow(tick, "next", still);
                s.Exit(prefix + "Held", still, "true");
            }
            if (s.Wired("ToolUpdate"))
            {
                string tick = s.Add("OnLocalFrame");
                string state = s.Add("ToolState");
                s.Bind(state, "slot", tool, "slot");
                string mine = s.Add("IsMachineUser");
                s.Wire(state, "user", mine, "user");
                string both = s.Add("And", "bool,bool");
                s.Wire(state, "equipped", both, "a");
                s.Wire(mine, "local", both, "b");
                string check = s.Add("If");
                s.Wire(both, "result", check, "condition");
                s.Flow(tick, "next", check);
                s.Exit("ToolUpdate", check, "true");
            }
        }

        // package stream events to ours field by field, fields ours lacks read their type's default
        public static void StreamEvent(PackageNodeScope s)
        {
            var (ours, call, fields) = s.Node.Class switch
            {
                "TwitchChatMessageEvent" => ("OnStreamChatMessage", "OnMessage", new Dictionary<string, string?>
                {
                    ["Message"] = "text",
                    ["UserId"] = "userId",
                    ["DisplayName"] = "name",
                    ["Color"] = "color",
                    ["IsHighlighted"] = "highlighted",
                    ["IsSubscriber"] = "subscriber",
                    ["IsModerator"] = "moderator",
                    ["IsBroadcaster"] = "broadcaster",
                    ["IsVIP"] = "vip",
                    ["Bits"] = "bits",
                    ["CustomRewardId"] = "rewardId",
                    ["IsTurbo"] = null,
                    ["CheerBadge"] = null,
                    ["CheerAmount"] = null,
                    ["BitsDollars"] = null,
                    ["SubscribedMonthCount"] = null,
                }),
                "TwitchRaidEvent" => ("OnStreamRaid", "OnRaid", new Dictionary<string, string?>
                {
                    ["UserId"] = "userId",
                    ["DisplayName"] = "name",
                    ["Color"] = "color",
                    ["ViewerCount"] = "viewers",
                    ["IsSubscriber"] = null,
                }),
                "TwitchRewardRedeemEvent" => ("OnStreamReward", "OnRedeem", new Dictionary<string, string?>
                {
                    ["DisplayName"] = "name",
                    ["Message"] = "text",
                    ["RewardId"] = "rewardId",
                    ["TimeStamp"] = null,
                    ["RewardTitle"] = null,
                    ["RewardPrompt"] = null,
                    ["Status"] = null,
                    ["RewardCost"] = null,
                }),
                _ => ("OnStreamSubscription", "OnSubscription", new Dictionary<string, string?>
                {
                    ["DisplayName"] = "name",
                    ["Message"] = "message",
                    ["Months"] = "months",
                    ["IsResub"] = "resub",
                    ["IsGifted"] = "gifted",
                    ["GiftedBy"] = "giftedBy",
                    ["IsAnonymous"] = "anonymous",
                    ["UserId"] = null,
                    ["Plan"] = null,
                }),
            };
            var reader = Source(s, "Interface", "stream chat reader");
            string? heard = null;
            if (reader != null && s.Wired(call))
            {
                heard = s.Add(ours);
                s.Bind(heard, "source", reader, "slot");
                s.Exit(call, heard, "next");
            }
            var missing = new List<string>();
            foreach (var (theirs, port) in fields)
            {
                if (heard != null && port != null)
                {
                    s.Out(theirs, heard, port);
                    continue;
                }
                if (heard != null && s.IsRead(theirs))
                    missing.Add(theirs);
                s.OutConstant(theirs, null);
            }
            if (missing.Count > 0)
                s.Problem($"{string.Join(", ", missing)} not carried by ours; read as their defaults");
        }

        // a package footstep relay relays the steps of the user wearing the object. ours fires for any user, so
        // filter to that wearer
        // impact is a straight down fall speed, no triangle index
        public static void Footsteps(PackageNodeScope s)
        {
            if (s.Unset("Source") || !s.Wired("Footstep"))
            {
                foreach (var output in new[] { "Side", "Position", "Rotation", "ImpactVelocity", "HasLanded", "HitCollider", "HitTriangleIndex" })
                    s.OutConstant(output, null);
                return;
            }
            string step = s.Add("OnFootstep");
            string self = s.Add("SelfSlot");
            string wearer = s.Add("UserOf", "slot");
            s.Wire(self, "slot", wearer, "slot");
            string same = s.Add("IsSame", "user");
            s.Wire(step, "user", same, "a");
            s.Wire(wearer, "user", same, "b");
            string check = s.Add("If");
            s.Wire(same, "same", check, "condition");
            s.Flow(step, "next", check);
            s.Exit("Footstep", check, "true");
            s.Out("Side", step, "side");
            s.Out("Position", step, "position");
            s.Out("Rotation", step, "rotation");
            s.Out("HasLanded", step, "landing");
            s.Out("HitCollider", step, "ground");
            string down = s.Add("Negate", "float");
            s.Wire(step, "speed", down, "value");
            string fall = s.Add("Multiply", "float3,float");
            s.Set(fall, "a", new[] { 0d, 1d, 0d });
            s.Wire(down, "result", fall, "b");
            s.Out("ImpactVelocity", fall, "result");
            s.OutConstant("HitTriangleIndex", -1d);
        }
    }
}
