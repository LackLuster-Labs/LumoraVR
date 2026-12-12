// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Components.Touch;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesK1(Dictionary<string, string> aliases)
    {
        // joined into those graphs as the starting press in PackageNodeTable.Buttons, so not attached
        JoinsGraphs.Add("ButtonDynamicImpulseTrigger");
        JoinsGraphs.Add("ButtonDynamicImpulseTriggerWithValue");
        JoinsGraphs.Add("ButtonDynamicImpulseTriggerWithReference");

        // the text field's editor is our TextInput, which handles its own presses and focus
        Carried.Add("TextField");
        // sets the account picture from the dash, does nothing in a world
        Carried.Add("ButtonUserProfileIconSet");
        // package grip point for an equipped tool, ours hold a tool where it was gripped
        Carried.Add("GripPoseReference");

        aliases["PhysicalButton"] = "PlungerButton";
        aliases["TextEditor"] = "TextInput";
        aliases["FloatTextEditorParser"] = "TextInputFloatParser";
        aliases["ButtonEditColorX"] = "PressEditColor";
        aliases["ButtonClipboardCopyText"] = "PressCopyText";

        // snapping is the Magnet family, Magnet snaps and MagnetSocket takes it
        aliases["Snapper"] = "Magnet";
        aliases["SnapTarget"] = "MagnetSocket";

        aliases["GrabbableReceiverSurface"] = "DropSurface";
        aliases["GrabInstancer"] = "GrabSpawner";
        aliases["RawDataTool"] = "ScriptedTool";
        aliases["DestroyProxy"] = "DestroyAlongside";
        aliases["Joint"] = "GrabHinge";
        aliases["CharacterParenter"] = "UserCarrier";
        aliases["CharacterTeleporter"] = "UserTeleporter";
        aliases["ChildrenSaveBlocker"] = "ChildrenSaveBlock";
        aliases["GrabbableSaveBlock"] = "GrabSaveBlock";
        // zone and hand-speed response merge into one zone in ApplyK1. a second on a slot goes, one zone per slot
        aliases["HapticVolume"] = "HapticZone";
        aliases["VelocityHapticFilter"] = "HapticZone";
        // a touch toggle holds its own state, here a held bool with a pad and a toggle beside it, see ApplyK1 - xlinka
        aliases["TouchToggle"] = "ValueHolder<bool>";
    }
}

