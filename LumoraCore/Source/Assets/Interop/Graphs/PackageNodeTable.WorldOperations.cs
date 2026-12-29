// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// guard missing objects before actions that must end flow - xlinka
internal static partial class PackageNodeTable
{
    private static void TailWorld()
    {
        TailW.Slots();
        TailW.Transforms();
        TailW.Users();
        TailW.Session();
        TailW.Times();
        TailW.Bodies();
        TailW.Grabbing();
        TailW.Components();
        TailW.Devices();
        TailW.Undo();
        TailW.Graphs();
        TailW.Variables();
        TailW.Delays();
        TailW.Cloud();
        TailW.Locals();
        TailW.Assets();
        TailW.Drawing();
    }

    private static class TailW
    {
        private static readonly double[] Origin = { 0d, 0d, 0d };
        private static readonly double[] Ones = { 1d, 1d, 1d };

        // mirror between the graphs space and ours, Z negated going in and coming out
        // diagonal so row or column major doesnt matter
        private static readonly double[] Flip = { 1d, 0d, 0d, 0d, 0d, 1d, 0d, 0d, 0d, 0d, -1d, 0d, 0d, 0d, 0d, 1d };

        private static readonly ConditionalWeakTable<PackageGraphWriter, Dictionary<PackageNode, string>> LocalObjects = new();

        public static void Slots()
        {
            // the package stops 255 levels up, ours goes to the root
            Map("IsChildOf", "SlotIsChildOf", null, ins: "Instance=slot Other=parent IncludeSelf=includeSelf", outs: "=under");
            Map("GetObjectRoot", "FindObjectRoot", null, ins: "Instance=slot OnlyExplicit=markedOnly", outs: "=root");
            // fresh list each read, minus children the script can't see. the package returns the live list
            Map("Children", "ListChildren", null, ins: "Instance=slot", outs: "=children");
            Map("GetSlotActiveSelf", "SlotActiveSelf", null, ins: "Instance=slot", outs: "=active");
            Map("GetSlotActive", "SlotActive", null, ins: "Instance=slot", outs: "=active");
            Map("GetSlotOrderOffset", "SlotOrderOffset", null, ins: "Instance=slot", outs: "=offset");
            Map("GetSlotPersistent", "SlotPersistent", null, ins: "Instance=slot", outs: "=saved");
            Map("GetSlotPersistentSelf", "SlotPersistent", null, ins: "Instance=slot", outs: "=self");

            On("FindParentByTag", s =>
            {
                string find = s.Add("FindParentByTag");
                s.In("Instance", find, "slot");
                s.In("Tag", find, "tag");
                PastFirstLevel(s, "SearchDepth", find, "maxDepth", unwiredEveryLevel: true);
                s.Out("", find, "parent");
            });

            // proxies compile to nothing, the node they serve reads what it needs from them
            Same(_ => { }, "OnStart+Proxy", "WorldSaved+Proxy", "WorldFocusEvent+Proxy", "OnDestroy+Proxy");

            // last flow as the object is destroyed, on every machine, or host only with OnlyHost
            On("OnDestroy", s =>
            {
                if (!s.Wired("Trigger"))
                    return;
                string going = s.Add("OnBeforeDestroy");
                bool? only = ConstantFlag(s, "OnlyHost", false);
                if (only == false)
                {
                    s.Exit("Trigger", going, "next");
                    return;
                }
                string host = s.Add("IsSessionHost");
                s.Wire(s.Add("MachineUser"), "user", host, "user");
                string gate = s.Add("If");
                if (only == true)
                    s.Wire(host, "host", gate, "condition");
                else
                {
                    string anyone = s.Add("Not", "bool");
                    s.In("OnlyHost", anyone, "value");
                    string either = s.Add("Or", "bool,bool");
                    s.Wire(anyone, "result", either, "a");
                    s.Wire(host, "host", either, "b");
                    s.Wire(either, "result", gate, "condition");
                }
                s.Flow(going, "next", gate);
                s.Exit("Trigger", gate, "true");
            });

            On("SetSlotOrderOffset", s => SetterOnSlot(s, ("SetSlotOrderOffset", "OrderOffset", "offset", 0d)));

            // the package refuses an index outside its children, and the world root. flow stops there
            On("SetChildIndex", s =>
            {
                if (!s.Wired("Instance"))
                {
                    s.OpEnds("");
                    return;
                }
                string parent = s.Add("ParentSlot");
                s.In("Instance", parent, "slot");
                string count = s.Add("ChildCount");
                s.Wire(parent, "parent", count, "slot");
                string low = s.Add("GreaterOrEqual", "int,int");
                s.In("Index", low, "a", 0d);
                s.Set(low, "b", 0d);
                string high = s.Add("LessThan", "int,int");
                s.In("Index", high, "a", 0d);
                s.Wire(count, "count", high, "b");
                string within = s.Add("And", "bool,bool");
                s.Wire(low, "result", within, "a");
                s.Wire(high, "result", within, "b");
                string check = s.Add("If");
                s.Wire(within, "result", check, "condition");
                s.Op("", check);
                string set = s.Add("SetSlotChildIndex");
                s.In("Instance", set, "slot");
                s.In("Index", set, "index", 0d);
                s.Flow(check, "true", set);
                s.Exit("Next", set, "next");
            });
        }

        public static void Transforms()
        {
            On("SetGlobalScale", s => SetterOnSlot(s, ("SetSlotScale", "Scale", "scale", Ones)));
            foreach (var (cls, input, axis) in new[] { ("SetBackward", "Backward", "Forward"), ("SetDown", "Down", "Down"), ("SetLeft", "Left", "Left"), ("SetRight", "Right", "Right") })
                On(cls, s => Aim(s, input, axis));
            On("SetTRS", s => MatrixOnSlot(s, "SetSlotLocalMatrix", "TRS"));
            On("SetGlobalTransformMatrix", s => MatrixOnSlot(s, "SetSlotWorldMatrix", "Matrix"));
        }

        // zero direction, the package leaves the slot and goes on, ours would stop
        private static void Aim(PackageNodeScope s, string input, string axis)
        {
            var arrival = HowSlotArrives(s, "Instance", out _);
            if (arrival == SlotArrival.Never)
            {
                s.OpEnds("");
                return;
            }
            string zero = s.Add("IsSame", "float3");
            s.In(input, zero, "a", Origin);
            s.Set(zero, "b", Origin);
            string skip = s.Add("If");
            s.Wire(zero, "same", skip, "condition");
            if (PastNullSlot(s, arrival) is { } gate)
                s.Flow(gate.Node, gate.Exit, skip);
            else
                s.Op("", skip);
            s.Exit("Next", skip, "true");
            string aim = s.Add("SetSlotDirection");
            s.In("Instance", aim, "slot");
            s.Set(aim, "axis", axis);
            s.In(input, aim, "direction", Origin);
            s.Flow(skip, "false", aim);
            s.Exit("Next", aim, "next");
        }

        // a matrix is flipped on both sides of the mirror. unwired is the identity on both
        private static void MatrixOnSlot(PackageNodeScope s, string ours, string input)
        {
            var arrival = HowSlotArrives(s, "Instance", out _);
            if (arrival == SlotArrival.Never)
            {
                s.OpEnds("");
                return;
            }
            string set = s.Add(ours);
            s.In("Instance", set, "slot");
            if (s.Wired(input))
            {
                string inner = s.Add("Multiply", "float4x4,float4x4");
                s.In(input, inner, "a");
                s.Set(inner, "b", Flip);
                string outer = s.Add("Multiply", "float4x4,float4x4");
                s.Set(outer, "a", Flip);
                s.Wire(inner, "result", outer, "b");
                s.Wire(outer, "result", set, "matrix");
            }
            if (PastNullSlot(s, arrival) is { } gate)
                s.Flow(gate.Node, gate.Exit, set);
            else
                s.Op("", set);
            s.Exit("Next", set, "next");
        }

