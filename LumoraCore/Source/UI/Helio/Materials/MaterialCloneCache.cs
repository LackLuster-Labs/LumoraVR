// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Helio.UI;

public sealed class MaterialCloneCache
{
    private readonly Slot _root;
    private readonly Dictionary<ClipMaterialKey, Entry> _clipMaterials = new();
    private readonly Dictionary<PriorityMaterialKey, Entry> _priorityMaterials = new();
    private readonly Dictionary<StencilMaterialKey, Entry> _stencilMaterials = new();
    private int _frame;

    public MaterialCloneCache(Slot owner)
    {
        _root = owner.AddLocalSlot("MaterialCloneCache");
        _frame = 1;
    }

    public void BeginFrame()
    {
        _frame++;
        if (_frame == int.MaxValue)
        {
            _frame = 1;
            foreach (var entry in _clipMaterials.Values)
            {
                entry.LastUsedFrame = 0;
            }
            foreach (var entry in _priorityMaterials.Values)
            {
                entry.LastUsedFrame = 0;
            }
            foreach (var entry in _stencilMaterials.Values)
            {
                entry.LastUsedFrame = 0;
            }
        }
    }

    public IAssetProvider<MaterialAsset>? GetClippedMaterial(IAssetProvider<MaterialAsset>? source, in Rect clipRect)
    {
        if (source == null || source.IsDestroyed)
        {
            return null;
        }

        return source switch
        {
            UIUnlitMaterial unlit => GetClippedUIUnlit(unlit, clipRect),
            UITextMaterial text => GetClippedUIText(text, clipRect),
            _ => source,
        };
    }

    // keyed by surface index not priority, priorities shift with surface count and would re-mint every bloody clone
    // copy path rewrites RenderQueue on every fetch so a shifted priority updates in place -xlinka
    public IAssetProvider<MaterialAsset>? GetRenderPriorityMaterial(IAssetProvider<MaterialAsset>? source, int surfaceIndex, int renderPriority)
    {
        if (source == null || source.IsDestroyed)
        {
            return null;
        }

        return source switch
        {
            UIUnlitMaterial unlit => GetPriorityUIUnlit(unlit, surfaceIndex, renderPriority),
            UITextMaterial text => GetPriorityUIText(text, surfaceIndex, renderPriority),
            _ => source,
        };
    }

    public IAssetProvider<MaterialAsset>? GetStencilMaterial(IAssetProvider<MaterialAsset>? source, StencilRole role, Rect? clipRect)
    {
        if (source == null || source.IsDestroyed || role == StencilRole.None)
        {
            return source;
        }

        if (source is UIUnlitMaterial unlit)
        {
            return GetStencilUIUnlit(unlit, role, clipRect);
        }

        // text under a stencil mask gets shape-clipped too, Test only since masks are Image shapes, never text
        if (source is UITextMaterial text && role == StencilRole.Test)
        {
            return GetStencilUIText(text, clipRect);
        }

        return clipRect.HasValue ? GetClippedMaterial(source, clipRect.Value) : source;
    }

    private UITextMaterial GetStencilUIText(UITextMaterial source, Rect? clipRect)
    {
        var key = new StencilMaterialKey(source, StencilRole.Test, clipRect);
        if (!_stencilMaterials.TryGetValue(key, out var entry) || entry.Material is not UITextMaterial clone || clone.IsDestroyed)
        {
            var slot = _root.AddLocalSlot("StencilTestTextMaterial");
            clone = slot.AttachComponent<UIStencilTestTextMaterial>();
            entry = new Entry(slot, clone);
            _stencilMaterials[key] = entry;
        }

        entry.LastUsedFrame = _frame;
        CopyUIText(source, clone, clipRect, null);
        return clone;
    }