public static partial class PackageMemberMapper
{
    static partial void MemberAliasesK1(Dictionary<string, Dictionary<string, string>> table)
    {
        // members aliased to WorldK1.Taken are read by ApplyK1, they need converting or would land on a different member
        WorldK1.Alias(table, "PlungerButton", ("AcceptPhysicalTouch", "AcceptFingertipTouch"), ("PressDepth", "Depth"),
            ("_buttonOffset", "RestOffset"), ("_currentPressingDepth", "CurrentDepth"));
        // a touch button's state is read by drivers lighting it up while a hand or beam is on it
        WorldK1.Alias(table, "TouchPad", ("AcceptPhysicalTouch", "AcceptFingertipTouch"), ("IsHovering", "Hovering"), ("IsPressed", "Touching"));
        WorldK1.Alias(table, "TextInput", ("Text", WorldK1.Taken));
        foreach (var ours in new[] { "Grabbable", "GrabHinge", "GrabSlider", "TouchControl" })
            WorldK1.Alias(table, ours, ("EditModeOnly", "BuildersOnly"));
        WorldK1.Alias(table, "ValueHolder`1", ("State", "Value"), ("EventType", WorldK1.Taken), ("ToggleEvent", WorldK1.Taken),
            ("OnEvent", WorldK1.Taken), ("OffEvent", WorldK1.Taken), ("AcceptOutOfSightTouch", WorldK1.Taken),
            ("AcceptPhysicalTouch", WorldK1.Taken), ("AcceptRemoteTouch", WorldK1.Taken), ("Vibrate", WorldK1.Taken),
            ("EditModeOnly", WorldK1.Taken), ("ActiveUserFilter", WorldK1.Taken));
        WorldK1.Alias(table, "TextInputFloatParser", ("UpdateStringFromValue", "UpdateTextFromValue"), ("StringFormat", "Format"));
        WorldK1.Alias(table, "Magnet", ("UseBoundingBoxCenter", "UseBoundsCenter"), ("SnapCheckRadius", WorldK1.Taken),
            ("SnapTargetWhitelist", "SocketWhitelist"), ("Keywords", "Tags"), ("CheckStaticColliders", WorldK1.Taken));
        WorldK1.Alias(table, "MagnetSocket", ("SnapperWhitelist", "MagnetWhitelist"), ("SnapperKeywordWhitelist", "TagWhitelist"),
            ("MaximumSnapDistance", "MaxDistance"), ("MaximumAngleDeviation", WorldK1.Taken), ("AnimationTime", "SettleTime"),
            ("AutoSnap", "AutoAttach"), ("Filters", WorldK1.Taken), ("DirectSnapOnly", "ListedOnly"),
            ("_snapColliderRadius", WorldK1.Taken), ("proxySphere", WorldK1.Taken));
        WorldK1.Alias(table, "DropSurface", ("MaxDistance", WorldK1.Taken), ("Offset", "Lift"), ("ParentPlaced", "ParentDropped"),
            ("OverrideParent", "ParentUnder"), ("Directions", WorldK1.Taken), ("TweenTime", "GlideTime"), ("TagFilter", WorldK1.Taken));
        WorldK1.Alias(table, "GrabSpawner", ("ActivateRoot", "ActivateInstance"), ("SetInstancePersistent", WorldK1.Taken),
            ("Physical", "PhysicalOnly"));
        WorldK1.Alias(table, "Grabbable", ("ReparentOnRelease", "ReturnToParent"), ("ActiveUserFilter", WorldK1.Taken),
            ("GrabPriorityWhenGrabbed", WorldK1.Taken), ("OnlyUsers", WorldK1.Taken), ("_lastParent", WorldK1.Taken),
            ("_lastParentIsUserSpace", WorldK1.Taken), ("PreserveUserSpace", WorldK1.Taken), ("CustomCanGrabCheck", WorldK1.Taken));
        WorldK1.Alias(table, "ScriptedTool", ("UseLaser", "UsesBeam"), ("UseSecondary", "ClaimsSecondary"),
            ("AllowUseWhenHolding", "UsableWhileHolding"));
        WorldK1.Alias(table, "DestroyAlongside", ("DestroyTarget", "Target"));
        WorldK1.Alias(table, "UserTeleporter", ("Exits", WorldK1.Taken), ("MinimumVelocity", WorldK1.Taken),
            ("DirectionReference", WorldK1.Taken), ("MaxDirectionAngle", WorldK1.Taken), ("IgnoreParentUser", WorldK1.Taken),
            ("TeleportEntered", WorldK1.Taken), ("TeleportExited", WorldK1.Taken));
        WorldK1.Alias(table, "GrabHinge", ("_grabber", "GrabberRef"), ("TwistReferenceAxis", "TwistReference"),
            ("PositionTwistThresholdAngle", "FollowPointAngle"), ("SnapIncrement", "SnapStep"), ("SnapOrientations", WorldK1.Taken),
            ("ActiveUserFilter", WorldK1.Taken), ("VibrationPreset", WorldK1.Taken), ("VibrationAngle", "HapticStep"),
            ("DontDrive", WorldK1.Taken), ("CustomGrabCheck", WorldK1.Taken), ("SnapInterpolationCurve", WorldK1.Taken),
            ("_holdSlot", WorldK1.Taken), ("_pos", WorldK1.Taken), ("_rot", WorldK1.Taken), ("_scl", WorldK1.Taken),
            ("origRotation", WorldK1.Taken), ("rotReference", WorldK1.Taken), ("dirReference", WorldK1.Taken),
            ("twistReference", WorldK1.Taken), ("usePositionTwist", WorldK1.Taken));
        WorldK1.Alias(table, "HapticZone", ("VelocitySmoothTime", WorldK1.Taken), ("StartVelocity", WorldK1.Taken),
            ("EndVelocity", WorldK1.Taken), ("StartIntensity", WorldK1.Taken), ("EndIntensity", WorldK1.Taken), ("Power", WorldK1.Taken),
            ("Intensity", WorldK1.Taken));
    }

