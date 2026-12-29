// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Utility;
using Lumora.Core.Persistence;
using Logger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesUi(Dictionary<string, string> aliases)
    {
        // panels. gradient image = our four-corner gradient, ratio fitter = our ratio lock fitting in its parent
        // outlined ring = our ring segment, radii come from the rect in PackageMemberMapper.ApplyUi
        aliases["GradientImage"] = "GradientPanel";
        aliases["AspectRatioFitter"] = "AspectRatioConstraint";
        aliases["OutlinedArc"] = "ArcSegment";
        aliases["TiledRawImage"] = "TiledImage";
        aliases["OverlappingLayout"] = "LayeredLayout";
        aliases["ContentSizeFitter"] = "SizeToContent";
        aliases["IgnoreLayout"] = "SkipLayout";
        aliases["HoverArea"] = "HoverSensor";
        aliases["InteractionBlock"] = "PointerBlocker";
        aliases["GraphicChunkRoot"] = "DrawBatchRoot";
        aliases["ReferenceProxy"] = "ReferenceGrip";
        aliases["ReferenceProxySource"] = "ReferenceGripSource";
        aliases["ValueProxy"] = "ValueGrip";
        aliases["ValueProxySource"] = "ValueGripSource";
        aliases["PrimitiveMemberEditor"] = "PrimitiveEditor";
        aliases["QuaternionMemberEditor"] = "RotationEditor";
        aliases["EnumMemberEditor"] = "EnumEditor";
        aliases["NullableMemberEditor"] = "OptionalEditor";
        aliases["BooleanMemberEditor"] = "BoolEditor";
        aliases["ColorMemberEditor"] = "ColorEditor";
        aliases["SliderMemberEditor"] = "SliderEditor";
        aliases["ReflectionProbeWizard"] = "ReflectionWizard";
        aliases["WizardForm"] = "WizardSheet";
        aliases["LineGraphMesh"] = "LineGraph";
        aliases["FolderImportDialog"] = "FolderImportPanel";
        aliases["ImageImportDialog"] = "ImageImportPanel";
        aliases["ModelImportDialog"] = "ModelImportPanel";
        aliases["VideoImportDialog"] = "VideoImportPanel";
        aliases["SizeFit"] = "ContentFit";

        aliases["Hyperlink"] = "WebLink";
        aliases["ButtonPressEventRelay"] = "PressRelay";
        aliases["ButtonActionTrigger"] = "PressDestroy";
        aliases["ButtonLoopSet"] = "PressPlayback";

        aliases["GrabbableReparentBlock"] = "ReleaseReturnBlock";
        aliases["DestroyRoot"] = "DestroyRootMarker";
        aliases["Float2ToFloat3SwizzleDriver"] = "Float2ToFloat3Remap";
        aliases["ConvertibleFloatDriver"] = "NumberToFloat";
        aliases["UserDistanceValueDriver"] = "ProximityValue";

        aliases["AssetProxy"] = "AssetHolder";
        aliases["ReferenceCast"] = "CastReference";
        aliases["UsersAssetLoadProgress"] = "AssetLoadTally";
        // texture size as a float2. our TextureSizeDriver sizes a quad from an image, different job
        aliases["TextureSizeDriver"] = "TextureSizeValue";

        aliases["Consumable"] = "Edible";
        aliases["CommonAvatarBuilder"] = "WorldLocomotions";
        aliases["GrabWorldLocomotion"] = "WorldGrabLocomotion";

        Carried.Add("SingleShapeCharacterControllerManager");
        // package bone list, ours is the skeleton built from the renderers' bone lists
        Carried.Add("Rig");
        Carried.Add("VideoPlayerInterface");
        // item card thumbnail source. ours captures the thumbnail itself, and a picture item's card is the picture already
        Carried.Add("ItemTextureThumbnailSource");
        // session thumbnail source, ours is the host's view
        Carried.Add("SessionCaptureThumbnailSource");
        // save texture or model to file from a menu, no counterpart here
        Carried.Add("TextureExportable");
        Carried.Add("ModelExportable");
    }

    private static Type? ArgumentUi(string raw, string simple)
    {
        switch (simple)
        {
            // transport controls drive anything that plays, ours hold it as the component
            case "IPlayable":
                return typeof(Component);
            case "IChangeable":
                return typeof(IWorldElement);
        }
        // bare asset name, as a holder or load tally takes it
        if (AssetType(simple) is { } asset)
            return asset;
        // aliased to one of ours, closed over its own arguments
        if (Aliases.TryGetValue(simple, out var alias) && FindType(SimpleName(alias)) is { } found)
            return found.ContainsGenericParameters ? Close(found, GenericArguments(raw, raw: true), false) : found;
        return null;
    }
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyUi handles them or they have nothing to land on
    private const string TakenUi = "\u0000ui";

    static partial void MemberAliasesUi(Dictionary<string, Dictionary<string, string>> table)
    {
        // checkbox State, or TargetState in its place, the field it shows and flips
        WorldUi.Alias(table, "Checkbox", ("State", "IsChecked"), ("TargetState", "StateField"));
        WorldUi.Alias(table, "GradientPanel", ("TintTopLeft", "TopLeft"), ("TintTopRight", "TopRight"),
            ("TintBottomRight", "BottomRight"), ("TintBottomLeft", "BottomLeft"));
        WorldUi.Alias(table, "ArcSegment", ("Arc", "ArcLength"), ("Offset", TakenUi), ("OuterRadiusRatio", "OuterRadius"),
            ("InnerRadiusRatio", "InnerRadius"), ("RoundedCornerRadius", "CornerRadius"), ("FillColor", "Tint"));
        WorldUi.Alias(table, "PressDestroy", ("OnPressed", TakenUi), ("OnPressing", TakenUi), ("OnReleased", TakenUi),
            ("Enabled", TakenUi));
        WorldUi.Alias(table, "ReleaseReturnBlock", ("DontReparent", "Blocks"), ("MaxDepth", "Depth"));
        WorldUi.Alias(table, "ArrangeOnSphere", ("AutoAddIgnoreTags", "IgnoreTags"), ("DistributionOffset", "Offset"),
            ("AlignToNormal", "FaceOutward"), ("NormalizedStart", "Start"), ("NormalizedEnd", "End"), ("Items", TakenUi));
        WorldUi.Alias(table, "Float2ToFloat3Remap", ("X", TakenUi), ("Y", TakenUi), ("Z", TakenUi));
        WorldUi.Alias(table, "ProximityValue`1", ("Node", "Point"), ("TargetField", "Target"), ("NearValue", "Near"),
            ("FarValue", "Far"));
        WorldUi.Alias(table, "AssetHolder`1", ("AssetReference", "Asset"));
        WorldUi.Alias(table, "TextureSizeValue", ("DriveMode", "Mode"));
        WorldUi.Alias(table, "AssetLoadTally`1", ("ProgressInfo", TakenUi), ("UsersNotLoaded", "NotLoaded"),
            ("UsersLoading", "Loading"), ("UsersPartiallyLoaded", "PartiallyLoaded"), ("UsersFullyLoaded", "FullyLoaded"),
            ("UsersFailedToLoad", "Failed"));
        WorldUi.Alias(table, "WorldLocomotions", ("LocomotionModules", "Modules"), ("ForceDefaultLocomotionModule", "Default"),
            ("FindUserPreferredModule", "KeepPreferred"));
        WorldUi.Alias(table, "WorldGrabLocomotion", ("_visual", "Visual"), ("Turn", TakenUi));
        WorldUi.Alias(table, "PhysicalLocomotion", ("GripVelocityMultiplier", "FlingScale"), ("Turn", TakenUi));
        WorldUi.Alias(table, "NoclipLocomotion", ("Turn", TakenUi));
        WorldUi.Alias(table, "Edible", ("MustBeHolding", "MustBeHeld"), ("CanFeedToOthers", "FeedOthers"), ("Radius", "Reach"),
            ("DestroyOnConsumed", "DestroyWhenEaten"), ("CurrentStageIndex", "BitesTaken"), ("Stages", TakenUi));
        // caption colour lands on a colorHDR or plain color field, whichever the target is, see ApplyUi
        WorldUi.Alias(table, "ValueCaption`1", ("Color", TakenUi));
        WorldUi.Alias(table, "ReferenceCaption`1", ("Color", TakenUi));
        // playhead read whole in ApplyUi
        WorldUi.Alias(table, "VideoProvider", ("Playback", TakenUi));
    }

    static partial void ApplyUi(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        if (component.GetType() is { IsGenericType: true } generic
            && (generic.GetGenericTypeDefinition() == typeof(ValueCaption<>) || generic.GetGenericTypeDefinition() == typeof(ReferenceCaption<>)))
            WorldUi.CaptionTint(component, data, queueReference);
        switch (component)
        {
            case Helio.UI.Layout.AspectRatioConstraint fitter when data.TryGetNode("Mode") == null:
                // package fitter shrinks the rect to the ratio inside it, about its pivot
                fitter.Mode.Value = Helio.UI.Layout.AspectRatioConstraint.AspectMode.FitInParent;
                break;
            case Helio.UI.ArcSegment arc when data.TryGetNode("OuterRadiusRatio") != null:
                WorldUi.Ring(arc, data);
                break;
            // only the action trigger lands here, with no call saved an enabled one would destroy its own slot
            case PressDestroy press:
                WorldUi.PressCall(press, data, queueReference);
                break;
            // 180 turn = ours flipped both ways, the rewind arrow is the fast-forward one turned
            // quarter turns have no counterpart, stay upright
            case Helio.UI.RawImage raw when WorldUi.Plain(data, "Orientation") is "UpsideDown180":
                raw.FlipHorizontal.Value = !raw.FlipHorizontal.Value;
                raw.FlipVertical.Value = !raw.FlipVertical.Value;
                break;
            case Float2ToFloat3Remap remap:
                remap.X.Value = WorldUi.Channel(data, "X", RemapChannel.X);
                remap.Y.Value = WorldUi.Channel(data, "Y", RemapChannel.Y);
                remap.Z.Value = WorldUi.Channel(data, "Z", RemapChannel.Zero);
                break;
            case Lumora.Core.Components.Interaction.Edible edible:
                WorldUi.Bites(edible, data);
                break;
            case PhysicalLocomotion walk when data.TryGetNode("Gripping") != null:
                walk.Climb.Value = WorldUi.Plain(data, "Gripping") is string grip && grip != "None";
                break;
            // page or video service links point outside the package on purpose, keep them, dont bin them like an
            // unfetched asset
            // the generic pass leaves alone a member it cant remap, so this one stands
            case VideoProvider video:
                WorldUi.Address(video.URL, data, remapUrl);
                if (data.TryGetNode("Playback") is DataTreeDictionary playback)
                    WorldUi.Playhead(video, playback);
                break;
            case WebLink link:
                WorldUi.Address(link.URL, data, remapUrl);
                break;
        }
    }
}