    private UIUnlitMaterial GetStencilUIUnlit(UIUnlitMaterial source, StencilRole role, Rect? clipRect)
    {
        var key = new StencilMaterialKey(source, role, clipRect);
        if (!_stencilMaterials.TryGetValue(key, out var entry) || entry.Material is not UIUnlitMaterial clone || clone.IsDestroyed)
        {
            var slot = _root.AddLocalSlot(role == StencilRole.Write ? "StencilWriteMaterial" : "StencilTestMaterial");
            clone = role == StencilRole.Write
                ? slot.AttachComponent<UIStencilWriteMaterial>()
                : slot.AttachComponent<UIStencilTestMaterial>();
            entry = new Entry(slot, clone);
            _stencilMaterials[key] = entry;
        }

        entry.LastUsedFrame = _frame;
        CopyUIUnlit(source, clone, clipRect, null);
        return clone;
    }

    // this chunks rebuild cycles. eager eviction re-mints on every settle-time priority shift
    // a fresh clone is a not-yet-applied material so the panel flashes broken -xlinka
    private const int EvictAfterCycles = 120;

    public void EndFrame()
    {
        List<ClipMaterialKey>? remove = null;
        foreach (var pair in _clipMaterials)
        {
            if (_frame - pair.Value.LastUsedFrame <= EvictAfterCycles)
            {
                continue;
            }

            remove ??= new List<ClipMaterialKey>();
            remove.Add(pair.Key);
        }

        if (remove == null)
        {
            RemoveUnusedPriorityMaterials();
            RemoveUnusedStencilMaterials();
            return;
        }

        foreach (var key in remove)
        {
            var entry = _clipMaterials[key];
            entry.Slot.Destroy();
            _clipMaterials.Remove(key);
        }

        RemoveUnusedPriorityMaterials();
        RemoveUnusedStencilMaterials();
    }

    // a clone whose original material is gone goes with it. a cache nothing calls EndFrame on never evicted, and its
    // clone held that material, its picture, and through those slots every view and card wired to them. a deleted loom
    // table stayed in memory whole, two gigabytes a delete - xlinka
    public void DropGone()
    {
        DropGone(_clipMaterials, static key => key.Source);
        DropGone(_priorityMaterials, static key => key.Source);
        DropGone(_stencilMaterials, static key => key.Source);
    }

    private static void DropGone<K>(Dictionary<K, Entry> entries, System.Func<K, IAssetProvider<MaterialAsset>> source) where K : notnull
    {
        List<K>? gone = null;
        foreach (var pair in entries)
        {
            if (source(pair.Key).IsDestroyed)
                (gone ??= new List<K>()).Add(pair.Key);
        }
        if (gone == null)
            return;
        foreach (var key in gone)
        {
            var entry = entries[key];
            if (!entry.Slot.IsDestroyed)
                entry.Slot.Destroy();
            entries.Remove(key);
        }
    }

    public void Destroy()
    {
        _root.Destroy();
        _clipMaterials.Clear();
        _priorityMaterials.Clear();
        _stencilMaterials.Clear();
    }

    private UIUnlitMaterial GetClippedUIUnlit(UIUnlitMaterial source, in Rect clipRect)
    {
        var key = new ClipMaterialKey(source, clipRect);
        if (!_clipMaterials.TryGetValue(key, out var entry) || entry.Material is not UIUnlitMaterial clone || clone.IsDestroyed)
        {
            var slot = _root.AddLocalSlot("ClipMaterial");
            clone = slot.AttachComponent<UIUnlitMaterial>();
            entry = new Entry(slot, clone);
            _clipMaterials[key] = entry;
        }

        entry.LastUsedFrame = _frame;
        CopyUIUnlit(source, clone, clipRect);
        return clone;
    }

    private UITextMaterial GetClippedUIText(UITextMaterial source, in Rect clipRect)
    {
        var key = new ClipMaterialKey(source, clipRect);
        if (!_clipMaterials.TryGetValue(key, out var entry) || entry.Material is not UITextMaterial clone || clone.IsDestroyed)
        {
            var slot = _root.AddLocalSlot("ClipTextMaterial");
            clone = slot.AttachComponent<UITextMaterial>();
            entry = new Entry(slot, clone);
            _clipMaterials[key] = entry;
        }

        entry.LastUsedFrame = _frame;
        CopyUIText(source, clone, clipRect);
        return clone;
    }