    static partial void ApplyK1(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        switch (component)
        {
            case PlungerButton plunger when data.TryGetNode("PressDepth") != null:
                WorldK1.PhysicalButton(plunger, data);
                break;
            case TouchPad pad when data.TryGetNode("HoverVibration") != null:
                WorldK1.PhysicalButton(pad, data);
                break;
            case ValueHolder<bool> held when data.TryGetNode("ToggleEvent") != null:
                WorldK1.TouchToggle(held, data);
                break;
            case Helio.UI.TextInput input when data.TryGetNode("FinishHandling") != null:
                WorldK1.TextEditor(input, data, queueReference);
                break;
            case Magnet magnet when data.TryGetNode("SnapCheckRadius") != null:
                // snappers only use targets and land their origin
                // target reach controls attachment distance so add no extra reach - xlinka
                magnet.UseGuides.Value = false;
                magnet.Radius.Value = 0f;
                magnet.BoundsCenterLands.Value = false;
                break;
            case MagnetSocket socket when data.TryGetNode("MaximumSnapDistance") != null:
                if (WorldK1.Number(data, "MaximumAngleDeviation") is { } angle)
                    socket.MaxAngle.Value = System.Math.Clamp(angle, 0f, 180f);
                // attached objects inherit the target scale - xlinka
                socket.ResetItemScale.Value = true;
                break;
            case Components.Grabbable grabbable when data.TryGetNode("ReparentOnRelease") != null:
                WorldK1.Grab(grabbable, data);
                break;
            case Components.Grabbable drag when data.TryGetNode("Range") != null && data.TryGetNode("Origin") != null:
                WorldK1.Drag(drag, data);
                break;
            case GrabSlider slide when data.TryGetNode("Range") != null && data.TryGetNode("Origin") != null:
                WorldK1.Slide(slide, data);
                break;
            case DropSurface surface when data.TryGetNode("Directions") != null:
                WorldK1.ReceiverSurface(surface, data);
                break;
            case GrabSpawner spawner when data.TryGetNode("ActivateRoot") != null:
                WorldK1.Instancer(spawner, data);
                break;
            case Components.UserTeleporter teleporter when data.TryGetNode("Exits") != null:
                WorldK1.Teleporter(teleporter, data, queueReference);
                break;
            case GrabHinge hinge when data.TryGetNode("PositionTwistThresholdAngle") != null:
                WorldK1.Joint(hinge, data);
                break;
            case HapticZone zone:
                WorldK1.Haptic(zone, data);
                break;
            case Components.Interaction.GrabSaveBlock saveBlock:
                saveBlock.BlockInventorySave.Value = true;
                saveBlock.BlockWhileHeld.Value = false;
                saveBlock.BlockWorldSave.Value = false;
                break;
        }
    }

    // the plain package slider keeps its slot in a box round Origin. one open side and the rest shut = our slide along
    // that axis, else -1
    internal static int SlideAxis(DataTreeDictionary data)
    {
        if (WorldK1.Stored(data, "Range") is not DataTreeList range || ReadNumbers(range) is not { Length: 3 } r
            || WorldK1.Stored(data, "Rotatable") is DataTreeValue { Value: true } || WorldK1.Stored(data, "Scalable") is DataTreeValue { Value: true })
            return -1;
        int open = -1;
        for (int i = 0; i < 3; i++)
        {
            if (!float.IsFinite(r[i]) || r[i] > 1e6f)
                return -1;
            if (r[i] <= 1e-6f)
                continue;
            if (open >= 0)
                return -1;
            open = i;
        }
        return open;
    }

    private static class WorldK1
    {
        // member name nothing of ours has, for package members ApplyK1 reads itself
        public const string Taken = "\u0000";

