// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageMemberMapper
{
    static PackageMemberMapper()
    {
        MemberAliasesK1(MemberAliases);
        MemberAliasesK2(MemberAliases);
        MemberAliasesK3(MemberAliases);
        MemberAliasesK4(MemberAliases);
        MemberAliasesK5(MemberAliases);
        MemberAliasesK6(MemberAliases);
        MemberAliasesK7(MemberAliases);
        MemberAliasesK8(MemberAliases);
        MemberAliasesK9(MemberAliases);
        MemberAliasesK10(MemberAliases);
        MemberAliasesK11(MemberAliases);
        MemberAliasesRendering(MemberAliases);
        MemberAliasesUi(MemberAliases);
        MemberAliasesMats(MemberAliases);
        EnumAliasesMats(EnumValueAliases);
    }

    static partial void MemberAliasesK1(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK2(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK3(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK4(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK5(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK6(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK7(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK8(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK9(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK10(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesK11(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesRendering(Dictionary<string, Dictionary<string, string>> table);
    static partial void MemberAliasesUi(Dictionary<string, Dictionary<string, string>> table);
    static partial void ApplyUi(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);

    static partial void ApplyK1(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK2(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK3(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK4(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK5(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK6(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK7(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK8(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK9(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK10(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);
    static partial void ApplyK11(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);

    private static readonly Dictionary<string, Dictionary<string, string>> MemberAliases =
        new(StringComparer.Ordinal)
        {
            ["SkinnedMeshRenderer"] = new(StringComparer.Ordinal)
            {
                ["Mesh"] = "MeshAsset",
            },

            // the package's member of this name is a flip hint in the spine bone's space, ours is the body front in
            // the rig's. FinishAvatar measures ours off the stance, a copied one laid calibration arms out backwards -xlinka
            ["HumanoidRig"] = new(StringComparer.Ordinal) { ["ForwardAxis"] = "\u0000" },

            // the current holder, graphs read it through this member
            ["Grabbable"] = new(StringComparer.Ordinal) { ["_grabber"] = "GrabberRef" },

            // each half only drives where the package linked it, a turn-only one must not also pull its slot to the user
            ["PlaceAtUser"] = new(StringComparer.Ordinal)
            {
                ["TargetPositionOffset"] = "Offset",
                ["PositionDrive"] = "Position",
                ["RotationDrive"] = "Rotation",
                ["TargetUser"] = "User",
            },

            ["Text"] = new(StringComparer.Ordinal) { ["ParseRichText"] = "RichText" },

            // the text it writes is its drive's target here
            ["ValuesToText"] = new(StringComparer.Ordinal) { ["Text"] = "Target" },

            ["VariableScope"] = new(StringComparer.Ordinal)
            {
                ["SpaceName"] = "ScopeName",
                ["OnlyDirectBinding"] = "DirectBindingOnly",
            },

            // kept permanent, see ApplyReferenceProxy
            ["ReferenceGrip"] = new(StringComparer.Ordinal)
            {
                ["Reference"] = "Target",
                ["SpawnInstanceOnTrigger"] = "SpawnInstanceOnActivate",
            },

            // package probe box is full size centred on the slot like ours, its baked cubemap is what ours shows, see
            // ApplyReflectionProbe
            ["ReflectionProbe"] = new(StringComparer.Ordinal)
            {
                ["BoxSize"] = "Size",
                ["BakedCubemap"] = "Cubemap",
            },

            ["BoolToValue`1"] = new(StringComparer.Ordinal)
            {
                ["TargetField"] = "Target",
            },
            ["ValueGradient`1"] = new(StringComparer.Ordinal)
            {
                ["Points"] = "Stops",
            },

            // Path, Value, Target, WriteBack keep their names. link state is per machine here, no field
            ["CloudValue`1"] = new(StringComparer.Ordinal)
            {
                ["VariableOwnerId"] = "Owner",
                ["ChangeHandling"] = "Writes",
                ["IsLinkedToCloud"] = "Linked",
            },
            ["CloudValueDriver`1"] = new(StringComparer.Ordinal)
            {
                ["FallbackValue"] = "Fallback",
                ["OverrideOwner"] = "Owner",
            },
            ["WearerCloudValue`1"] = new(StringComparer.Ordinal)
            {
                ["IsLinkedToCloud"] = "Linked",
                ["UpdateCloudVariable"] = "WriteBack",
                ["FallbackValue"] = "Fallback",
            },

            ["PressSetValue`1"] = new(StringComparer.Ordinal) { ["SetValue"] = "Value" },
            ["PressSetReference`1"] = new(StringComparer.Ordinal) { ["SetReference"] = "Value" },
            ["PressCycleReference`1"] = new(StringComparer.Ordinal) { ["Targets"] = "References" },
            ["ValueEquals`1"] = new(StringComparer.Ordinal) { ["TargetValue"] = "Source" },
            ["AnyAllBools"] = new(StringComparer.Ordinal) { ["Conditions"] = "Inputs" },
            ["BoolToReference`1"] = new(StringComparer.Ordinal)
            {
                ["TargetReference"] = "Target",
                ["FalseTarget"] = "FalseReference",
                ["TrueTarget"] = "TrueReference",
            },
            ["ValueCaption`1"] = Caption("Value"),
            ["ReferenceCaption`1"] = Caption("Reference"),
            ["ValueCaptionCase`1"] = new(StringComparer.Ordinal) { ["ReferenceValue"] = "Match", ["Color"] = "Tint", ["Sprite"] = "Icon" },
            ["ReferenceCaptionCase`1"] = new(StringComparer.Ordinal) { ["ReferenceTarget"] = "Match", ["Color"] = "Tint", ["Sprite"] = "Icon" },

            ["AvatarScale"] = new(StringComparer.Ordinal) { ["DefaultScale"] = "Scale", ["SetOnEquip"] = "ApplyOnEquip" },
            ["BlinkLocomotion"] = new(StringComparer.Ordinal) { ["RangeExp"] = "RangeExponent", ["Drag"] = "ArcDrag" },
            ["Seat"] = new(StringComparer.Ordinal) { ["TransformRestoreMode"] = "RestoreMode" },
            ["WalkAnimationHold"] = new(StringComparer.Ordinal) { ["SuppressFeetSimulation"] = "SuppressFeet" },
            ["SeatReleaseOnMove"] = new(StringComparer.Ordinal)
            {
                ["ReleaseOnBinaryAction"] = "ReleaseOnJump",
                ["ReleaseStrengthThreshold"] = "MoveStrengthThreshold",
            },

            ["ContextMenuEntry"] = new(StringComparer.Ordinal)
            {
                ["Color"] = "Tint",
                ["Sprite"] = "Icon",
                ["ButtonEnabled"] = "Interactable",
                ["CloseMenuOnPress"] = "CloseOnPress",
            },
            ["AvatarIK"] = new(StringComparer.Ordinal)
            {
                ["ForceUsePelvisProxy"] = "ForcePelvisProxy",
                ["ForceUseChestProxy"] = "ForceChestProxy",
                ["ForceUseElbowProxies"] = "ForceElbowProxies",
                ["ForceUseKneeProxies"] = "ForceKneeProxies",
                ["ForceUseFeetProxies"] = "ForceFeetProxies",
            },
            ["ContextMenuPin"] = new(StringComparer.Ordinal)
            {
                ["Item"] = "Entry",
                ["OnlyForSide"] = "Side",
                ["ExcludeOnTools"] = "NotWithTool",
                ["ExcludePrimaryHand"] = "NotOnPrimaryHand",
                ["ExcludeSecondaryHand"] = "NotOnSecondaryHand",
            },

            ["Button"] = new(StringComparer.Ordinal) { ["RequireLockInToPress"] = "ActOnRelease" },

            // PARTICLE INITIALIZERS. package has Value or MinValue/MaxValue, ours are named by quantity like
            // MinColor, MinSpeed -xlinka
            ["ParticleColorInitializer"] = Range("Color"),
            ["ParticleColorRangeInitializer"] = Range("MinColor", "MaxColor"),
            ["ParticleLifetimeInitializer"] = Range("Lifetime"),
            ["ParticleLifetimeRangeInitializer"] = Range("MinLifetime", "MaxLifetime"),
            ["ParticleSpeedInitializer"] = Range("Speed"),
            ["ParticleSpeedRangeInitializer"] = Range("MinSpeed", "MaxSpeed"),
            ["ParticleVelocityInitializer"] = Range("Velocity"),
            ["ParticleVelocityRangeInitializer"] = Range("MinVelocity", "MaxVelocity"),
            ["ParticleSizeInitializer"] = Range("Size"),
            ["ParticleSizeRangeInitializer"] = Range("MinSize", "MaxSize"),
            ["ParticleUniformSizeInitializer"] = Range("Size"),
            ["ParticleUniformSizeRangeInitializer"] = Range("MinSize", "MaxSize"),
            ["ParticleRotationInitializer"] = Range("Roll"),
            ["ParticleRotationRangeInitializer"] = Range("MinRoll", "MaxRoll"),
            ["ParticleRotation3DInitializer"] = Range("EulerAngles"),
            ["ParticleRotation3DRangeInitializer"] = Range("MinEulerAngles", "MaxEulerAngles"),
            ["ParticleAngularVelocityInitializer"] = Range("AngularVelocity"),
            ["ParticleAngularVelocityRangeInitializer"] = Range("MinAngularVelocity", "MaxAngularVelocity"),
            ["ParticleAngularVelocity3DInitializer"] = Range("AngularVelocity"),
            ["ParticleAngularVelocity3DRangeInitializer"] = Range("MinAngularVelocity", "MaxAngularVelocity"),
            ["ParticleTrailColorInitializer"] = Range("Color"),
            ["ParticleTrailColorRangeInitializer"] = Range("MinColor", "MaxColor"),
            ["ParticleTrailWidthInitializer"] = Range("Width"),
            ["ParticleTrailWidthRangeInitializer"] = Range("MinWidth", "MaxWidth"),
            ["ParticleTrailLifetimeInitializer"] = Range("Lifetime"),
            ["ParticleTrailLifetimeRangeInitializer"] = Range("MinLifetime", "MaxLifetime"),

            // package Color/MainTexture would collide with ICommonMaterial's properties, so our fields use Base*
            // and bind through here
            ["ToonExtendedMaterial"] = new(StringComparer.Ordinal)
            {
                ["Color"] = "BaseColor",
                ["MainTexture"] = "BaseTexture",
                ["BlendMode"] = "AlphaMode",
            },

            ["ToonMaterial"] = new(StringComparer.Ordinal)
            {
                ["BlendMode"] = "AlphaMode",
            },

            ["Light"] = new(StringComparer.Ordinal)
            {
                ["LightType"] = "Type",
                ["Color"] = "LightColor",
                ["ShadowType"] = "Shadows",
            },
        };

    private static readonly Dictionary<string, string> GlobalMemberAliases = new(StringComparer.Ordinal)
    {
        // package names the side to DRAW, ours the side to CULL ffs. values invert too, see CullingValues, the rename
        // alone isnt enough
        ["Sidedness"] = "Culling",
        ["UseVertexColors"] = "UseVertexColor",

        ["MaxParticleCount"] = "MaxParticles",
        ["EmitFromShell"] = "FromShell",
    };

    // keyed by the PACKAGE's member name not ours, two members with opposite bloody conventions both land on our
    // `Culling`
    // Sidedness { Auto, Front, Back, Double } names the face to DRAW, inverts
    // Culling { Off, Front, Back } names the face to CULL, matches ours -xlinka
    private static readonly Dictionary<string, Dictionary<string, string>> EnumValueAliases =
        new(StringComparer.Ordinal)
        {
            ["TransformRestoreMode"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["RelativeTransform"] = "SeatRelative",
                ["GlobalTransform"] = "WorldTransform",
            },

            // names the face to DRAW, inverted to our cull convention
            ["Sidedness"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["Auto"] = "Back",      // package default draws front so cull back
                ["Front"] = "Back",     // draw front == cull back
                ["Back"] = "Front",     // draw back  == cull front
                ["Double"] = "None",    // draw both  == cull nothing
                ["DualSided"] = "None",
                ["Both"] = "None",
            },
            // already names the face to CULL, Front and Back carry across, only "Off" differs
            // package splits sRGB into with and without alpha, vertex colour blending only cares about the space
            ["VertexColorInterpolationSpace"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["sRGBAlpha"] = "sRGB",
            },
            ["Culling"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["Off"] = "None",
            },

            ["BlendMode"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["Alpha"] = "Blend",
                ["Transparent"] = "Blend",
                ["Additive"] = "Blend",
                ["Multiply"] = "Blend",
            },

            // unmapped trigger flavours fail to parse and keep our default Static, then every zone is a solid
            // invisible fucking wall -xlinka
            ["Type"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["StaticTrigger"] = "Trigger",
                ["StaticTriggerAuto"] = "Trigger",
                ["HapticTrigger"] = "Trigger",
                ["HapticStaticTrigger"] = "Trigger",
                ["HapticStaticTriggerAuto"] = "Trigger",
                ["HapticSampler"] = "Trigger",
            },
        };

    private static Dictionary<string, string> Caption(string source) => new(StringComparer.Ordinal)
    {
        [source] = "Source",
        ["ForceDeselected"] = "ShowOtherwise",
        ["Color"] = "Tint",
        ["Sprite"] = "Icon",
        ["DefaultOption"] = "Otherwise",
        ["Options"] = "Cases",
    };

    // package Value / MinValue / MaxValue onto this initializer's own names
    private static Dictionary<string, string> Range(string value) =>
        new(StringComparer.Ordinal) { ["Value"] = value };

    private static Dictionary<string, string> Range(string min, string max) =>
        new(StringComparer.Ordinal) { ["MinValue"] = min, ["MaxValue"] = max };

    internal static string ResolveMemberName(Component component, string theirName) => ResolveMemberName(component.GetType(), theirName);

    internal static string ResolveMemberName(Type? type, string theirName)
    {
        var start = type;
        while (type != null)
        {
            if (MemberAliases.TryGetValue(type.Name, out var table)
                && table.TryGetValue(theirName, out var ours))
                return CurrentName(start, ours);
            type = type.BaseType;
        }
        string current = CurrentName(start, theirName);
        if (!ReferenceEquals(current, theirName))
            return current;
        return GlobalMemberAliases.TryGetValue(theirName, out var global) ? global : theirName;
    }

    // a member renamed here still answers to its old names, special markers pass through - xlinka
    private static string CurrentName(Type? type, string name)
    {
        if (type == null || name.Length == 0 || name[0] == '\0')
            return name;
        foreach (var (old, current) in RenamedMembers(type))
        {
            if (old == name)
                return current;
        }
        return name;
    }

    public static int Apply(
        Component component,
        DataTreeDictionary data,
        Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList,
        Func<Uri, Uri?> remapUrl)
    {
        if (component is SpringChain chain)
        {
            ApplyDynamicChain(chain, data, queueReferenceList);
            RestBonesAsStored(data, queueReference, remapUrl);
        }
        if (component is LocalViewOverride view)
            ApplyViewOverride(view, data, remapUrl);
        if (component is ParticleForce force)
            ApplyGravityForce(force, data);
        if (component is LitTriplanarMaterial triplanar)
            ApplyTriplanar(triplanar, data);
        if (component is ReflectionProbe probe)
            ApplyReflectionProbe(probe, data);
        if (component is Components.Audio.AudioClipPlayer player)
            ApplyClipPlayback(player, data);
        if (component is Components.Utility.CopyWorldTransform copier)
            ApplyCopyChannels(copier, data);
        // package reference proxy is part of its object. ours defaults to a temporary inspector card that deletes its
        // slot once dropped or left alone
        if (component is ReferenceGrip referenceProxy)
            referenceProxy.Temporary.Value = false;
        if (component is Components.Utility.PlaceAtUser place)
            ApplyPlaceAtUser(place, data);
        if (component is Components.Utility.AnyAllBools bools)
            ApplyNoneOf(bools, data);
        if (component is Components.Avatar.Seat seat)
            ApplyAnchor(seat, data);
        if (component is Components.Avatar.SeatReleaseOnMove release)
            ApplyAnchorRelease(release, data);
        if (component is ImageProvider picture)
            ApplyPicture(picture, data);
        ApplyK1(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK2(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK3(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK4(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK5(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK6(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK7(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK8(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK9(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK10(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyK11(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyRendering(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyUi(component, data, queueReference, queueReferenceList, remapUrl);
        ApplyMats(component, data);
        // index our members by name, then walk the STORED members, so an alias can point a differently named member
        // at the right one
        var ours = new Dictionary<string, ISyncMember>(StringComparer.Ordinal);
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            try
            {
                var memberName = component.GetSyncMemberName(i);
                var syncMember = component.GetSyncMember(i);
                if (!string.IsNullOrEmpty(memberName) && syncMember != null)
                    ours[memberName] = syncMember;
            }
            catch
            {
                // members that won't introspect can't be mapped, skip
            }
        }
        foreach (var (old, current) in RenamedMembers(component.GetType()))
        {
            if (!ours.ContainsKey(old) && ours.TryGetValue(current, out var renamed))
                ours[old] = renamed;
        }

        int matched = 0;
        foreach (var pair in data.Children)
        {
            string name = pair.Key;
            if (component is SpringChain && name == "Bones")
                continue;
            if (pair.Value is not DataTreeDictionary holder)
                continue;
            var node = holder.TryGetNode("Data");
            string ourName = ResolveMemberName(component, name);
            if (!ours.TryGetValue(ourName, out var member))
                continue;
            if (node == null)
            {
                // inline records keep their members beside the id, no Data of their own
                if (RecordMembers(member.GetType()).Count == 0)
                    continue;
                matched++;
                ApplyRecord(member, holder, queueReference, queueReferenceList, remapUrl);
                continue;
            }

            matched++;
            // package-named member wins, empty link included. a component's default target must not take a link
            // in the frames before the queued references land -xlinka
            if (member is SyncElement stored)
                stored.ValueCameFromData = true;
            try
            {
                Assign(member, node, ourName, name, queueReference, queueReferenceList, remapUrl);
            }
            catch
            {
                // member that won't take the stored value stays at default. never fatal, one odd field must not cost
                // the whole component
            }
        }

        // AvatarRoot.Scale is the authored wear scale, separate from the slot's saved world size and DefaultUserScale
        // One is not an unset calibration
        if (component is AvatarForm form
            && (data.TryGetNode("Scale") as DataTreeDictionary)?.TryGetNode("Data") is { } equipScale
            && TryConvert(equipScale, typeof(float3), out var convertedScale, remapUrl, "Scale")
            && convertedScale is float3 scale
            && float.IsFinite(scale.x) && float.IsFinite(scale.y) && float.IsFinite(scale.z)
            && scale.x > 0f && scale.y > 0f && scale.z > 0f)
            form.SetEquipScale(scale);

        // package stereo texture takes the left eye from the plain transform, ours keeps the left eye separate
        if (ours.TryGetValue("LeftEyeTiling", out var leftScale) && leftScale is Sync<float2> leftScaleField
            && ours.TryGetValue("LeftEyeTilingOffset", out var leftOffset) && leftOffset is Sync<float2> leftOffsetField
            && ours.TryGetValue("Tiling", out var plainScale) && plainScale is Sync<float2> plainScaleField
            && ours.TryGetValue("TilingOffset", out var plainOffset) && plainOffset is Sync<float2> plainOffsetField
            && (data.TryGetNode("StereoTextureTransform") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: true })
        {
            leftScaleField.Value = plainScaleField.Value;
            leftOffsetField.Value = plainOffsetField.Value;
        }

        // no V flip for 360 projections since panorama coords keep the packages rows, or triplanar which works on positions
        if (component is MaterialProvider && component is not PanoramaMaterial and not LitTriplanarSurfaceMaterial)
            FlipTextureTransforms(component, ours);
        FlipMeshPictures(component);
        return matched;
    }

    // package V counts up so meshes come in mirrored via PackageMeshReader, offset' = 1 - scale - offset
    // whole-number tiling hides a fuck-up here
    private static readonly (string Scale, string Offset)[] UvTransforms =
    {
        ("Tiling", "TilingOffset"),
        ("DetailTiling", "DetailTilingOffset"),
        ("MaskTiling", "MaskTilingOffset"),
        ("WarpTiling", "WarpTilingOffset"),
        ("LeftEyeTiling", "LeftEyeTilingOffset"),
        ("RightEyeTiling", "RightEyeTilingOffset"),
        ("SplatTiling", "SplatTilingOffset"),
        ("BlendTiling", "BlendTilingOffset"),
        ("TilingA", "TilingOffsetA"),
        ("TilingB", "TilingOffsetB"),
        ("BaseTiling", "BaseTilingOffset"),
        ("SecondBaseTiling", "SecondBaseTilingOffset"),
        ("GlowTiling", "GlowTilingOffset"),
        ("SecondGlowTiling", "SecondGlowTilingOffset"),
        ("NormalTiling", "NormalTilingOffset"),
        ("OcclusionTiling", "OcclusionTilingOffset"),
        ("MetallicTiling", "MetallicTilingOffset"),
        ("SpecularTiling", "SpecularTilingOffset"),
        ("ResolutionTiling", "ResolutionTilingOffset"),
        ("ColorTiling", "ColorTilingOffset"),
        ("DepthTiling", "DepthTilingOffset"),
        ("FacingTiling", "FacingTilingOffset"),
        ("EdgeTiling", "EdgeTilingOffset"),
        ("InsideTiling", "InsideTilingOffset"),
        ("OutsideTiling", "OutsideTilingOffset"),
        ("SpreadTiling", "SpreadTilingOffset"),
        ("ThicknessTiling", "ThicknessTilingOffset"),
        ("ShadowRampMaskTiling", "ShadowRampMaskTilingOffset"),
        ("HiddenTiling", "HiddenTilingOffset"),
        ("HiddenFacingTiling", "HiddenFacingTilingOffset"),
        ("HiddenEdgeTiling", "HiddenEdgeTilingOffset"),
    };

    // polar mapping moves mesh UV into its own upright space, so with it on the transforms after it stay as stored
    private static readonly Dictionary<string, string> PolarFlags = new(StringComparer.Ordinal)
    {
        ["HiddenTiling"] = "PolarUV",
        ["FacingTiling"] = "PolarUV",
        ["EdgeTiling"] = "PolarUV",
        ["HiddenFacingTiling"] = "PolarUV",
        ["HiddenEdgeTiling"] = "PolarUV",
        ["BlendTiling"] = "BlendPolarUV",
    };

    // an overlay's own Tiling is its visible pair and polar mapping covers it, plain unlit tiling flips either way
    private static string? PolarFlagOf(object component, string scaleName)
        => PolarFlags.TryGetValue(scaleName, out var flag) ? flag
            : scaleName == "Tiling" && component is UnlitOverlayMaterial or UnlitFresnelOverlayMaterial ? "PolarUV" : null;

    private static void FlipTextureTransforms(Component component, Dictionary<string, ISyncMember> ours)
    {
        foreach (var (scaleName, offsetName) in UvTransforms)
        {
            if (!ours.TryGetValue(scaleName, out var scaleMember) || scaleMember is not Sync<float2> scale
                || !ours.TryGetValue(offsetName, out var offsetMember) || offsetMember is not Sync<float2> offset)
                continue;
            if (PolarFlagOf(component, scaleName) is { } polarName && ours.TryGetValue(polarName, out var polarMember)
                && polarMember is Sync<bool> { Value: true })
                continue;
            offset.Value = new float2(offset.Value.x, 1f - scale.Value.y - offset.Value.y);
        }
    }

    // the flipped UV transform pair a member belongs to, by our names
    // script writes or drives into either one need the same flip
    internal static bool FlippedUvPair(Component component, string member, out string scale, out string offset)
    {
        scale = offset = string.Empty;
        if (component is not MaterialProvider || component is PanoramaMaterial or LitTriplanarSurfaceMaterial)
            return false;
        foreach (var (scaleName, offsetName) in UvTransforms)
        {
            if (member != scaleName && member != offsetName)
                continue;
            if (PolarFlagOf(component, scaleName) is { } polarName
                && component.GetType().GetField(polarName)?.GetValue(component) is Sync<bool> { Value: true })
                return false;
            scale = scaleName;
            offset = offsetName;
            return true;
        }
        return false;
    }

    // record members by name like a caption case or a combiner input, same assignment path as component members
    private static void ApplyRecord(object record, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        var members = RecordMembers(record.GetType());
        foreach (var (theirName, value) in data.Children)
        {
            if (value is not DataTreeDictionary holder || holder.TryGetNode("Data") is not { } node)
                continue;
            string ourName = ResolveMemberName(record.GetType(), theirName);
            if (!members.TryGetValue(ourName, out var field) || field.GetValue(record) is not ISyncMember member)
                continue;
            try
            {
                Assign(member, node, ourName, theirName, queueReference, queueReferenceList, remapUrl);
            }
            catch
            {
                // same as component members, stays at default
            }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Dictionary<string, System.Reflection.FieldInfo>> _recordMembers = new();

    // a record types synced members by name, read off its fields. components go through the worker index
    private static Dictionary<string, System.Reflection.FieldInfo> RecordMembers(Type type) =>
        _recordMembers.GetOrAdd(type, static t =>
        {
            var found = new Dictionary<string, System.Reflection.FieldInfo>(StringComparer.Ordinal);
            if (!typeof(SyncElement).IsAssignableFrom(t) || typeof(ISyncRef).IsAssignableFrom(t) || ValueProperty(t) != null)
                return found;
            foreach (var field in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (field.IsInitOnly && typeof(ISyncMember).IsAssignableFrom(field.FieldType))
                    found[field.Name] = field;
            }
            foreach (var field in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (!field.IsInitOnly || !typeof(ISyncMember).IsAssignableFrom(field.FieldType))
                    continue;
                foreach (OldNameAttribute old in field.GetCustomAttributes(typeof(OldNameAttribute), false))
                {
                    foreach (var name in old.OldNames)
                        found.TryAdd(name, field);
                }
            }
            return found;
        });

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (string Old, string Current)[]> _renamedMembers = new();

    // old names of a components synced members, read off the fields like the worker index does - xlinka
    private static (string Old, string Current)[] RenamedMembers(Type type) =>
        _renamedMembers.GetOrAdd(type, static t =>
        {
            var found = new List<(string, string)>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly;
            for (var at = t; at != null && at != typeof(object); at = at.BaseType)
            {
                foreach (var field in at.GetFields(flags))
                {
                    var olds = field.GetCustomAttributes(typeof(OldNameAttribute), false);
                    if (olds.Length == 0)
                        continue;
                    string current = (field.GetCustomAttributes(typeof(NameOverrideAttribute), false) is { Length: > 0 } names
                        ? ((NameOverrideAttribute)names[0]).Name : null) ?? field.Name;
                    if (current.EndsWith("_Field", StringComparison.Ordinal) && current != "_Field")
                        current = current[..current.LastIndexOf("_Field", StringComparison.Ordinal)];
                    foreach (OldNameAttribute old in olds)
                    {
                        foreach (var name in old.OldNames)
                            found.Add((name, current));
                    }
                }
            }
            return found.ToArray();
        });

    // package anchor only releases through a separate component, SeatReleaseOnMove
    private static void ApplyAnchor(Components.Avatar.Seat seat, DataTreeDictionary data)
    {
        if (data.TryGetNode("TransformRestoreMode") == null)
            return;
        seat.ReleaseOnJump.Value = false;
    }

    // no stored strength = never release on a stick push, ours writes that as zero
    private static void ApplyAnchorRelease(Components.Avatar.SeatReleaseOnMove release, DataTreeDictionary data)
    {
        if ((data.TryGetNode("ReleaseStrengthThreshold") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: null })
            release.MoveStrengthThreshold.Value = 0f;
    }

    // package has All, Any, None. ours has no None, so it's Any inverted
    private static void ApplyNoneOf(Components.Utility.AnyAllBools bools, DataTreeDictionary data)
    {
        if ((data.TryGetNode("Mode") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string mode }
            && string.Equals(mode, "None", StringComparison.OrdinalIgnoreCase))
        {
            bools.Mode.Value = Components.Utility.BoolCombineMode.Any;
            bools.Invert.Value = true;
        }
    }

    // GravityForce stores downward magnitude so convert it to a vector
    // triplanar scale expands per axis and object space inverts the world space switch - xlinka
    private static void ApplyTriplanar(LitTriplanarMaterial material, DataTreeDictionary data)
    {
        List<float>? Numbers(string name)
        {
            if ((data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList list)
                return null;
            var values = new List<float>(3);
            foreach (var node in list.Children)
            {
                if (node is DataTreeValue { Value: IConvertible number } && number is not string)
                    values.Add(Convert.ToSingle(number, System.Globalization.CultureInfo.InvariantCulture));
            }
            return values;
        }
        if (Numbers("TextureScale") is { Count: >= 2 } scale)
            material.Tiling.Value = new float3(scale[0], scale[1], scale[0]);
        if (Numbers("TextureOffset") is { Count: >= 2 } offset)
            material.Offset.Value = new float3(offset[0], offset[1], 0f);
        if ((data.TryGetNode("TriplanarBlendPower") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: IConvertible power }
            && power is not string)
            material.BlendSharpness.Value = Convert.ToSingle(power, System.Globalization.CultureInfo.InvariantCulture);
        if ((data.TryGetNode("ObjectSpace") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: bool objectSpace })
            material.WorldSpace.Value = !objectSpace;
    }

    private static void ApplyReflectionProbe(ReflectionProbe probe, DataTreeDictionary data)
    {
        if ((data.TryGetNode("ProbeType") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string type })
            probe.UpdateMode.Value = type == "Realtime" ? ProbeUpdateMode.Always
                : type == "Baked" && (data.TryGetNode("BakedCubemap") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string cubemap }
                    && cubemap.Length > 0 && !IsNullId(cubemap) ? ProbeUpdateMode.FromCubemap
                : ProbeUpdateMode.Once;
        // package probes only reflect, ambient comes from the world lighting
        probe.AmbientMode.Value = ProbeAmbientMode.Disabled;
        if ((data.TryGetNode("ShadowDistance") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: IConvertible shadow }
            && shadow is not string)
            probe.CaptureShadows.Value = Convert.ToSingle(shadow, CultureInfo.InvariantCulture) > 0f;
    }

    private static void ApplyPlaceAtUser(Components.Utility.PlaceAtUser place, DataTreeDictionary data)
    {
        object? Field(string name)
        {
            var node = data.TryGetNode(name);
            if (node is DataTreeDictionary wrapped)
                node = wrapped.TryGetNode("Data");
            return (node as DataTreeValue)?.Value;
        }
        place.Mode.Value = Field("PositionAtLocalUser") is false
            ? Components.Utility.FacingUserMode.SpecificUser : Components.Utility.FacingUserMode.LocalUser;
        place.UseHead.Value = Field("PositionSource") is not string source || source is "Head" or "View";
        place.FollowRotation.Value = Field("RotationSource") is string rotation && rotation is not ("" or "None")
            && (!data.Children.ContainsKey("RotationDrive") || Field("RotationDrive") is string { Length: > 0 });
    }

    // package keeps play, loop, speed and play position in one playback member, ours keeps loop and speed beside it
    // without this a looping sound saved while playing loads stopped
    private static void ApplyClipPlayback(Components.Audio.AudioClipPlayer player, DataTreeDictionary data)
    {
        if (data.TryGetNode("playback") is not DataTreeDictionary member)
            return;
        var state = member.TryGetNode("Data") as DataTreeDictionary ?? member;
        object? Field(string name)
        {
            var node = state.TryGetNode(name);
            if (node is DataTreeDictionary wrapped)
                node = wrapped.TryGetNode("Data");
            return (node as DataTreeValue)?.Value;
        }
        bool play = Field("Play") is bool p && p;
        bool loop = Field("Loop") is bool l && l;
        float position = Field("RawPosition") is IConvertible rp and not string and not bool ? Convert.ToSingle(rp, CultureInfo.InvariantCulture) : 0f;
        float speed = Field("Speed") is IConvertible sp and not string and not bool ? Convert.ToSingle(sp, CultureInfo.InvariantCulture) : 1f;
        if (!float.IsFinite(speed))
            speed = 1f;
        player.Loop.Value = loop;
        player.Speed.Value = speed;
        player.Playback.SetLoadedState(play, loop ? PlaybackLoopMode.Loop : PlaybackLoopMode.Once, position, speed);
    }

    // package copier holds a channel only when its drive has a target, ours defaults position and rotation on
    // a rotation-only copier with position left on drags a leg bone onto the bone it only turns with -xlinka
    private static void ApplyCopyChannels(Components.Utility.CopyWorldTransform copier, DataTreeDictionary data)
    {
        bool? Holds(string name)
        {
            if (data.TryGetNode(name) is not DataTreeDictionary member)
                return null;
            var id = (member.TryGetNode("Data") as DataTreeValue)?.Value?.ToString();
            return !string.IsNullOrEmpty(id) && !IsNullId(id);
        }
        if ((Holds("_posDrive") ?? Holds("_targetPos")) is bool position)
            copier.CopyPosition.Value = position;
        if ((Holds("_rotDrive") ?? Holds("_targetRot")) is bool rotation)
            copier.CopyRotation.Value = rotation;
        if ((Holds("_scaleDrive") ?? Holds("_targetScl")) is bool scale)
            copier.CopyScale.Value = scale;
    }

    private static void ApplyGravityForce(ParticleForce force, DataTreeDictionary data)
    {
        if (data.TryGetNode("Gravity") is not DataTreeDictionary holder)
            return;
        if (holder.TryGetNode("Data") is not DataTreeValue value || value.Value == null)
            return;

        try
        {
            float gravity = Convert.ToSingle(value.Value);
            force.Force.Value = new float3(0f, -gravity, 0f);
        }
        catch
        {
            // not a number, keep the force
        }
    }

    private static void ApplyDynamicChain(SpringChain chain, DataTreeDictionary data,
        Action<object, string, IReadOnlyList<string>> queueReferenceList)
    {
        DataTreeNode? Read(string name) => (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data");
        if (Read("Bones") is DataTreeList bones)
        {
            var ids = new List<string>();
            foreach (var entry in bones.Children)
            {
                var record = entry as DataTreeDictionary;
                if (record?.TryGetNode("Data") is DataTreeDictionary nested)
                    record = nested;
                var boneSlot = record?.TryGetNode("BoneSlot") as DataTreeDictionary;
                var value = boneSlot?.TryGetNode("Data") ?? record?.TryGetNode("Data") ?? entry;
                if (value is DataTreeValue { Value: string id } && !IsNullId(id) && id.Length > 0)
                    ids.Add(id);
            }
            if (ids.Count > 0)
                queueReferenceList(chain.Bones, nameof(chain.Bones), ids);
        }
        if (Read("DynamicPlayerCollision") is DataTreeValue { Value: bool players })
            chain.CollideWithPlayers.Value = players;
        if (Read("IsGrabbable") is DataTreeValue { Value: bool grab })
            chain.AllowGrab.Value = grab;
        if (Read("IgnoreGrabOnFirstBone") is DataTreeValue { Value: bool ignoreFirst })
            chain.GrabFirstBone.Value = !ignoreFirst;
    }

    private static void ApplyViewOverride(LocalViewOverride view, DataTreeDictionary data, Func<Uri, Uri?> remapUrl)
    {
        // nullable package transforms become a value plus an enable flag
        // zero scale is a value not a missing override, it hides the wearers head but keeps its shadow -xlinka
        Apply("PositionOverride", typeof(float3), value => { view.PositionOverride.Value = (float3)value; view.HasPositionOverride.Value = true; });
        Apply("RotationOverride", typeof(floatQ), value => { view.RotationOverride.Value = (floatQ)value; view.HasRotationOverride.Value = true; });
        Apply("ScaleOverride", typeof(float3), value => { view.ScaleOverride.Value = (float3)value; view.HasScaleOverride.Value = true; });
        void Apply(string name, Type type, Action<object> set)
        {
            var node = (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data");
            if (node != null && TryConvert(node, type, out var value, remapUrl, name) && value != null)
                set(value);
        }
    }

    private static void Assign(
        ISyncMember member,
        DataTreeNode node,
        string name,
        string theirName,
        Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList,
        Func<Uri, Uri?> remapUrl)
    {
        // refs carry the target id, resolved once every component exists
        if (member is ISyncRef reference)
        {
            if (node is DataTreeValue { Value: string id } && id.Length > 0 && !IsNullId(id))
            {
                queueReference(reference, id);
                return;
            }

            // a LIST into a single ref is Materials -> Material, package holds a list and ours one
            // take the first entry, dropping it renders the mesh untextured
            if (node is DataTreeList single)
            {
                foreach (var first in single.Children)
                {
                    string? firstId = first switch
                    {
                        DataTreeDictionary d => (d.TryGetNode("Data") as DataTreeValue)?.Value?.ToString(),
                        DataTreeValue v => v.Value?.ToString(),
                        _ => null,
                    };
                    if (!string.IsNullOrEmpty(firstId) && !IsNullId(firstId))
                        queueReference(reference, firstId);
                    break;
                }
            }
            return;
        }

        if (node is DataTreeDictionary entries && ObjectDictionary(member.GetType()) is { } bag)
        {
            foreach (var entry in entries.Children)
            {
                if (!Enum.TryParse(bag.KeyType, entry.Key, ignoreCase: true, out var key) || key == null)
                    continue;

                var data = entry.Value is DataTreeDictionary holder ? holder.TryGetNode("Data") : entry.Value;
                if (data == null)
                    continue;

                object? slotForKey;
                try
                {
                    slotForKey = bag.GetOrAdd.Invoke(member, new[] { key });
                }
                catch
                {
                    continue;
                }

                if (slotForKey is ISyncRef keyed)
                {
                    if (data is DataTreeValue { Value: string id } && id.Length > 0 && !IsNullId(id))
                        queueReference(keyed, id);
                    continue;
                }

                // not a ref bag, so a keyed VALUE, same conversion as any member
                var property = slotForKey == null ? null : ValueProperty(slotForKey.GetType());
                if (property != null && TryConvert(data, property.PropertyType, out var keyedValue, remapUrl, theirName))
                    property.SetValue(slotForKey, keyedValue);
            }
            return;
        }

        // ref lists like renderer materials are member-shaped holders with one id each
        // text lists look the bloody same so SyncFieldList<string> is excluded or selector labels load as refs to
        // nothing and come out blank
        if (node is DataTreeList list && LooksLikeReferenceList(list) && member is not SyncFieldList<string>)
        {
            var ids = new List<string>(list.Count);
            bool any = false;
            foreach (var entry in list.Children)
            {
                string? id = entry switch
                {
                    DataTreeDictionary d => (d.TryGetNode("Data") as DataTreeValue)?.Value?.ToString(),
                    DataTreeValue v => v.Value?.ToString(),
                    _ => null,
                };
                // an empty entry keeps its place, skinned bones and materials pair with the mesh by position - xlinka
                bool real = !string.IsNullOrEmpty(id) && !IsNullId(id);
                ids.Add(real ? id! : EmptyEntry);
                any |= real;
            }
            if (any)
                queueReferenceList(member, name, ids);
            return;
        }

        var valueProperty = ValueProperty(member.GetType());
        if (valueProperty == null)
        {
            if (node is DataTreeList values)
                AssignValueList(member, values, remapUrl, theirName, queueReference, queueReferenceList);
            return;
        }

        // null text on a value component like a switch, selector, field or variable is a value, driven, shows
        // Text.NullFallback
        // an empty string shows nothing and a search box loses its "Search..." prompt. other text members keep the
        // default -xlinka
        if (node is DataTreeValue { Value: null } && valueProperty.PropertyType == typeof(string) && HoldsTextValue(member))
        {
            valueProperty.SetValue(member, null);
            return;
        }

        if (TryConvert(node, valueProperty.PropertyType, out var value, remapUrl, theirName))
            valueProperty.SetValue(member, value);
    }

    // true when the member is the Value of a component generic over its value type, text here
    private static bool HoldsTextValue(ISyncMember member)
    {
        if ((member as SyncElement)?.Parent is not { } owner || !owner.GetType().IsGenericType)
            return false;
        const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic;
        for (var type = owner.GetType(); type != null && type != typeof(object); type = type.BaseType)
        {
            foreach (var field in type.GetFields(Flags | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (!ReferenceEquals(field.GetValue(owner), member))
                    continue;
                return type.IsGenericType
                    && type.GetGenericTypeDefinition().GetField(field.Name, Flags | System.Reflection.BindingFlags.DeclaredOnly)?.FieldType.ContainsGenericParameters == true;
            }
        }
        return false;
    }

    // elements arrive member-shaped as { ID, Data }, unwrap each before converting to our element type
    private static void AssignValueList(ISyncMember member, DataTreeList list,
        Func<Uri, Uri?> remapUrl, string theirName, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList)
    {
        var found = ResolveValueListShape(member.GetType());
        if (found == null)
            return;
        var shape = found.Value;

        shape.Clear.Invoke(member, null);

        foreach (var entry in list.Children)
        {
            var element = shape.Add.Invoke(member, null);
            if (element == null)
                continue;

            var payload = entry is DataTreeDictionary holder ? holder.TryGetNode("Data") ?? entry : entry;
            var elementValue = ValueProperty(element.GetType());
            if (elementValue == null)
            {
                // record list, each entry is a record with its members beside its id
                if (payload is DataTreeDictionary record && RecordMembers(element.GetType()).Count > 0)
                    ApplyRecord(element, record, queueReference, queueReferenceList, remapUrl);
                continue;
            }
            if (TryConvert(payload, elementValue.PropertyType, out var converted, remapUrl, theirName))
                elementValue.SetValue(element, converted);
        }
    }

    private readonly struct ValueListShape
    {
        public readonly System.Reflection.MethodInfo Add;
        public readonly System.Reflection.MethodInfo Clear;
        public ValueListShape(System.Reflection.MethodInfo add, System.Reflection.MethodInfo clear)
        { Add = add; Clear = clear; }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, ValueListShape?> _valueListShapes = new();

    // cached per member TYPE, same reason as ValueProperty
    private static ValueListShape? ResolveValueListShape(Type memberType) =>
        _valueListShapes.GetOrAdd(memberType, static t =>
        {
            // parameterless Add() returning the new element, walked by hand since SyncFieldList<T>.Add(T) hides the
            // base Add()
            // reflection resolves a name at the first declaring level so GetMethod("Add", EmptyTypes) returns fucking
            // null here -xlinka
            System.Reflection.MethodInfo? add = null;
            System.Reflection.MethodInfo? clear = null;
            for (var level = t; level != null && (add == null || clear == null); level = level.BaseType)
            {
                const System.Reflection.BindingFlags flags =
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.DeclaredOnly;
                foreach (var method in level.GetMethods(flags))
                {
                    if (method.GetParameters().Length != 0)
                        continue;
                    if (add == null && method.Name == "Add" && method.ReturnType != typeof(void))
                        add = method;
                    else if (clear == null && method.Name == "Clear")
                        clear = method;
                }
            }
            if (add == null || clear == null)
                return null;
            return new ValueListShape(add, clear);
        });

    // one reflection lookup per member TYPE, not per member per component
    // an import touches thousands of members and GetProperty is slow as shit, uncached it stalls the frame on an
    // avatar import -xlinka
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, System.Reflection.PropertyInfo?> _valueProperties = new();

    private static System.Reflection.PropertyInfo? ValueProperty(Type memberType) =>
        _valueProperties.GetOrAdd(memberType, static t =>
        {
            if (!t.IsGenericType)
                return null;
            var property = t.GetProperty("Value");
            return property != null && property.CanWrite ? property : null;
        });

    private readonly struct DictionaryShape
    {
        public readonly Type KeyType;
        public readonly System.Reflection.MethodInfo GetOrAdd;

        public DictionaryShape(Type keyType, System.Reflection.MethodInfo getOrAdd)
        {
            KeyType = keyType;
            GetOrAdd = getOrAdd;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, DictionaryShape?> _objectDictionaries = new();

    // only SyncObjectDictionary with an ENUM key, the rest goes to the paths below
    // a string-keyed bag has no fixed vocabulary to translate against, guessing one silently mis-assigns members
    private static DictionaryShape? ObjectDictionary(Type memberType) =>
        _objectDictionaries.GetOrAdd(memberType, static t =>
        {
            for (var walk = t; walk != null; walk = walk.BaseType)
            {
                if (!walk.IsGenericType || walk.GetGenericTypeDefinition() != typeof(SyncObjectDictionary<,>))
                    continue;

                var keyType = walk.GetGenericArguments()[0];
                if (!keyType.IsEnum)
                    return null;

                var getOrAdd = t.GetMethod("GetOrAdd", new[] { keyType });
                return getOrAdd == null ? null : new DictionaryShape(keyType, getOrAdd);
            }
            return null;
        });

    // the first entry that holds anything decides, a list can open on empty ones
    private static bool LooksLikeReferenceList(DataTreeList list)
    {
        foreach (var entry in list.Children)
        {
            if (entry is DataTreeDictionary d && d.TryGetNode("Data") is DataTreeValue { Value: null })
                continue;
            return entry is DataTreeDictionary held && held.TryGetNode("Data") is DataTreeValue { Value: string };
        }
        return false;
    }

    // stands in for an empty entry of a reference list so the ones after it keep their index
    public const string EmptyEntry = "00000000-0000-0000-0000-000000000000";

    // a cleared ref is written as an all-zero id
    public static bool IsNullId(string id)
    {
        foreach (char c in id)
        {
            if (c != '0' && c != '-')
                return false;
        }
        return true;
    }

    // an enum value renamed here still answers to its old names - xlinka
    private static bool EnumByOldName(Type target, string name, out object? value)
    {
        foreach (var field in target.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            foreach (OldNameAttribute old in field.GetCustomAttributes(typeof(OldNameAttribute), false))
            {
                foreach (var oldName in old.OldNames)
                {
                    if (string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = field.GetValue(null);
                        return true;
                    }
                }
            }
        }
        value = null;
        return false;
    }

    private static bool TryConvert(DataTreeNode node, Type target, out object? value, Func<Uri, Uri?> remapUrl,
        string theirMemberName)
    {
        value = null;

        target = Nullable.GetUnderlyingType(target) ?? target;

        if (target.IsEnum)
        {
            if (node is not DataTreeValue { Value: string enumName } || enumName.Length == 0)
                return false;

            // a package member can land on two of our enums like BlendMode and AlphaMode on toon, try translated,
            // else original -xlinka
            if (EnumValueAliases.TryGetValue(theirMemberName, out var valueMap)
                && valueMap.TryGetValue(enumName, out var translated)
                && Enum.TryParse(target, translated, ignoreCase: true, out var aliased))
            {
                value = aliased;
                return true;
            }

            if (Enum.TryParse(target, enumName, ignoreCase: true, out var parsed))
            {
                value = parsed;
                return true;
            }
            return EnumByOldName(target, enumName, out value);
        }

        if (node is DataTreeValue scalar)
        {
            if (scalar.Value == null)
                return false;

            try
            {
                if (target == typeof(string)) { value = PackageTextMarkup.Translate(scalar.Value.ToString() ?? string.Empty); return true; }
                if (target == typeof(bool)) { value = Convert.ToBoolean(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(float)) { value = Convert.ToSingle(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(double)) { value = Convert.ToDouble(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(int)) { value = Convert.ToInt32(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(long)) { value = Convert.ToInt64(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(byte)) { value = Convert.ToByte(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(sbyte)) { value = Convert.ToSByte(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(short)) { value = Convert.ToInt16(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(ushort)) { value = Convert.ToUInt16(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(uint)) { value = Convert.ToUInt32(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(ulong)) { value = Convert.ToUInt64(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(decimal)) { value = Convert.ToDecimal(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(char)) { value = Convert.ToChar(scalar.Value, CultureInfo.InvariantCulture); return true; }
                if (target == typeof(Uri) && scalar.Value is string)
                {
                    // package urls point at package storage, dead once the file closes. swap for the local asset
                    // written during conversion
                    // no local copy = leave the member alone, dont store a dead address
                    var original = scalar.ExtractUrl();
                    value = original == null ? null : remapUrl(original);
                    return value != null;
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        if (target == typeof(SphericalHarmonicsL2))
            return TryHarmonics(node, out value);

        // reflection swaps the low and high Z corners - xlinka
        if (target == typeof(BoundingBox) && node is DataTreeDictionary corners
            && corners.TryGetNode("Min") is DataTreeList low && corners.TryGetNode("Max") is DataTreeList high
            && ReadNumbers(low) is { Length: >= 3 } a && ReadNumbers(high) is { Length: >= 3 } b)
        {
            value = new BoundingBox(new float3(a[0], a[1], -b[2]), new float3(b[0], b[1], -a[2]));
            return true;
        }

        // corner and size by name, y counts up from the bottom in both so nothing flips
        if (target == typeof(Rect) && node is DataTreeDictionary box
            && RectPart(box, "X") is { } rx && RectPart(box, "Y") is { } ry
            && RectPart(box, "Width") is { } rw && RectPart(box, "Height") is { } rh)
        {
            value = new Rect(rx, ry, rw, rh);
            return true;
        }

        // four rows of four. stays in package space, only package graphs keep one
        if (target == typeof(float4x4) && node is DataTreeList { Count: 4 } rows)
        {
            var m = new float[4][];
            for (int r = 0; r < 4; r++)
            {
                var row = rows[r] is DataTreeDictionary held ? held.TryGetNode("Data") : rows[r];
                m[r] = row is DataTreeList entries ? ReadNumbers(entries) : Array.Empty<float>();
                if (m[r].Length < 4)
                    return false;
            }
            value = new float4x4(new float4(m[0][0], m[1][0], m[2][0], m[3][0]), new float4(m[0][1], m[1][1], m[2][1], m[3][1]),
                new float4(m[0][2], m[1][2], m[2][2], m[3][2]), new float4(m[0][3], m[1][3], m[2][3], m[3][3]));
            return true;
        }

        // vectors and colours are number arrays, a trailing non-numeric entry is ignored
        if (node is DataTreeList numbers)
        {
            var parts = ReadNumbers(numbers);
            // our colours are sRGB. Linear package colour converts on the curve below 1, a channel of 1 or more stays
            // as is
            // the packages renderer reads those as sRGB, fuck knows why. up the curve the sky and ambient came out
            // 2.57 times too dark -xlinka
            if ((target == typeof(color) || target == typeof(colorHDR)) && parts.Length >= 3 && IsLinearProfile(numbers))
            {
                for (int i = 0; i < 3; i++)
                {
                    if (System.Math.Abs(parts[i]) < 1f)
                        parts[i] = parts[i] < 0f ? -ColorSpace.LinearToGamma(-parts[i]) : ColorSpace.LinearToGamma(parts[i]);
                }
            }
            if (!TryBuildVector(parts, target, out value))
                return false;
            if (value is floatQ rotation)
                value = PackageHandedness.Rotation(rotation);
            else if (value is float3 vector)
                value = PackageHandedness.Member(theirMemberName, vector);
            return true;
        }

        return false;
    }

    private static float? RectPart(DataTreeDictionary box, string name)
        => box.TryGetNode(name) is DataTreeValue { Value: IConvertible part } && part is not string and not bool
            ? Convert.ToSingle(part, CultureInfo.InvariantCulture) : null;

    private static bool IsLinearProfile(DataTreeList list)
    {
        foreach (var entry in list.Children)
        {
            if (entry is DataTreeValue { Value: string profile })
                return profile == "Linear";
        }
        return false;
    }

    public static float[] ReadNumbers(DataTreeList list)
    {
        var values = new List<float>(list.Count);
        foreach (var entry in list.Children)
        {
            if (entry is not DataTreeValue { Value: not null } v)
                continue;
            try
            {
                // colours carry their profile name as a trailing string, stop there, don't fail
                if (v.Value is string)
                    break;
                values.Add(Convert.ToSingle(v.Value, CultureInfo.InvariantCulture));
            }
            catch
            {
                break;
            }
        }
        return values.ToArray();
    }

    private static bool TryBuildVector(float[] p, Type target, out object? value)
    {
        value = null;
        if (p.Length == 0)
            return false;

        if (target == typeof(float2) && p.Length >= 2) { value = new float2(p[0], p[1]); return true; }
        if (target == typeof(float3) && p.Length >= 3) { value = new float3(p[0], p[1], p[2]); return true; }
        if (target == typeof(float4) && p.Length >= 4) { value = new float4(p[0], p[1], p[2], p[3]); return true; }
        if (target == typeof(floatQ) && p.Length >= 4) { value = new floatQ(p[0], p[1], p[2], p[3]); return true; }
        if (target == typeof(color) && p.Length >= 3) { value = new color(p[0], p[1], p[2], p.Length > 3 ? p[3] : 1f); return true; }
        if (target == typeof(colorHDR) && p.Length >= 3) { value = new colorHDR(p[0], p[1], p[2], p.Length > 3 ? p[3] : 1f); return true; }
        if (target == typeof(int2) && p.Length >= 2) { value = new int2(Whole(p[0]), Whole(p[1])); return true; }
        if (target == typeof(int3) && p.Length >= 3) { value = new int3(Whole(p[0]), Whole(p[1]), Whole(p[2])); return true; }
        if (target == typeof(int4) && p.Length >= 4) { value = new int4(Whole(p[0]), Whole(p[1]), Whole(p[2]), Whole(p[3])); return true; }
        if (target == typeof(bool2) && p.Length >= 2) { value = new bool2(p[0] != 0f, p[1] != 0f); return true; }
        if (target == typeof(bool3) && p.Length >= 3) { value = new bool3(p[0] != 0f, p[1] != 0f, p[2] != 0f); return true; }
        if (target == typeof(bool4) && p.Length >= 4) { value = new bool4(p[0] != 0f, p[1] != 0f, p[2] != 0f, p[3] != 0f); return true; }

        return false;
    }

    public static float[]? ReadNumberArray(DataTreeDictionary node, string member)
    {
        if (node.TryGetNode(member) is not DataTreeDictionary holder)
            return null;
        if (holder.TryGetNode("Data") is not DataTreeList list)
            return null;
        var parts = ReadNumbers(list);
        return parts.Length > 0 ? parts : null;
    }
}