    private UIUnlitMaterial GetPriorityUIUnlit(UIUnlitMaterial source, int surfaceIndex, int renderPriority)
    {
        var key = new PriorityMaterialKey(source, surfaceIndex);
        if (!_priorityMaterials.TryGetValue(key, out var entry) || entry.Material is not UIUnlitMaterial clone || clone.IsDestroyed)
        {
            var slot = _root.AddLocalSlot("RenderPriorityMaterial");
            // keep the concrete type, stencil variants pick the shader per subclass and a plain UIUnlitMaterial
            // strips it -xlinka
            clone = AttachUIUnlitLike(slot, source);
            entry = new Entry(slot, clone);
            _priorityMaterials[key] = entry;
        }

        entry.LastUsedFrame = _frame;
        CopyUIUnlit(source, clone, null, RenderQueueForGodotPriority(renderPriority));
        // CopyUIUnlit only copies base Sync fields, carry ShowMaskGraphic over by hand
        if (source is UIStencilWriteMaterial sourceWrite && clone is UIStencilWriteMaterial cloneWrite)
        {
            cloneWrite.ShowMaskGraphic.Value = sourceWrite.ShowMaskGraphic.Value;
        }
        return clone;
    }

    // same concrete type as the source so the clone keeps the stencil shader variant -xlinka
    private static UIUnlitMaterial AttachUIUnlitLike(Slot slot, UIUnlitMaterial source)
    {
        return source switch
        {
            UIStencilWriteMaterial => slot.AttachComponent<UIStencilWriteMaterial>(),
            UIStencilTestMaterial => slot.AttachComponent<UIStencilTestMaterial>(),
            _ => slot.AttachComponent<UIUnlitMaterial>(),
        };
    }

    private static UITextMaterial AttachUITextLike(Slot slot, UITextMaterial source)
    {
        return source switch
        {
            UIStencilTestTextMaterial => slot.AttachComponent<UIStencilTestTextMaterial>(),
            _ => slot.AttachComponent<UITextMaterial>(),
        };
    }

    private UITextMaterial GetPriorityUIText(UITextMaterial source, int surfaceIndex, int renderPriority)
    {
        var key = new PriorityMaterialKey(source, surfaceIndex);
        if (!_priorityMaterials.TryGetValue(key, out var entry) || entry.Material is not UITextMaterial clone || clone.IsDestroyed)
        {
            var slot = _root.AddLocalSlot("RenderPriorityTextMaterial");
            // keep the concrete type or a stencil-test text clone loses the UI_TextStencil shader -xlinka
            clone = AttachUITextLike(slot, source);
            entry = new Entry(slot, clone);
            _priorityMaterials[key] = entry;
        }

        entry.LastUsedFrame = _frame;
        CopyUIText(source, clone, null, RenderQueueForGodotPriority(renderPriority));
        return clone;
    }

    private static void CopyUIUnlit(UIUnlitMaterial source, UIUnlitMaterial clone, in Rect clipRect)
        => CopyUIUnlit(source, clone, clipRect, null);

