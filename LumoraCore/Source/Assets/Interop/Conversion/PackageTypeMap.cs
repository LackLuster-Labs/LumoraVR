// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Assets.Interop;

public enum PackageTypeFate
{
    // we have a component for the same job, the instance gets rebuilt
    Mapped,
    // not attached as components. visual scripting nodes become scripts via PackageNodeGraphs, the rest is plumbing
    // read elsewhere or carrying nothing
    // not counted as conversion losses, what a graph couldnt carry is reported with the scripts -xlinka
    Stripped,
    // licensed third-party IK, not included, our own solver stands in at the rig level
    ForeignIK,
    // materials and shaders, parameters survive but the shader program doesnt
    Shader,
    Unsupported,
}

// names arrive as "[AssemblyName]Namespace.TypeName", generics inline, nested types after a '+' -xlinka
public static partial class PackageTypeMap
{
    static PackageTypeMap()
    {
        AliasesK1(Aliases);
        AliasesK2(Aliases);
        AliasesK3(Aliases);
        AliasesK4(Aliases);
        AliasesK5(Aliases);
        AliasesK6(Aliases);
        AliasesK7(Aliases);
        AliasesK8(Aliases);
        AliasesK9(Aliases);
        AliasesK10(Aliases);
        AliasesK11(Aliases);
        AliasesRendering(Aliases);
        AliasesUi(Aliases);
        AliasesMats(Aliases);
        AliasesFace(Aliases);
        AliasesNames(Aliases);
    }

    static partial void AliasesK1(Dictionary<string, string> aliases);
    static partial void AliasesK2(Dictionary<string, string> aliases);
    static partial void AliasesK3(Dictionary<string, string> aliases);
    static partial void AliasesK4(Dictionary<string, string> aliases);
    static partial void AliasesK5(Dictionary<string, string> aliases);
    static partial void AliasesK6(Dictionary<string, string> aliases);
    static partial void AliasesK7(Dictionary<string, string> aliases);
    static partial void AliasesK8(Dictionary<string, string> aliases);
    static partial void AliasesK9(Dictionary<string, string> aliases);
    static partial void AliasesK10(Dictionary<string, string> aliases);
    static partial void AliasesK11(Dictionary<string, string> aliases);
    static partial void AliasesRendering(Dictionary<string, string> aliases);
    static partial void AliasesUi(Dictionary<string, string> aliases);
    static partial void AliasesFace(Dictionary<string, string> aliases);
    static partial void AliasesNames(Dictionary<string, string> aliases);

    private static readonly HashSet<string> Carried = new(StringComparer.Ordinal) { "AvatarToolAnchor", "FileMetadata", "StaticBinary" };
    private static readonly HashSet<string> JoinsGraphs = new(StringComparer.Ordinal);

    // retired serialized types load empty - xlinka
    private static readonly HashSet<string> Retired = new(StringComparer.Ordinal) { "SettingSync" };

    // a generic variant that maps to a different component than the rest of its family, keyed by simple name with
    // package args like "ButtonValueSet<int2>"
    // for value types we keep in parts
    private static readonly Dictionary<string, Type> ClosedAliases = new(StringComparer.Ordinal);

    // renamed types, left side is the package simple name
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        // aliases need real target types
        // dual sided uses separate textures per side and cannot represent one surface lit both ways
        // PositionAtUser only follows the user root containing it - xlinka
        ["PositionAtUser"] = "PlaceAtUser",
        // PARTICLES. only the name differs, checked field by field -xlinka
        ["TextureSheetAnimator"] = "ParticleFlipbook",
        ["RibbonFollowerColorRangeInitializer"] = "ParticleTrailColorRangeInitializer",
        ["RibbonFollowerWidthRangeInitializer"] = "ParticleTrailWidthRangeInitializer",
        // gravity IS a linear force pointing down. the stored float becomes our vector in PackageMemberMapper, that's
        // the only reason this alias works
        ["GravityForce"] = "ParticleForce",
        ["SizeMultiplierByVelocity"] = "ParticleSizeBySpeed",
        ["SizeModifier"] = "ParticleSizeModifier",
        ["SizeOffsetByVelocity"] = "ParticleSizeOffsetBySpeed",
        // ParticlePivotBySpeed owns both the velocity offset and its application - xlinka
        ["PivotFromVelocityMagnitude"] = "ParticlePivotBySpeed",
        ["UniformSizeConstantInitializer"] = "ParticleUniformSizeInitializer",
        ["SpeedConstantInitializer"] = "ParticleSpeedInitializer",
        // StartSize and EndSize, same names, both float3
        ["SizeOverLifetimeStartEnd"] = "ParticleSizeOverLifetime",
        // StartColor and EndColor, same names
        ["ColorOverLifetimeStartEnd"] = "ParticleColorOverLifetime",
        // MinValue and MaxValue land on MinSize and MaxSize through the initializer ranges
        ["SizeRangeInitializer"] = "ParticleSizeRangeInitializer",
        // Force, Mode and the distance clamps keep their names and modes
        ["RadialForce"] = "ParticleRadialForce",