internal static class WorldUi
{
    // THE PACKAGE'S INTERFACE PALETTE
    // filled at run time so the package stores every entry empty, cheers. the set is fixed so each is a constant here
    private static readonly Dictionary<string, string> PaletteHex = new(StringComparer.Ordinal)
    {
        ["Neutrals.Dark"] = "#11151d",
        ["Neutrals.Mid"] = "#2b2f35",
        ["Neutrals.MidLight"] = "#86888b",
        ["Neutrals.Light"] = "#e1e1e0",
        ["Hero.Yellow"] = "#f8f770",
        ["Hero.Green"] = "#59eb5c",
        ["Hero.Red"] = "#ff7676",
        ["Hero.Purple"] = "#ba64f2",
        ["Hero.Cyan"] = "#61d1fa",
        ["Hero.Orange"] = "#e69e50",
        ["Mid.Yellow"] = "#a0a14e",
        ["Mid.Green"] = "#3f9e44",
        ["Mid.Red"] = "#ae5458",
        ["Mid.Purple"] = "#824aab",
        ["Mid.Cyan"] = "#458fab",
        ["Mid.Orange"] = "#976c3d",
        ["Sub.Yellow"] = "#484a2c",
        ["Sub.Green"] = "#24512c",
        ["Sub.Red"] = "#5d323a",
        ["Sub.Purple"] = "#492f64",
        ["Sub.Cyan"] = "#284c5d",
        ["Sub.Orange"] = "#48392a",
        ["Dark.Yellow"] = "#2b2e26",
        ["Dark.Green"] = "#192d24",
        ["Dark.Red"] = "#1a1318",
        ["Dark.Purple"] = "#241e35",
        ["Dark.Cyan"] = "#1a2a36",
        ["Dark.Orange"] = "#292423",
    };