    private static void CopyUIUnlit(UIUnlitMaterial source, UIUnlitMaterial clone, Rect? clipRect, int? renderQueueOverride)
    {
        bool changed = false;
        changed |= SetTarget(clone.BaseTexture, source.BaseTexture.Target);
        changed |= SetDirectTexture(clone, source.DirectTexture);
        changed |= Set(clone.Tiling, source.Tiling.Value);
        changed |= Set(clone.TilingOffset, source.TilingOffset.Value);
        changed |= Set(clone.BaseColor, source.BaseColor.Value);
        changed |= Set(clone.UseVertexColor, source.UseVertexColor.Value);
        changed |= Set(clone.UseAlphaCutoff, source.UseAlphaCutoff.Value);
        changed |= Set(clone.AlphaCutoff, source.AlphaCutoff.Value);
        changed |= Set(clone.BlendMode, source.BlendMode.Value);
        changed |= Set(clone.Culling, source.Culling.Value);
        changed |= Set(clone.DepthWrite, source.DepthWrite.Value);
        changed |= Set(clone.DepthTest, source.DepthTest.Value);
        changed |= Set(clone.RenderQueue, renderQueueOverride ?? source.RenderQueue.Value);
        changed |= Set(clone.ColorWriteMask, source.ColorWriteMask.Value);
        changed |= Set(clone.StencilCompare, source.StencilCompare.Value);
        changed |= Set(clone.StencilAction, source.StencilAction.Value);
        changed |= Set(clone.StencilReference, source.StencilReference.Value);
        changed |= Set(clone.StencilWriteMask, source.StencilWriteMask.Value);
        changed |= Set(clone.StencilReadMask, source.StencilReadMask.Value);
        changed |= Set(clone.ClipRect, clipRect ?? source.ClipRect.Value);
        changed |= Set(clone.UseClipRect, clipRect.HasValue || source.UseClipRect.Value);
        changed |= Set(clone.ClipOffset, source.ClipOffset.Value);
        changed |= SetTarget(clone.MaskTexture, source.MaskTexture.Target);
        changed |= Set(clone.MaskTiling, source.MaskTiling.Value);
        changed |= Set(clone.MaskTilingOffset, source.MaskTilingOffset.Value);
        changed |= Set(clone.MaskMode, source.MaskMode.Value);
        changed |= Set(clone.DepthOffsetSlope, source.DepthOffsetSlope.Value);
        changed |= Set(clone.DepthOffsetUnits, source.DepthOffsetUnits.Value);
        changed |= Set(clone.TintHidden, source.TintHidden.Value);
        changed |= Set(clone.HiddenTint, source.HiddenTint.Value);
        changed |= Set(clone.TextureMode, source.TextureMode.Value);
        changed |= Set(clone.PlayFrames, source.PlayFrames.Value);

        if (changed)
        {
            clone.ForceUpdate();
        }
    }

    private static void CopyUIText(UITextMaterial source, UITextMaterial clone, in Rect clipRect)
        => CopyUIText(source, clone, clipRect, null);

    private static void CopyUIText(UITextMaterial source, UITextMaterial clone, Rect? clipRect, int? renderQueueOverride)
    {
        bool changed = false;
        changed |= SetTarget(clone.GlyphAtlas, source.GlyphAtlas.Target);
        changed |= SetDirectTexture(clone, source.DirectTexture);
        changed |= Set(clone.Tiling, source.Tiling.Value);
        changed |= Set(clone.TilingOffset, source.TilingOffset.Value);
        changed |= Set(clone.BaseColor, source.BaseColor.Value);
        changed |= Set(clone.UseVertexColor, source.UseVertexColor.Value);
        changed |= Set(clone.PixelRange, source.PixelRange.Value);
        changed |= Set(clone.UseMSDF, source.UseMSDF.Value);
        changed |= Set(clone.OutlineColor, source.OutlineColor.Value);
        changed |= Set(clone.OutlineWidth, source.OutlineWidth.Value);
        changed |= Set(clone.Weight, source.Weight.Value);
        changed |= Set(clone.EdgeSoftness, source.EdgeSoftness.Value);
        changed |= Set(clone.ShadowColor, source.ShadowColor.Value);
        changed |= Set(clone.ShadowOffset, source.ShadowOffset.Value);
        changed |= Set(clone.ShadowSoftness, source.ShadowSoftness.Value);
        changed |= Set(clone.UseAlphaCutoff, source.UseAlphaCutoff.Value);
        changed |= Set(clone.AlphaCutoff, source.AlphaCutoff.Value);
        changed |= Set(clone.BlendMode, source.BlendMode.Value);
        changed |= Set(clone.Culling, source.Culling.Value);
        changed |= Set(clone.DepthWrite, source.DepthWrite.Value);
        changed |= Set(clone.DepthTest, source.DepthTest.Value);
        changed |= Set(clone.RenderQueue, renderQueueOverride ?? source.RenderQueue.Value);
        changed |= Set(clone.ColorWriteMask, source.ColorWriteMask.Value);
        changed |= Set(clone.StencilCompare, source.StencilCompare.Value);
        changed |= Set(clone.StencilAction, source.StencilAction.Value);
        changed |= Set(clone.StencilReference, source.StencilReference.Value);
        changed |= Set(clone.StencilWriteMask, source.StencilWriteMask.Value);
        changed |= Set(clone.StencilReadMask, source.StencilReadMask.Value);
        changed |= Set(clone.ClipRect, clipRect ?? source.ClipRect.Value);
        changed |= Set(clone.UseClipRect, clipRect.HasValue || source.UseClipRect.Value);
        changed |= Set(clone.ClipOffset, source.ClipOffset.Value);

        if (changed)
        {
            clone.ForceUpdate();
        }
    }