        ["AvatarPoseNode"] = "AvatarPoseDriver",
        ["AvatarRoot"] = "AvatarForm",
        ["BipedRig"] = "HumanoidRig",
        // equip builds AvatarIK from the restored pose
        // aliasing imported IK targets would apply the eye-to-bone offset twice - xlinka
        ["RenderTransformOverride"] = "LocalViewOverride",

        // asset providers, package names the concrete asset and ours the provider role
        ["StaticTexture2D"] = "ImageProvider",
        ["StaticMesh"] = "MeshProvider",
        ["StaticFont"] = "FontProvider",
        // levels by screen height in the package, by distance here, converted in FinishLodGroups
        ["LODGroup"] = "LodGroup",
        ["HSV_Material"] = "ScreenHSVMaterial",
        ["LUT_Material"] = "ScreenLUTMaterial",
        // main font plus fallbacks, same as ours. files are read off the fonts it names
        ["FontChain"] = "FontProvider",
        ["StaticSprite"] = "SpriteProvider",

        // variables, ours drop the "Dynamic" prefix and call the container a scope
        ["ValueField"] = "ValueHolder",
        ["ReferenceField"] = "ReferenceHolder",
        ["TouchButton"] = "TouchPad",
        ["BooleanValueDriver"] = "BoolToValue",
        ["ValueGradientDriver"] = "ValueGradient",

        ["DynamicVariableSpace"] = "VariableScope",
        ["DynamicValueVariable"] = "ValueVariable",
        ["DynamicReferenceVariable"] = "ReferenceVariable",
        ["DynamicField"] = "FieldVariable",
        ["DynamicTypeVariable"] = "TypeVariable",
        ["DynamicValueVariableDriver"] = "ValueVariableDriver",
        ["DynamicReferenceVariableDriver"] = "ReferenceVariableDriver",

        // cloud values, their paths move under the importers account after import in PackageCloudPaths
        ["CloudValueVariable"] = "CloudValue",
        ["CloudValueVariableDriver"] = "CloudValueDriver",
        ["ActiveUserCloudValueVariable"] = "WearerCloudValue",
        // ours writes on load and on spawn alike, the package's separate paste switch has nothing to land on
        ["DynamicValueVariableReset"] = "ValueVariableReset",
        ["DynamicReferenceVariableReset"] = "ReferenceVariableReset",

        ["ValueCopy"] = "CopyValue",
        ["ReferenceCopy"] = "CopyReference",
        ["ReferenceEqualityDriver"] = "ReferenceEquals",
        ["AssetLoader"] = "AssetHolder",
        // stepping press, ours with the range always on, see ApplyK3
        ["ButtonValueShift"] = "PressShiftValue",

        // press actions driven by whatever button is on the slot, ours carry a Press prefix
        ["ButtonToggle"] = "PressToggle",
        ["ButtonValueSet"] = "PressSetValue",
        ["ButtonReferenceSet"] = "PressSetReference",
        ["ButtonValueCycle"] = "PressCycleValue",
        ["ButtonReferenceCycle"] = "PressCycleReference",

        // the asset driver names the asset, ours the provider
        ["ValueEqualityDriver"] = "ValueEquals",
        ["MultiBoolConditionDriver"] = "AnyAllBools",
        ["BooleanReferenceDriver"] = "BoolToReference",
        ["BooleanAssetDriver"] = "BoolToReference",
        ["ValueOptionDescriptionDriver"] = "ValueCaption",
        ["ReferenceOptionDescriptionDriver"] = "ReferenceCaption",

        ["DefaultUserScale"] = "AvatarScale",

        ["TeleportLocomotion"] = "BlinkLocomotion",

