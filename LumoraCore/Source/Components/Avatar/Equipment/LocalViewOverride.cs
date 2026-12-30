// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

// scale override of zero means shadows-only rendering, not a real zero scale
// on a BONE of a skinned mesh the hook collapses that bone for the wearer's eyes instead -xlinka
[ComponentCategory("Users/Avatar")]
public class LocalViewOverride : ImplementableComponent<IHook>
{
    private const float HideScaleEpsilon = 0.0001f;

    public readonly Sync<ViewContext> Context = new();

    public readonly Sync<bool>   HasPositionOverride = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> PositionOverride    = new();

    public readonly Sync<bool>   HasRotationOverride = new();
    public readonly Sync<floatQ> RotationOverride    = new();

    // float3.Zero hides in this context, mesh stops drawing but keeps casting
    public readonly Sync<bool>   HasScaleOverride = new();
    public readonly Sync<float3> ScaleOverride    = new();

    // meshes a hide collapses this slot's bones in. empty = every skinned mesh rigged to this slot or below, looked
    // up each time the hide comes on
    // avatar setup fills it with what it found so the list shows what's hidden and a mesh can be removed -xlinka
    public readonly SyncRefList<SkinnedMeshRenderer> SkinnedMeshRenderers = new();

    private readonly UserRootRegistrationTracker _userRootReg;

    // use current slot ancestry rather than renderer placement so detached head parts become visible - xlinka
    public int HierarchyVersion { get; private set; }

    public bool Covers(Slot? slot)
        => slot != null && !slot.IsDestroyed && Slot is { IsDestroyed: false } own
           && (ReferenceEquals(slot, own) || slot.IsDescendantOf(own));

    // a skinned mesh while any bone it is rigged to sits under the slot, a rigid one while its own slot does
    public bool CoversRenderer(SkinnedMeshRenderer? renderer)
        => renderer != null && !renderer.IsDestroyed && Slot is { IsDestroyed: false } own && renderer.BindsBoneUnder(own);

    public LocalViewOverride()
    {
        _userRootReg = new UserRootRegistrationTracker(this);
    }

    public bool HidesFromOwnView
        => Context.Value == ViewContext.UserView && HasScaleOverride.Value && IsEffectivelyZero(ScaleOverride.Value);

    public static bool IsEffectivelyZero(in float3 v)
    {
        return System.Math.Abs(v.x) < HideScaleEpsilon
            && System.Math.Abs(v.y) < HideScaleEpsilon
            && System.Math.Abs(v.z) < HideScaleEpsilon;
    }

    public void HideFromOwnView()
    {
        Context.Value = ViewContext.UserView;
        HasScaleOverride.Value = true;
        ScaleOverride.Value = float3.Zero;
    }

    public void CollectSkinnedRenderers(List<SkinnedMeshRenderer> output)
    {
        if (SkinnedMeshRenderers.Count > 0)
        {
            foreach (var listed in SkinnedMeshRenderers)
            {
                if (listed != null && !listed.IsDestroyed && !output.Contains(listed))
                    output.Add(listed);
            }
            return;
        }
        FindBoundRenderers(output);
    }

    // ignores the SkinnedMeshRenderers list, a moved bone moves every mesh rigged to it
    public void CollectBoundRenderers(List<SkinnedMeshRenderer> output) => FindBoundRenderers(output);

    // adds missing skinned meshes rigged here, removes ones whose loaded mesh binds nothing here, listed while still
    // loading. returns how many were added
    public int ListBoundRenderers()
    {
        var found = new List<SkinnedMeshRenderer>();
        FindBoundRenderers(found);
        for (int i = SkinnedMeshRenderers.Count - 1; i >= 0; i--)
        {
            var listed = SkinnedMeshRenderers[i];
            if (listed == null || listed.IsDestroyed || (!found.Contains(listed) && listed.KnowsWeightedBones))
                SkinnedMeshRenderers.RemoveAt(i);
        }
        int added = 0;
        foreach (var renderer in found)
        {
            if (SkinnedMeshRenderers.Contains(renderer))
                continue;
            SkinnedMeshRenderers.Add(renderer);
            added++;
        }
        return added;
    }