    private sealed class Palette
    {
        public readonly Dictionary<string, string> Entries = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<(Slot, string, Type), IWorldElement> Holders = new();
    }

    private static readonly ConditionalWeakTable<PackageNodeInput, Palette> Palettes = new();

    public static void CollectPalette(PackageNodeInput import, DataTreeDictionary data)
    {
        var palette = Palettes.GetOrCreateValue(import);
        foreach (var (group, node) in data.Children)
        {
            if (node is not DataTreeDictionary entries)
                continue;
            foreach (var (name, member) in entries.Children)
            {
                if (member is not DataTreeDictionary field || field.TryGetNode("ID") is not DataTreeValue { Value: string id } || id.Length == 0)
                    continue;
                bool hex = name.EndsWith("Hex", StringComparison.Ordinal);
                string key = group + "." + (hex ? name[..^3] : name);
                if (PaletteHex.ContainsKey(key))
                    palette.Entries[id] = hex ? key + "#" : key;
            }
        }
    }

    // palette entry colour as a hex code, hex = the entry is that code as text
    // for scripts reading one, same constant a copy's holder carries
    public static bool TryPaletteEntry(PackageNodeInput import, string? id, out string code, out bool hex)
    {
        code = string.Empty;
        hex = false;
        if (id == null || !Palettes.TryGetValue(import, out var palette) || !palette.Entries.TryGetValue(id, out var entry))
            return false;
        hex = entry.EndsWith('#');
        code = PaletteHex[hex ? entry[..^1] : entry];
        return true;
    }