        ["AvatarAnchor"] = "Seat",
        ["AvatarAnchorLocomotionRelease"] = "SeatReleaseOnMove",

        // the package keeps an entry's target ring on a separate component, ours keeps it on the entry, filled in
        // after the build
        ["ContextMenuItemSource"] = "ContextMenuEntry",
        ["RootContextMenuItem"] = "ContextMenuPin",

        // aliases need existing component types or import loses a resolvable component - xlinka
        ["ColorRangeInitializer"] = "ParticleColorRangeInitializer",
        ["LifetimeRangeInitializer"] = "ParticleLifetimeRangeInitializer",
        ["SpeedRangeInitializer"] = "ParticleSpeedRangeInitializer",
        ["RotationRangeInitializer"] = "ParticleRotationRangeInitializer",
        ["Rotation3DEulerRangeInitializer"] = "ParticleRotation3DRangeInitializer",
        ["AngularVelocityRangeInitializer"] = "ParticleAngularVelocityRangeInitializer",
        ["AngularVelocity3DRangeInitializer"] = "ParticleAngularVelocity3DRangeInitializer",
        ["UniformSizeRangeInitializer"] = "ParticleUniformSizeRangeInitializer",

        // trail initializers, same shape, prefixed
        ["TrailColorRangeInitializer"] = "ParticleTrailColorRangeInitializer",
        ["TrailWidthRangeInitializer"] = "ParticleTrailWidthRangeInitializer",
        ["TrailLifetimeRangeInitializer"] = "ParticleTrailLifetimeRangeInitializer",
        ["TrailLifetimeFromSizeInitializer"] = "ParticleTrailLifetimeFromSizeInitializer",

        // package "Module" suffix dropped
        ["ParticleLightsModule"] = "ParticleLights",
        ["ParticleTrailsModule"] = "ParticleTrails",
        ["ParticleRibbonsModule"] = "ParticleRibbons",

        ["OrientByVelocity"] = "ParticleOrientByVelocity",
        ["AlphaOverLifetimeLinearGradient"] = "ParticleAlphaOverLifetime",
        ["ColorOverLifetimeLinearGradient"] = "ParticleColorOverLifetime",