    private void FindBoundRenderers(List<SkinnedMeshRenderer> output)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        var root = OwnParts.Above<AvatarForm>(slot)?.Slot
                   ?? slot.ActiveUserRoot?.Slot
                   ?? TopmostUnderWorldRoot(slot);
        if (root == null || root.IsDestroyed)
            return;
        FindSkinnedRenderersBoundUnder(root, slot, output);
    }

    public static void FindSkinnedRenderersBoundUnder(Slot searchRoot, Slot bone, List<SkinnedMeshRenderer> output)
    {
        if (searchRoot == null || bone == null)
            return;
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(searchRoot))
        {
            if (renderer.IsDestroyed || output.Contains(renderer))
                continue;
            if (renderer.BindsBoneUnder(bone))
                output.Add(renderer);
        }
    }

    private static Slot? TopmostUnderWorldRoot(Slot slot)
    {
        var worldRoot = slot.World?.RootSlot;
        var walk = slot;
        while (walk.Parent != null && walk.Parent != worldRoot)
            walk = walk.Parent;
        return walk;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        _userRootReg.Attach();
        // equip reparents under the wearer, the hook gates on local user, and nothing else re-runs it on that change
        if (Slot != null)
        {
            Slot.ActiveUserRootChanged += OnActiveUserRootChanged;
            Slot.SubtreeStructureChanged += OnSubtreeChanged;
        }
    }

    private void OnActiveUserRootChanged(Slot _) => RunApplyChanges();

    private void OnSubtreeChanged(Slot _)
    {
        HierarchyVersion++;
        RunApplyChanges();
    }

    public override void OnInit()
    {
        base.OnInit();
        Context.Value          = ViewContext.UserView;
        RotationOverride.Value = floatQ.Identity;
        ScaleOverride.Value    = float3.One;
    }

    // the hook also gates on external camera since third-person/free-cam shows the full avatar, poke it when that
    // flips because no sync field changes
    private bool _lastExternalCamera;

    // an external view with its lens at the users own head, a wall pulled the orbit in, a focused panel zoomed back
    // through them, a free cam parked in their face, keeps the first-person head hide or the inside of the head fills
    // the view. lovely
    // user-scale metres, in/out gap so it cant flicker -xlinka
    private const float LensAtHeadIn = 0.3f;
    private const float LensAtHeadOut = 0.4f;
    private static bool _lensAtHead;

    public static bool ExternalViewShowsHead
    {
        get
        {
            // a posed head left where the view stood is seen from outside like any other -xlinka
            if (BodyPoser.OwnHeadAway)
                return true;
            if (!UserInputState.FocusedExternalCameraActive)
                return false;
            var input = Engine.Current?.InputInterface;
            var root = Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root;
            var head = root?.HeadSlot;
            if (input == null || !input.DesktopCameraPoseValid || root == null || head == null || head.IsDestroyed)
                return true;
            float scale = System.MathF.Max(root.GlobalScale, 0.01f);
            float distance = float3.Distance(input.DesktopCameraPosition, head.GlobalPosition) / scale;
            _lensAtHead = distance < (_lensAtHead ? LensAtHeadOut : LensAtHeadIn);
            return !_lensAtHead;
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        bool external = ExternalViewShowsHead;
        if (external != _lastExternalCamera)
        {
            _lastExternalCamera = external;
            RunApplyChanges();
        }
    }

    public override void OnDestroy()
    {
        if (Slot != null)
        {
            Slot.ActiveUserRootChanged -= OnActiveUserRootChanged;
            Slot.SubtreeStructureChanged -= OnSubtreeChanged;
        }
        _userRootReg.Detach();
        base.OnDestroy();
    }
}
