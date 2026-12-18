// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Physics;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// read and write Materials BY INDEX, MeshRenderer.Material ADDS an empty slot-zero entry on an empty list ffs -xlinka
[ComponentCategory("Interaction/Tools")]
public sealed class MaterialTool : EquippableTool
{
    // distances along the tool from the hand, cartridge cone tip
    private const float SocketDistance = 0.10f;
    private const float ConeDistance = 0.20f;
    private const float TipDistance = 0.225f;
    private const float SocketRadius = 0.06f;
    private const float SnapReach = 0.05f;
    private const float DefaultAreaRadius = 0.02f;
    private static readonly float[] AreaSizes = { 0.02f, 0.05f, 0.1f, 0.2f };
    private const int MaxParentWalk = 16;

    public readonly Sync<MaterialToolMode> Mode = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> AreaRadius = new();

    // saves from before the cartridge keep the material here, loaded as an orb on start
    public readonly AssetRef<MaterialAsset> StoredMaterial = new();

    private readonly SyncRef<MagnetSocket> _cartridge = new();
    private readonly SyncRef<Slot> _areaIndicator = new();
    // keeps the model it came with, nothing gets built over it. set on tools that brought their own look in
    public readonly Sync<bool> OwnLook = new();

    private UndoBatchScope _stroke;
    private bool _stroking;
    private readonly HashSet<Component> _strokePainted = new();
    private readonly List<Slot> _areaHits = new();

    protected override colorHDR VisualTint => new(1f, 1f, 1f, 1f);

    protected override bool KeepsOwnLook => OwnLook.Value;

    protected override float3 DefaultLocalTip => float3.Backward * TipDistance;

    public MagnetSocket? Cartridge => _cartridge.Target is { IsDestroyed: false } socket ? socket : null;

    public bool HasOrb => Cartridge?.Attached.Target is { IsDestroyed: false };

    public MaterialOrb? LoadedOrb => Cartridge?.Attached.Target?.Slot?.GetComponent<MaterialOrb>();