        ["ColorConstantInitializer"] = "ParticleColorInitializer",
        ["LifetimeConstantInitializer"] = "ParticleLifetimeInitializer",
        ["Rotation3DConstantInitializer"] = "ParticleRotation3DInitializer",
    };

    private static readonly HashSet<string> UserspaceConflicts = new(StringComparer.Ordinal)
    {
        "InteractionLaser",
    };

    public static bool ConflictsWithUserspace(string simpleName) =>
        simpleName.Length > 0 && UserspaceConflicts.Contains(simpleName);

    private static readonly HashSet<string> GeneratedOrphanSlots = new(StringComparer.Ordinal)
    {
        "Voice Range Visual",
    };

    private static readonly HashSet<string> ParticlePlumbing = new(StringComparer.Ordinal)
    {
        // the style holds a package system's modules and renderer, read, not attached
        "ParticleStyle",
        // integrators, our simulation does this itself
        "PositionSimulatorModule",
        "RotationSimulatorModule",
        // storage half of the pivot pair, ParticlePivotBySpeed does the apply
        // with no driver its buffer is all zeroes and offsets nothing, dropping it loses nothing
        "PivotModule",
        // renderers, WireParticleLook reads mesh, material and texture off these directly
        "BillboardParticleRenderer",
        "MeshParticleRenderer",
        "LegacyRendererSwitcher",
        // no stand-in needed, a system with no mesh and no texture already draws nothing
        "NullParticleRenderer",
    };

    private static bool IsParticlePlumbing(string simple)
    {
        if (ParticlePlumbing.Contains(simple))
            return true;
        return (simple.StartsWith("Legacy", StringComparison.Ordinal) && !Aliases.ContainsKey(simple))
            || simple.EndsWith("+LegacyDirectionConverter", StringComparison.Ordinal);
    }

    public static bool IsGeneratedOrphanSlot(string slotName) =>
        slotName.Length > 0 && GeneratedOrphanSlots.Contains(slotName);

    private static readonly string[] SuppliedByUsFragments =
    {
        "nameplate",
        "name badge",
        "nametag",
        "name tag",
    };

    public static bool IsSuppliedByUs(string slotName)
    {
        if (slotName.Length == 0)
            return false;
        foreach (var fragment in SuppliedByUsFragments)
        {
            if (slotName.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // markers for a whole subsystem, not one component
    private const string VisualScriptingMarker = "ProtoFlux";
    private const string ForeignIkMarker = "FinalIK";

    public readonly struct Resolution
    {
        public readonly PackageTypeFate Fate;
        public readonly string SimpleName;
        public readonly Type? Target;

        public Resolution(PackageTypeFate fate, string simpleName, Type? target)
        {
            Fate = fate;
            SimpleName = simpleName;
            Target = target;
        }
    }

    // the tool that edits graphs has the same prefix as the nodes it edits
    private static bool IsGraphType(string encodedName, string simple) => simple != "ProtoFluxTool"
        && encodedName.Contains(VisualScriptingMarker, StringComparison.Ordinal);

    public static bool IsVisualScripting(string encodedName)
    {
        string simple = SimpleName(encodedName);
        return IsGraphType(encodedName, simple) || JoinsGraphs.Contains(simple);
    }

    public static Resolution Resolve(string encodedName)
    {
        if (string.IsNullOrWhiteSpace(encodedName))
            return new Resolution(PackageTypeFate.Unsupported, string.Empty, null);
        encodedName = AngleForm(encodedName);

        string simple = SimpleName(encodedName);
        if (IsGraphType(encodedName, simple))
            return new Resolution(PackageTypeFate.Stripped, simple, null);

        if (encodedName.Contains(ForeignIkMarker, StringComparison.Ordinal))
            return new Resolution(PackageTypeFate.ForeignIK, simple, null);

        if (Carried.Contains(simple) || JoinsGraphs.Contains(simple) || Retired.Contains(simple))
            return new Resolution(PackageTypeFate.Stripped, simple, null);
        if (simple == "ContextMenuSubmenu")
            return new Resolution(PackageTypeFate.Stripped, simple, null);
        // on a locomotions slot these are settings, ours are the users body, walk reads pace from it after build
        // anywhere else its a physics body and becomes a rigid body there, PackageObjectImporter.CharacterAsBody
        if (simple == "CharacterController")
            return new Resolution(PackageTypeFate.Stripped, simple, null);
        if (simple == "AvatarUserViewHeadOverride")
            return new Resolution(PackageTypeFate.Stripped, simple, null);

        // PARTICLE PLUMBING THAT CARRIES NOTHING ACROSS, so its a strip not a loss -xlinka
        if (IsParticlePlumbing(simple))
            return new Resolution(PackageTypeFate.Stripped, simple, null);
        if (simple.Length == 0)
            return new Resolution(PackageTypeFate.Unsupported, simple, null);
        if (ClosedAliases.Count > 0 && encodedName.Contains('<')
            && ClosedAliases.TryGetValue(simple + "<" + string.Join(",", GenericArguments(encodedName)) + ">", out var closedAlias))
            return new Resolution(PackageTypeFate.Mapped, simple, closedAlias);

        // two kinds share the name: the canvas slider is generic, the plain one drags its own slot about in world space
        // and lands as a grabbable that goes home to its parent, or a one-axis slide, picked per instance on attach
        if (simple == "Slider" && !encodedName.Contains('<') && !encodedName.Contains(".UIX.", StringComparison.Ordinal))
            return new Resolution(PackageTypeFate.Mapped, simple, typeof(Components.Grabbable));

        string candidate = Aliases.TryGetValue(simple, out var alias) ? alias : simple;
        var target = FindType(SimpleName(candidate));
        if (target != null)
        {
            // generic resolves to its open definition, close it with the packages arguments like ValueVariable<bool>
            // left open it throws "ContainsGenericParameters is true" and gets skipped, hundreds of the fuckers per avatar -xlinka
            if (target.ContainsGenericParameters)
            {
                var arguments = GenericArguments(encodedName, raw: true);
                if (arguments.Count == 0)
                    arguments = GenericArguments(candidate, raw: true);
                target = Close(target, arguments, TakesProviders.Contains(simple), TakesRawIds.Contains(simple));
                if (target == null)
                    return new Resolution(PackageTypeFate.Unsupported, simple, null);
            }
            return new Resolution(PackageTypeFate.Mapped, simple, target);
        }

        if (LooksLikeShader(simple))
            return new Resolution(PackageTypeFate.Shader, simple, null);

        return new Resolution(PackageTypeFate.Unsupported, simple, null);
    }

    // package value-type names for primitives used as generic arguments
    private static readonly Dictionary<string, Type> ValueTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bool"] = typeof(bool),
        ["byte"] = typeof(byte),
        ["sbyte"] = typeof(sbyte),
        ["short"] = typeof(short),
        ["ushort"] = typeof(ushort),
        ["int"] = typeof(int),
        ["uint"] = typeof(uint),
        ["long"] = typeof(long),
        ["ulong"] = typeof(ulong),
        ["float"] = typeof(float),
        ["double"] = typeof(double),
        ["string"] = typeof(string),
        ["float2"] = typeof(Math.float2),
        ["float3"] = typeof(Math.float3),
        ["float4"] = typeof(Math.float4),
        ["floatQ"] = typeof(Math.floatQ),
        ["color"] = typeof(Math.color),
        ["colorX"] = typeof(Math.colorHDR),
        ["colorHDR"] = typeof(Math.colorHDR),
        ["ColorProfile"] = typeof(Math.ColorProfile),
        ["Uri"] = typeof(Uri),
        ["float3x3"] = typeof(Math.float3x3),
        ["float4x4"] = typeof(Math.float4x4),
        ["int2"] = typeof(Math.int2),
        ["int3"] = typeof(Math.int3),
        ["int4"] = typeof(Math.int4),
        ["bool2"] = typeof(Math.bool2),
        ["bool3"] = typeof(Math.bool3),
        ["bool4"] = typeof(Math.bool4),
        ["float2x2"] = typeof(Math.float2x2),
        ["Rect"] = typeof(Math.Rect),
        ["char"] = typeof(char),
        ["decimal"] = typeof(decimal),
        ["DateTime"] = typeof(DateTime),
        // nine coefficients, package stores colours and ours plain linear RGB, see PackageMemberMapper
        ["SphericalHarmonicsL2"] = typeof(Math.SphericalHarmonicsL2),
        // coders and value components hold one, stored as Min and Max, see PackageMemberMapper
        ["BoundingBox"] = typeof(Math.BoundingBox),
        // runtime type names older saves use for the same primitives, see AngleForm
        // the rest match the lowercase names above, the table is case-insensitive
        ["Boolean"] = typeof(bool),
        ["Single"] = typeof(float),
        ["Int16"] = typeof(short),
        ["UInt16"] = typeof(ushort),
        ["Int32"] = typeof(int),
        ["UInt32"] = typeof(uint),
        ["Int64"] = typeof(long),
        ["UInt64"] = typeof(ulong),
    };

    // copies that move a raw id between two refs. only a copy keeps no id of its own, so nothing stale gets saved
    // anything storing an id field writes the live number, which a load reallocates
    private static readonly HashSet<string> TakesRawIds = new(StringComparer.Ordinal) { "ValueCopy" };

    // package types whose argument is an asset, ours take its provider
    private static readonly HashSet<string> TakesProviders = new(StringComparer.Ordinal) { "BooleanAssetDriver", "AssetMultiplexer" };

    private static Type? Close(Type openType, IReadOnlyList<string> arguments, bool providers, bool rawIds = false)
    {
        var parameters = openType.GetGenericArguments();
        if (arguments.Count != parameters.Length)
            return null;

        // a ReferenceVariable over any list or array lands on the list variable, the one type graphs read lists
        // through. its Reference field then takes whichever list our member turned out to be -xlinka
        if (openType == typeof(Components.Variables.ReferenceVariable<>) && HoldsList(arguments[0]))
            return typeof(Components.Variables.ReferenceVariable<Networking.Sync.ISyncList>);

        var resolved = new Type[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            var argument = rawIds && SimpleName(arguments[i]) == "RefID" ? typeof(RefID) : Argument(arguments[i], providers);
            if (argument == null)
                return null;
            resolved[i] = argument;
        }

        try
        {
            var closed = openType.MakeGenericType(resolved);
            // unsatisfied constraints throw here, not at construction
            return closed.ContainsGenericParameters ? null : closed;
        }
        catch
        {
            return null;
        }
    }

    // any synced list or array by its name, SyncFieldList, SyncRefList, SyncArray and the like -xlinka
    private static bool HoldsList(string raw)
    {
        string simple = SimpleName(raw);
        return simple.StartsWith("Sync", StringComparison.Ordinal)
            && (simple.EndsWith("List", StringComparison.Ordinal) || simple.EndsWith("Array", StringComparison.Ordinal));
    }

    // one package type argument, a value, component, slot or user, or an asset provider named by our asset type
    private static Type? Argument(string raw, bool provider)
    {
        string simple = SimpleName(raw);
        if (provider)
            return AssetType(simple) is { } asset ? typeof(IAssetProvider<>).MakeGenericType(asset) : null;
        if (ValueTypes.TryGetValue(simple, out var valueType))
            return valueType;
        if (simple == "IAssetProvider")
            return GenericArguments(raw, raw: true) is { Count: 1 } inner && AssetType(SimpleName(inner[0])) is { } held
                ? typeof(IAssetProvider<>).MakeGenericType(held) : ArgumentK3(raw, simple);
        if (simple == "Slot")
            return typeof(Slot);
        if (simple == "User")
            return typeof(User);
        if (MemberArgument(raw, simple) is { } member)
            return member;
        // a generic component argument gets closed over its own args, otherwise it stays open and the outer type can't close
        if (FindType(simple) is { } found)
            return found.ContainsGenericParameters ? Close(found, GenericArguments(raw, raw: true), false) : found;
        return ArgumentK3(raw, simple) ?? ArgumentUi(raw, simple);
    }

    private static Type? AssetType(string name) => name switch
    {
        "Material" => typeof(MaterialAsset),
        "ITexture2D" or "Texture2D" or "ITexture" => typeof(TextureAsset),
        "Texture3D" => typeof(VolumeTextureAsset),
        "VideoTexture" => typeof(VideoTexture),
        "AudioClip" => typeof(AudioClip),
        "Animation" => typeof(AnimationAsset),
        // package font is one face, ours is the FontSet a text draws with, which its provider gives
        "Font" or "FontSet" => typeof(FontSet),
        _ => null,
    };

    // field arguments must retain their value type so indirect references still connect - xlinka
    private static Type? MemberArgument(string raw, string simple)
    {
        switch (simple)
        {
            // IDestroyable maps to IWorldElement here, which takes members too
            case "IDestroyable" or "IWorldElement":
                return typeof(IWorldElement);
            // seats and grabbables are components here like the transport targets in ArgumentUi
            // neither of our interfaces is a world element a ref could hold
            case "IAvatarAnchor" or "IGrabbable":
                return typeof(Component);
            // a tool is our equippable tool, so a tool variable reads as the script tool type
            case "ITool":
                return typeof(Components.Interaction.ToolItem);
        }
        var inner = GenericArguments(raw, raw: true);
        // bare IField, any type
        if (simple == "IField" && inner.Count == 0)
            return typeof(IField);
        if (inner.Count != 1)
            return null;
        switch (simple)
        {
            case "SyncRef" or "SyncRefList":
                {
                    var held = Argument(inner[0], provider: false);
                    if (held == null || held.IsValueType || !typeof(IWorldElement).IsAssignableFrom(held))
                        return null;
                    return (simple == "SyncRef" ? typeof(SyncRef<>) : typeof(SyncRefList<>)).MakeGenericType(held);
                }
            case "Sync":
                {
                    var held = Argument(inner[0], provider: false);
                    return held != null && (held.IsValueType || held == typeof(string) || held == typeof(Uri))
                        ? typeof(IField<>).MakeGenericType(held) : null;
                }
            case "AssetRef":
                return AssetType(SimpleName(inner[0])) is { } asset ? typeof(AssetRef<>).MakeGenericType(asset) : null;
        }
        return null;
    }

    private static bool LooksLikeShader(string simple) =>
        simple.EndsWith("Material", StringComparison.Ordinal)
        || simple.StartsWith("PBS", StringComparison.Ordinal)
        || simple.Contains("Shader", StringComparison.Ordinal);

    private static Dictionary<string, Type>? _componentsByName;
    private static readonly object _indexLock = new();

    private static Dictionary<string, Type> ComponentIndex
    {
        get
        {
            lock (_indexLock)
            {
                if (_componentsByName != null)
                    return _componentsByName;

                var index = new Dictionary<string, Type>(StringComparer.Ordinal);
                var componentBase = typeof(Component);
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var name = assembly.GetName().Name;
                    if (name == null || !name.StartsWith("Lumora", StringComparison.Ordinal))
                        continue;

                    Type[] types;
                    try { types = assembly.GetTypes(); }
                    catch (System.Reflection.ReflectionTypeLoadException ex)
                    {
                        types = Array.ConvertAll(
                            Array.FindAll(ex.Types, t => t != null), t => t!);
                    }

                    foreach (var type in types)
                    {
                        if (type == null || type.IsAbstract || !componentBase.IsAssignableFrom(type))
                            continue;
                        // generics indexed by bare name like "ValueVariable`1", arguments matched separately
                        var key = type.Name;
                        int tick = key.IndexOf('`');
                        if (tick > 0)
                            key = key[..tick];
                        index.TryAdd(key, type);
                    }
                }
                return _componentsByName = index;
            }
        }
    }

    private static Type? FindType(string simpleName) => ComponentIndex.GetValueOrDefault(simpleName);

    // "[Assembly]Namespace.Outer+Nested<...>" -> "Nested"
    // generic args dropped, identity is the open type, args are carried separately by whatever rebuilds it
    public static string SimpleName(string encodedName)
    {
        var s = AngleForm(encodedName);

        int close = s.IndexOf(']');
        if (s.Length > 0 && s[0] == '[' && close > 0)
            s = s[(close + 1)..];

        int generic = s.IndexOf('<');
        if (generic >= 0)
            s = s[..generic];

        int nested = s.LastIndexOf('+');
        if (nested >= 0)
            s = s[(nested + 1)..];

        int dot = s.LastIndexOf('.');
        if (dot >= 0)
            s = s[(dot + 1)..];

        return s.Trim();
    }

    // generic args in source order, for reporting. "Foo<bar, [X]Y.Z>" -> ["bar", "Z"]
    public static IReadOnlyList<string> GenericArguments(string encodedName) => GenericArguments(encodedName, raw: false);

    // normalize runtime generic names to angle syntax before splitting namespace and type - xlinka
    private static string AngleForm(string encoded)
    {
        int tick = encoded.IndexOf('`');
        if (tick < 0)
            return encoded;
        int open = encoded.IndexOf('[', tick);
        int angle = encoded.IndexOf('<');
        if (open < 0 || (angle >= 0 && angle < tick))
            return encoded;
        var sb = new StringBuilder(encoded.Length);
        sb.Append(encoded, 0, tick);
        int i = open + 1;
        var args = new List<string>();
        while (i < encoded.Length && encoded[i] == '[')
        {
            int depth = 0, start = i + 1, end = i;
            for (int j = i; j < encoded.Length; j++)
            {
                if (encoded[j] == '[')
                    depth++;
                else if (encoded[j] == ']' && --depth == 0)
                {
                    end = j;
                    break;
                }
            }
            if (end <= start)
                break;
            // keep the type out of "Type, Assembly, Version=..., ...", cut at the first comma outside its own brackets
            string inner = encoded[start..end];
            int cut = inner.Length, level = 0;
            for (int k = 0; k < inner.Length; k++)
            {
                if (inner[k] == '[')
                    level++;
                else if (inner[k] == ']')
                    level--;
                else if (inner[k] == ',' && level == 0)
                {
                    cut = k;
                    break;
                }
            }
            args.Add(AngleForm(inner[..cut].Trim()));
            i = end + 1;
            if (i < encoded.Length && encoded[i] == ',')
                i++;
        }
        if (args.Count == 0)
            return sb.ToString();
        return sb.Append('<').Append(string.Join(",", args)).Append('>').ToString();
    }

    // raw = each argument as written, nested args included
    private static IReadOnlyList<string> GenericArguments(string encodedName, bool raw)
    {
        encodedName = AngleForm(encodedName);
        int open = encodedName.IndexOf('<');
        if (open < 0)
            return Array.Empty<string>();

        var args = new List<string>();
        var current = new StringBuilder();
        int depth = 0;
        for (int i = open; i < encodedName.Length; i++)
        {
            char c = encodedName[i];
            if (c == '<')
            {
                depth++;
                if (depth == 1) continue;
            }
            else if (c == '>')
            {
                depth--;
                if (depth == 0)
                {
                    Flush(args, current, raw);
                    break;
                }
            }
            else if (c == ',' && depth == 1)
            {
                Flush(args, current, raw);
                continue;
            }
            current.Append(c);
        }
        return args;

        static void Flush(List<string> into, StringBuilder sb, bool raw)
        {
            var text = sb.ToString().Trim();
            sb.Clear();
            if (text.Length > 0)
                into.Add(raw ? text : SimpleName(text));
        }
    }
}