        public static void Users()
        {
            // ours trims the name, a partial match takes the shortest name starting with it after an exact match. the
            // package takes the longest
            Map("UserFromUsername", "UserNamed", "string,bool,bool", ins: "Username=name IgnoreCase=ignoreCase AllowPartialMatch=partial", outs: "=user");
            Map("GetUserFromComponent", "UserOf", "component", ins: "Instance=component", outs: "=user");
            // a user root is its user here
            Same(s => s.OutThrough("", "UserRoot"), "ActiveUserRootUser");
            Map("IsAppDashOpened", "UserPresence", null, ins: "User=user", outs: "=dashOpen");
            Map("IsUserLagging", "UserTraffic", null, ins: "User=user", outs: "=lagging");
            Map("IsUserSilenced", "UserVoice", null, ins: "User=user", outs: "=silenced");
            Map("SanitizedUserUsername", "PlainUserName", null, ins: "User=user", outs: "=name");
            Map("UserControlMessages", "UserTraffic", null, ins: "User=user", outs: "=controls");
            Map("UserDeltaMessages", "UserTraffic", null, ins: "User=user", outs: "=deltas");
            Map("UserStreamMessages", "UserTraffic", null, ins: "User=user", outs: "=streams");
            foreach (var (cls, port) in new[]
                     {
                         ("UserDownloadSpeed", "download"), ("UserDownloadSpeedMax", "peakDownload"), ("UserDownloadedBytes", "downloaded"),
                         ("UserUploadSpeed", "upload"), ("UserUploadSpeedMax", "peakUpload"), ("UserUploadedBytes", "uploaded"),
                         ("UserPacketLoss", "packetLoss"),
                     })
                Map(cls, "UserNetwork", null, ins: "User=user", outs: "=" + port);
            Map("UserEngineVersion", "UserDevice", null, ins: "User=user", outs: "=appVersion");
            Map("UserRuntimeVersion", "UserDevice", null, ins: "User=user", outs: "=runtimeVersion");
            Map("Users", "ListAllUsers", null, outs: "=users");
            Map("LocalTimeOffset", "LocalTimeOffset", null, outs: "=offset");

            // time zones aren't synced here, another user's offset reads as none
            On("UserTimeOffset", s =>
            {
                if (!s.Wired("User"))
                {
                    s.OutConstant("", null);
                    return;
                }
                string offset = s.Add("LocalTimeOffset");
                string? mine = null;
                s.Out("", OnlyTheirs(s, "User", offset, "offset", "timespan", null, ref mine), "result");
            });

            // no kiosk mode or voice messages here, both read false
            Same(s => s.OutConstant("", false), "IsUserInKioskMode", "UserRecordingVoiceMessage");

            // an invalid hand side resolves no controller - xlinka
            Same(s =>
            {
                bool hand = s.Node.Class == "HandSlot";
                string kind = hand ? "Hand" : "Controller";
                if (!s.Wired("UserRoot"))
                {
                    s.OutConstant("", null);
                    return;
                }
                var side = s.Feeder("Side");
                string? named = side is { Class: "ValueInput" } ? side.Value("Value") as string : null;
                if (side is { Class: "ValueInput" } && named is not ("Left" or "Right"))
                {
                    s.OutConstant("", null);
                    return;
                }
                string slot = s.Add("UserTrackedSlot");
                s.In("UserRoot", slot, "user");
                if (!s.Wired("Side"))
                    s.Set(slot, "node", "Left" + kind);
                else if (named != null)
                    s.Set(slot, "node", named + kind);
                else
                {
                    string onSide = s.Add("BodyNodeOnSide");
                    s.Set(onSide, "node", "Left" + kind);
                    s.In("Side", onSide, "side");
                    s.Wire(onSide, "result", slot, "node");
                }
                s.Out("", slot, "slot");
            }, "HandSlot", "ControllerSlot");

            // turn the hips by the change in flattened head facing
            // the pivot stays at the hips so the head can shift a little - xlinka
            Same(s =>
            {
                if (!s.Wired("UserRoot"))
                {
                    s.OpEnds("");
                    return;
                }
                string pose = s.Add("UserBodyPose");
                s.In("UserRoot", pose, "user");
                string flat = s.Add("Multiply", "float3,float3");
                if (s.Node.Class == "SetHeadFacingDirection")
                    s.In("Direction", flat, "a", Origin);
                else
                {
                    string forward = s.Add("RotateVector", "floatQ,float3");
                    s.In("Rotation", forward, "rotation", new[] { 0d, 0d, 0d, 1d });
                    s.Set(forward, "vector", new[] { 0d, 0d, 1d });
                    s.Wire(forward, "result", flat, "a");
                }
                s.Set(flat, "b", new[] { 1d, 0d, 1d });
                string turn = s.Add("FromToRotation", "float3,float3");
                s.Wire(pose, "facing", turn, "from");
                s.Wire(flat, "result", turn, "to");
                string hips = s.Add("CombineRotations");
                s.Wire(pose, "hipsRotation", hips, "first");
                s.Wire(turn, "rotation", hips, "then");
                string place = s.Add("TurnHips");
                s.In("UserRoot", place, "user");
                s.Wire(hips, "rotation", place, "rotation");
                s.Op("", place);
                s.Exit("Next", place, "next");
            }, "SetHeadFacingDirection", "SetHeadFacingRotation");
        }

        public static void Session()
        {
            Map("WorldName", "WorldTitle", null, outs: "=name");
            Map("WorldDescription", "WorldAbout", null, outs: "=description");
            Map("WorldMobileFriendly", "MobileReady", null, outs: "=friendly");
            Map("WorldMaxUsers", "SessionCapacity", null, outs: "=max");
            Map("WorldUserCount", "UserCount", null, outs: "=count");
            Map("WorldActiveUserCount", "PresentUsers", null, outs: "=count");
            Map("WorldSessionID", "SessionIdentity", null, outs: "=id");
            Map("WorldAwayKickEnabled", "IdleKick", null, outs: "=enabled");
            Map("WorldAwayKickMinutes", "IdleKick", null, outs: "=minutes");
            Map("WorldAwayKickInterval", "IdleKick", null, outs: "=time");

            // fires on the machine that saved - xlinka
            On("WorldSaved", s =>
            {
                if (!s.Wired("OnSaved"))
                    return;
                string saved = s.Add("OnWorldSaved");
                s.Exit("OnSaved", saved, "next");
            });

            // focus events run only on the local machine - xlinka
            Same(s =>
            {
                bool focused = s.Node.Class == "WorldFocused";
                string call = focused ? "OnFocused" : "OnUnFocused";
                if (!s.Wired(call))
                    return;
                string heard = s.Add(focused ? "OnWorldFocused" : "OnWorldUnfocused");
                s.Exit(call, heard, "next");
            }, "WorldFocused", "WorldUnFocused");

            // join link only exists on the host here, empty elsewhere
            On("WorldSessionURL", s =>
            {
                string link = s.Add("SessionJoinLink");
                string text = s.Add("UrlToText");
                s.Wire(link, "url", text, "url");
                s.Out("", text, "text");
            });
        }

        public static void Times()
        {
            // ours smooths fps, the package smooths frame time, each at its own rate. close, not equal
            On("SmoothDeltaTime", s =>
            {
                string fps = s.Add("FrameRate");
                string step = s.Add("Divide", "float,float");
                s.Set(step, "a", 1d);
                s.Wire(fps, "fps", step, "b");
                s.Out("", step, "result");
            });
            On("InvertedSmoothDeltaTime", s => s.Out("", s.Add("FrameRate"), "fps"));

            // world clock step, unclamped. first frame has none, the smoothed one is used there
            Same(s =>
            {
                bool inverted = s.Node.Class == "InvertedRawDeltaTime";
                string clock = s.Add("WorldTime");
                string change = s.Add("FrameChange", "double");
                s.Wire(clock, "seconds", change, "value");
                string step = s.Add("ToFloat", "double");
                s.Wire(change, "delta", step, "value");
                string some = s.Add("GreaterThan", "float,float");
                s.Wire(step, "result", some, "a");
                s.Set(some, "b", 0d);
                string fps = s.Add("FrameRate");
                string pick = s.Add("Conditional", "float");
                s.Wire(some, "result", pick, "condition");
                if (inverted)
                {
                    string per = s.Add("Divide", "float,float");
                    s.Set(per, "a", 1d);
                    s.Wire(step, "result", per, "b");
                    s.Wire(per, "result", pick, "whenTrue");
                    s.Wire(fps, "fps", pick, "whenFalse");
                }
                else
                {
                    string smooth = s.Add("Divide", "float,float");
                    s.Set(smooth, "a", 1d);
                    s.Wire(fps, "fps", smooth, "b");
                    s.Wire(step, "result", pick, "whenTrue");
                    s.Wire(smooth, "result", pick, "whenFalse");
                }
                s.Out("", pick, "result");
            }, "RawDeltaTime", "InvertedRawDeltaTime");

            // world time like the other world time nodes read it, doubled or halved
            Same(s =>
            {
                string time = s.Add("WorldTime");
                string single = s.Add("ToFloat", "double");
                s.Wire(time, "seconds", single, "value");
                string scaled = s.Add("Multiply", "float,float");
                s.Wire(single, "result", scaled, "a");
                s.Set(scaled, "b", s.Node.Class == "WorldTime2Float" ? 2d : 0.5d);
                s.Out("", scaled, "result");
            }, "WorldTime2Float", "WorldTimeHalfFloat");
            Map("WorldTimeDouble", "WorldTime", null, outs: "=seconds");

            // seconds since last reset as a double or span, stored the same way the float one stores them
            Same(s =>
            {
                double saved = 0;
                if (s.Helper("ElapsedTime+Proxy")?.Value("StartTime") is IConvertible stored)
                    saved = Convert.ToDouble(stored, CultureInfo.InvariantCulture);
                if (!double.IsFinite(saved))
                    saved = 0;
                string start = s.Add("StoredValue", "double");
                string begin = s.Add("OnStart");
                string clock = s.Add("WorldTime");
                string back = s.Add("Subtract", "double,double");
                s.Wire(clock, "seconds", back, "a");
                s.Set(back, "b", saved);
                string seed = s.Add("WriteValue", "double");
                s.Set(seed, "var", start);
                s.Wire(back, "result", seed, "value");
                s.Flow(begin, "next", seed);

                string since = s.Add("Subtract", "double,double");
                s.Wire(clock, "seconds", since, "a");
                s.Wire(start, "value", since, "b");
                if (s.Node.Class == "ElapsedTimeDouble")
                    s.Out("", since, "result");
                else
                {
                    string span = s.Add("SpanFromSeconds");
                    s.Wire(since, "result", span, "seconds");
                    s.Out("", span, "span");
                }

                string reset = s.Add("WriteValue", "double");
                s.Set(reset, "var", start);
                s.Wire(clock, "seconds", reset, "value");
                s.Op("Reset", reset);
                s.Exit("OnReset", reset, "next");
            }, "ElapsedTimeDouble", "ElapsedTimeTimeSpan");

            // rotation delta since last frame. first frame reads identity here, all zeros in the package
            Map("Delta_floatQ", "FrameChange", "floatQ", ins: "Value=value", outs: "=delta");
            // no double rotations here, runs at float precision
            Map("Delta_doubleQ", "FrameChange", "floatQ", ins: "Value=value", outs: "=delta");
        }