    public IAssetProvider<MaterialAsset>? LoadedMaterial => LoadedOrb?.Material;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Material Tool";
        AreaRadius.Value = DefaultAreaRadius;
    }

    public override void OnStart()
    {
        base.OnStart();
        LoadStoredMaterial();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        RefreshAreaIndicator();
    }

    private bool MayShape()
        => World != null && Slot != null && (IsMintedHere || Slot.IsUnderLocalUser || (World.IsAuthority && Slot.ActiveUserRoot == null));

    // VISUAL

    // a tool with its own look brings its own orb socket too, see UseCartridge, and its own area marker which its
    // model moves about itself
    protected override void EnsureVisual()
    {
        if (!MayShape() || KeepsOwnLook)
            return;

        var cone = Slot.FindChild("Visual", recursive: false) ?? Slot.AddSlot("Visual");
        cone.LocalPosition.Value = float3.Backward * ConeDistance;
        // cone apex is +Y, turned down the tip direction (Backward)
        cone.LocalRotation.Value = floatQ.AxisAngleRad(float3.Right, -MathF.PI * 0.5f);
        cone.LocalScale.Value = float3.One;
        cone.FindChild("Bead", recursive: false)?.Destroy();
        cone.GetComponent<UnlitMaterial>()?.Destroy();

        var coneMesh = cone.GetComponent<ConeMesh>() ?? cone.AttachComponent<ConeMesh>();
        coneMesh.BottomRadius.Value = 0.03f;
        coneMesh.TopRadius.Value = 0.005f;
        coneMesh.Height.Value = 0.05f;
        coneMesh.Segments.Value = 24;
        var coneMaterial = cone.GetComponent<LitMaterial>() ?? cone.AttachComponent<LitMaterial>();
        coneMaterial.BaseColor.Value = new colorHDR(1f, 1f, 1f, 1f);
        coneMaterial.Metallic.Value = 0.05f;
        coneMaterial.Smoothness.Value = 0.05f;
        var coneRenderer = cone.GetComponent<MeshRenderer>() ?? cone.AttachComponent<MeshRenderer>();
        coneRenderer.Mesh.Target = coneMesh;
        SetFirstMaterial(coneRenderer, coneMaterial);
        ToolOutline.Ensure(cone, coneRenderer);

        var socketSlot = Slot.FindChild("OrbSlot", recursive: false) ?? Slot.AddSlot("OrbSlot");
        socketSlot.LocalPosition.Value = float3.Backward * SocketDistance;
        var socket = socketSlot.GetComponent<MagnetSocket>() ?? socketSlot.AttachComponent<MagnetSocket>();
        socket.MaxDistance.Value = SnapReach;
        // orbs seat at their own size whatever they were scaled to, a video players 360 orb is screen height outside
        // and a plain 5 cm orb in the cartridge
        socket.ResetItemScale.Value = true;
        bool tagged = false;
        foreach (var tag in socket.TagWhitelist)
            tagged |= tag == MaterialOrb.MagnetTag;
        if (!tagged)
            socket.TagWhitelist.Add(MaterialOrb.MagnetTag);

        var glass = socketSlot.GetComponent<UnlitFresnelMaterial>() ?? socketSlot.AttachComponent<UnlitFresnelMaterial>();
        glass.EdgeColor.Value = new colorHDR(1f, 1f, 1f, 1f);
        glass.FacingColor.Value = new colorHDR(1f, 1f, 1f, 0f);
        glass.BlendMode.Value = BlendMode.Alpha;
        var bubble = socketSlot.GetComponent<SphereMesh>() ?? socketSlot.AttachComponent<SphereMesh>();
        bubble.Radius.Value = SocketRadius;
        bubble.Segments.Value = 32;
        bubble.Rings.Value = 16;
        var bubbleRenderer = socketSlot.GetComponent<MeshRenderer>() ?? socketSlot.AttachComponent<MeshRenderer>();
        bubbleRenderer.Mesh.Target = bubble;
        SetFirstMaterial(bubbleRenderer, glass);
        bubbleRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
        _cartridge.Target = socket;

        EnsureAreaIndicator();
    }

    private static void SetFirstMaterial(MeshRenderer renderer, IAssetProvider<MaterialAsset> material)
    {
        if (renderer.Materials.Count == 0)
            renderer.Materials.Add(material);
        else if (!ReferenceEquals(renderer.Materials.GetElement(0).Target, material))
            renderer.Materials.GetElement(0).Target = material;
    }

    // area mode sphere, just past the tip, only shown in that mode
    private void EnsureAreaIndicator()
    {
        var slot = _areaIndicator.Target;
        if (slot == null || slot.IsDestroyed)
        {
            slot = Slot.FindChild("AreaIndicator", recursive: false) ?? Slot.AddSlot("AreaIndicator");
            var mesh = slot.GetComponent<SphereMesh>() ?? slot.AttachComponent<SphereMesh>();
            mesh.Radius.Value = 1f;
            var glass = slot.GetComponent<UnlitFresnelMaterial>() ?? slot.AttachComponent<UnlitFresnelMaterial>();
            glass.EdgeColor.Value = new colorHDR(0.3f, 0.6f, 1f, 0.9f);
            glass.FacingColor.Value = new colorHDR(0.3f, 0.6f, 1f, 0f);
            glass.BlendMode.Value = BlendMode.Alpha;
            var renderer = slot.GetComponent<MeshRenderer>() ?? slot.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            SetFirstMaterial(renderer, glass);
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
            _areaIndicator.Target = slot;
        }
        RefreshAreaIndicator();
    }

    internal void UseCartridge(MagnetSocket socket)
    {
        if (socket is { IsDestroyed: false } && !ReferenceEquals(_cartridge.Target, socket))
            _cartridge.Target = socket;
    }

    private void RefreshAreaIndicator()
    {
        var slot = _areaIndicator.Target;
        if (slot == null || slot.IsDestroyed || !MayShape() || KeepsOwnLook)
            return;
        float radius = MathF.Max(0.005f, AreaRadius.Value);
        var position = float3.Backward * (TipDistance + radius);
        if (slot.LocalPosition.Value != position)
            slot.LocalPosition.Value = position;
        var scale = float3.One * radius;
        if (slot.LocalScale.Value != scale)
            slot.LocalScale.Value = scale;
        bool shown = Mode.Value == MaterialToolMode.Area;
        if (slot.ActiveSelf.Value != shown)
            slot.ActiveSelf.Value = shown;
    }

    // PAINTING

    public override bool OnPrimaryPress()
    {
        var material = LoadedMaterial;
        if (material == null || EditingBlocked)
            return false;

        _strokePainted.Clear();
        if (Mode.Value == MaterialToolMode.Area)
        {
            // area stroke paints while held, the whole stroke is one undo step
            _stroke = BeginUndoBatch(UndoLocale.ApplyMaterial);
            _stroking = true;
            PaintArea(material);
            return true;
        }

        using (BeginUndoBatch(UndoLocale.ApplyMaterial))
            return Paint(material);
    }

    public override bool OnPrimaryHold()
    {
        if (!_stroking)
            return false;
        var material = LoadedMaterial;
        if (material != null && !EditingBlocked)
            PaintArea(material);
        return true;
    }

    public override bool OnPrimaryRelease()
    {
        if (!_stroking)
            return false;
        EndStroke();
        return true;
    }

    public override void OnUnequipped()
    {
        base.OnUnequipped();
        EndStroke();
    }

    private void EndStroke()
    {
        if (!_stroking)
            return;
        _stroking = false;
        _stroke.Dispose();
        _strokePainted.Clear();
    }

    private bool Paint(IAssetProvider<MaterialAsset> material)
    {
        var hitSlot = TryGetAim(out var aim) ? aim.HitSlot : null;
        if (hitSlot != null && FindRelay(hitSlot) is { } relay)
            return PaintRelay(relay, hitSlot, material);
        var renderer = hitSlot != null ? FindRenderer(hitSlot) : null;
        // nothing paintable under the beam (sky, or no surface of its own) so a sky material goes on the world sky
        if (renderer == null)
            return material is ISkyboxMaterial sky && PaintSky(sky);
        if (Mode.Value == MaterialToolMode.Ray && !MaterialPaintPolicy.Allows(renderer.Slot))
            return false;
        int surface = SurfaceUnder(renderer, hitSlot!, aim.Point);

        if (Mode.Value is MaterialToolMode.Object or MaterialToolMode.Scene)
        {
            var scope = Mode.Value == MaterialToolMode.Scene ? World?.RootSlot : ObjectOf(hitSlot!);
            if (scope == null)
                return false;
            int recorded = 0;
            foreach (var replaced in MaterialsOf(renderer, surface))
            {
                if (!ReferenceEquals(replaced, material))
                    recorded += ReplaceEverywhere(scope, replaced, material);
            }
            return recorded > 0;
        }

        return Apply(renderer, surface, material) > 0;
    }

    // everything in the tip sphere, every surface, once per stroke. never the painter
    private void PaintArea(IAssetProvider<MaterialAsset> material)
    {
        var physics = World?.Physics;
        if (physics == null || Slot == null)
            return;
        float radius = MathF.Max(0.005f, AreaRadius.Value);
        var center = Slot.LocalPointToGlobal(float3.Backward * (TipDistance + radius));
        _areaHits.Clear();
        // include sensors, a grabbable props collider is one. bare triggers are zones or volumes, skip those
        physics.OverlapSphere(center, Slot.LocalScaleToGlobal(radius), _areaHits, hitTriggers: true);
        var own = Slot.ActiveUserRoot;
        foreach (var hit in _areaHits)
        {
            if (hit == null || hit.IsDestroyed || (own != null && ReferenceEquals(hit.ActiveUserRoot, own)) || IsBareTrigger(hit))
                continue;
            if (FindRelay(hit) is { } relay)
            {
                if (_strokePainted.Add(relay) && MaterialPaintPolicy.Allows(relay.Slot))
                    ApplyRelay(relay, material);
                continue;
            }
            var renderer = FindRenderer(hit);
            if (renderer != null && _strokePainted.Add(renderer) && MaterialPaintPolicy.Allows(renderer.Slot))
                Apply(renderer, -1, material);
        }
    }

    private bool PaintRelay(RendererMaterialLink relay, Slot hitSlot, IAssetProvider<MaterialAsset> material)
    {
        if (Mode.Value is MaterialToolMode.Object or MaterialToolMode.Scene)
        {
            var replaced = relay.FirstMaterial;
            if (replaced == null || ReferenceEquals(replaced, material))
                return false;
            var scope = Mode.Value == MaterialToolMode.Scene ? World?.RootSlot : ObjectOf(hitSlot);
            return scope != null && ReplaceEverywhere(scope, replaced, material) > 0;
        }
        return MaterialPaintPolicy.Allows(relay.Slot) && ApplyRelay(relay, material) > 0;
    }

    private int ApplyRelay(RendererMaterialLink relay, IAssetProvider<MaterialAsset> material)
    {
        int recorded = 0;
        Guarded(() =>
        {
            for (int i = 0; i < relay.Surfaces.Count; i++)
            {
                if (relay.Surfaces[i] is not { IsDestroyed: false } surface)
                    continue;
                var batch = AssignAt(surface, material);
                if (batch == null)
                    continue;
                recorded++;
                RecordUndo(batch);
            }
        });
        if (relay.Renderer.Target is { IsDestroyed: false } skinned)
            recorded += Apply(skinned, -1, material);
        return recorded;
    }

    // surface -1 = every surface. returns the number of undo steps recorded
    private int Apply(Component renderer, int surface, IAssetProvider<MaterialAsset> material)
    {
        int recorded = 0;
        Guarded(() => MaterialSurfaces.Apply(renderer, surface, material, batch =>
        {
            recorded++;
            RecordUndo(batch);
        }));
        return recorded;
    }

    // swaps every material reference under scope holding the old one, renderers particles UI sky switches
    // a refusal skips that reference only
    private int ReplaceEverywhere(Slot scope, IAssetProvider<MaterialAsset> replaced, IAssetProvider<MaterialAsset> material)
    {
        var references = new List<AssetRef<MaterialAsset>>();
        CollectMaterialReferences(scope, references);
        int recorded = 0;
        foreach (var element in references)
        {
            if (!ReferenceEquals(element.Target, replaced) || element is ILinkable { IsDriven: true })
                continue;
            IUndoBatch? batch = null;
            Guarded(() => batch = AssignAt(element, material));
            if (batch == null)
                continue;
            recorded++;
            RecordUndo(batch);
        }
        return recorded;
    }

    private void CollectMaterialReferences(Slot scope, List<AssetRef<MaterialAsset>> into)
        => MaterialSurfaces.CollectReferences(scope, Slot, into);

    // the hit surface's material, or all of them when the surface is unknown
    private static List<IAssetProvider<MaterialAsset>> MaterialsOf(Component renderer, int surface)
    {
        var found = new List<IAssetProvider<MaterialAsset>>();
        void Add(IAssetProvider<MaterialAsset>? material)
        {
            if (material != null && !found.Contains(material))
                found.Add(material);
        }
        if (surface >= 0)
        {
            Add(MaterialAt(renderer, surface));
            return found;
        }
        switch (renderer)
        {
            case MeshRenderer mesh:
                for (int i = 0; i < mesh.Materials.Count; i++)
                    Add(mesh.Materials.GetElement(i).Target);
                break;
            case SkinnedMeshRenderer skinned:
                Add(skinned.Material.Target);
                for (int i = 0; i < skinned.Materials.Count; i++)
                    Add(skinned.Materials.GetElement(i).Target);
                break;
        }
        return found;
    }

    private static bool IsBareTrigger(Slot slot)
    {
        bool trigger = false;
        foreach (var component in slot.Components)
        {
            if (component is not Collider { IsDestroyed: false } collider || !collider.Enabled.Value)
                continue;
            if (collider.Type.Value != ColliderType.Trigger)
                return false;
            trigger = true;
        }
        return trigger && slot.GetComponentInParents<Grabbable>() == null;
    }

    // SKY

    private Skybox? ActiveSkybox()
    {
        if (World?.RootSlot is not { } root)
            return null;
        foreach (var skybox in root.GetComponentsInChildren<Skybox>())
        {
            if (!skybox.IsDestroyed && skybox.IsActiveSkybox)
                return skybox;
        }
        return null;
    }

    // onto the active Skybox, else the first one made active, else a new one
    // a gradient-sky world has no Skybox, the new one outranks the gradient and undo removes it
    private bool PaintSky(ISkyboxMaterial material)
    {
        var root = World?.RootSlot;
        if (root == null)
            return false;
        var sky = ActiveSkybox();
        if (sky == null)
        {
            foreach (var skybox in root.GetComponentsInChildren<Skybox>())
            {
                if (!skybox.IsDestroyed && Paintable(skybox.Slot))
                {
                    sky = skybox;
                    break;
                }
            }
        }
        if (sky == null)
        {
            if (SpawnBlocked)
                return false;
            var slot = TryAddSlot(root, "Skybox");
            if (slot == null)
                return false;
            Guarded(() => sky = slot.AttachComponent<Skybox>());
            if (sky == null)
            {
                Guarded(() => slot.Destroy());
                return false;
            }
            RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { slot }, UndoLocale.ApplyMaterial));
        }
        if (!Paintable(sky.Slot) || !MaterialPaintPolicy.Allows(sky.Slot))
            return false;

        int recorded = 0;
        if (!sky.IsActiveSkybox)
        {
            var priority = (IField)sky.Priority;
            object? before = priority.BoxedValue;
            Guarded(() => sky.MakeActive());
            if (!Equals(before, priority.BoxedValue))
            {
                recorded++;
                RecordUndo(new FieldEditUndoBatch(priority, before, priority.BoxedValue, UndoLocale.ApplyMaterial));
            }
        }
        IUndoBatch? batch = null;
        Guarded(() => batch = AssignAt(sky.Material, material));
        if (batch != null)
        {
            recorded++;
            RecordUndo(batch);
        }
        return recorded > 0;
    }

    // nothing under the beam = orb of the sky. an active Skybox gives its material, a gradient sky has none so the
    // orb gets a new lookalike material
    private bool LoadSky()
    {
        var root = World?.RootSlot;
        if (root == null)
            return false;
        var skybox = ActiveSkybox();
        if (skybox != null)
            return skybox.SkyMaterial is { } worn && Load(worn) != null;
        foreach (var gradient in root.GetComponentsInChildren<GradientSkybox>())
        {
            if (gradient.IsDestroyed || !gradient.Enabled.Value || !gradient.Slot.IsActive)
                continue;
            return Load("Gradient Sky", slot =>
            {
                var copy = slot.AttachComponent<SkyGradientMaterial>();
                copy.CopyFrom(gradient);
                return copy;
            }) != null;
        }
        return false;
    }

    private static IUndoBatch? AssignAt(AssetRef<MaterialAsset> element, IAssetProvider<MaterialAsset> material)
        => MaterialSurfaces.AssignAt(element, material);

    // SAMPLING

    // secondary loads the cartridge with an orb of the material under the laser, or of the material whose card the
    // same hand holds
    // holding an object's card pulls every material under it out as orbs. a loaded cartridge is left alone, Eject empties it
    public override bool OnSecondaryPress()
    {
        var heldObject = HeldReference<Slot>();
        if (heldObject != null)
            return !Security.ItemSeals.RefusesHere(heldObject, Security.SealRule.Inspect) && ExtractAllMaterials(heldObject) > 0;
        if (HasOrb)
            return false;

        var material = HeldReference<IAssetProvider<MaterialAsset>>();
        Slot? source = (material as Component)?.Slot;
        if (material == null)
        {
            if (!TryGetAim(out var aim) || aim.HitSlot == null)
                return LoadSky();
            if (FindRelay(aim.HitSlot) is { } relay)
            {
                material = relay.FirstMaterial;
                source = relay.Slot;
            }
            else if (FindRenderer(aim.HitSlot) is { } renderer)
            {
                int surface = SurfaceUnder(renderer, aim.HitSlot, aim.Point);
                material = MaterialAt(renderer, surface < 0 ? 0 : surface);
                source = renderer.Slot;
            }
        }
        if (material != null && Security.ItemSeals.RefusesHere(source, Security.SealRule.Inspect, inside: true))
            return false;
        return material != null && Load(material) != null;
    }

    // orbs carry the materials themselves not copies, editing one edits what the object wears
    private int ExtractAllMaterials(Slot scope)
    {
        var root = World?.RootSlot;
        if (root == null || SpawnBlocked || ImmutableComponent.IsProtected(scope))
            return 0;
        var made = new List<Slot>();
        foreach (var material in MaterialsUnder(scope))
        {
            var slot = TryAddSlot(root, (material as Component)?.Slot?.Name.Value ?? "Material");
            if (slot != null && Guarded(() => MaterialOrb.Build(slot, material)))
                made.Add(slot);
        }
        if (made.Count > 0)
            RecordUndo(SlotExistenceUndoBatch.Created(World!, made.ToArray(), UndoLocale.ExtractMaterials));
        ArrangeAtTip(made);
        return made.Count;
    }

    private List<IAssetProvider<MaterialAsset>> MaterialsUnder(Slot scope)
    {
        var found = new List<IAssetProvider<MaterialAsset>>();
        var seen = new HashSet<IAssetProvider<MaterialAsset>>();
        void Take(IAssetProvider<MaterialAsset>? material)
        {
            if (material != null && seen.Add(material))
                found.Add(material);
        }
        foreach (var mesh in OwnParts.Components<MeshRenderer>(scope))
        {
            if (!Paintable(mesh.Slot))
                continue;
            for (int i = 0; i < mesh.Materials.Count; i++)
                Take(mesh.Materials.GetElement(i).Target);
        }
        foreach (var skinned in OwnParts.Components<SkinnedMeshRenderer>(scope))
        {
            if (!Paintable(skinned.Slot))
                continue;
            Take(skinned.Material.Target);
            for (int i = 0; i < skinned.Materials.Count; i++)
                Take(skinned.Materials.GetElement(i).Target);
        }
        return found;
    }

    // grid facing the user, centred on the tip, a bit over an orb's width apart
    private void ArrangeAtTip(List<Slot> slots)
    {
        if (slots.Count == 0)
            return;
        const float spacing = 0.1125f;
        int columns = (int)MathF.Ceiling(MathF.Sqrt(slots.Count));
        int rows = (slots.Count + columns - 1) / columns;
        var head = World?.LocalUser?.Root?.HeadSlot;
        var right = head != null && !head.IsDestroyed ? head.GlobalRotation * float3.Right : float3.Right;
        right = new float3(right.x, 0f, right.z);
        right = right.LengthSquared > 1e-6f ? right.Normalized : float3.Right;
        var tip = Tip;
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            float x = (i % columns - (columns - 1) * 0.5f) * spacing;
            float y = ((rows - 1) * 0.5f - i / columns) * spacing;
            Guarded(() => slot.GlobalPosition = tip + right * x + float3.Up * y);
        }
    }

    // CONVERTING

    private void Convert(Slot? scope)
    {
        if (IsDestroyed || World == null || SpawnBlocked || Security.ItemSeals.RefusesHere(scope, Security.SealRule.Inspect))
            return;
        var single = scope == null ? LoadedMaterial as MaterialProvider : null;
        if (scope == null && single == null)
            return;
        var panel = CreateNewPanel.Spawn(World);
        if (panel == null)
            return;
        panel.CategoryPath.Value = "Materials";
        panel.OnCreated = made => Guarded(() => RunConversion(made, single, scope));
    }

    private void RunConversion(Slot made, MaterialProvider? single, Slot? scope)
    {
        var template = made?.GetComponentInChildren<MaterialProvider>();
        var root = World?.RootSlot;
        if (IsDestroyed || made == null || made.IsDestroyed || template == null || root == null)
            return;

        using (BeginUndoBatch(UndoLocale.ConvertMaterials))
        {
            if (scope == null)
            {
                if (single == null || single.IsDestroyed)
                    return;
                MaterialConversion.CopyProperties(single, template);
                ReplaceEverywhere(root, single, template);
                made.Name.Value = single.Slot?.Name.Value ?? made.Name.Value;
                return;
            }

            if (scope.IsDestroyed)
                return;
            var orbs = new List<Slot>();
            foreach (var old in MaterialsUnder(scope))
            {
                if (old is not MaterialProvider source)
                    continue;
                var copy = TryDuplicate(made, made.Parent ?? root);
                var converted = copy?.GetComponentInChildren<MaterialProvider>();
                if (copy == null || converted == null)
                    continue;
                MaterialConversion.CopyProperties(source, converted);
                ReplaceEverywhere(scope, old, converted);
                copy.Name.Value = source.Slot?.Name.Value ?? copy.Name.Value;
                orbs.Add(copy);
            }
            made.Destroy();
            ArrangeAtTip(orbs);
        }
    }

    private MaterialOrb? Load(IAssetProvider<MaterialAsset> material)
        => Load((material as Component)?.Slot?.SlotName.Value ?? "Material", _ => material);

    // make gets the orb's slot, it can build the material there or return one from elsewhere
    private MaterialOrb? Load(string name, Func<Slot, IAssetProvider<MaterialAsset>> make)
    {
        var socket = Cartridge;
        var root = World?.RootSlot;
        if (socket == null || root == null || SpawnBlocked)
            return null;

        var orbSlot = TryAddSlot(root, name);
        if (orbSlot == null)
            return null;
        MaterialOrb? orb = null;
        bool seated = false;
        if (!Guarded(() =>
            {
                orbSlot.GlobalPosition = socket.Slot.GlobalPosition;
                orb = MaterialOrb.Build(orbSlot, make(orbSlot));
                seated = orbSlot.GetComponent<Magnet>()?.AttachTo(socket) == true;
            }) || !seated)
        {
            Guarded(() => orbSlot.Destroy());
            return null;
        }
        return orb;
    }

    private void LoadStoredMaterial()
    {
        var stored = StoredMaterial.Target;
        if (stored == null || HasOrb || !MayShape())
            return;
        if (Load(stored) != null)
            Guarded(() => StoredMaterial.Target = null!);
    }

    // out of the cartridge, left where it is as its own object
    private void Eject()
    {
        var socket = Cartridge;
        var magnet = socket?.Attached.Target;
        var orbSlot = magnet?.Slot;
        var root = World?.RootSlot;
        if (socket == null || magnet == null || orbSlot == null || root == null)
            return;
        Guarded(() =>
        {
            socket.ReleaseItem(magnet);
            orbSlot.SetParent(root, preserveGlobalTransform: true);
        });
    }

    // TARGETS

    // relay at or above the hit goes first, a collider tree beside a mesh has no renderer above it
    private RendererMaterialLink? FindRelay(Slot? hitSlot)
    {
        var current = hitSlot;
        for (int depth = 0; current != null && depth < MaxParentWalk; depth++, current = current.Parent)
        {
            if (current.IsDestroyed || !Paintable(current))
                return null;
            var relay = current.GetComponent<RendererMaterialLink>();
            if (relay != null && !relay.IsDestroyed && relay.Enabled.Value && relay.StandsForAnything)
                return relay;
        }
        return null;
    }

    private Component? FindRenderer(Slot? hitSlot) => MaterialSurfaces.FindRenderer(hitSlot, Paintable);

    // not an orb (they keep their material, shader graph orbs too), not any tool including this one, not a protected subtree
    private bool Paintable(Slot slot)
        => MaterialSurfaces.Paintable(slot) && (Slot == null || !(ReferenceEquals(slot, Slot) || slot.IsDescendantOf(Slot)));

    private static IAssetProvider<MaterialAsset>? MaterialAt(Component renderer, int surface) => MaterialSurfaces.MaterialAt(renderer, surface);

    private static int SurfaceUnder(Component renderer, Slot hitSlot, float3 point) => MaterialSurfaces.SurfaceUnder(renderer, hitSlot, point);

    private static Slot? ObjectOf(Slot hit) => MaterialSurfaces.ObjectOf(hit);

    // MENU

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        bool global = Mode.Value is MaterialToolMode.Object or MaterialToolMode.Scene;
        page.AddItem(new ContextMenuItem
        {
            Label = (Mode.Value switch
            {
                MaterialToolMode.Area => ToolMenuLocale.ModeArea,
                MaterialToolMode.Object => ToolMenuLocale.ModeObject,
                MaterialToolMode.Scene => ToolMenuLocale.ModeScene,
                _ => ToolMenuLocale.ModeRay,
            }).Resolve(),
            Hint = ToolMenuLocale.ModeDetail(Mode.Value).Resolve(),
            Colour = RingColour.Mode,
            IconPath = Mode.Value switch
            {
                MaterialToolMode.Area => "location",
                MaterialToolMode.Object => "package",
                MaterialToolMode.Scene => "worlds",
                _ => "laser",
            },
            FillColor = global ? ClearFill : ActiveFill,
            OnPressed = _ =>
            {
                if (!IsDestroyed)
                    Guarded(() => Mode.Value = (MaterialToolMode)(((int)Mode.Value + 1) % 4));
            },
        });

        if (Mode.Value == MaterialToolMode.Area)
        {
            page.AddItem(new ContextMenuItem
            {
                Label = ToolMenuLocale.SizeCm(AreaRadius.Value * 100f).Resolve(),
                Hint = RingHints.MaterialSize.Resolve(),
                Colour = RingColour.Size,
                IconPath = "resize",
                FillColor = ItemFill,
                OnPressed = _ =>
                {
                    if (IsDestroyed)
                        return;
                    int current = 0;
                    for (int i = 1; i < AreaSizes.Length; i++)
                    {
                        if (MathF.Abs(AreaSizes[i] - AreaRadius.Value) < MathF.Abs(AreaSizes[current] - AreaRadius.Value))
                            current = i;
                    }
                    Guarded(() => AreaRadius.Value = AreaSizes[(current + 1) % AreaSizes.Length]);
                },
            });
        }

        if (HasOrb)
        {
            var loaded = new ContextMenuPage(ToolMenuLocale.Material.Resolve());
            loaded.AddItem(new ContextMenuItem { Label = ToolMenuLocale.Edit.Resolve(), Hint = RingHints.MaterialEdit.Resolve(), IconPath = "edit-widgets", Colour = RingColour.MaterialEdit, FillColor = ItemFill, OnPressed = _ => EditMaterial() });
            loaded.AddItem(new ContextMenuItem { Label = ToolMenuLocale.Copy.Resolve(), Hint = RingHints.MaterialCopy.Resolve(), IconPath = "copy", Colour = RingColour.MaterialCopy, FillColor = ItemFill, OnPressed = _ => CopyMaterial() });
            loaded.AddItem(new ContextMenuItem { Label = ToolMenuLocale.Convert.Resolve(), Hint = RingHints.MaterialConvert.Resolve(), IconPath = "refresh", Colour = RingColour.MaterialConvert, FillColor = ArmFill, OnPressed = _ => Convert(null) });
            loaded.AddItem(new ContextMenuItem { Label = ToolMenuLocale.Eject.Resolve(), Hint = RingHints.MaterialEject.Resolve(), IconPath = "eject", Colour = RingColour.MaterialEject, FillColor = ClearFill, OnPressed = _ => { if (!IsDestroyed) Eject(); } });
            page.AddItem(new ContextMenuItem { Label = ToolMenuLocale.Material.Resolve(), Hint = RingHints.MaterialLoaded.Resolve(), IconPath = "material", Colour = RingColour.Material, FillColor = ActiveFill, SubPage = loaded });
        }

        if (HeldReference<Slot>() is { } heldObject)
        {
            page.AddItem(new ContextMenuItem { Label = ToolMenuLocale.ConvertAll.Resolve(), Hint = RingHints.ConvertAll.Resolve(), IconPath = "refresh", Colour = RingColour.ConvertAll, FillColor = ArmFill, OnPressed = _ => Convert(heldObject) });
        }

        page.AddItem(new ContextMenuItem
        {
            Label = ToolMenuLocale.New.Resolve(),
            Hint = RingHints.NewMaterial.Resolve(),
            IconPath = "plus",
            Colour = RingColour.NewMaterial,
            FillColor = ItemFill,
            OnPressed = _ =>
            {
                if (IsDestroyed || World == null)
                    return;
                var panel = CreateNewPanel.Spawn(World);
                if (panel != null)
                    panel.CategoryPath.Value = "Materials";
            },
        });
    }

    private void EditMaterial()
    {
        if (IsDestroyed || World == null || LoadedMaterial is not MaterialProvider material)
            return;
        MaterialInspectorPanel.Spawn(World, material);
    }

    private void CopyMaterial()
    {
        var root = World?.RootSlot;
        if (IsDestroyed || root == null || SpawnBlocked || LoadedMaterial is not MaterialProvider source)
            return;
        var slot = TryAddSlot(root, $"{source.Slot?.SlotName.Value ?? "Material"} - Copy");
        if (slot == null)
            return;
        Guarded(() =>
        {
            var copy = (MaterialProvider)slot.AttachComponent(source.GetType());
            copy.CopyValues(source);
            MaterialOrb.Build(slot, copy);
            InFrontOfUser(out var position, out var rotation);
            slot.GlobalPosition = position;
            slot.GlobalRotation = rotation;
        });
    }

    // 0.5 m along the head's flattened forward, a bit below the eyes, facing back
    private void InFrontOfUser(out float3 position, out floatQ rotation)
    {
        var head = World?.LocalUser?.Root?.HeadSlot;
        if (head == null || head.IsDestroyed)
        {
            position = Slot?.GlobalPosition ?? float3.Zero;
            rotation = floatQ.Identity;
            return;
        }
        float3 forward = head.GlobalRotation * float3.Backward;
        forward.y = 0f;
        forward = forward.LengthSquared > 1e-6f ? forward.Normalized : float3.Backward;
        position = head.GlobalPosition + forward * 0.5f + new float3(0f, -0.12f, 0f);
        rotation = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(-forward.x, -forward.z));
    }
}
