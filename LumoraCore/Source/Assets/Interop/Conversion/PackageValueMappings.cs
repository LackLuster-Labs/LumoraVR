// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components;
using Lumora.Core.Components.Media;
using Lumora.Core.Components.Utility;
using Lumora.Core.Components.Variables;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesK3(Dictionary<string, string> aliases)
    {
        aliases["SmoothValue"] = "ValueSmoother";
        aliases["ValueMultiplexer"] = "ValueSelector";
        aliases["ReferenceMultiplexer"] = "ReferenceSelector";
        // asset picked by index = provider picked by index
        aliases["AssetMultiplexer"] = "ReferenceSelector";
        aliases["ValueDriver"] = "CopyValue";
        aliases["DynamicReference"] = "ReferenceFieldVariable";
        aliases["IsPlayingDriver"] = "PlaybackFlags";
        aliases["LinearMapper1D"] = "RangeMap1D";
        aliases["LinearMapper2D"] = "RangeMap2D";
        aliases["LinearMapper3D"] = "RangeMap3D";
        // lamp glass and emissive following a light's brightness go past 1, so the high range map. one aimed only at
        // plain colours goes plain in PlainColourComponents
        aliases["LinearColorMapper"] = "ColorHdrRangeMap";
        // rotation picked along a range is a slerp here too, ears that fold back as a value rises and the like - xlinka
        aliases["LinearRotationMapper"] = "RotationRangeMap";

        // motion runs on the session clock. spin axis and rate, panner offsets and wobble base are worked out in ApplyK3
        aliases["Spinner"] = "Rotator";
        aliases["Panner2D"] = "UVPanner";
        aliases["Panner1D"] = "ValuePanner";
        aliases["Wobbler3D"] = "Jitter";
        aliases["Wiggler"] = "Jitter";
        // 1D and 2D wobble, the seed is a position in the noise which is our phase
        // the noise is ours so same reach and pace, different path
        aliases["Wobbler1D"] = "Jitter1D";
        aliases["Wobbler2D"] = "Jitter2D";

        // entry values write together on press or inspector action - xlinka
        aliases["DataPreset"] = "Preset";
        aliases["DataPresetValue"] = "PresetValue";
        aliases["DataPresetReference"] = "PresetReference";

        // scale, repeat, ping-pong and the drive keep their names, the count runs on the session clock
        aliases["TimeIntDriver"] = "TimeInteger";
        // only the scale channel of our copier, see ApplyK3
        aliases["CopyGlobalScale"] = "CopyWorldTransform";
        // a slot held at another as if parented there, the channels it drives are the ones copied - xlinka
        aliases["VirtualParent"] = "CopyWorldTransform";
        // a slot eased after its own parent through the world, ours trails the parent when the parent is its source - xlinka
        aliases["SmoothTransform"] = "TransformSmoother";

        aliases["BoundingBoxDriver"] = "BoundsDriver";
        aliases["Float2Driver"] = "Float2Compose";
        aliases["Float3Driver"] = "Float3Compose";
        aliases["Float3ToFloat2SwizzleDriver"] = "Float3ToFloat2Remap";
        aliases["RectTransformLerp"] = "RectLerp";
        aliases["RectSizeDriver"] = "RectSizeOutput";
        aliases["AxisMultiViewportPanner"] = "PageCarousel";

        // switcher = an index plus one comparison per target. the index is held here, ApplyK3 adds a ValueEquals per target
        aliases["BooleanSwitcher"] = "ValueHolder<int>";
    }

    public static Type? PlainColourType(string encodedName)
    {
        var resolved = Resolve(PlainColourArgument.Replace(encodedName, "color"));
        if (resolved.Fate != PackageTypeFate.Mapped || resolved.Target is not { } target)
            return null;
        var valid = target.GetProperty("IsValidGenericType",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.FlattenHierarchy);
        return valid?.GetValue(null) is false ? null : target;
    }

    private static readonly System.Text.RegularExpressions.Regex PlainColourArgument =
        new(@"(?<=[<,]\s*)colorX(?=\s*[,>])", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // enums the package names differently, or that no synced member of ours declares
    private static readonly Dictionary<string, Type> EnumArgumentsK3 = new(StringComparer.Ordinal)
    {
        ["MotionVectorMode"] = typeof(MotionVectorMode),
        ["TrailTextureMode"] = typeof(Simulation.Particles.StrandUVMode),
        // Panoramic has no camera implementation and leaves the default - xlinka
        ["CameraProjection"] = typeof(ProjectionType),
    };

    private static Type? ArgumentK3(string raw, string simple)
    {
        if (simple.EndsWith('?'))
        {
            // nothing of ours stores a nullable enum, a nullable argument closes over its plain type
            int mark = raw.LastIndexOf('?');
            return mark > 0 ? Argument(raw[..mark], provider: false) : null;
        }

        var inner = GenericArguments(raw, raw: true);
        switch (simple)
        {
            case "ICollider":
                return typeof(Slot);
            case "IWorldAudioDataSource" or "IAudioStream" or "IAudioSource" or "ITool" or "IComponent":
                return typeof(Component);
            case "IField" or "IValue" when inner.Count == 1:
                {
                    var held = Argument(inner[0], provider: false);
                    return held != null && (held.IsValueType || held == typeof(string) || held == typeof(Uri))
                        ? typeof(IField<>).MakeGenericType(held) : null;
                }
            case "IAssetProvider" when inner.Count == 1 && SimpleName(inner[0]) == "Sprite":
                return typeof(Sprite);
        }

        if (EnumArgumentsK3.TryGetValue(simple, out var aliased))
            return aliased;
        foreach (var type in GenericComponentTypes.EnumTypes)
        {
            if (type.Name == simple)
                return type;
        }
        return null;
    }
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyK3 handles them
    // the generic pass runs after the hooks and would put the stored value back over the worked-out one
    private const string HandledK3 = "\u0000k3";

    static partial void MemberAliasesK3(Dictionary<string, Dictionary<string, string>> table)
    {
        foreach (var variable in new[] { "ValueVariable`1", "ReferenceVariable`1", "FieldVariable`1", "ReferenceFieldVariable`1", "TypeVariable" })
            MergeK3(table, variable, ("OverrideOnLink", "OverrideOnBind"));
        MergeK3(table, "ReferenceVariableDriver`1", ("DefaultTarget", "DefaultValue"));

        MergeK3(table, "CopyValue`1", ("ValueSource", "Source"), ("DriveTarget", "Target"));
        MergeK3(table, "ValueSelector`1", ("AllowWriteBack", "WriteBack"));
        // no write back for a ref picked from a list here, a write to the target holds until the next pick
        MergeK3(table, "ReferenceSelector`1", ("Assets", "References"), ("AllowWriteBack", HandledK3));
        foreach (var map in new[] { "RangeMap1D", "RangeMap2D", "RangeMap3D", "ColorHdrRangeMap" })
            MergeK3(table, map, ("AllowReverseMapping", "ReverseMapping"));

        // package names the clip players state, ours the player, see ApplyIsPlaying
        MergeK3(table, "PlaybackFlags", ("Playback", HandledK3), ("Targets", HandledK3));

        MergeK3(table, "Rotator", ("_target", "Rotation"), ("_offset", "BaseRotation"), ("_speed", HandledK3), ("Range", HandledK3));
        MergeK3(table, "UVPanner", ("_target", "Offset"), ("_speed", HandledK3), ("_preOffset", HandledK3), ("_offset", HandledK3),
            ("_repeat", "Repeat"));
        MergeK3(table, "ValuePanner", ("_target", "Target"), ("_speed", "Speed"), ("_preOffset", "StartOffset"), ("_offset", "Offset"),
            ("_repeat", "Repeat"));
        // wobbler and wiggler seeds are both Phase here, which is what a graph driving one writes too
        MergeK3(table, "Jitter", ("Target", "Position"), ("Offset", HandledK3), ("Magnitude", HandledK3), ("Seed", "Phase"),
            ("_target", "Rotation"), ("_offset", "BaseRotation"), ("_speed", "Speed"), ("_magnitude", HandledK3), ("_seed", "Phase"));

        MergeK3(table, "BoundsDriver", ("BoundedSource", "Source"));
        MergeK3(table, "Float3ToFloat2Remap", ("X", HandledK3), ("Y", HandledK3));
        MergeK3(table, "RectLerp", ("SourceRect", "Source"));
        MergeK3(table, "RectSizeOutput", ("TargetSize", "Target"));
        MergeK3(table, "PageCarousel", ("ViewportIndex", "Index"), ("AnimationTime", "SlideTime"), ("Viewports", "Pages"));
        MergeK3(table, "ValueHolder`1", ("ActiveIndex", "Value"), ("Targets", HandledK3), ("ActivationMode", HandledK3));

        // drive lists aimed at fields, joined one by one in ApplyK3
        MergeK3(table, "ValueFanOut`1", ("Drives", HandledK3));
        MergeK3(table, "ReferenceFanOut`1", ("Drives", HandledK3));

        MergeK3(table, "ReferenceEquals`1", ("TargetReference", "Source"));

        // older saves use the wobble's original member names
        foreach (var wander in new[] { "Jitter1D", "Jitter2D" })
            MergeK3(table, wander, ("_target", "Target"), ("Offset", "BaseValue"), ("_baseValue", "BaseValue"), ("_speed", "Speed"),
                ("_magnitude", "Magnitude"), ("Seed", "Phase"), ("_seed", "Phase"));
        // scale drive is our copier's own channel, NonUniform is our switch inverted
        MergeK3(table, "CopyWorldTransform", ("NonUniform", HandledK3), ("_scaleDrive", HandledK3));
        // its held offset is not carried, the slot sits on the parent itself
        MergeK3(table, "CopyWorldTransform", ("OverrideParent", "Source"), ("_targetPos", HandledK3), ("_targetRot", HandledK3),
            ("_targetScl", HandledK3), ("LocalPosition", HandledK3), ("LocalRotation", HandledK3), ("LocalScale", HandledK3));
        // its targets are the pose in the parent, ours the offset in the source. one speed for all three, see ApplySmoothing
        MergeK3(table, "TransformSmoother", ("TargetPosition", "Offset"), ("TargetRotation", "RotationOffset"), ("TargetScale", HandledK3),
            ("SmoothSpeed", "PositionSpeed"), ("InterpolationSpace", HandledK3), ("_updateIndex", HandledK3));
        // IsActive is worked out here, never read from the save
        MergeK3(table, "Preset", ("IsActive", HandledK3));
        MergeK3(table, "PresetValue`1", ("PresetValue", "Value"), ("TargetField", "Target"));
        MergeK3(table, "PresetReference`1", ("PresetReference", "Reference"), ("TargetReference", "Target"));
        // the package range is always on, an exclusive max = max minus one step, see WorldK3.ApplyShift
        MergeK3(table, "PressShiftValue`1", ("WrapAround", "Wrap"), ("MaxIsExclusive", HandledK3));

        // trail texture layout, a copy between the trail and ribbon modules keeps it in step
        MergeK3(table, "ParticleTrails", ("TextureMode", "UVMode"));
        MergeK3(table, "ParticleRibbons", ("TextureMode", "UVMode"));
        EnumValueAliases["TextureMode"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Stretch"] = "StretchAlongStrand",
            ["DistributePerSegment"] = "StretchAlongStrand",
            ["Tile"] = "TilePerSegment",
            ["RepeatPerSegment"] = "TilePerSegment",
        };
    }

    private static void MergeK3(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Theirs, string Ours)[] pairs)
    {
        if (!table.TryGetValue(ours, out var map))
            table[ours] = map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (theirs, mine) in pairs)
            map[theirs] = mine;
    }

    static partial void ApplyK3(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        if (component.GetType() is { IsGenericType: true } generic)
        {
            var definition = generic.GetGenericTypeDefinition();
            if (definition == typeof(ValueFanOut<>) || definition == typeof(ReferenceFanOut<>))
                WorldK3.JoinDriveList(component, data, "Drives", queueReference, "Targets");
            var argument = generic.GetGenericArguments()[0];
            if (argument == typeof(Uri))
                WorldK3.ApplyWebAddresses(component, data);
            else if (argument == typeof(float3x3))
                WorldK3.ApplyMatrices(component, data);
        }

        switch (component)
        {
            case PlaybackFlags playing when data.TryGetNode("Playback") != null:
                WorldK3.ApplyIsPlaying(playing, data, queueReference);
                break;
            case Rotator rotator when data.TryGetNode("_speed") != null:
                WorldK3.ApplySpinner(rotator, data, remapUrl);
                break;
            case UVPanner panner when data.TryGetNode("_speed") != null:
                WorldK3.ApplyPanner(panner, data, queueReference, remapUrl);
                break;
            case Jitter jitter when data.TryGetNode("Magnitude") != null:
                WorldK3.ApplyWobble(jitter, data, queueReference, remapUrl);
                break;
            case Jitter jitter when data.TryGetNode("_magnitude") != null:
                WorldK3.ApplyWiggle(jitter, data, remapUrl);
                break;
            case Jitter2D pair:
                WorldK3.ApplyWobble2D(pair, data, queueReference);
                break;
            case CopyWorldTransform copier when data.TryGetNode("NonUniform") != null:
                // package scale copier, source size in this slots parent, averaged unless NonUniform
                copier.CopyPosition.Value = false;
                copier.CopyRotation.Value = false;
                copier.CopyScale.Value = true;
                copier.UniformScale.Value = WorldK3.StoredK3(data, "NonUniform") is not DataTreeValue { Value: true };
                break;
            case TransformSmoother smoother when data.TryGetNode("SmoothSpeed") != null:
                WorldK3.ApplySmoothing(smoother, data, queueReference, remapUrl);
                break;
            case RangeMap3D map when data.TryGetNode("AllowReverseMapping") != null:
                WorldK3.ApplyMapper3D(map, data, queueReference);
                break;
            case Float3ToFloat2Remap remap:
                remap.X.Value = WorldK3.Channel(WorldK3.StoredK3(data, "X"), RemapChannel.X);
                remap.Y.Value = WorldK3.Channel(WorldK3.StoredK3(data, "Y"), RemapChannel.Y);
                break;
            case ValueHolder<int> holder when data.TryGetNode("ActivationMode") != null:
                WorldK3.ApplySwitcher(holder, data, queueReference);
                break;
            case PointerElement element when data.TryGetNode("ColorDrivers") != null:
                WorldK3.ApplyColorDrivers(element, data, queueReference, remapUrl);
                break;
            case ReferenceVariable<Slot> variable:
                WorldK3.SlotOfComponent(variable.Reference, data, "Reference", queueReference);
                break;
            case ReferenceVariableDriver<Slot> driver:
                WorldK3.SlotOfComponent(driver.DefaultValue, data, "DefaultTarget", queueReference);
                break;
            case ReferenceHolder<Slot> holder:
                WorldK3.SlotOfComponent(holder.Reference, data, "Reference", queueReference);
                break;
            case PressShiftValue<int> shift:
                WorldK3.ApplyShift(shift, data, queueReference, (max, step) => max - System.Math.Abs(step));
                break;
            case PressShiftValue<long> shift:
                WorldK3.ApplyShift(shift, data, queueReference, (max, step) => max - System.Math.Abs(step));
                break;
            case PressShiftValue<float> shift:
                WorldK3.ApplyShift(shift, data, queueReference, (max, step) => max - MathF.Abs(step));
                break;
            case PressShiftValue<double> shift:
                WorldK3.ApplyShift(shift, data, queueReference, (max, step) => max - System.Math.Abs(step));
                break;
            case PressShiftValue<float2> shift:
                WorldK3.ApplyShift(shift, data, queueReference, (max, step) => new float2(max.x - MathF.Abs(step.x), max.y - MathF.Abs(step.y)));
                break;
            case PressShiftValue<float3> shift:
                WorldK3.ApplyShift(shift, data, queueReference,
                    (max, step) => new float3(max.x - MathF.Abs(step.x), max.y - MathF.Abs(step.y), max.z - MathF.Abs(step.z)));
                break;
            case PressShiftValue<floatQ> shift:
                WorldK3.ApplyShift(shift, data, queueReference, null);
                break;
        }
    }

    // aimed at a member we have no counterpart for, the ref takes the member's owner
    public interface IMemberOwnerReference : ISyncRef
    {
    }

    private static class WorldK3
    {
        public static DataTreeNode? StoredK3(DataTreeDictionary data, string name)
            => (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data");

        public static string? StoredId(DataTreeDictionary data, string name)
            => StoredK3(data, name) is DataTreeValue { Value: string id } && id.Length > 0 && !IsNullId(id) ? id : null;

        public static List<string?> StoredIds(DataTreeDictionary data, string name)
        {
            var ids = new List<string?>();
            if (StoredK3(data, name) is not DataTreeList list)
                return ids;
            foreach (var entry in list.Children)
            {
                var value = entry is DataTreeDictionary holder ? holder.TryGetNode("Data") : entry;
                ids.Add(value is DataTreeValue { Value: string id } && id.Length > 0 && !IsNullId(id) ? id : null);
            }
            return ids;
        }

        public static T StoredValue<T>(DataTreeDictionary data, string name, T fallback, Func<Uri, Uri?> remapUrl)
            => StoredK3(data, name) is { } node && TryConvert(node, typeof(T), out var value, remapUrl, name) && value is T typed
                ? typed : fallback;

        // resolution invokes the callback without retaining a target so the join always completes - xlinka
        private class Arrival : ISyncRef
        {
            private readonly Action<IWorldElement> _seen;

            public Arrival(Action<IWorldElement> seen) => _seen = seen;

            public RefID Value { get => RefID.Null; set { } }
            public IWorldElement Target { get => null!; set => TrySet(value); }
            public IWorldElement RawTarget => null!;
            public Type TargetType => typeof(IWorldElement);
            public ReferenceState State => default;
            public void Clear() { }

            public bool TrySet(IWorldElement target)
            {
                if (target != null)
                    _seen(target);
                return true;
            }
        }

        private sealed class OwnerArrival : Arrival, IMemberOwnerReference
        {
            public OwnerArrival(Action<IWorldElement> seen) : base(seen)
            {
            }
        }

        // owning component of a member, plus the member's name on it
        public static Worker? OwnerOf(IWorldElement element, out string name)
        {
            name = string.Empty;
            var parent = (element as SyncElement)?.Parent;
            while (parent != null && parent is not Worker)
                parent = (parent as SyncElement)?.Parent;
            if (parent is not Worker owner)
                return null;
            for (int i = 0; i < owner.SyncMemberCount; i++)
            {
                if (ReferenceEquals(owner.GetSyncMember(i), element))
                {
                    name = owner.GetSyncMemberName(i);
                    break;
                }
            }
            return owner;
        }

        // mirror for a float3 written into this field, same rule as the stored member read
        // slot position and directions flip Z, angular quantities flip X and Y - xlinka
        public static float3 MirrorFor(IWorldElement field, in float3 value)
        {
            var owner = OwnerOf(field, out var name);
            if (owner is Slot slot)
                return ReferenceEquals(field, slot.LocalPosition) ? PackageHandedness.Point(value) : value;
            return owner == null ? value : PackageHandedness.Member(name, value);
        }

        // eased in the world or the user's space the slot trails its parent, so the parent is the source
        // eased in a slot's own space it never lags and follows nothing here. a scale other than the parent's stays put
        // the speed is one value, a press cycling it lands on position and the other two copy it - xlinka
        public static void ApplySmoothing(TransformSmoother smoother, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
            Func<Uri, Uri?> remapUrl)
        {
            var slot = smoother.Slot;
            if (slot == null)
                return;
            float speed = StoredValue(data, "SmoothSpeed", 8f, remapUrl);
            smoother.RotationSpeed.Value = speed;
            smoother.ScaleSpeed.Value = speed;
            var scale = StoredValue(data, "TargetScale", float3.One, remapUrl);
            smoother.FollowScale.Value = MathF.Abs(scale.x - 1f) < 0.001f && MathF.Abs(scale.y - 1f) < 0.001f && MathF.Abs(scale.z - 1f) < 0.001f;
            var space = data.TryGetNode("InterpolationSpace") as DataTreeDictionary;
            var local = space == null ? null : StoredId(space, "LocalSpace");
            bool none = local == null && space != null && StoredK3(space, "Default") is DataTreeValue { Value: "Null" };
            if (!none && slot.Parent is { } parent)
                smoother.Source.Target = parent;
            if (local != null)
            {
                bool useParent = StoredK3(space!, "UseParentSpace") is DataTreeValue { Value: true };
                queueReference(new Arrival(element =>
                {
                    if (smoother.IsDestroyed || element is not Slot target)
                        return;
                    var chosen = useParent && target.Parent != null ? target.Parent : target;
                    if (ReferenceEquals(chosen, slot) || ReferenceEquals(chosen, slot.Parent))
                        smoother.Source.Target = null!;
                }), local);
            }
            bool turns = StoredId(data, "Rotation") != null;
            bool sizes = smoother.FollowScale.Value && StoredId(data, "Scale") != null;
            foreach (var (on, field) in new[] { (turns, smoother.RotationSpeed), (sizes, smoother.ScaleSpeed) })
            {
                if (!on)
                    continue;
                var copy = slot.AttachComponent<CopyValue<float>>();
                copy.Source.Target = smoother.PositionSpeed;
                copy.Target.DriveTarget(field);
            }
        }

        // package targets playback state, ours the player. one target per driver so extras get a driver each
        public static void ApplyIsPlaying(PlaybackFlags playing, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            var player = StoredId(data, "Playback");
            bool first = true;
            foreach (var target in StoredIds(data, "Targets"))
            {
                if (target == null)
                    continue;
                var driver = first ? playing : playing.Slot.AttachComponent<PlaybackFlags>();
                first = false;
                if (player != null)
                    queueReference(new OwnerArrival(element => SetOwner(driver, element)), player);
                queueReference(driver.Playing, target);
            }
            if (first && player != null)
                queueReference(new OwnerArrival(element => SetOwner(playing, element)), player);
        }

        public static void SetOwner(PlaybackFlags driver, IWorldElement element)
        {
            var owner = element as Component ?? OwnerOf(element, out _) as Component;
            if (!driver.IsDestroyed && owner is Media.IPlayable)
                driver.Player.Target = owner;
        }

        // package does Euler rates per axis, ours one axis and one rate. multi-axis rates become one spin about the
        // sum
        // close but not the same tumble. rate vector is angular, mirrors as one
        public static void ApplySpinner(Rotator rotator, DataTreeDictionary data, Func<Uri, Uri?> remapUrl)
        {
            var speed = PackageHandedness.Axial(StoredValue(data, "_speed", float3.Zero, remapUrl));
            float rate = speed.Length;
            rotator.Axis.Value = rate > 1e-6f ? speed / rate : float3.Up;
            rotator.Speed.Value = rate;
        }

        // periodic scroll can fold offsets before or after wrapping
        // material V direction needs flipping once the target is known - xlinka
        public static void ApplyPanner(UVPanner panner, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
            Func<Uri, Uri?> remapUrl)
        {
            panner.Speed.Value = StoredValue(data, "_speed", float2.Zero, remapUrl);
            panner.StartOffset.Value = StoredValue(data, "_preOffset", float2.Zero, remapUrl) + StoredValue(data, "_offset", float2.Zero, remapUrl);
            if (StoredId(data, "_target") is not { } target)
                return;
            queueReference(new Arrival(element =>
            {
                if (panner.IsDestroyed || OwnerOf(element, out var name) is not MaterialProvider material || material is PanoramaMaterial)
                    return;
                foreach (var (scaleName, offsetName) in UvTransforms)
                {
                    if (offsetName != name)
                        continue;
                    float scaleY = 1f;
                    for (int i = 0; i < material.SyncMemberCount; i++)
                    {
                        if (material.GetSyncMemberName(i) == scaleName && material.GetSyncMember(i) is Sync<float2> scale)
                            scaleY = scale.Value.y;
                    }
                    var speed = panner.Speed.Value;
                    var start = panner.StartOffset.Value;
                    panner.Speed.Value = new float2(speed.x, -speed.y);
                    panner.StartOffset.Value = new float2(start.x, 1f - scaleY - start.y);
                    return;
                }
            }), target);
        }

        // seed becomes phase, one noise pattern shared. base and swing mirror like the driven field, known only once
        // the target is, so read as stored. neither half takes a default target before references land
        // aimed at its own slot the wobble flings a flags strips metres apart -xlinka
        public static void ApplyWobble(Jitter jitter, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
            Func<Uri, Uri?> remapUrl)
        {
            jitter.RotationMagnitude.Value = float3.Zero;
            jitter.Rotation.ValueCameFromData = true;
            jitter.Position.ValueCameFromData = true;
            jitter.Seed.Value = 0;
            var offset = AsStored(data, "Offset", remapUrl);
            var magnitude = AsStored(data, "Magnitude", remapUrl);
            jitter.BasePosition.Value = offset;
            jitter.PositionMagnitude.Value = magnitude;
            if (StoredId(data, "Target") is { } target)
            {
                queueReference(new Arrival(element =>
                {
                    if (jitter.IsDestroyed)
                        return;
                    jitter.BasePosition.Value = MirrorFor(element, offset);
                    jitter.PositionMagnitude.Value = MirrorFor(element, magnitude);
                }), target);
            }
        }

        // package wiggler rotates on the same noise about the parent's axes, in degrees, over a kept base
        // ours is the jitter's rotation half with position left alone, seed as phase. aimed at nothing, drives nothing
        public static void ApplyWiggle(Jitter jitter, DataTreeDictionary data, Func<Uri, Uri?> remapUrl)
        {
            jitter.PositionMagnitude.Value = float3.Zero;
            jitter.Position.ValueCameFromData = true;
            jitter.Rotation.ValueCameFromData = true;
            jitter.TurnAboutParent.Value = true;
            jitter.Seed.Value = 0;
            jitter.RotationMagnitude.Value = PackageHandedness.Axial(AsStored(data, "_magnitude", remapUrl));
        }

        // a 2D wobble on a materials texture offset works in package rows, which run the other way here, see
        // FlipTextureTransforms
        // its base flips like the offset did, the swing with it. only known once the target is
        public static void ApplyWobble2D(Jitter2D pair, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            if ((StoredId(data, "Target") ?? StoredId(data, "_target")) is not { } target)
                return;
            queueReference(new Arrival(element =>
            {
                if (pair.IsDestroyed || OwnerOf(element, out var name) is not MaterialProvider material
                    || !PackageMemberMapper.FlippedUvPair(material, name, out var scaleName, out var offsetName) || offsetName != name)
                    return;
                float scaleY = Member(material, scaleName) is Sync<float2> scale ? scale.Value.y : 1f;
                var at = pair.BaseValue.Value;
                var swing = pair.Magnitude.Value;
                pair.BaseValue.Value = new float2(at.x, 1f - scaleY - at.y);
                pair.Magnitude.Value = new float2(swing.x, -swing.y);
            }), target);
        }

        // float3 as stored, no mirror by name
        private static float3 AsStored(DataTreeDictionary data, string name, Func<Uri, Uri?> remapUrl)
            => StoredK3(data, name) is { } node && TryConvert(node, typeof(float3), out var value, remapUrl, string.Empty)
                && value is float3 stored ? stored : float3.Zero;

        public static void ApplyMapper3D(RangeMap3D map, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            if (StoredId(data, "Target") is not { } target)
                return;
            queueReference(new Arrival(element =>
            {
                if (map.IsDestroyed)
                    return;
                map.TargetMin.Value = MirrorFor(element, map.TargetMin.Value);
                map.TargetMax.Value = MirrorFor(element, map.TargetMax.Value);
            }), target);
        }

        public static RemapChannel Channel(DataTreeNode? node, RemapChannel fallback)
        {
            if (node is not DataTreeValue { Value: IConvertible value } || value is string)
                return fallback;
            return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture) switch
            {
                0 => RemapChannel.X,
                1 => RemapChannel.Y,
                2 => RemapChannel.Z,
                _ => fallback,
            };
        }

        // one comparison per target against the held index, on at the index or everywhere but
        // the up-to and from-index modes have no comparison of ours and light the index alone
        public static void ApplySwitcher(ValueHolder<int> holder, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            bool allBut = StoredK3(data, "ActivationMode") is DataTreeValue { Value: string mode }
                && string.Equals(mode, "AllButIndex", StringComparison.OrdinalIgnoreCase);
            var targets = StoredIds(data, "Targets");
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] is not { } target)
                    continue;
                var equals = holder.Slot.AttachComponent<ValueEquals<int>>();
                equals.Source.Target = holder.Value;
                equals.Reference.Value = i;
                equals.Invert.Value = allBut;
                queueReference(equals.Target, target);
            }
        }

        // replace the default tint driver with the imported targets so smoothing stays in the chain - xlinka
        public static void ApplyColorDrivers(PointerElement element, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
            Func<Uri, Uri?> remapUrl)
        {
            var slot = element.Slot;
            var made = new List<StateTint>();
            foreach (var existing in slot.GetComponents<StateTint>())
            {
                if (existing.Interaction.Target == null || ReferenceEquals(existing.Interaction.Target, element))
                    made.Add(existing);
            }
            foreach (var existing in made)
                existing.Destroy();

            if (StoredK3(data, "ColorDrivers") is not DataTreeList list)
                return;
            foreach (var entry in list.Children)
            {
                if (entry is not DataTreeDictionary record)
                    continue;
                if (record.TryGetNode("Data") is DataTreeDictionary inner)
                    record = inner;
                var driver = slot.AttachComponent<StateTint>();
                driver.Interaction.Target = element;
                if (StoredK3(record, "TintColorMode") is DataTreeValue { Value: string mode }
                    && DataTreeCoder.TryParseEnum(typeof(TintBlend), mode, true, out var parsed) && parsed is TintBlend blend)
                    driver.Blend.Value = blend;
                driver.RestColor.Value = StoredValue(record, "NormalColor", driver.RestColor.Value, remapUrl);
                driver.HoverColor.Value = StoredValue(record, "HighlightColor", driver.HoverColor.Value, remapUrl);
                driver.PushedColor.Value = StoredValue(record, "PressColor", driver.PushedColor.Value, remapUrl);
                driver.DisabledColor.Value = StoredValue(record, "DisabledColor", driver.DisabledColor.Value, remapUrl);
                if (StoredId(record, "ColorDrive") is { } target)
                    queueReference(driver.Target, target);
            }
        }

        // drive list, each aimed at a field by id. joined one by one as single refs
        // a list joins against whole components and a field isn't one, so as a list every entry comes in empty
        public static void JoinDriveList(Component component, DataTreeDictionary data, string member, Action<ISyncRef, string> queueReference,
            string? ours = null)
        {
            ISyncList? list = null;
            for (int i = 0; i < component.SyncMemberCount; i++)
            {
                if (component.GetSyncMemberName(i) == (ours ?? member))
                    list = component.GetSyncMember(i) as ISyncList;
            }
            if (list == null)
                return;
            foreach (var id in StoredIds(data, member))
            {
                if (list.AddElement() is ISyncRef drive && id != null)
                    queueReference(drive, id);
            }
        }

        // web urls held as values like a radio stream or a page a button opens
        // the shared conversion only keeps package-internal urls it can swap for the local copy, a web one is the
        // value itself and carries over as is
        public static void ApplyWebAddresses(Component component, DataTreeDictionary data)
        {
            foreach (var (name, holder) in data.Children)
            {
                if ((holder as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeValue { Value: string } stored
                    || stored.ExtractUrl() is not { IsAbsoluteUri: true } address
                    || !(address.Scheme is "http" or "https" or "rtmp" or "rtsp" or "mms" or "ftp"))
                    continue;
                if (Member(component, ResolveMemberName(component, name)) is Sync<Uri> field)
                    field.Value = address;
            }
        }

        // 3x3 matrix stored as three rows, ours keeps columns
        public static void ApplyMatrices(Component component, DataTreeDictionary data)
        {
            foreach (var (name, holder) in data.Children)
            {
                if ((holder as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList rows || rows.Count != 3
                    || Member(component, ResolveMemberName(component, name)) is not Sync<float3x3> field)
                    continue;
                var r = new float[3][];
                for (int i = 0; i < 3; i++)
                {
                    r[i] = rows[i] is DataTreeList row ? ReadNumbers(row) : Array.Empty<float>();
                    if (r[i].Length < 3)
                        return;
                }
                field.Value = new float3x3(
                    new float3(r[0][0], r[1][0], r[2][0]),
                    new float3(r[0][1], r[1][1], r[2][1]),
                    new float3(r[0][2], r[1][2], r[2][2]));
            }
        }

        public static ISyncMember? Member(Worker worker, string name)
        {
            for (int i = 0; i < worker.SyncMemberCount; i++)
            {
                if (worker.GetSyncMemberName(i) == name)
                    return worker.GetSyncMember(i);
            }
            return null;
        }

        // exclusive max stops one step short
        // resolve it after the stored max and step have been assigned - xlinka
        public static void ApplyShift<T>(PressShiftValue<T> shift, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
            Func<T, T, T>? lessStep)
        {
            shift.UseRange.Value = typeof(T) != typeof(floatQ);
            if (lessStep == null || StoredK3(data, "MaxIsExclusive") is not DataTreeValue { Value: true }
                || data.TryGetNode("ID") is not DataTreeValue { Value: string self } || self.Length == 0)
                return;
            queueReference(new Arrival(_ =>
            {
                if (!shift.IsDestroyed)
                    shift.Max.Value = lessStep(shift.Max.Value, shift.Delta.Value);
            }), self);
        }

        // package collider handle is the collider, ours is its slot
        public static void SlotOfComponent(SyncRef<Slot> reference, DataTreeDictionary data, string member, Action<ISyncRef, string> queueReference)
        {
            if (StoredId(data, member) is not { } id)
                return;
            queueReference(new Arrival(element =>
            {
                if (element is Component { IsDestroyed: false } component && !reference.IsDisposed)
                    reference.Target = component.Slot;
            }), id);
        }
    }
}