        public static void Bodies()
        {
            Map("ComposeFinger", "FingerBone", null, ins: "Finger=finger Segment=segment Chirality=side", outs: "=node");
            // a pose source read only by finger poses goes, each pose reads its user straight -xlinka
            On("UserFingerPoseSource", s =>
            {
                if (OnlyFingerPoses(s.Index, s.Node))
                    return;
                string source = s.Add("HandPoseSourceOf");
                s.In("User", source, "user");
                s.Out("", source, "source");
            });
            On("FingerPose", s =>
            {
                bool direct = s.Index.TryNode(s.Node.Ref("PoseSource"), out var feeder, out _) && feeder.Class == "UserFingerPoseSource";
                string pose = s.Add("FingerPose", direct ? "user,bodyNode" : "component,bodyNode");
                if (direct)
                    s.InFrom(feeder, "User", pose, "user");
                else
                    s.In("PoseSource", pose, "source");
                s.In("FingerNode", pose, "node");
                s.Out("Position", pose, "position");
                s.Out("Rotation", pose, "rotation");
            });
            Map("BodyNodeSlotInChildren", "FindBoneSlot", null, ins: "Source=slot Node=node", outs: "=bone", values: "Node=NONE");

            // a hand is its tracked slot, read for where it is or how it turns -xlinka
            foreach (var (cls, hand, read, port) in new[]
            {
                ("LeftHandPosition", "LeftHand", "SlotPosition", "position"), ("LeftHandRotation", "LeftHand", "SlotRotation", "rotation"),
                ("RightHandPosition", "RightHand", "SlotPosition", "position"), ("RightHandRotation", "RightHand", "SlotRotation", "rotation"),
            })
            {
                string node = hand, reader = read, output = port;
                On(cls, s =>
                {
                    string tracked = s.Add("UserTrackedSlot");
                    s.In("UserRoot", tracked, "user");
                    s.Set(tracked, "node", node);
                    string at = s.Add(reader);
                    s.Wire(tracked, "slot", at, "slot");
                    s.Out("", at, output);
                });
            }

            // no user = 0 in the package, 1 here, so the packages 0 gets set for it
            Same(s =>
            {
                if (!s.Wired("User"))
                {
                    s.OutConstant("", 0d);
                    return;
                }
                string scale = s.Add("UserBaseScale");
                s.In("User", scale, "user");
                string none = s.Add("IsNull", "user");
                s.In("User", none, "value");
                string pick = s.Add("Conditional", "float");
                s.Wire(none, "null", pick, "condition");
                s.Set(pick, "whenTrue", 0d);
                s.Wire(scale, "scale", pick, "whenFalse");
                s.Out("", pick, "result");
            }, "DefaultUserScale", "DefaultUserRootScale");

            // seat controls for the local user sitting, polled every frame while seated = walk, turn, jump, crouch
            // the package fires on the sitters frames too. its second stick maps to our turn only
            On("AnchorLocomotionData", s =>
            {
                var seat = SlotOfElement(s.WorldOf("Anchor"));
                if (seat == null)
                {
                    Unheard(s, "Anchor", "a seat", "HasPrimary", "HasSecondary", "PrimaryAxis", "SecondaryAxis", "PrimaryAction", "SecondaryAction");
                    return;
                }
                string controls = s.Add("SeatControls");
                s.Bind(controls, "seat", seat, "slot");
                s.Out("HasPrimary", controls, "seated");
                s.Out("HasSecondary", controls, "seated");
                s.Out("PrimaryAxis", controls, "move");
                s.Out("PrimaryAction", controls, "jump");
                s.Out("SecondaryAction", controls, "crouch");
                if (s.IsRead("SecondaryAxis"))
                {
                    string stick = s.Add("MakeVector", "float,float");
                    s.Wire(controls, "turn", stick, "x");
                    s.Set(stick, "y", 0d);
                    s.Out("SecondaryAxis", stick, "vector");
                }
                if (!s.Wired("OnLocomotionUpdate"))
                    return;
                string tick = s.Add("OnLocalFrame");
                string sitting = s.Add("If");
                s.Wire(controls, "seated", sitting, "condition");
                s.Flow(tick, "next", sitting);
                s.Exit("OnLocomotionUpdate", sitting, "true");
            });
        }