    // clip_offset on every live clone, clip, priority and stencil, for render-offset scrolling
    // the clip rect stays fixed in canvas space and this pins the clip window to the viewport as the chunk slides. a
    // scroll is one uniform write per frame, no re-mesh or re-clone -xlinka
    public void SetClipOffset(float2 offset, bool persist)
    {
        foreach (var e in _clipMaterials.Values) SetClipOffsetOn(e.Material, offset, persist);
        foreach (var e in _priorityMaterials.Values) SetClipOffsetOn(e.Material, offset, persist);
        foreach (var e in _stencilMaterials.Values) SetClipOffsetOn(e.Material, offset, persist);
    }

    private static void SetClipOffsetOn(IAssetProvider<MaterialAsset> material, float2 offset, bool persist)
    {
        if (persist)
        {
            // rebuild path, write the Sync too. UpdateMaterial runs on structural rebuilds and would re-push the
            // baked 0 and snap the content back to the top -xlinka
            switch (material)
            {
                case UIUnlitMaterial u: u.ClipOffset.Value = offset; break;
                case UITextMaterial t: t.ClipOffset.Value = offset; break;
            }
        }
        // ApplyFloat2Now not SetFloat2. SetFloat2 only stages the value till a full ApplyChanges and the live scroll
        // path never runs one
        // so the shader never sees it and the content just stops moving, ffs. this flushes just clip_offset -xlinka
        material.Asset?.ApplyFloat2Now("ClipOffset", offset);
    }

    private void RemoveUnusedPriorityMaterials()
    {
        List<PriorityMaterialKey>? remove = null;
        foreach (var pair in _priorityMaterials)
        {
            if (_frame - pair.Value.LastUsedFrame <= EvictAfterCycles)
            {
                continue;
            }

            remove ??= new List<PriorityMaterialKey>();
            remove.Add(pair.Key);
        }

        if (remove == null)
        {
            return;
        }

        foreach (var key in remove)
        {
            var entry = _priorityMaterials[key];
            entry.Slot.Destroy();
            _priorityMaterials.Remove(key);
        }
    }

    private void RemoveUnusedStencilMaterials()
    {
        List<StencilMaterialKey>? remove = null;
        foreach (var pair in _stencilMaterials)
        {
            if (_frame - pair.Value.LastUsedFrame <= EvictAfterCycles)
            {
                continue;
            }

            remove ??= new List<StencilMaterialKey>();
            remove.Add(pair.Key);
        }

        if (remove == null)
        {
            return;
        }

        foreach (var key in remove)
        {
            var entry = _stencilMaterials[key];
            entry.Slot.Destroy();
            _stencilMaterials.Remove(key);
        }
    }