    public static bool TakePaletteLink(PackageNodeInput import, ISyncRef reference, string id)
    {
        if (!Palettes.TryGetValue(import, out var palette) || !palette.Entries.TryGetValue(id, out var entry))
            return false;
        bool hex = entry.EndsWith('#');
        string code = PaletteHex[hex ? entry[..^1] : entry];
        var wanted = reference.TargetType;
        var held = wanted.IsGenericType ? wanted.GetGenericArguments()[0] : null;
        IWorldElement? owner = reference as IWorldElement;
        while (owner is Networking.Sync.SyncElement element && owner is not Component)
            owner = element.Parent;
        if (owner is not Component { Slot: { IsDestroyed: false } slot } || held == null)
            return false;
        if (!palette.Holders.TryGetValue((slot, entry, held), out var field))
        {
            object? value = held == typeof(string) ? code
                : held == typeof(color) ? color.FromHex(code)
                : held == typeof(colorHDR) ? colorHDR.FromHex(code)
                : null;
            if (value == null)
                return false;
            var holder = slot.AttachComponent(typeof(ValueHolder<>).MakeGenericType(held));
            var valueField = holder.GetType().GetField("Value")!.GetValue(holder)!;
            valueField.GetType().GetProperty("Value")!.SetValue(valueField, value);
            field = (IWorldElement)valueField;
            palette.Holders[(slot, entry, held)] = field;
        }
        reference.TrySet(field);
        return true;
    }