        public static void Grabbing()
        {
            // Can Be Grabbed and Grabbed Grabbables look through it to its user and hand. read as a component for its
            // slot it is that hand's grabber slot from Tracked Slot
            On("GetUserGrabber", s =>
            {
                bool slotRead = false;
                foreach (var reader in ReadersOf(s.Index, s.Node.Id))
                {
                    if (reader.Class is "CanBeGrabbed" or "GrabbedGrabbables")
                        continue;
                    if (reader.Class == "ObjectCast" && ReadersOf(s.Index, reader.Id) is { Count: > 0 } through && through.TrueForAll(r => r.Class == "GetSlot"))
                    {
                        slotRead = true;
                        continue;
                    }
                    s.Fail("its grabber is read by something that has no counterpart for one here");
                    return;
                }
                if (!slotRead)
                    return;
                string tracked = s.Add("UserTrackedSlot");
                if (s.Wired("User"))
                    s.In("User", tracked, "user");
                else
                    s.Wire(s.Add("MachineUser"), "user", tracked, "user");
                s.In("Node", tracked, "node", "NONE");
                s.Out("", tracked, "grabber");
            });

            // on purpose, a grabber read as a component for its slot gives the holding hands slot here, where held
            // things sit. readers through Grabber Body Node keep the existing handler
            if (TryGet("GrabbableGrabber", out var grabbableGrabber))
            {
                On("GrabbableGrabber", s =>
                {
                    bool slotRead = false;
                    foreach (var reader in ReadersOf(s.Index, s.Node.Id))
                    {
                        if (reader.Class == "GrabberBodyNode")
                            continue;
                        if (reader.Class == "ObjectCast" && ReadersOf(s.Index, reader.Id) is { Count: > 0 } through && through.TrueForAll(r => r.Class == "GetSlot"))
                        {
                            slotRead = true;
                            continue;
                        }
                        grabbableGrabber(s);
                        return;
                    }
                    if (!slotRead)
                    {
                        grabbableGrabber(s);
                        return;
                    }
                    string hand = s.Add("HoldingHand");
                    s.In("Grabbable", hand, "slot");
                    string node = s.Add("BodyNodeOnSide");
                    s.Set(node, "node", "LeftHand");
                    s.Wire(hand, "side", node, "side");
                    string tracked = s.Add("UserTrackedSlot");
                    s.Wire(hand, "user", tracked, "user");
                    s.Wire(node, "result", tracked, "node");
                    s.Out("", tracked, "slot");
                });
            }

            // on purpose, a seat that didnt import is never sat in so its events never fire and the rest of the
            // graph still runs instead of the node failing its whole group
            if (TryGet("AnchorEvents", out var anchorEvents))
            {
                On("AnchorEvents", s =>
                {
                    if (SlotOfElement(s.WorldOf("Anchor")) != null)
                    {
                        anchorEvents(s);
                        return;
                    }
                    if (s.Unset("Anchor"))
                    {
                        s.Problem("listens to no seat, so it never fires");
                        s.OutConstant("User", null);
                        return;
                    }
                    Unheard(s, "Anchor", "a seat", "User");
                });
            }

            On("CanBeGrabbed", s =>
            {
                if (!s.Wired("Slot") || !Hand(s, "Grabber", out var grabber, out var side))
                {
                    if (s.Feeder("Grabber") is { Class: not "GetUserGrabber" } && s.Wired("Grabber"))
                    {
                        s.Fail($"asks about {Aimed(s, "Grabber")}, which has no counterpart here");
                        return;
                    }
                    s.OutConstant("", false);
                    return;
                }
                string can = s.Add("HandCanGrab");
                s.In("Slot", can, "slot");
                GrabberUser(s, grabber!, can, "user");
                SideOf(s, grabber!, side, can, "side");
                s.Out("", can, "can");
            });

            On("GrabbedGrabbables", s =>
            {
                if (!Hand(s, "Grabber", out var grabber, out var side))
                {
                    if (s.Feeder("Grabber") is { Class: not "GetUserGrabber" } && s.Wired("Grabber"))
                    {
                        s.Fail($"reads what {Aimed(s, "Grabber")} holds, which has no counterpart here");
                        return;
                    }
                    s.OutConstant("", null);
                    return;
                }
                string held = s.Add("HeldInHand");
                GrabberUser(s, grabber!, held, "user");
                SideOf(s, grabber!, side, held, "side");
                s.Out("", held, "held");
            });

            // a character is its user here, found from any of their slots. a slot with no user gives none
            Map("FindCharacterControllerFromSlot", "UserOf", "slot", ins: "Source=slot", outs: "=user");

            // force for this frame = delta time times force, divided by the stock character mass of 10 unless mass is
            // ignored, same as Apply Character Impulse
            On("ApplyCharacterForce", s =>
            {
                if (!s.Wired("Character"))
                {
                    s.OpEnds("");
                    return;
                }
                string step = s.Add("FrameDelta");
                string force = s.Add("Multiply", "float3,float");
                s.In("Force", force, "a", Origin);
                s.Wire(step, "seconds", force, "b");
                string light = s.Add("Multiply", "float3,float");
                s.Wire(force, "result", light, "a");
                s.Set(light, "b", 0.1d);
                string change = s.Add("Conditional", "float3");
                s.In("IgnoreMass", change, "condition", false);
                s.Wire(force, "result", change, "whenTrue");
                s.Wire(light, "result", change, "whenFalse");
                string none = s.Add("IsNull", "user");
                s.In("Character", none, "value");
                string check = s.Add("If");
                s.Wire(none, "null", check, "condition");
                s.Op("", check);
                string push = s.Add("PushUser");
                s.In("Character", push, "user");
                s.Wire(change, "result", push, "velocity");
                s.Flow(check, "false", push);
                s.Exit("Next", push, "next");
            });

            // cast at the read, like Raycast One without its flow. no range reaches 1000 km here, a zero direction
            // hits nothing in both
            On("Raycaster", s =>
            {
                string cast = s.Add("CastRay");
                s.In("Origin", cast, "origin");
                s.In("Direction", cast, "direction", Origin);
                s.In("MaxDistance", cast, "range", 1e6);
                s.In("HitTriggers", cast, "triggers", false);
                s.In("UsersOnly", cast, "usersOnly", false);
                s.In("IgnoreHierarchy", cast, "ignore");
                s.In("Root", cast, "root");
                s.Out("HasHit", cast, "hit");
                s.Out("HitCollider", cast, "slot");
                s.Out("HitPoint", cast, "point");
                s.Out("HitNormal", cast, "normal");
                s.Out("HitDistance", cast, "distance");
                if (s.IsRead("HitTriangleIndex"))
                {
                    string mesh = s.Add("HitMeshPoint");
                    s.Wire(cast, "slot", mesh, "slot");
                    s.Wire(cast, "point", mesh, "point");
                    s.Out("HitTriangleIndex", mesh, "triangle");
                }
            });

            Map("GrabbablePriority", "GrabSettings", null, ins: "Grabbable=slot", outs: "=priority");
            Map("IsGrabbableReceivable", "GrabSettings", null, ins: "Grabbable=slot", outs: "=receivable");
            Map("IsGrabbableScalable", "GrabSettings", null, ins: "Grabbable=slot", outs: "=scalable");

            // outputs identify the received slot and releasing user but do not carry a grabber - xlinka
            On("OnGrabbableReceiverSurfaceReceived", s =>
            {
                var surface = SlotOfElement(s.WorldOf("Source"));
                if (surface == null)
                {
                    if (s.Unset("Source"))
                        s.Problem("listens to no surface, so it never fires");
                    else
                        Unheard(s, "Source", "a receiving surface", "ReceivedGrabbable", "FromGrabber");
                    return;
                }
                string heard = s.Add("OnDropReceived");
                s.Bind(heard, "source", surface, "slot");
                s.Out("ReceivedGrabbable", heard, "dropped");
                if (s.IsRead("FromGrabber"))
                    s.Problem("its grabber is not carried, so what reads it reads nothing");
                s.OutConstant("FromGrabber", null);
                s.Exit("OnReceived", heard, "next");
            });

            Map("HasTool", "ToolInHand", null, ins: "User=user Side=side", outs: "=has", values: "Side=Left");
            Map("GetTool", "ToolInHand", null, ins: "User=user Side=side", outs: "=tool", values: "Side=Left");
            Map("IsToolInUse", "ToolState", null, ins: "Tool=slot", outs: "=inUse");
            Map("ToolEquippingSide", "ToolState", null, ins: "Tool=slot", outs: "=side");
            Map("ToolEquippingSlot", "ToolState", null, ins: "Tool=slot", outs: "=hand");

            // each call is an event on the tool's slot
            On("ToolEvents", s =>
            {
                var tool = SlotOfElement(s.WorldOf("Tool"));
                if (tool == null)
                {
                    if (s.Unset("Tool"))
                        s.Problem("listens to no tool, so it never fires");
                    else
                        Unheard(s, "Tool", "a tool");
                    return;
                }
                foreach (var (call, ours) in new[] { ("Equipped", "OnToolEquipped"), ("Dequipped", "OnToolUnequipped") })
                {
                    if (!s.Wired(call))
                        continue;
                    string heard = s.Add(ours);
                    s.Bind(heard, "source", tool, "slot");
                    s.Exit(call, heard, "next");
                }
            });

            // only text fields take focus here. the package goes on whether focus took or not
            // ours only focuses from user input and goes on either way
            foreach (var (cls, ours) in new[] { ("FocusFocusable", "FocusTextField"), ("DefocusFocusable", "UnfocusTextField") })
            {
                On(cls, s =>
                {
                    if (!s.Wired("Target"))
                    {
                        s.OpEnds("");
                        return;
                    }
                    string none = s.Add("IsNull", "slot");
                    s.In("Target", none, "value");
                    string check = s.Add("If");
                    s.Wire(none, "null", check, "condition");
                    s.Op("", check);
                    string act = s.Add(ours);
                    s.In("Target", act, "slot");
                    s.Flow(check, "false", act);
                    s.Exit("Next", act, "next");
                    s.Exit("Next", act, "failed");
                });
            }
            On("ClearFocus", s =>
            {
                string clear = s.Add("UnfocusTextField");
                s.Op("", clear);
                s.Exit("Next", clear, "next");
                s.Exit("Next", clear, "failed");
            });
            Map("HasLocalFocus", "HasTextFocus", null, ins: "Target=slot", outs: "=focused");
            // local focus only, another user's reads as none
            On("GetActiveFocus", s =>
            {
                if (!s.Wired("User"))
                {
                    s.OutConstant("", null);
                    return;
                }
                string field = s.Add("FocusedTextField");
                string? mine = null;
                s.Out("", OnlyTheirs(s, "User", field, "field", "slot", null, ref mine), "result");
            });
        }

        public static void Components()
        {
            // no state, the package changes nothing and goes on but still stops with no component
            On("SetComponentEnabled", s =>
            {
                if (!s.Wired("Component"))
                {
                    s.OpEnds("");
                    return;
                }
                string none = s.Add("IsNull", "component");
                s.In("Component", none, "value");
                string check = s.Add("If");
                s.Wire(none, "null", check, "condition");
                s.Op("", check);
                if (!s.Wired("State"))
                {
                    s.Exit("Next", check, "false");
                    return;
                }
                string field = s.Add("FieldNamed", "bool");
                s.In("Component", field, "component");
                s.Set(field, "name", "Enabled");
                string set = s.Add("SetField", "bool");
                s.Wire(field, "field", set, "field");
                s.In("State", set, "value");
                s.Flow(check, "false", set);
                s.Exit("Next", set, "next");
            });

            On("GetComponentEnabled", s =>
            {
                if (!s.Wired("Component"))
                {
                    s.OutConstant("", false);
                    return;
                }
                string field = s.Add("FieldNamed", "bool");
                s.In("Component", field, "component");
                s.Set(field, "name", "Enabled");
                string read = s.Add("GetField", "bool");
                s.Wire(field, "field", read, "field");
                s.Out("", read, "result");
            });

            // destroyed and never assigned references both read null - xlinka
            Same(s =>
            {
                if (!s.Wired("Element"))
                {
                    s.OutConstant("", false);
                    return;
                }
                var feeder = s.Feeder("Element");
                string? type = feeder is { Class: "ObjectCast" } && feeder.Args.Count > 0 ? FamilyC.Handle(feeder.Args[0]) : "slot";
                if (type == null)
                {
                    s.Fail("tests an element whose type has no counterpart here");
                    return;
                }
                string none = s.Add("IsNull", type);
                s.In("Element", none, "value");
                s.Out("", none, "null");
            }, "IsDestroyed", "IsDisposed", "IsRemoved");

            Same(s => s.OutThrough("", "Provider"), "GetAsset");
        }