    // queue derived and explicit surface priority have to agree or coplanar surfaces fall back to distance sorting
    // queues 2501..2999 map to negative bands, from 3000 its ten per step and from 4000 one per step
    // priority -1 has no queue form and folds to -2 - xlinka
    private static int RenderQueueForGodotPriority(int renderPriority)
    {
        int priority = System.Math.Clamp(renderPriority, -128, 127);
        if (priority >= 100)
            return 4000 + priority - 100;
        if (priority >= 0)
            return 3000 + priority * 10;
        return System.Math.Min(2999, 2500 + System.Math.Max(1, ((priority + 128) * 500 + 126) / 127));
    }

    private static bool Set<T>(Sync<T> field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field.Value, value))
        {
            return false;
        }

        field.Value = value;
        return true;
    }

    private static bool SetTarget<T>(AssetRef<T> field, IAssetProvider<T>? target) where T : Asset
    {
        if (ReferenceEquals(field.Target, target))
        {
            return false;
        }

        field.Target = target!;
        return true;
    }

    private static bool SetDirectTexture(UIUnlitMaterial clone, TextureAsset? texture)
    {
        if (ReferenceEquals(clone.DirectTexture, texture))
        {
            return false;
        }

        clone.DirectTexture = texture!;
        return true;
    }

    private static bool SetDirectTexture(UITextMaterial clone, TextureAsset? texture)
    {
        if (ReferenceEquals(clone.DirectTexture, texture))
        {
            return false;
        }

        clone.DirectTexture = texture!;
        return true;
    }

    private sealed class Entry
    {
        public readonly Slot Slot;
        public readonly IAssetProvider<MaterialAsset> Material;
        public int LastUsedFrame;

        public Entry(Slot slot, IAssetProvider<MaterialAsset> material)
        {
            Slot = slot;
            Material = material;
        }
    }

    private readonly struct ClipMaterialKey
    {
        private readonly IAssetProvider<MaterialAsset> _material;
        private readonly Rect _clipRect;

        public IAssetProvider<MaterialAsset> Source => _material;

        public ClipMaterialKey(IAssetProvider<MaterialAsset> material, in Rect clipRect)
        {
            _material = material;
            _clipRect = clipRect;
        }

        public override bool Equals(object? obj)
        {
            return obj is ClipMaterialKey other
                && ReferenceEquals(_material, other._material)
                && _clipRect == other._clipRect;
        }

        public override int GetHashCode()
        {
            return System.HashCode.Combine(_material, _clipRect);
        }
    }

    private readonly struct PriorityMaterialKey
    {
        private readonly IAssetProvider<MaterialAsset> _material;
        private readonly int _surfaceIndex;

        public IAssetProvider<MaterialAsset> Source => _material;

        public PriorityMaterialKey(IAssetProvider<MaterialAsset> material, int surfaceIndex)
        {
            _material = material;
            _surfaceIndex = surfaceIndex;
        }

        public override bool Equals(object? obj)
        {
            return obj is PriorityMaterialKey other
                && ReferenceEquals(_material, other._material)
                && _surfaceIndex == other._surfaceIndex;
        }

        public override int GetHashCode()
        {
            return System.HashCode.Combine(_material, _surfaceIndex);
        }
    }

    private readonly struct StencilMaterialKey
    {
        private readonly IAssetProvider<MaterialAsset> _material;
        private readonly StencilRole _role;
        private readonly bool _hasClip;
        private readonly Rect _clipRect;

        public IAssetProvider<MaterialAsset> Source => _material;

        public StencilMaterialKey(IAssetProvider<MaterialAsset> material, StencilRole role, Rect? clipRect)
        {
            _material = material;
            _role = role;
            _hasClip = clipRect.HasValue;
            _clipRect = clipRect ?? default;
        }

        public override bool Equals(object? obj)
        {
            return obj is StencilMaterialKey other
                && ReferenceEquals(_material, other._material)
                && _role == other._role
                && _hasClip == other._hasClip
                && _clipRect == other._clipRect;
        }

        public override int GetHashCode()
        {
            return System.HashCode.Combine(_material, _role, _hasClip, _clipRect);
        }
    }
}