        public static void Alias(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Theirs, string Ours)[] pairs)
        {
            if (!table.TryGetValue(ours, out var names))
                table[ours] = names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (theirs, mine) in pairs)
                names[theirs] = mine;
        }

        public static DataTreeNode? Stored(DataTreeDictionary data, string member)
            => (data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data");

        public static float? Number(DataTreeDictionary data, string member)
            => Stored(data, member) is DataTreeValue { Value: IConvertible value } && value is not string and not bool
                ? Convert.ToSingle(value, CultureInfo.InvariantCulture) : null;

        public static string? Id(DataTreeDictionary data, string member)
            => Stored(data, member) is DataTreeValue { Value: string id } && id.Length > 0 && !IsNullId(id) ? id : null;

        // package press, press-start and hover haptics onto the control's contact and hover haptics
        public static void PhysicalButton(TouchControl plunger, DataTreeDictionary data)
        {
            if ((Haptic(data, "PressVibration") ?? Haptic(data, "BeginPressVibration")) is { } contact)
                plunger.ContactHaptics.Value = contact;
            if (Haptic(data, "HoverVibration") is { } hover)
                plunger.HoverHaptics.Value = hover;
        }

        private static TouchHaptics? Haptic(DataTreeDictionary data, string member) => Stored(data, member) is DataTreeValue { Value: string preset }
            ? preset switch
            {
                "None" => TouchHaptics.None,
                "Short" => TouchHaptics.Light,
                "Medium" => TouchHaptics.Medium,
                "Long" => TouchHaptics.Strong,
                _ => null,
            }
            : null;

        // package editor edits a Text components content, ours keeps the value and shows it on that text
        // so the value starts as the texts content and the text gets driven after that
        // until the text is found the field must not fall back to a child named Text or it wipes that text before its
        // read, ffs -xlinka
        public static void TextEditor(Helio.UI.TextInput input, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            if (Id(data, "Text") is not { } id)
                return;
            input.ContentDrive.ValueCameFromData = true;
            queueReference(new Resolved(target =>
            {
                if (target is not Helio.UI.Text text || text.IsDestroyed || input.IsDestroyed)
                    return false;
                input.Text.Value = text.Content.Value;
                input.ContentDrive.DriveTarget(text.Content);
                return true;
            }), id);
        }

        // directions in order, the first as Direction, the rest after it. max distance unlimited when the package's
        // is. tag filter either way round
        public static void ReceiverSurface(DropSurface surface, DataTreeDictionary data)
        {
            if (Number(data, "MaxDistance") is { } reach)
                surface.Reach.Value = float.IsFinite(reach) ? System.Math.Max(reach, 0f) : float.MaxValue;
            if (Stored(data, "Directions") is DataTreeList directions)
            {
                surface.ExtraDirections.Clear();
                bool first = true;
                foreach (var entry in directions)
                {
                    var value = (entry as DataTreeDictionary)?.TryGetNode("Data") ?? entry;
                    if (value is not DataTreeList vector || ReadNumbers(vector) is not { Length: >= 3 } d)
                        continue;
                    var direction = PackageHandedness.Point(new float3(d[0], d[1], d[2]));
                    if (!(direction.LengthSquared > 1e-12f))
                        continue;
                    if (first)
                        surface.Direction.Value = direction;
                    else
                        surface.ExtraDirections.Add(direction);
                    first = false;
                }
            }
            if (data.TryGetNode("TagFilter") is DataTreeDictionary filter
                && (filter.TryGetNode("List") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeList tags)
            {
                bool whitelist = (filter.TryGetNode("Mode") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: "Whitelist" };
                var list = whitelist ? surface.TagWhitelist : surface.TagBlacklist;
                list.Clear();
                foreach (var entry in tags)
                {
                    if (((entry as DataTreeDictionary)?.TryGetNode("Data") ?? entry) is DataTreeValue { Value: string tag } && tag.Length > 0)
                        list.Add(tag);
                }
            }
        }

        private static GrabUserFilter? UserFilter(DataTreeDictionary data) => Stored(data, "ActiveUserFilter") is DataTreeValue { Value: string mode }
            ? mode switch
            {
                "Disabled" => GrabUserFilter.Anyone,
                "OnlyActiveUser" => GrabUserFilter.WearerOnly,
                "ActiveUserWhenPresent" => GrabUserFilter.WearerWhenWorn,
                "ExcludeActiveUser" => GrabUserFilter.NotWearer,
                _ => null,
            }
            : null;

        // a dragged slot never changes parent, ours rides the hand while held and goes home on release. the box it was
        // kept in and the locked turn have nothing to land on here
        public static void Drag(Components.Grabbable drag, DataTreeDictionary data)
        {
            drag.ReturnToParent.Value = true;
            if (UserFilter(data) is { } filter)
                drag.UserFilter.Value = filter;
            if (Stored(data, "AllowSteal") is DataTreeValue { Value: bool steal })
                drag.AllowSnatch.Value = steal;
            if (Stored(data, "DropOnDisable") is DataTreeValue { Value: bool drop })
                drag.ReleaseOnDisable.Value = drop;
        }

        // one open side of the box: the slide runs its length about Origin, Value from where the slot sits now
        public static void Slide(GrabSlider slide, DataTreeDictionary data)
        {
            int axis = SlideAxis(data);
            if (axis < 0 || Stored(data, "Range") is not DataTreeList range || Stored(data, "Origin") is not DataTreeList origin
                || ReadNumbers(range) is not { Length: 3 } r || ReadNumbers(origin) is not { Length: 3 } o)
                return;
            var unit = axis == 0 ? float3.Right : axis == 1 ? float3.Up : float3.Forward;
            var centre = new float3(o[0], o[1], o[2]);
            var start = PackageHandedness.Point(centre - unit * (r[axis] * 0.5f));
            var along = PackageHandedness.Point(unit);
            slide.Start.Value = start;
            slide.Axis.Value = along;
            slide.Length.Value = r[axis];
            if (slide.Slot is { } slot)
                slide.Value.Value = System.Math.Clamp(float3.Dot(slot.LocalPosition.Value - start, along) / r[axis], 0f, 1f);
            if (UserFilter(data) is { } filter)
                slide.UserFilter.Value = filter;
            if (Stored(data, "AllowSteal") is DataTreeValue { Value: bool steal })
                slide.AllowSnatch.Value = steal;
            if (Stored(data, "DropOnDisable") is DataTreeValue { Value: bool drop })
                slide.ReleaseOnDisable.Value = drop;
        }

        public static void Grab(Components.Grabbable grabbable, DataTreeDictionary data)
        {
            if (UserFilter(data) is { } filter)
                grabbable.UserFilter.Value = filter;
            if (Number(data, "GrabPriorityWhenGrabbed") is { } held && float.IsFinite(held))
                grabbable.HeldGrabPriority.Value = (int)held;
        }

        // package joint = poses with their own reach, the hand tick, and who may turn it
        public static void Joint(GrabHinge hinge, DataTreeDictionary data)
        {
            if (Stored(data, "SnapOrientations") is DataTreeList poses)
                HingePoses(hinge, poses);
            if (UserFilter(data) is { } filter)
                hinge.UserFilter.Value = filter;
            if (Stored(data, "VibrationPreset") is DataTreeValue { Value: string preset })
            {
                hinge.TurnHaptics.Value = preset switch
                {
                    "Short" => TouchHaptics.Light,
                    "Medium" => TouchHaptics.Medium,
                    "Long" => TouchHaptics.Strong,
                    _ => TouchHaptics.None,
                };
            }
        }

        // package spawns the copy where its template stands, beside the dispenser, not at the world root. no count,
        // takes nothing back
        // no saving setting stored keeps the template's own
        public static void Instancer(GrabSpawner spawner, DataTreeDictionary data)
        {
            spawner.ResetTemplateTransform.Value = false;
            spawner.DestroyOnReturn.Value = false;
            spawner.MaxInstances.Value = 0;
            if (spawner.Slot?.Parent is { IsDestroyed: false, IsRootSlot: false } parent)
                spawner.SpawnParent.Target = parent;
            if (Stored(data, "SetInstancePersistent") is DataTreeValue { Value: bool persistent })
                spawner.PersistInstances.Value = persistent;
            else
                spawner.KeepTemplatePersistence.Value = true;
        }

        // the first exit that names a slot, where you land and whether you keep your offset and turn
        // weights, speed and direction gates, exit speed and parenting after a send are not carried - xlinka
        public static void Teleporter(Components.UserTeleporter teleporter, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            if (Stored(data, "Exits") is not DataTreeList exits)
                return;
            foreach (var entry in exits)
            {
                var record = (entry as DataTreeDictionary)?.TryGetNode("Data") as DataTreeDictionary ?? entry as DataTreeDictionary;
                if (record == null || Id(record, "TeleportExit") is not { } exit)
                    continue;
                queueReference(teleporter.Exit, exit);
                if (Stored(record, "RelativeExitPoint") is DataTreeValue { Value: bool keep })
                    teleporter.KeepOffset.Value = keep;
                if (Stored(record, "TransformRotation") is DataTreeValue { Value: bool turn })
                    teleporter.TurnWithExit.Value = turn;
                return;
            }
        }

        // joint snap poses, each with its own reach
        public static void HingePoses(GrabHinge hinge, DataTreeList poses)
        {
            hinge.SnapRotations.Clear();
            hinge.SnapRanges.Clear();
            foreach (var entry in poses)
            {
                var record = (entry as DataTreeDictionary)?.TryGetNode("Data") as DataTreeDictionary ?? entry as DataTreeDictionary;
                if (record == null || Stored(record, "Orientation") is not DataTreeList orientation || ReadNumbers(orientation) is not { Length: >= 4 } q)
                    continue;
                hinge.SnapRotations.Add(PackageHandedness.Rotation(new floatQ(q[0], q[1], q[2], q[3])));
                hinge.SnapRanges.Add(System.Math.Clamp(Number(record, "MaxAngle") ?? 5f, 0f, 180f));
            }
        }

        // haptic zone strength or the hand-speed response beside it, onto the slots first zone which is the one thats kept
        public static void Haptic(HapticZone zone, DataTreeDictionary data)
        {
            var kept = zone;
            if (zone.Slot != null)
            {
                foreach (var other in zone.Slot.GetComponents<HapticZone>())
                {
                    if (!ReferenceEquals(other, zone) && !other.IsDestroyed)
                    {
                        kept = other;
                        break;
                    }
                }
            }
            if (Number(data, "Intensity") is { } intensity)
                kept.Intensity.Value = System.Math.Clamp(intensity, 0f, 1f);
            if (data.TryGetNode("VelocitySmoothTime") == null)
                return;
            kept.UseSpeed.Value = true;
            if (Number(data, "VelocitySmoothTime") is { } response)
                kept.SpeedResponse.Value = response;
            if (Number(data, "StartVelocity") is { } startSpeed)
                kept.StartSpeed.Value = startSpeed;
            if (Number(data, "EndVelocity") is { } endSpeed)
                kept.EndSpeed.Value = endSpeed;
            if (Number(data, "StartIntensity") is { } startIntensity)
                kept.StartIntensity.Value = startIntensity;
            if (Number(data, "EndIntensity") is { } endIntensity)
                kept.EndIntensity.Value = endIntensity;
            if (Number(data, "Power") is { } power)
                kept.Power.Value = power;
        }

        // the touch comes in on a pad, the toggle edge flips the held bool and the on and off edges set it
        // a pad already on the slot is shared and keeps its own settings. hover edges have no response here - xlinka
        public static void TouchToggle(ValueHolder<bool> held, DataTreeDictionary data)
        {
            var slot = held.Slot;
            if (slot == null || Stored(data, "EventType") is DataTreeValue { Value: "Hover" })
                return;
            var pad = slot.GetComponent<TouchControl>();
            if (pad == null)
            {
                pad = slot.AttachComponent<TouchPad>();
                pad.AcceptRemoteTouch.Value = Stored(data, "AcceptRemoteTouch") is not DataTreeValue { Value: false };
                pad.AcceptFingertipTouch.Value = Stored(data, "AcceptPhysicalTouch") is not DataTreeValue { Value: false };
                pad.AcceptOutOfSightTouch.Value = Stored(data, "AcceptOutOfSightTouch") is DataTreeValue { Value: true };
                pad.BuildersOnly.Value = Stored(data, "EditModeOnly") is DataTreeValue { Value: true };
                if (Haptic(data, "Vibrate") is { } haptics)
                    pad.ContactHaptics.Value = haptics;
            }
            if (Edge(data, "ToggleEvent") is { } flip)
            {
                var toggle = slot.AttachComponent<TouchToggleBool>();
                toggle.SourceControl.Target = pad;
                toggle.Response.Value = flip;
                toggle.TargetValue.Target = held.Value;
            }
            foreach (var (member, state) in new[] { ("OnEvent", true), ("OffEvent", false) })
            {
                if (Edge(data, member) is not { } edge)
                    continue;
                var set = slot.AttachComponent<TouchSetValue<bool>>();
                set.SourceControl.Target = pad;
                set.Response.Value = edge;
                set.Value.Value = state;
                set.TargetValue.Target = held.Value;
            }
        }

        private static TouchResponse? Edge(DataTreeDictionary data, string member) => Stored(data, member) is DataTreeValue { Value: string state }
            ? state switch
            {
                "Begin" => TouchResponse.Pressed,
                "Stay" => TouchResponse.Pressing,
                "End" => TouchResponse.Released,
                _ => null,
            }
            : null;

        // one stored member can resolve to several targets or part of a target - xlinka
        public sealed class Resolved : ISyncRef
        {
            private readonly Func<IWorldElement, bool> _then;

            public Resolved(Func<IWorldElement, bool> then) => _then = then;

            public RefID Value { get => default; set { } }
            public IWorldElement Target { get => null!; set { } }
            public IWorldElement RawTarget => null!;
            public Type TargetType => typeof(IWorldElement);
            public ReferenceState State => default;
            public void Clear() { }
            public bool TrySet(IWorldElement target) => target != null && _then(target);
        }
    }
}