        public static void Devices()
        {
            foreach (var (cls, button, port) in new[]
                     {
                         ("LeftMouseReleased", 0, "released"), ("RightMouseHeld", 1, "held"), ("RightMousePressed", 1, "pressed"),
                         ("RightMouseReleased", 1, "released"), ("MiddleMouseHeld", 2, "held"), ("MiddleMouseReleased", 2, "released"),
                     })
                Map(cls, "MouseButtonState", null, outs: "=" + port, set: "button=" + button.ToString(CultureInfo.InvariantCulture));
            // pixels and fractions from the window's top left here, not verified which corner the package counts from
            Map("MousePosition", "MousePointer", null, outs: "=window");
            Map("NormalizedMousePosition", "MousePointer", null, outs: "=fraction");
            Map("DesktopMousePosition", "MousePointer", null, outs: "=desktop");
            Map("MouseScrollDelta", "MouseWheel", null, outs: "=scroll");
            Map("MouseScrollDelta2D", "MouseWheel", null, outs: "=both");
            Map("LocalWindowAspectRatio", "DisplaySize", null, outs: "=aspect");
            Map("LocalPrimaryResolution", "DisplaySize", null, outs: "=screen");
            Map("TypeDelta", "TypedText", null, outs: "=text");
            Map("ViewOverriden", "LocalViewPose", null, outs: "=overridden");

            On("LocalScreenPointToDirection", s =>
            {
                string screen = s.Add("ScreenPointToWorld");
                if (s.Wired("NormalizedScreenPoint"))
                {
                    string centred = s.Add("Subtract", "float2,float2");
                    s.In("NormalizedScreenPoint", centred, "a");
                    s.Set(centred, "b", new[] { 0.5, 0.5 });
                    string scaled = s.Add("Multiply", "float2,float2");
                    s.Wire(centred, "result", scaled, "a");
                    s.Set(scaled, "b", new[] { 2d, -2d });
                    s.Wire(scaled, "result", screen, "point");
                }
                s.Out("", screen, "direction");
            });

            // package button names mapped onto our single controller node
            On("WindowsMRController", s => Controller(s, new[]
            {
                ("Grip", "gripPressed"), ("App", "menu"), ("Joystick", "stick"), ("JoystickClick", "stickPressed"), ("Trigger", "trigger"),
                ("TriggerClick", "triggerPressed"), ("Touchpad", "touchpad"), ("TouchpadTouch", "touchpadTouched"), ("TouchpadClick", "touchpadPressed"),
            }, "TriggerHair"));
            On("CosmosController", s => Controller(s, new[]
            {
                ("Menu", "menu"), ("ButtonBY", "secondary"), ("ButtonAX", "primary"), ("GripClick", "gripPressed"), ("Joystick", "stick"),
                ("JoystickTouch", "stickTouched"), ("JoystickClick", "stickPressed"), ("Trigger", "trigger"), ("TriggerTouch", "triggerTouched"),
                ("TriggerClick", "triggerPressed"),
            }, "Bumper"));
            On("HPReverbController", s => Controller(s, new[]
            {
                ("AppMenu", "menu"), ("ButtonYB", "secondary"), ("ButtonXA", "primary"), ("Grip", "grip"), ("GripClick", "gripPressed"),
                ("Joystick", "stick"), ("JoystickClick", "stickPressed"), ("Trigger", "trigger"), ("TriggerClick", "triggerPressed"),
            }, "GripTouch"));
            // a frame controller has four face buttons in a diamond, the bottom and right ones are our primary and
            // secondary, the same as A and B on an index controller, the left and top ones and the bumper are the
            // split pad's own. its system button belongs to the runtime and never reaches us - xlinka
            On("FrameController", s => Controller(s, new[]
            {
                ("Grip", "grip"), ("GripClick", "gripPressed"), ("Thumbstick", "stick"), ("ThumbstickTouch", "stickTouched"),
                ("ThumbstickClick", "stickPressed"), ("Trigger", "trigger"), ("TriggerTouch", "triggerTouched"), ("TriggerClick", "triggerPressed"),
                ("Down_A_Click", "primary"), ("Down_A_Touch", "primaryTouched"), ("Right_B_Click", "secondary"), ("Right_B_Touch", "secondaryTouched"),
                ("Left_X_Click", "faceLeft"), ("Left_X_Touch", "faceLeftTouched"), ("Up_Y_Click", "faceUp"), ("Up_Y_Touch", "faceUpTouched"),
                ("BumperClick", "shoulder"), ("BumperTouch", "shoulderTouched"), ("ViewMenuClick", "menu"),
            }, "GripTouch", "ViewMenuTouch", "SystemTouch", "SystemClick"));

            // the package buzzes controllers holding something under the slot at full strength, duration set by the
            // relative intensity, same as Trigger Haptics On Controller
            // nothing to buzz stops the flow
            On("TriggerHapticsInHierarchy", s =>
            {
                const double shortest = 0.005, longest = 0.1;
                string pulse = s.Add("HapticPulse", "slot,float,float");
                if (s.Wired("TargetHierarchy"))
                    s.In("TargetHierarchy", pulse, "target");
                else
                    s.Wire(s.Add("SelfSlot"), "slot", pulse, "target");
                s.Set(pulse, "strength", 1d);
                if (s.Feeder("RelativeIntensity") is { Class: "ValueInput" } fixedIntensity && fixedIntensity.Value("Value") is IConvertible amount)
                    s.Set(pulse, "seconds", shortest + (longest - shortest) * Convert.ToDouble(amount, CultureInfo.InvariantCulture));
                else if (!s.Wired("RelativeIntensity"))
                    s.Set(pulse, "seconds", shortest + (longest - shortest) * 0.5);
                else
                {
                    string scaled = s.Add("Multiply", "float,float");
                    s.In("RelativeIntensity", scaled, "a");
                    s.Set(scaled, "b", longest - shortest);
                    string seconds = s.Add("Add", "float,float");
                    s.Wire(scaled, "result", seconds, "a");
                    s.Set(seconds, "b", shortest);
                    s.Wire(seconds, "result", pulse, "seconds");
                }
                s.Op("", pulse);
                string done = s.Add("If");
                s.Wire(pulse, "pulsed", done, "condition");
                s.Flow(pulse, "next", done);
                s.Exit("Next", done, "true");
            });

            // the package keeps a scope per host, ours checks the host once
            Map("IsHostAccessAllowedUrl", "WebHostAllowed", "uri", ins: "Host=url", outs: "=allowed");
        }

        private static void Controller(PackageNodeScope s, (string Theirs, string Ours)[] outputs, params string[] unread)
        {
            string state = s.Add("ControllerState");
            string info = s.Add("ControllerInfo");
            s.In("User", state, "user");
            s.In("User", info, "user");
            if (s.Feeder("Node") is { Class: "ValueInput" } side && side.Value("Value") is string chirality)
            {
                s.Set(state, "right", chirality == "Right");
                s.Set(info, "right", chirality == "Right");
            }
            else if (s.Wired("Node"))
            {
                string isRight = s.Add("IsSame", "chirality");
                s.In("Node", isRight, "a");
                s.Set(isRight, "b", "Right");
                s.Wire(isRight, "same", state, "right");
                s.Wire(isRight, "same", info, "right");
            }
            else
            {
                s.Set(state, "right", false);
                s.Set(info, "right", false);
            }
            foreach (var (theirs, ours) in outputs)
            {
                if (s.IsRead(theirs))
                    s.Out(theirs, state, ours);
            }
            foreach (var (theirs, ours) in new[] { ("IsActive", "present"), ("Type", "controller"), ("BatteryLevel", "battery") })
            {
                if (s.IsRead(theirs))
                    s.Out(theirs, info, ours);
            }
            s.OutConstant("IsBatteryCharging", false);
            foreach (var none in unread)
            {
                if (s.IsRead(none))
                    s.Problem($"its {none} has no counterpart here, so what reads it reads nothing");
                s.OutConstant(none, null);
            }
        }

        public static void Undo()
        {
            // slot is parked for undo with everything under it, assets too
            On("UndoableDestroy", s =>
            {
                if (Gated(s, "Target", "slot", "DestroySlot", "slot", "slot,bool,bool") is { } destroy)
                    s.Set(destroy, "undo", true);
            });
            On("CreateReferenceUndoStep", s => Gated(s, "Target", "reference", "RecordReference", "reference"));
            On("CreateSpawnUndoStep", s =>
            {
                if (s.Wired("Description"))
                    s.Problem("its undo description is not carried; Open Undo Batch names one");
                Gated(s, "Target", "slot", "RecordSpawn", "slot");
            });
            Map("CreateUndoBatch", "UndoBatch", null, ins: "Description=description", ops: "=in", exits: "Create=body OnCreated=next");
        }