    // list record members like gradient stops carry separate ids a copy or driver can name. ours map by position
    public static void RecordListEntries(Dictionary<string, IWorldElement> byId, Component component, DataTreeDictionary data)
    {
        foreach (var (name, node) in data.Children)
        {
            if (node is not DataTreeDictionary member || member.TryGetNode("Data") is not DataTreeList stored)
                continue;
            string ours = PackageMemberMapper.ResolveMemberName(component, name);
            if (component.GetType().GetField(ours)?.GetValue(component) is not Networking.Sync.ISyncList list)
                continue;
            for (int i = 0; i < stored.Count && i < list.Count; i++)
            {
                if (stored[i] is not DataTreeDictionary item || list.GetElement(i) is not { } entry)
                    continue;
                var record = item.TryGetNode("Data") as DataTreeDictionary ?? item;
                foreach (var (fieldName, fieldNode) in record.Children)
                {
                    if (fieldNode is not DataTreeDictionary field || field.TryGetNode("ID") is not DataTreeValue { Value: string id } || id.Length == 0)
                        continue;
                    if (entry.GetType().GetField(fieldName)?.GetValue(entry) is IWorldElement found)
                        byId.TryAdd(id, found);
                }
            }
        }
    }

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
        => Plain(data, member) is IConvertible value && value is not string and not bool
            ? Convert.ToSingle(value, CultureInfo.InvariantCulture) : null;

    // member value, wrapped with its id or bare, record parts are bare
    public static object? Plain(DataTreeDictionary data, string member)
    {
        var node = data.TryGetNode(member);
        if (node is DataTreeDictionary wrapped)
            node = wrapped.TryGetNode("Data");
        return (node as DataTreeValue)?.Value;
    }

    // a record member's members, wrapped with its id or not
    public static DataTreeDictionary? Record(DataTreeDictionary data, string member)
    {
        if (data.TryGetNode(member) is not DataTreeDictionary node)
            return null;
        return node.TryGetNode("Data") as DataTreeDictionary ?? node;
    }

    // web urls kept as is, package urls go to the local copy, none stays none
    public static void Address(Sync<Uri> field, DataTreeDictionary data, Func<Uri, Uri?> remapUrl)
    {
        Uri? uri = Plain(data, "URL") switch
        {
            Uri stored => stored,
            string text when text.Length > 0 => Uri.TryCreate(text.StartsWith('@') && !text.StartsWith("@@", StringComparison.Ordinal)
                ? text[1..] : text, UriKind.Absolute, out var parsed) ? parsed : null,
            _ => null,
        };
        if (uri == null)
            return;
        if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            field.Value = uri;
        else if (remapUrl(uri) is { } local)
            field.Value = local;
    }

    // unsaved package members only carry their id as "<name>-ID" and things can still point at them, a variable on a
    // hover flag, a driver reading a count. kept so those refs find our member of the same name
    public static void RecordUnsaved(PackageNodeInput graphs, IWorldElement owner, DataTreeDictionary data)
    {
        foreach (var (name, value) in data.Children)
        {
            if (name.Length <= 3 || !name.EndsWith("-ID", StringComparison.Ordinal)
                || value is not DataTreeValue { Value: string id } || id.Length == 0 || PackageMemberMapper.IsNullId(id))
                continue;
            graphs.Members.TryAdd(id, new PackageMemberRecord(owner, name[..^3], -1));
        }
    }

