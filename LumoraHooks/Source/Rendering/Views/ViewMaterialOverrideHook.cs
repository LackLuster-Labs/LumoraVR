// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks;

// view specific copies use the requested materials and view band, overridden meshes stay out of batching and
// occlusion and skinned copies share skin, skeleton and weights - xlinka
[ImplementableHook(typeof(ViewMaterialOverride))]
public sealed class ViewMaterialOverrideHook : ComponentHook<ViewMaterialOverride>
{
    private const int MatchFrames = 5;

    private static readonly List<ViewMaterialOverrideHook> Live = new();
    private static bool _ticking;
    private static int _frame;

    private ImplementableComponent? _target;
    private MeshInstance3D? _original;
    private ViewCopy? _copy;
    private ViewMaterialScope _scope;
    private uint _before;
    private int _viewLayers;
    private readonly List<Material?> _owned = new();

    protected override bool ReadsNodePose => false;

    internal MeshInstance3D? CopyInstance => _copy?.Instance;

    public override void ApplyChanges()
    {
        var target = Owner.Enabled ? Owner.Target : null;
        if (target == null || !Owner.AppliesHere)
        {
            Release();
            return;
        }
        if (!ReferenceEquals(target, _target) || Owner.View.Value != _scope)
            Release();
        _target = target;
        _scope = Owner.View.Value;
        if (!Live.Contains(this))
            Live.Add(this);
        if (!_ticking && global::Godot.Engine.GetMainLoop() is SceneTree tree)
        {
            _ticking = true;
            tree.ProcessFrame += Tick;
        }
        Refresh(true);
    }

    public override void Destroy(bool destroyingWorld)
    {
        Release();
        base.Destroy(destroyingWorld);
    }