        // the package stops this action with no object, so Is Null first, then ours, then next
        private static string? Gated(PackageNodeScope s, string input, string type, string ours, string port, string? signature = null)
        {
            if (!s.Wired(input))
            {
                s.OpEnds("");
                return null;
            }
            string none = s.Add("IsNull", type);
            s.In(input, none, "value");
            string check = s.Add("If");
            s.Wire(none, "null", check, "condition");
            s.Op("", check);
            string act = s.Add(ours, signature);
            s.In(input, act, port);
            s.Flow(check, "false", act);
            s.Exit("Next", act, "next");
            return act;
        }

        public static void Graphs()
        {
            On("UnpackProtoFlux", s => Gated(s, "Root", "slot", "UnpackNodes", "root"));

            // packs in place, a target slot to move them to is not carried. nothing to pack stops the flow too
            On("PackProtoFluxNodes", s =>
            {
                if (!s.Wired("Root"))
                {
                    s.OpEnds("");
                    return;
                }
                if (s.Wired("Target"))
                    s.Problem("packs its nodes into a target slot; here they are packed where they stand");
                string pack = s.Add("PackNodes");
                s.In("Root", pack, "root");
                s.Op("", pack);
                string some = s.Add("GreaterThan", "int,int");
                s.Wire(pack, "count", some, "a");
                s.Set(some, "b", 0d);
                string done = s.Add("If");
                s.Wire(some, "result", done, "condition");
                s.Flow(pack, "next", done);
                s.Exit("Next", done, "true");
            });

            // package test node for its own upgrades, does nothing, flow ends
            On("TestFeatureUpgrade", s => s.OpEnds(""));
            Map("EstimatedMasterClockError", "SessionClockError", null, outs: "=seconds");

            // script file access is unsupported and ends flow - xlinka
            On("WriteTextToFile", s => s.OpEnds(""));
        }

        public static void Variables()
        {
            // made at the path's scope, or on the target with onSlot. the package's two failures both go out the one wired call
            Same(s =>
            {
                bool value = s.Node.Class == "CreateDynamicValueVariable";
                string? type = value ? s.Arg(0) : FamilyC.Handle(s.Node.Args.Count > 0 ? s.Node.Args[0] : null);
                if (type == null || !Resolves("CreateScopedVariable", type))
                {
                    s.Fail("its type cannot be held in a variable here");
                    return;
                }
                string make = s.Add("CreateScopedVariable", type);
                if (s.Wired("Target"))
                    s.In("Target", make, "slot");
                else
                    s.Wire(s.Add("SelfSlot"), "slot", make, "slot");
                s.In("Path", make, "path");
                s.In("InitialValue", make, "value");
                s.In("CreateDirectlyOnTarget", make, "onSlot", false);
                if (s.Feeder("CreateNonPersistent") is { Class: "ValueInput" } fleeting && fleeting.Value("Value") is bool gone)
                    s.Set(make, "saved", !gone);
                else if (s.Wired("CreateNonPersistent"))
                {
                    string kept = s.Add("Not", "bool");
                    s.In("CreateNonPersistent", kept, "value");
                    s.Wire(kept, "result", make, "saved");
                }
                s.Op("", make);
                string made = s.Add("If");
                s.Flow(make, "next", made);
                s.Wire(make, "created", made, "condition");
                s.Exit("OnCreated", made, "true");
                string there = s.Add("If");
                s.Flow(made, "false", there);
                s.Wire(make, "exists", there, "condition");
                s.Exit("OnAlreadyExists", there, "true");
                s.Exit("OnNotFound", there, "false");
                s.Exit("OnFailed", make, "failed");
            }, "CreateDynamicValueVariable", "CreateDynamicObjectVariable");

            // zones here hold values and text only, any other type is never there, so the sample is its default, like
            // the package where no zone covers the point
            On("SampleObjectSpatialVariable", s =>
            {
                string? type = s.Arg(0);
                if (type == null || !Resolves("SampleZone", type))
                {
                    s.Problem("samples a zone holding something zones here never hold; it reads its default");
                    s.OutThrough("", "DefaultValue");
                    return;
                }
                string sample = s.Add("SampleZone", type);
                s.In("Point", sample, "point");
                s.In("Name", sample, "zone");
                s.In("DefaultValue", sample, "defaultValue");
                s.Out("", sample, "value");
            });
        }

        public static void Delays()
        {
            // order = store the value as flow arrives, run the triggers chain, then wait
            // a frame count beside the time is only carried as at least one frame, which every wait here takes anyway
            foreach (var (cls, unit) in new[]
                     {
                         ("DelayUpdatesOrTimeWithObjectSecondsFloat", "float"), ("DelayUpdatesOrTimeWithObjectSecondsDouble", "double"),
                         ("DelayUpdatesOrTimeWithObjectSecondsInt", "int"), ("DelayUpdatesOrTimeWithObjectTimeSpan", "timespan"),
                         ("DelayUpdatesOrTimeWithValueSecondsFloat", "float"), ("DelayUpdatesOrTimeWithValueSecondsDouble", "double"),
                         ("DelayUpdatesOrTimeWithValueSecondsInt", "int"), ("DelayUpdatesOrTimeWithValueTimeSpan", "timespan"),
                         ("DelayUpdatesOrSecondsDouble", "double"), ("DelayUpdatesOrSecondsInt", "int"), ("DelayUpdatesOrTimeSpan", "timespan"),
                     })
            {
                On(cls, s =>
                {
                    bool kept = cls.Contains("With", StringComparison.Ordinal);
                    string? type = null;
                    if (kept)
                    {
                        type = cls.Contains("WithObject", StringComparison.Ordinal) ? ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null) : s.Arg(0);
                        if (type == null)
                        {
                            s.Fail("its value's type has no counterpart here");
                            return;
                        }
                    }
                    if (s.Feeder("Updates") is { Class: "ValueInput" } frames && frames.Value("Value") is IConvertible n
                        && Convert.ToInt32(n, CultureInfo.InvariantCulture) > 1 || s.Wired("Updates") && s.Feeder("Updates") is not { Class: "ValueInput" })
                        s.Problem("also waits a count of frames; here it waits the time alone");
                    string wait = s.Add("Delay");
                    Seconds(s, "Duration", unit, wait, "seconds");
                    string? first = null;
                    if (kept)
                    {
                        string store = s.Add("StoredValue", type!);
                        string keep = s.Add("WriteValue", type!);
                        s.Set(keep, "var", store);
                        s.In("Value", keep, "value");
                        s.Out("DelayedValue", store, "value");
                        s.Op("", keep);
                        first = keep;
                    }
                    if (s.Wired("OnTriggered"))
                    {
                        string both = s.Add("Sequence");
                        if (first != null)
                            s.Flow(first, "next", both);
                        else
                            s.Op("", both);
                        s.Exit("OnTriggered", both, "out0");
                        s.Flow(both, "out1", wait);
                    }
                    else if (first != null)
                        s.Flow(first, "next", wait);
                    else
                        s.Op("", wait);
                    s.Exit("Next", wait, "then");
                });
            }

            // value delayed by a frame count, same as Delay Updates With Object
            On("DelayUpdatesWithValue", s =>
            {
                if (s.Arg(0) is not { } type)
                {
                    s.Fail("its value's type has no counterpart here");
                    return;
                }
                int count = 1;
                if (s.Feeder("Updates") is { Class: "ValueInput" } frames && frames.Value("Value") is IConvertible n)
                    count = System.Math.Clamp(Convert.ToInt32(n, CultureInfo.InvariantCulture), 1, 64);
                else if (s.Wired("Updates"))
                    s.Problem("waits a frame count worked out as it runs; it waits one frame");
                string first = s.Add("Delay");
                s.Set(first, "seconds", 0d);
                string last = first;
                for (int i = 1; i < count; i++)
                {
                    string next = s.Add("Delay");
                    s.Set(next, "seconds", 0d);
                    s.Flow(last, "then", next);
                    last = next;
                }
                string store = s.Add("StoredValue", type);
                string keep = s.Add("WriteValue", type);
                s.Set(keep, "var", store);
                s.In("Value", keep, "value");
                s.Out("DelayedValue", store, "value");
                s.Op("", keep);
                if (s.Wired("OnTriggered"))
                {
                    string both = s.Add("Sequence");
                    s.Flow(keep, "next", both);
                    s.Exit("OnTriggered", both, "out0");
                    s.Flow(both, "out1", first);
                }
                else
                    s.Flow(keep, "next", first);
                s.Exit("Next", last, "then");
            });

