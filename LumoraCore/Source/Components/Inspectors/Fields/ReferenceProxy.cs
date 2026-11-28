// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Physics;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class ReferenceProxy : Component, IHeldActivatable
{
    public readonly SyncRef<IWorldElement> Target;

    public readonly Sync<bool> SpawnInstanceOnActivate;

    // a card pulled from a row is temporary, gone when dropped, activated, left alone or emptied
    // one thats part of an object, like an imported item standing for a clip or source, stays through all of that -xlinka
    public readonly Sync<bool> Temporary;

    public readonly Sync<string> Method;

    private const float UnheldLifetime = 10f;

    private RayTarget? _rayTarget;
    private Grabbable? _grabbable;
    private float _idleTime;

    public bool IsCarried => Temporary.Value && _grabbable?.IsGrabbed == true;

    public ReferenceProxy()
    {
        Target = new SyncRef<IWorldElement>(this);
        SpawnInstanceOnActivate = new Sync<bool>(this, true);
        Temporary = new Sync<bool>(this, true);
        Method = new Sync<string>(this, "");
    }

    public override void OnStart()
    {
        base.OnStart();
        // resting card activation, primary on a set-down card goes through the lasers ray activation path since the
        // ray target outranks the canvas, and fires this -xlinka
        _rayTarget = Slot?.GetComponent<RayTarget>();
        if (_rayTarget != null)
            _rayTarget.Activated += OnRestingActivated;
        BindRelease();
    }

    public override void OnDestroy()
    {
        if (_rayTarget != null)
            _rayTarget.Activated -= OnRestingActivated;
        if (_grabbable != null)
            _grabbable.OnLocalReleased -= OnReleased;
        base.OnDestroy();
    }

    private void BindRelease()
    {
        if (_grabbable != null) return;
        _grabbable = Slot.GetComponent<Grabbable>();
        if (_grabbable != null) _grabbable.OnLocalReleased += OnReleased;
    }

    private void OnReleased(IGrabbable released)
    {
        // let reference receivers and held activation finish the release first
        World.RunInUpdates(1, () =>
        {
            if (!IsDestroyed && !Slot.IsDestroyed && _grabbable?.IsGrabbed != true && Temporary.Value)
                Slot.Destroy();
        });
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Temporary.Value || _grabbable?.IsGrabbed == true) { _idleTime = 0; return; }
        _idleTime += delta;
        if (World.IsAuthority && (_idleTime >= UnheldLifetime || Target.Target == null || Target.Target.IsDestroyed))
            Slot.Destroy();
    }

    // primary press while carried activates the card, releasing it from the hand first
    public bool OnHeldActivate(Grabber grabber)
    {
        if (!ShouldActivate())
            return false;

        // release first so the grab list and holder reset clean, then activate which removes the card -xlinka
        var grabbable = Slot?.GetComponent<Grabbable>();
        if (grabbable != null)
            grabber.Release(grabbable);
        Activate();
        return true;
    }

    // from the lasers ray target. a protected inert card stays put
    private void OnRestingActivated(float3 hitPoint)
    {
        if (ShouldActivate())
            Activate();
    }

    private bool ShouldActivate()
    {
        var target = Target.Target;
        return SpawnInstanceOnActivate.Value && target != null && !target.IsDestroyed && World != null;
    }

    private void Activate()
    {
        OpenInspectorForTarget();
        TrySpawnAssetInstance();
        if (Slot != null && !Slot.IsDestroyed && Temporary.Value)
            Slot.Destroy();
    }

    // material providers get the material inspector, anything else the scene inspector on the owning slot with
    // component targets pre-expanded
    // both spawn facing the local user -xlinka
    private bool OpenInspectorForTarget()
        => ElementInspector.Open(World, Target.Target, Slot.GlobalPosition);

    private bool TrySpawnAssetInstance()
    {
        var target = Target.Target;
        if (target == null || World == null)
            return false;

        var (_, component) = ResolveOwner(target);
        var provider = target as IAssetProvider ?? component as IAssetProvider;

        float3 pos = Slot.GlobalPosition;
        floatQ facing = FaceUser(pos);

        if (provider is IAssetProvider<MaterialAsset> material)
        {
            SpawnMaterialOrb(material, pos, facing);
            return true;
        }
        if (provider is IAssetProvider<TextureAsset> texture)
        {
            SpawnTextureQuad(texture, pos, facing);
            return true;
        }
        if (component is ProceduralMesh || provider is IAssetProvider<MeshDataAsset>)
        {
            SpawnMeshPreview(component, pos, facing);
            return true;
        }
        return false;
    }

    // grabbable sphere wearing the material, drop it on objects or into a slot
    private void SpawnMaterialOrb(IAssetProvider<MaterialAsset> material, float3 pos, floatQ facing)
    {
        var slot = MakeInstanceSlot("Material Orb", pos, facing);

        var mesh = slot.AttachComponent<SphereMesh>();
        mesh.Radius.Value = 0.08f;
        mesh.Segments.Value = 32;
        mesh.Rings.Value = 16;

        var collider = slot.AttachComponent<SphereCollider>();
        collider.Radius.Value = mesh.Radius.Value;
        collider.Type.Value = ColliderType.Trigger;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;

        slot.AttachComponent<Grabbable>();
    }

    // grabbable double-sided unlit quad with the texture
    private void SpawnTextureQuad(IAssetProvider<TextureAsset> texture, float3 pos, floatQ facing)
    {
        var slot = MakeInstanceSlot("Texture", pos, facing);
        slot.LocalScale.Value = float3.One * 0.3f;

        var mesh = slot.AttachComponent<QuadMesh>();
        mesh.Size.Value = float2.One;
        // two-sided from the material not DualSided, that builds a second quad flipped 180 at the same depth and it
        // z-fights the first like hell
        mesh.DualSided.Value = false;

        var material = slot.AttachComponent<UnlitMaterial>();
        material.BlendMode.Value = BlendMode.Transparent;
        material.Culling.Value = Culling.None;
        material.Texture.Target = texture;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;

        var collider = slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(1f, 1f, 0.02f);
        collider.Type.Value = ColliderType.Trigger;

        slot.AttachComponent<Grabbable>();
    }

    // mesh preview with a plain material kept at its authored size, no asset bounds here to normalize with
    private void SpawnMeshPreview(Component? meshComponent, float3 pos, floatQ facing)
    {
        if (meshComponent == null || meshComponent.IsDestroyed)
            return;

        var slot = MakeInstanceSlot("Mesh", pos, facing);

        var material = slot.AttachComponent<UnlitMaterial>();
        material.TintColor.Value = new colorHDR(0.72f, 0.76f, 0.82f, 1f);

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = meshComponent;
        renderer.Material.Target = material;

        slot.AttachComponent<Grabbable>();
    }

    private Slot MakeInstanceSlot(string name, float3 pos, floatQ facing)
    {
        var slot = World.RootSlot.AddSlot(name);
        slot.Persistent.Value = false;
        slot.Tag.Value = "Developer";
        slot.GlobalPosition = pos;
        slot.GlobalRotation = facing;
        // activating a card is a world edit, goes on the undo stack
        InspectorUndo.Record(this, SlotExistenceUndoBatch.Created(World, new[] { slot }, UndoLocale.SpawnNamed(name)));
        return slot;
    }

    // yaw only, readable front toward the local user's head
    private floatQ FaceUser(float3 fromPosition)
    {
        var head = World?.LocalUser?.Root?.HeadSlot;
        if (head == null)
            return Slot.GlobalRotation;
        var toHead = head.GlobalPosition - fromPosition;
        toHead.y = 0f;
        if (toHead.LengthSquared <= 1e-6f)
            return Slot.GlobalRotation;
        return floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toHead.x, toHead.z));
    }

    // slot is itself, component gives its slot, a sync member walks up its parents to the component/slot -xlinka
    private static (Slot? slot, Component? component) ResolveOwner(IWorldElement? element)
        => ElementInspector.OwnerOf(element);

    private static bool IsProtectedElement(IWorldElement? element)
    {
        var (slot, _) = ResolveOwner(element);
        return slot != null && slot.ActiveUserRoot != null;
    }

    // let go first, a destroyed slot still on the grabbers list reaches every drop receiver in the release pass, fun -xlinka
    public void Consume(IGrabbable? grabbed, Grabber? grabber)
    {
        if (grabbed != null)
            grabber?.Release(grabbed);
        if (Slot != null && !Slot.IsDestroyed && Temporary.Value)
            Slot.Destroy();
    }

    public static IGrabbable? Spawn(World world, IWorldElement? target, float3 position, string? method = null)
    {
        if (world == null || target == null || target.IsDestroyed)
            return null;
        if (Security.ItemSeals.RefusesHere(ObjectBoundary.SlotOf(target), Security.SealRule.Inspect, inside: true))
            return null;

        var slot = world.RootSlot.AddSlot("ReferenceProxy");
        slot.Persistent.Value = false;
        slot.Tag.Value = "Developer";
        slot.GlobalPosition = position;

        var head = world.LocalUser?.Root?.HeadSlot;
        if (head != null)
        {
            float3 toHead = head.GlobalPosition - position;
            toHead.y = 0f;
            if (toHead.LengthSquared > 1e-6f)
                slot.GlobalRotation = floatQ.LookRotation(toHead.Normalized, float3.Up).Inverse;
        }
        float userScale = world.LocalUser?.Root?.Slot?.GlobalScale.y ?? 1f;
        userScale = userScale > 0.0001f ? userScale : 1f;
        slot.LocalScale.Value = float3.One * InspectorUI.PanelScale * userScale;

        var proxy = slot.AttachComponent<ReferenceProxy>();
        proxy.Target.Target = target;
        bool calls = !string.IsNullOrEmpty(method);
        if (calls)
            proxy.Method.Value = method!;
        // a method card is for the node tool, activating it would spawn a preview of the mesh it calls on
        proxy.SpawnInstanceOnActivate.Value = !calls && !IsProtectedElement(target);

        var grabbable = slot.AttachComponent<Grabbable>();
        grabbable.Scalable.Value = false;
        proxy.BindRelease();

        // ray target so a resting card clicks open without a grab
        // priority above the cards canvas, also an interaction target, so the laser picks this and primary takes the
        // ray activation path
        // hover radius covers the cards world size -xlinka
        var ray = slot.AttachComponent<RayTarget>();
        ray.InteractionPriority.Value = 2000;
        ray.HoverRadius.Value = 0.04f * userScale;
        ray.AllowActivation.Value = true;

        CardFace.Build(slot, InspectorUI.AccentColor, calls ? DescribeCall(target, method!) : Describe(target));
        return grabbable;
    }

    public static Localization.LocaleText DescribeCall(IWorldElement element, string method)
        => element is Component component
            ? Localization.LocaleText.Keyed("Inspector.Card.Call", "{0}() on {1} on {2}", method, component.GetType().Name, component.Slot?.SlotName.Value ?? "")
            : Localization.LocaleText.Plain($"{method}()");

    public static Localization.LocaleText Describe(IWorldElement element)
    {
        return element switch
        {
            Slot slot => InspectorPartsLocale.CardSlot(slot.SlotName.Value),
            Component component => InspectorPartsLocale.On(component.GetType().Name, component.Slot?.SlotName.Value ?? ""),
            ISyncMember member => Localization.LocaleText.Plain($"{InspectorUI.MemberDisplayName(member)} ({SyncMemberEditorBuilder.NiceTypeName(element.GetType())})"),
            _ => Localization.LocaleText.Plain(SyncMemberEditorBuilder.NiceTypeName(element.GetType())),
        };
    }
}