    // caption colour drives the field it named, a colorHDR one with the tint, a plain one like a button base colour
    // or
    // image tint with the same colour as plain
    public static void CaptionTint(Component caption, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
    {
        if (Plain(data, "Color") is not string id || id.Length == 0 || PackageMemberMapper.IsNullId(id))
            return;
        var type = caption.GetType();
        if (type.GetField("Tint")?.GetValue(caption) is not FieldDrive<colorHDR> tint
            || type.GetField("PlainTint")?.GetValue(caption) is not FieldDrive<color> plain)
            return;
        queueReference(new Arrival(element =>
        {
            if (caption.IsDestroyed)
                return false;
            switch (element)
            {
                case IField<colorHDR> high:
                    tint.DriveTarget(high);
                    return true;
                case IField<color> low:
                    plain.DriveTarget(low);
                    return true;
                default:
                    return false;
            }
        }), id);
    }

    // package ring radii are shares of the rect, its sweep starts a half turn from ours
    public static void Ring(Helio.UI.ArcSegment arc, DataTreeDictionary data)
    {
        arc.RadiiFromRect.Value = true;
        float offset = Number(data, "Offset") ?? 0f;
        float start = (offset + 180f) % 360f;
        arc.AngleStart.Value = start < 0f ? start + 360f : start;
    }

    // press that calls a method. only Destroy has a counterpart, ours, anything else leaves the press off so it
    // cant destroy the wrong thing
    public static void PressCall(PressDestroy press, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
    {
        press.DestroyWholeObject.Value = false;
        var call = Record(data, "OnPressed");
        string? method = call != null && Plain(call, "Method") is string m ? m : null;
        string? target = call != null && Plain(call, "Target") is string t && t.Length > 0
            && !PackageMemberMapper.IsNullId(t) ? t : null;
        // off until the named slot arrives, with no target ours destroys its own slot. the stored Enabled never lands
        // by name, see MemberAliasesUi, it only decides whether the press comes back on
        bool storedOn = Plain(data, "Enabled") is not false;
        press.Enabled.Value = false;
        if (target != null && method is "Destroy" or "DestroyPreservingAssets")
        {
            queueReference(new Arrival(element =>
            {
                if (element is not Slot slot || press.IsDestroyed)
                    return false;
                press.Target.Target = slot;
                press.Enabled.Value = storedOn;
                return true;
            }), target);
            return;
        }
        if (method != null)
            Logger.Log($"Package import: a press on '{press.Slot?.Name.Value}' calls {method}, which a press here does not run; left off");
    }

    internal sealed class Arrival : ISyncRef
    {
        private readonly Func<IWorldElement, bool> _then;

        public Arrival(Func<IWorldElement, bool> then) => _then = then;

        public RefID Value { get => default; set { } }
        public IWorldElement Target { get => null!; set { } }
        public IWorldElement RawTarget => null!;
        public Type TargetType => typeof(IWorldElement);
        public ReferenceState State => default;
        public void Clear() { }
        public bool TrySet(IWorldElement target) => target != null && _then(target);
    }

    public static RemapChannel Channel(DataTreeDictionary data, string member, RemapChannel fallback)
    {
        if (Plain(data, member) is not IConvertible value || value is string)
            return fallback;
        return Convert.ToInt32(value, CultureInfo.InvariantCulture) switch
        {
            0 => RemapChannel.X,
            1 => RemapChannel.Y,
            _ => RemapChannel.Zero,
        };
    }

    // package playback is all one member = playing, looping, position, speed
    public static void Playhead(VideoProvider video, DataTreeDictionary playback)
    {
        var state = playback.TryGetNode("Data") as DataTreeDictionary ?? playback;
        playback = state;
        bool play = Plain(playback, "Play") is true;
        bool loop = Plain(playback, "Loop") is true;
        float position = Number(playback, "RawPosition") ?? 0f;
        float speed = Number(playback, "Speed") ?? 1f;
        if (!float.IsFinite(position) || position < 0f)
            position = 0f;
        if (!float.IsFinite(speed))
            speed = 1f;
        video.Playback.SetLoadedState(play, loop ? PlaybackLoopMode.Loop : PlaybackLoopMode.Once, position, speed);
    }

    // culled by the panels rule, the package's face mark is for world meshes and can name the wrong bloody face here
    // left alone when a mesh in the world wears the same material
    private static void PanelMaterials(Slot root)
    {
        var onMeshes = new HashSet<IWorldElement>();
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            // skip panel meshes, they aren't world meshes
            if (renderer.Slot.GetComponentInParents<Helio.UI.Canvas>() != null)
                continue;
            for (int i = 0; i < renderer.Materials.Count; i++)
            {
                if (renderer.Materials[i] is IWorldElement material)
                    onMeshes.Add(material);
            }
        }
        foreach (var component in root.GetComponentsInChildren<Component>())
        {
            IAssetProvider<MaterialAsset>? material = component switch
            {
                Helio.UI.Image image => image.Material.Target,
                Helio.UI.RawImage raw => raw.Material.Target,
                _ => null,
            };
            if (material is not MaterialProvider provider || provider is UIUnlitMaterial or UITextMaterial || onMeshes.Contains(provider)
                || component.Slot.GetComponentInParents<Helio.UI.Canvas>() is not { } canvas)
                continue;
            if (provider.GetType().GetField("Culling")?.GetValue(provider) is Sync<Culling> culling && culling.Value != canvas.Culling.Value)
                culling.Value = canvas.Culling.Value;
        }
    }

    // a stage is a bite. ours has one bite length, so uneven stages become their average
    public static void Bites(Lumora.Core.Components.Interaction.Edible edible, DataTreeDictionary data)
    {
        if (Stored(data, "Stages") is not DataTreeList stages || stages.Count == 0)
            return;
        float seconds = 0f;
        int timed = 0;
        bool keep = false, wait = false;
        foreach (var stage in stages.Children)
        {
            if (stage is not DataTreeDictionary one)
                continue;
            if (Number(one, "ConsumeTime") is { } time)
            {
                seconds += time;
                timed++;
            }
            keep |= Stored(one, "KeepConsumeProgressOnPause") is DataTreeValue { Value: true };
            wait |= Stored(one, "WaitForResetBeforeStart") is DataTreeValue { Value: true };
        }
        edible.Bites.Value = stages.Count;
        if (timed > 0)
            edible.BiteSeconds.Value = seconds / timed;
        edible.KeepProgress.Value = keep;
        edible.PauseBetweenBites.Value = wait;
    }

    // a flying walk becomes our walk with flying, anything else that isn't ground walking has no counterpart
    public static bool Flies(PhysicalLocomotion walk, string mode)
    {
        if (mode != "DirectionalForce")
            return false;
        walk.Fly.Value = true;
        return true;
    }

    // after build drop each locomotion capsule, the users body is the capsule here
    // drop a second spawner when the world already spawns or arrivals get two bodies, a right mess
    public static void Finish(Slot root, IEnumerable<(Slot Slot, string Type, DataTreeDictionary Data)> locomotion)
    {
        foreach (var (slot, _, _) in locomotion)
        {
            if (slot.IsDestroyed || slot.GetComponent<LocomotionModule>() == null)
                continue;
            foreach (var capsule in new List<CapsuleCollider>(slot.GetComponents<CapsuleCollider>()))
            {
                if (capsule.Type.Value == Physics.ColliderType.CharacterOnly)
                    capsule.Destroy();
            }
        }

        PanelMaterials(root);

        var world = root.World;
        if (world == null)
            return;
        bool spawnsAlready = false;
        foreach (var spawn in world.RootSlot.GetComponentsInChildren<UserSpawnPoint>())
        {
            if (!spawn.IsDestroyed && !spawn.Slot.IsDescendantOf(root))
            {
                spawnsAlready = true;
                break;
            }
        }
        if (!spawnsAlready)
            return;
        foreach (var spawn in new List<UserSpawnPoint>(root.GetComponentsInChildren<UserSpawnPoint>()))
        {
            Logger.Log($"Package import: '{spawn.Slot.Name.Value}' spawns people, and this world already does; left out");
            spawn.Destroy();
        }
    }
}