    private static void Tick()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("ViewMaterialOverrideHook");
        if (++_frame % MatchFrames != 0)
            return;
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            if (i < Live.Count)
                Live[i].Refresh(false);
        }
    }

    private void Refresh(bool all)
    {
        var target = _target;
        if (target == null || target.IsDestroyed || Owner == null || Owner.IsDestroyed)
        {
            Release();
            return;
        }
        var instance = InstanceOf(target);
        if (instance == null || !instance.IsInsideTree())
        {
            DropCopy();
            return;
        }
        if (!ReferenceEquals(instance, _original) || _copy == null || !GodotObject.IsInstanceValid(_copy.Instance))
        {
            DropCopy();
            if (!Take(instance, target))
                return;
            all = true;
        }
        if (!_copy!.Keep(instance))
        {
            DropCopy();
            return;
        }
        if (target is MeshRenderer renderer && renderer.ViewLayers != _viewLayers)
            renderer.SetViewLayers(_viewLayers);
        FindOwned(instance, target);
        ViewCopy.Match(instance, _copy.Instance, all, Owned);
        var copy = _copy.Instance;
        // the eyes and the window only draw a toon too big for an ubershader once its own bloody pipelines exist, so
        // the copy keeps the stand-in till its drawn with them. every other scope is a side view, drawn as stock -xlinka
        bool hold = PipelineHold.On && _scope is ViewMaterialScope.OwnEyes or ViewMaterialScope.ThirdPerson;
        if (hold)
            Hold.BeginPass(copy);
        for (int i = 0; i < _owned.Count && i < copy.GetSurfaceOverrideMaterialCount(); i++)
        {
            var material = _owned[i];
            if (hold && material != null && _ownedToon[i] is { } toon
                && Hold.Wear(copy.GetSurfaceOverrideMaterial(i), AvatarFallbackMaterial.WhileShaderArrives(toon) ?? LoadingPlaceholderMaterial.Get(), material) is { } held)
                material = held;
            if (material != null && !ReferenceEquals(copy.GetSurfaceOverrideMaterial(i), material))
                copy.SetSurfaceOverrideMaterial(i, material);
        }
    }

    // refreshed every few frames anyway, so a view change needs nothing from here
    private PipelineHold? _pipelineHold;
    private PipelineHold Hold => _pipelineHold ??= new PipelineHold(static () => { });
    private readonly List<PoiyomiMaterial?> _ownedToon = new();

    private bool Owned(int surface) => surface < _owned.Count && _owned[surface] != null;

    private void FindOwned(MeshInstance3D instance, ImplementableComponent target)
    {
        _owned.Clear();
        _ownedToon.Clear();
        // a wearer with this world behind another shows the away look in every view, the copy wears what the body wears
        bool away = target is MeshRenderer { LocalAway: true } or SkinnedMeshRenderer { LocalAway: true };
        int surfaces = instance.GetSurfaceOverrideMaterialCount();
        for (int i = 0; i < surfaces; i++)
        {
            int index = MaterialIndexOf(target, i);
            var provider = index >= 0 && !away ? Owner.OverrideFor(index) : null;
            _owned.Add(provider?.Asset is MaterialAsset asset ? asset.SharedGodotMaterial as Material ?? asset.GodotMaterial as Material : null);
            _ownedToon.Add(provider as PoiyomiMaterial);
        }
    }

    private static int MaterialIndexOf(ImplementableComponent target, int surface)
    {
        switch (target)
        {
            case MeshRenderer renderer:
                int index = renderer.Hook is IViewMaterialTarget hooked ? hooked.MaterialIndexOf(surface) : surface;
                return renderer.Materials.Count == 0 ? -1 : System.Math.Min(index, renderer.Materials.Count - 1);
            case SkinnedMeshRenderer skinned:
                return skinned.Hook is SkinnedMeshHook skinnedHook ? skinnedHook.MaterialIndexOf(surface) : surface;
        }
        return -1;
    }

    private static MeshInstance3D? InstanceOf(ImplementableComponent target) => target switch
    {
        MeshRenderer renderer => (renderer.Hook as IDrawnInstance)?.DrawnInstance is { } drawn && GodotObject.IsInstanceValid(drawn) ? drawn : null,
        SkinnedMeshRenderer skinned => (skinned.Hook as SkinnedMeshHook)?.PictureSource,
        _ => null,
    };

    private bool Take(MeshInstance3D instance, ImplementableComponent target)
    {
        var renderer = target as MeshRenderer;
        // a mesh renderer's own layers are what its hook would give it without our view layers
        _before = renderer != null && renderer.ViewLayers != 0 && renderer.ViewLayers == _viewLayers
            ? _before
            : CameraHiding.OriginalOf(instance) ?? instance.Layers;
        uint band;
        uint seen;
        System.Func<uint, uint> notIn;
        switch (_scope)
        {
            case ViewMaterialScope.OtherViews:
                band = (uint)RenderHelper.LOCAL_HEAD_LAYER;
                seen = RenderHelper.OtherViewsSee;
                notIn = before => (before & RenderHelper.EYES_MASK) != 0 ? (uint)RenderHelper.EYES_ONLY_LAYER : 0u;
                break;
            default:
                var context = ContextOf(_scope);
                band = RenderHelper.OnlyIn(context);
                seen = RenderHelper.SeenIn(context);
                notIn = before => RenderHelper.NotIn(context, before);
                break;
        }
        if ((_before & seen) == 0)
            return false;
        bool cameras = _scope == ViewMaterialScope.Camera;
        if (renderer != null)
        {
            _copy = ViewCopy.Take(instance, "ViewMaterials", band, seen, notIn, cameras, topLevel: false, manageOriginal: false);
            _viewLayers = unchecked((int)notIn(_before));
            renderer.SetViewLayers(_viewLayers);
        }
        else
        {
            _copy = ViewCopy.Take(instance, "ViewMaterials", band, seen, notIn, cameras, topLevel: false);
        }
        if (_copy == null)
            return false;
        _original = instance;
        ViewCopy.Match(instance, _copy.Instance, true);
        if (instance.Skin != null && instance.GetNodeOrNull(instance.Skeleton) is Skeleton3D skeleton)
            _copy.Instance.Skeleton = _copy.Instance.GetPathTo(skeleton);
        if (target is SkinnedMeshRenderer && target.Hook is SkinnedMeshHook body)
            body.FollowWeights(_copy.Instance, true);
        return true;
    }

    private static ViewContext ContextOf(ViewMaterialScope scope) => scope switch
    {
        ViewMaterialScope.OwnEyes => ViewContext.UserView,
        ViewMaterialScope.ThirdPerson => ViewContext.ExternalView,
        ViewMaterialScope.Mirror => ViewContext.Mirror,
        ViewMaterialScope.Portal => ViewContext.Portal,
        ViewMaterialScope.Camera => ViewContext.Camera,
        _ => ViewContext.Any,
    };

    private void DropCopy()
    {
        if (_copy != null)
        {
            if (_target is SkinnedMeshRenderer && _target.Hook is SkinnedMeshHook body)
                body.FollowWeights(_copy.Instance, false);
            if (_original != null)
                _copy.Release(_original);
        }
        _copy = null;
        _original = null;
        if (_target is MeshRenderer { IsDestroyed: false } renderer && _viewLayers != 0 && renderer.ViewLayers == _viewLayers)
            renderer.SetViewLayers(0);
        _viewLayers = 0;
    }

    private void Release()
    {
        DropCopy();
        _target = null;
        Live.Remove(this);
    }
}