            // object version, same queue as the value one
            if (TryGet("DelayValue", out var delayValue))
                On("DelayObject", s =>
                {
                    if (ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null) is not { } type || !Resolves("ListAdd", type))
                    {
                        s.Fail("its value's type cannot be kept in a list here");
                        return;
                    }
                    delayValue(s);
                });
        }

        // duration input to our float seconds
        private static void Seconds(PackageNodeScope s, string input, string unit, string node, string port)
        {
            switch (unit)
            {
                case "float":
                    s.In(input, node, port, 0d);
                    break;
                case "timespan":
                    {
                        string total = s.Add("SpanTotalSeconds");
                        s.In(input, total, "span");
                        string single = s.Add("ToFloat", "double");
                        s.Wire(total, "seconds", single, "value");
                        s.Wire(single, "result", node, port);
                        break;
                    }
                default:
                    {
                        string single = s.Add("ToFloat", unit);
                        s.In(input, single, "value", 0d);
                        s.Wire(single, "result", node, port);
                        break;
                    }
            }
        }

        // no per-account value store here. reads and writes never complete, so they go out as failed and a read's
        // value stays its type's default
        public static void Cloud()
        {
            Same(s =>
            {
                bool read = s.Node.Class.StartsWith("Read", StringComparison.Ordinal);
                s.Problem(read ? "reads a value kept with someone's account, which has no counterpart here; it goes on as failed"
                    : "writes a value kept with someone's account, which has no counterpart here; it goes on as failed");
                if (read)
                    s.OutConstant("Value", null);
                s.OpThrough("", "OnFail");
            }, "ReadValueCloudVariable", "ReadObjectCloudVariable", "WriteValueCloudVariable", "WriteObjectCloudVariable");
        }

        // every machine evaluates this locally each frame - xlinka
        public static void Locals()
        {
            if (TryGet("FireWhileTrue", out var whileTrue))
                On("LocalFireWhileTrue", whileTrue);
            On("FireOnLocalObjectChange", FamilyC.FireOnLocalChange);
            if (TryGet("IndexOfFirstValueMatch", out var firstMatch))
                On("IndexOfFirstObjectMatch", firstMatch);

            // a Local Value, one per run
            On("LocalObject", s =>
            {
                if (ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null) is not { } type)
                {
                    s.Fail("its value's type has no counterpart here");
                    return;
                }
                s.Out("", LocalObject(s, s.Node, type), "value");
            });

            // writes into a local object go to its store, every other write keeps the existing handler
            foreach (var cls in new[] { "ObjectWrite", "ObjectWriteLatch" })
            {
                if (!TryGet(cls, out var earlier))
                    continue;
                bool latch = cls == "ObjectWriteLatch";
                On(cls, s =>
                {
                    if (!s.Index.TryNode(s.Node.Ref("Variable"), out var target, out var member) || member.Length > 0
                        || target.Class != "LocalObject" || ObjectType(target.Args.Count > 0 ? target.Args[0] : null) is not { } type)
                    {
                        earlier(s);
                        return;
                    }
                    var stored = new StoredVar(LocalObject(s, target, type));
                    if (!latch)
                    {
                        var (write, reports) = Write(s, stored, "Value", type);
                        s.Op("", write);
                        AfterWrite(s, write, reports, "OnWritten", "OnFail");
                        return;
                    }
                    var (set, setReports) = Write(s, stored, "SetValue", type);
                    s.Op("Set", set);
                    AfterWrite(s, set, setReports, "OnSet", "OnFail");
                    var (reset, resetReports) = Write(s, stored, "ResetValue", type);
                    s.Op("Reset", reset);
                    AfterWrite(s, reset, resetReports, "OnReset", "OnFail");
                });
            }
        }

        public static void Assets()
        {
            Map("FindAnimationTrackIndex", "FindAnimationTrack", null, ins: "Animation=animation Node=node Property=property", outs: "=track");
            Same(s =>
            {
                if (s.Arg(0) is not { } type || !Resolves("SampleAnimationTrack", type))
                {
                    s.Fail("its type has no counterpart here");
                    return;
                }
                string sample = s.Add("SampleAnimationTrack", type);
                s.In("Animation", sample, "animation");
                s.In("TrackIndex", sample, "track");
                s.In("Time", sample, "time");
                s.Out("", sample, "value");
            }, "SampleValueAnimationTrack", "SampleObjectAnimationTrack");
            Map("GetTexture2D_Pixel", "GetTexturePixel", null, ins: "Texture=texture Position=pixel MipLevel=mip", outs: "=color");
            Map("SampleTexture2D_UV", "SampleTextureUV", null, ins: "Texture=texture UV=uv WrapMode=wrap", outs: "=color");
            // the format is our own kind, nothing in the package reads it
            On("Texture2D_Format", s =>
            {
                string info = s.Add("TextureInfo");
                s.In("Texture", info, "texture");
                s.Out("MipMapCount", info, "mips");
                if (s.IsRead("Size"))
                {
                    if (!Resolves("MakeVector", "int,int"))
                    {
                        s.Fail("reads a texture's size as a pair of whole numbers, which has no counterpart here");
                        return;
                    }
                    string size = s.Add("MakeVector", "int,int");
                    s.Wire(info, "width", size, "x");
                    s.Wire(info, "height", size, "y");
                    s.Out("Size", size, "vector");
                }
                if (s.IsRead("Format"))
                    s.Problem("its texture format has no counterpart here, so what reads it reads nothing");
                s.OutConstant("Format", null);
            });

            // same eleven numbers with the packages unwired values, which differ from ours of course
            Map("ConstructZitaParameters", "ConstructReverbSettings", null,
                ins: "InDelay=preDelay Crossover=crossover RT60Low=lowRT60 RT60Mid=midRT60 HighFrequencyDamping=hfDamping EQ1Frequency=eq1Frequency "
                     + "EQ1Level=eq1Level EQ2Frequency=eq2Frequency EQ2Level=eq2Level Mix=mix Level=level",
                outs: "=settings",
                values: "InDelay=0 Crossover=200 RT60Low=1.49 RT60Mid=1.2 HighFrequencyDamping=6000 EQ1Frequency=250 EQ1Level=0 EQ2Frequency=5000 "
                        + "EQ2Level=0 Mix=0.7 Level=8");

            // a character is its user here, these read the user's
            Same(s => s.OutThrough("", "Character"), "CharacterControllerUser");
            Map("CharacterGroundCollider", "UserOnGround", null, ins: "Character=user", outs: "=ground");
            // the user's body collider, as the user standing in for its character. worn colliders don't count
            On("AsCharacterController", s =>
            {
                if (!s.Wired("Collider"))
                {
                    s.OutConstant("", null);
                    return;
                }
                string owner = s.Add("UserOf", "slot,bool");
                s.In("Collider", owner, "slot");
                s.Set(owner, "wornOnly", true);
                string root = s.Add("UserBodyRoot");
                s.Wire(owner, "user", root, "user");
                string same = s.Add("IsSame", "slot");
                s.Wire(root, "slot", same, "a");
                s.In("Collider", same, "b");
                string both = s.Add("And", "bool,bool");
                s.Wire(owner, "found", both, "a");
                s.Wire(same, "same", both, "b");
                string pick = s.Add("Conditional", "user");
                s.Wire(both, "result", pick, "condition");
                s.Wire(owner, "user", pick, "whenTrue");
                s.Out("", pick, "result");
            });
            // ours finds the nearest triangle itself, the package's triangle index isn't needed
            On("HitUVCoordinate", s =>
            {
                string point = s.Add("HitMeshPoint");
                s.In("HitCollider", point, "slot");
                s.In("HitPoint", point, "point");
                s.Out("UV", point, "uv");
                s.Out("SubmeshIndex", point, "submesh");
                s.Out("IsValidUV", point, "found");
            });

            // zone samples pick highest priority here, blending zones has no counterpart
            On("SampleNumericSpatialVariable", s =>
            {
                string? mode = !s.Wired("Mode") ? "HighestPriority" : s.Feeder("Mode") is { Class: "ValueInput" } named ? named.Value("Value") as string : null;
                if (mode != "HighestPriority")
                {
                    s.Fail(mode == null ? "picks how zones blend as it runs, which has no counterpart here" : $"blends zones by {mode}, which has no counterpart here");
                    return;
                }
                if (s.Arg(0) is not { } type || !Resolves("SampleZone", type))
                {
                    s.Fail("its type has no counterpart here");
                    return;
                }
                string sample = s.Add("SampleZone", type);
                s.In("Point", sample, "point");
                s.In("Name", sample, "zone");
                s.In("BaseValue", sample, "defaultValue");
                s.Out("", sample, "value");
            });

            foreach (var (cls, port) in new[] { ("FingerNodeIndex", "index"), ("GetFingerSegmentType", "segment"), ("GetFingerType", "finger"), ("IsEye", "isEye") })
                Map(cls, "SplitBodyNode", null, ins: "Node=node", outs: "=" + port);
            Map("GetSide", "BodyNodeOnSide", null, ins: "Node=node Side=side", outs: "=result", values: "Side=Left");
            Map("OtherSide", "OtherSideNode", null, ins: "Node=node", outs: "=mirrored");
            Map("RelativeBodyNode", "RelativeBodyNode", null, ins: "Node=node", outs: "=relativeTo");

            Map("IsUserInEditMode", "UserEditing", null, ins: "User=user", outs: "=on");
            Map("UserPlatform", "UserDevice", null, ins: "User=user", outs: "=platform");

            // move the head to the point and let the body follow - xlinka
            On("SetHeadPosition", s =>
            {
                if (!s.Wired("UserRoot"))
                {
                    s.OpEnds("");
                    return;
                }
                string place = s.Add("PlaceFeet");
                s.Set(place, "point", "Head");
                s.In("UserRoot", place, "user");
                s.In("Position", place, "position", Origin);
                s.Op("", place);
                s.Exit("Next", place, "next");
            });

            // the package's not-found maps to our found false
            Same(s =>
            {
                bool typed = s.Node.Class == "ClearDynamicVariablesOfType";
                string? type = typed ? s.Arg(0) : null;
                if (typed && (type == null || !Resolves("ClearScopeOfType", type)))
                {
                    s.Fail("its type has no counterpart here");
                    return;
                }
                string clear = typed ? s.Add("ClearScopeOfType", type) : s.Add("ClearScope");
                if (s.Wired("Target"))
                    s.In("Target", clear, "slot");
                else
                    s.Wire(s.Add("SelfSlot"), "slot", clear, "slot");
                s.In("SpaceName", clear, "scope");
                s.Out("ClearedCount", clear, "cleared");
                s.Op("", clear);
                string found = s.Add("If");
                s.Wire(clear, "found", found, "condition");
                s.Flow(clear, "next", found);
                s.Exit("OnCleared", found, "true");
                s.Exit("OnNotFound", found, "false");
            }, "ClearDynamicVariables", "ClearDynamicVariablesOfType");
            On("DeleteDynamicVariable", s =>
            {
                if (s.Arg(0) is not { } type || !Resolves("DeleteScopedVariable", type))
                {
                    s.Fail("its type has no counterpart here");
                    return;
                }
                string delete = s.Add("DeleteScopedVariable", type);
                if (s.Wired("Target"))
                    s.In("Target", delete, "slot");
                else
                    s.Wire(s.Add("SelfSlot"), "slot", delete, "slot");
                s.In("Path", delete, "path");
                s.Op("", delete);
                string gone = s.Add("If");
                s.Wire(delete, "deleted", gone, "condition");
                s.Flow(delete, "next", gone);
                s.Exit("OnDeleted", gone, "true");
                s.Exit("OnNotFound", gone, "false");
            });

            // reads like the plain one, scope link and unlink events are not carried
            foreach (var (cls, plain) in new[] { ("DynamicVariableValueInputWithEvents", "DynamicVariableValueInput"), ("DynamicVariableObjectInputWithEvents", "DynamicVariableObjectInput") })
            {
                if (!TryGet(plain, out var read))
                    continue;
                On(cls, s =>
                {
                    if (s.Wired("OnSpaceLinked") || s.Wired("OnSpaceUnlinked"))
                        s.Problem("its scope linked and unlinked events have no counterpart here, so they never fire");
                    read(s);
                });
            }
        }

        // draw locally and default an unwired point to the script slot - xlinka
        public static void Drawing()
        {
            On("DebugSphere", s =>
            {
                string draw = s.Add("DrawSphere");
                AtSelf(s, "Point", draw, "center");
                s.In("Radius", draw, "radius", 0d);
                s.In("Color", draw, "color", Ones4);
                s.In("Duration", draw, "seconds", 0d);
                s.Op("", draw);
                s.Exit("Next", draw, "next");
            });
            On("DebugText", s =>
            {
                string draw = s.Add("DrawText");
                AtSelf(s, "Position", draw, "position");
                s.In("Text", draw, "text");
                s.In("Size", draw, "size", 0.1);
                s.In("Color", draw, "color", Ones4);
                s.In("Duration", draw, "seconds", 0d);
                s.Op("", draw);
                s.Exit("Next", draw, "next");
            });
            On("DebugTriangle", s =>
            {
                string draw = s.Add("DrawTriangle");
                s.In("Point0", draw, "a", Origin);
                s.In("Point1", draw, "b", Origin);
                s.In("Point2", draw, "c", Origin);
                s.In("Color", draw, "color", Ones4);
                s.In("Duration", draw, "seconds", 0d);
                s.Op("", draw);
                s.Exit("Next", draw, "next");
            });
            // the package's radius is a ratio of its own thin line, ours is a radius of that line's width
            On("DebugVector", s =>
            {
                string draw = s.Add("DrawArrow");
                AtSelf(s, "Position", draw, "start");
                s.In("Vector", draw, "vector", Origin);
                s.In("Color", draw, "color", Ones4);
                if (s.Wired("RadiusRatio"))
                {
                    string radius = s.Add("Multiply", "float,float");
                    s.In("RadiusRatio", radius, "a");
                    s.Set(radius, "b", 0.005);
                    s.Wire(radius, "result", draw, "radius");
                }
                s.In("Duration", draw, "seconds", 0d);
                s.Op("", draw);
                s.Exit("Next", draw, "next");
            });
            On("DebugAxes", s =>
            {
                string draw = s.Add("DrawAxes");
                AtSelf(s, "Position", draw, "position");
                s.In("Rotation", draw, "rotation", new[] { 0d, 0d, 0d, 1d });
                s.In("Length", draw, "length", 0.1);
                s.In("RightColor", draw, "right", new[] { 1d, 0d, 0d, 1d });
                s.In("UpColor", draw, "up", new[] { 0d, 1d, 0d, 1d });
                s.In("ForwardColor", draw, "forward", new[] { 0d, 0d, 1d, 1d });
                s.In("Duration", draw, "seconds", 0d);
                s.Op("", draw);
                s.Exit("Next", draw, "next");
            });
        }

        private static readonly double[] Ones4 = { 1d, 1d, 1d, 1d };

        private static void AtSelf(PackageNodeScope s, string input, string node, string port)
        {
            if (s.Wired(input))
            {
                s.In(input, node, port);
                return;
            }
            string at = s.Add("SlotPosition");
            s.Wire(s.Add("SelfSlot"), "slot", at, "slot");
            s.Wire(at, "position", node, port);
        }

        // Stored Value for a local object, made by whichever comes first, the object or one of its writes
        private static string LocalObject(PackageNodeScope s, PackageNode node, string type)
        {
            var made = LocalObjects.GetOrCreateValue(s.Writer);
            if (!made.TryGetValue(node, out var id))
                made[node] = id = s.Add("LocalValue", type);
            return id;
        }

        // the package counts depth past the first level, negative = no limit. ours counts the first and uses 0 for no limit
        private static void PastFirstLevel(PackageNodeScope s, string input, string node, string port, bool unwiredEveryLevel)
        {
            if (!s.Wired(input))
            {
                s.Set(node, port, unwiredEveryLevel ? 0d : 1d);
                return;
            }
            if (s.Feeder(input) is { Class: "ValueInput" } depth && depth.Value("Value") is IConvertible d)
            {
                int levels = Convert.ToInt32(d, CultureInfo.InvariantCulture);
                s.Set(node, port, (double)(levels < 0 ? 0 : levels + 1));
                return;
            }
            string add = s.Add("Add", "int,int");
            s.In(input, add, "a");
            s.Set(add, "b", 1d);
            string floor = s.Add("Max", "int,int");
            s.Wire(add, "result", floor, "a");
            s.Set(floor, "b", 0d);
            s.Wire(floor, "result", node, port);
        }

        // user and hand behind a grabber input, when it's a GetUserGrabber for a body node
        private static bool Hand(PackageNodeScope s, string input, out PackageNode? grabber, out string? side)
        {
            grabber = s.Feeder(input) is { Class: "GetUserGrabber" } found ? found : null;
            side = null;
            if (grabber == null)
                return false;
            if (grabber.Ref("Node") == null)
                return false;
            if (s.Index.TryNode(grabber.Ref("Node"), out var constant, out _) && constant.Class == "ValueInput")
            {
                side = constant.Value("Value") switch { "LeftHand" => "Left", "RightHand" => "Right", _ => null };
                return side != null;
            }
            return true;
        }

        // package grabber with no user set is the local user's
        private static void GrabberUser(PackageNodeScope s, PackageNode grabber, string node, string port)
        {
            if (grabber.Ref("User") != null)
            {
                s.InFrom(grabber, "User", node, port);
                return;
            }
            s.Wire(s.Add("MachineUser"), "user", node, port);
        }

        private static void SideOf(PackageNodeScope s, PackageNode grabber, string? side, string node, string port)
        {
            if (side != null)
            {
                s.Set(node, port, side);
                return;
            }
            string split = s.Add("SplitBodyNode");
            s.InFrom(grabber, "Node", split, "node");
            s.Wire(split, "side", node, port);
        }

        private static bool Resolves(string ours, string signature)
            => ScriptEnvironment.Registry.TryResolveSaved(ours, signature, out _, out _);

        // true when only finger poses read the node, each as its pose source -xlinka
        private static bool OnlyFingerPoses(PackageNodeIndex index, PackageNode source)
        {
            var readers = index.Readers(source);
            foreach (var (reader, member) in readers)
            {
                if (reader.Class != "FingerPose" || member != "PoseSource")
                    return false;
            }
            return readers.Count > 0;
        }
    }
}
