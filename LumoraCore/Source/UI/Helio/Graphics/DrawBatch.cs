// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Helio.UI;

public sealed class DrawBatch
{
    public sealed class RenderData
    {
        private const int DefaultLogicalRenderQueue = 3000;
        private const int GodotRenderPriorityMin = -128;
        private const int GodotRenderPriorityMax = 127;
        private const int OverlayCanvasBandLow = 112;
        // Canvas.TopOverlay, over every other overlay canvas and the userspace surfaces under them at priority 111
        private const int TopOverlayBandLow = 124;

        private readonly Dictionary<SurfaceKey, List<PhosTriangleSubmesh>> _requestedMaterials = new();
        // filled on main, drained on the worker in EmitQueued
        // worker never walks the live slot tree, Bounds gets measured on main -xlinka
        private readonly List<(Graphic Graphic, Rect? Clip, Rect? RidingClip, StencilRole Stencil, Rect? Bounds, float Turn, float2 Pivot)> _emitQueue = new();
        private readonly DrawBatch _chunk;
        // submeshes opened this pass in creation order with their box so far and stencil role, surface order IS draw
        // order and GetSubmesh needs both to tell whether a graphic can drop back into an earlier surface - xlinka
        private readonly List<SubmeshSpan> _submeshSpans = new();
        private readonly Dictionary<PhosTriangleSubmesh, int> _spanOfSubmesh = new();
        // null box = spread unknown -xlinka
        private int _graphicFirstSpan;
        private readonly List<int> _graphicAdoptedSpans = new();
        private Rect? _graphicBounds;
        private Rect? _clipRect;
        private Rect? _ridingClipRect;
        private StencilRole _stencilRole;
        private bool _graphicTrims;
        // latch so the render-priority band exhaustion warning fires once per RenderData, not every submit -xlinka
        private bool _loggedBandExhaustion;
        // last submit drew a sheet wall as surface 0, with this material
        private bool _hasWall;
        private SurfaceMap _wallMap;

        public PhosMesh Mesh { get; } = new();
        public Rect? ClipRect => _clipRect;

        // frames a second, 0 for none. GPU clock moves frames so on-change capture hosts have to recapture at this rate
        public float PlayingFps { get; private set; }

        public void NotePlaying(float fps)
        {
            if (fps > PlayingFps)
                PlayingFps = fps;
        }

        public bool SuppressGeometryClip { get; set; }

        // material rect is a fixed canvas-space window and cant ride a live offset, so riding masks only trim at bake -xlinka
        public Rect? GeometryClipRect => SuppressGeometryClip ? _ridingClipRect : _clipRect;

        public RenderData(DrawBatch chunk)
        {
            _chunk = chunk;
            PrepareMesh();
        }

        public void SetClipRect(Rect? clipRect, Rect? ridingClipRect = null)
        {
            _clipRect = clipRect;
            _ridingClipRect = ridingClipRect;
        }

        public void SnapshotState()
        {
            PlayingFps = 0f;
            DropBuilt();
            Mesh.Clear();
            _requestedMaterials.Clear();
            _emitQueue.Clear();
            _submeshSpans.Clear();
            _spanOfSubmesh.Clear();
            _graphicFirstSpan = 0;
            _graphicAdoptedSpans.Clear();
            _graphicBounds = null;
            PrepareMesh();
        }

        // bounds = canvas-local box this graphic's geometry stays inside, null when unknown. everything opened from
        // here until the next BeginGraphic belongs to it -xlinka
        public void BeginGraphic(Rect? bounds)
        {
            _graphicFirstSpan = _submeshSpans.Count;
            _graphicAdoptedSpans.Clear();
            _graphicBounds = bounds;
        }

        // turn is radians counter clockwise about pivot, bounds already turned with it
        public void QueueGraphic(Graphic graphic, Rect? clip, Rect? ridingClip = null, StencilRole stencil = StencilRole.None, Rect? bounds = null,
            float turn = 0f, float2 pivot = default)
        {
            _emitQueue.Add((graphic, clip, ridingClip, stencil, bounds, turn, pivot));
        }

        // WORKER, no slot/datamodel access and no tree walk, materials are keyed by identity and resolved at submit
        // just each graphics EmitGeometry reading its snapshot + stable ArrangedRect into this mesh - xlinka
        public void EmitQueued()
        {
            for (int i = 0; i < _emitQueue.Count; i++)
            {
                var (graphic, clip, ridingClip, stencil, bounds, turn, pivot) = _emitQueue[i];
                BeginGraphic(bounds);
                SetClipRect(clip, ridingClip);
                _stencilRole = stencil;
                _graphicTrims = graphic.TrimsGeometryToClip;
                int from = Mesh.VertexCount;
                graphic.EmitGeometry(this);
                if (turn != 0f)
                    TurnVertices(from, turn, pivot);
            }
            _graphicTrims = false;
            PushForward();
        }

        private void TurnVertices(int from, float turn, in float2 pivot)
        {
            float cos = System.MathF.Cos(turn), sin = System.MathF.Sin(turn);
            for (int i = from; i < Mesh.VertexCount; i++)
            {
                var at = Mesh.RawPositions[i];
                float x = at.x - pivot.x, y = at.y - pivot.y;
                Mesh.RawPositions[i] = new float3(pivot.x + x * cos - y * sin, pivot.y + x * sin + y * cos, at.z);
            }
        }

        // merges forward only across non-overlapping surfaces, sheet walls stay first - xlinka
        private readonly List<PhosTriangleSubmesh?> _spanSubmesh = new();
        private readonly List<List<PhosTriangleSubmesh>?> _spanList = new();

        private void PushForward()
        {
            int count = _submeshSpans.Count;
            if (count < 3)
                return;
            _spanSubmesh.Clear();
            _spanList.Clear();
            for (int i = 0; i < count; i++)
            {
                _spanSubmesh.Add(null);
                _spanList.Add(null);
            }
            foreach (var pair in _requestedMaterials)
            {
                foreach (var submesh in pair.Value)
                {
                    int span = _spanOfSubmesh[submesh];
                    _spanSubmesh[span] = submesh;
                    _spanList[span] = pair.Value;
                }
            }

            for (int i = _chunk.IsSheet ? 1 : 0; i < count - 1; i++)
            {
                var moving = _spanSubmesh[i];
                var span = _submeshSpans[i];
                if (moving == null || moving.IndexCount == 0)
                    continue;
                for (int j = i + 1; j < count; j++)
                {
                    var next = _spanSubmesh[j];
                    if (next == null || next.IndexCount == 0)
                        continue;
                    if (ReferenceEquals(_spanList[j], _spanList[i]))
                    {
                        Join(i, j);
                        break;
                    }
                    var later = _submeshSpans[j];
                    if (!span.BoundsKnown || later.Stencil != span.Stencil || !later.BoundsKnown || later.Bounds.Overlaps(span.Bounds))
                        break;
                }
            }
            _spanSubmesh.Clear();
            _spanList.Clear();
        }

        // span i's triangles go in ahead of span j's, drawn where j draws
        private void Join(int i, int j)
        {
            var moving = _spanSubmesh[i]!;
            var into = _spanSubmesh[j]!;
            moving.Append(into);
            int at = Mesh.Submeshes.IndexOf(into);
            Mesh.Submeshes[at] = moving;
            Mesh.Submeshes.Remove(moving);
            _spanList[j]!.Remove(into);
            _spanOfSubmesh.Remove(into);
            _spanOfSubmesh[moving] = j;
            var span = _submeshSpans[j];
            var gone = _submeshSpans[i];
            span.BoundsKnown = span.BoundsKnown && gone.BoundsKnown;
            span.Bounds = span.BoundsKnown ? span.Bounds.Encapsulate(gone.Bounds) : default;
            _submeshSpans[j] = span;
            _spanSubmesh[j] = moving;
            _spanSubmesh[i] = null;
        }

        // WORKER after EmitQueued, the renderers own surfaces in emission order. submit only keeps them when the
        // render queue sort left that order alone, otherwise the hook converts on main -xlinka
        private object? _built;
        private readonly List<PhosTriangleSubmesh> _builtOrder = new();

        internal void BuildSurfaces()
        {
            var builder = SurfacePacking.Builder;
            if (builder == null)
                return;
            _builtOrder.Clear();
            foreach (var submesh in Mesh.Submeshes)
            {
                if (submesh is PhosTriangleSubmesh triangles && triangles.IndexCount > 0)
                    _builtOrder.Add(triangles);
            }
            if (_builtOrder.Count == 0)
                return;
            // a build that throws only costs this chunk its head start, never the cycle
            try
            {
                _built = builder.Build(Mesh, _builtOrder);
            }
            catch (System.Exception ex)
            {
                _built = null;
                if (!_loggedBuildFailure)
                {
                    _loggedBuildFailure = true;
                    Logger.Warn($"[Helio] chunk surface build failed, the hook uploads it: {ex}");
                }
            }
        }

        private static bool _loggedBuildFailure;

        private object? TakeBuilt()
        {
            var built = _built;
            _built = null;
            if (built == null)
                return null;
            int surface = 0;
            foreach (var submesh in Mesh.Submeshes)
            {
                if (submesh is not PhosTriangleSubmesh triangles || triangles.IndexCount <= 0)
                    continue;
                if (surface >= _builtOrder.Count || !ReferenceEquals(_builtOrder[surface], triangles))
                {
                    SurfacePacking.Drop(built);
                    return null;
                }
                surface++;
            }
            if (surface == _builtOrder.Count)
                return built;
            SurfacePacking.Drop(built);
            return null;
        }

        internal void DropBuilt()
        {
            SurfacePacking.Drop(_built);
            _built = null;
        }

        // a graphic trimming its own geometry on a non-scrolling chunk drops the window so masks can share a
        // material. scrolled content keeps the window, baked whole and cut at render -xlinka
        private Rect? MaterialClip => _graphicTrims && !SuppressGeometryClip ? null : _clipRect;

        public PhosTriangleSubmesh GetSubmesh(IAssetProvider<MaterialAsset>? material)
            => GetSubmesh(new SurfaceKey(material, null, null, MaterialClip, _stencilRole));

        public PhosTriangleSubmesh GetSubmesh(IAssetProvider<MaterialAsset>? material, SurfaceMapper mapper)
            => GetSubmesh(new SurfaceKey(material, null, mapper, MaterialClip, _stencilRole));

        public PhosTriangleSubmesh GetSubmesh(IAssetProvider<MaterialAsset>? material, object? key, SurfaceMapper? mapper)
            => GetSubmesh(new SurfaceKey(material, key, mapper, MaterialClip, _stencilRole));

        // surface order is draw order and the renderer drops surfaces past 256, so only reuse an earlier same-material
        // surface over non-overlapping later bounds with no stencil barrier, unmeasured bounds get their own - xlinka
        public PhosTriangleSubmesh GetSubmesh(in SurfaceKey key)
        {
            if (!_requestedMaterials.TryGetValue(key, out var submeshes))
            {
                submeshes = new List<PhosTriangleSubmesh>();
                _requestedMaterials.Add(key, submeshes);
            }

            if (submeshes.Count > 0)
            {
                var candidate = submeshes[submeshes.Count - 1];
                int span = _spanOfSubmesh[candidate];
                // a multi-material graphic keeps hopping surfaces and re-testing each hop would open one per hop
                // its own parts dont overlap so order inside one graphic is safe - xlinka
                if (span >= _graphicFirstSpan || _graphicAdoptedSpans.Contains(span))
                {
                    CoverSpan(span);
                    return candidate;
                }

                if (CanReachBack(span))
                {
                    _graphicAdoptedSpans.Add(span);
                    CoverSpan(span);
                    return candidate;
                }
            }

            var submesh = new PhosTriangleSubmesh(Mesh);
            Mesh.Submeshes.Add(submesh);
            submeshes.Add(submesh);
            _spanOfSubmesh[submesh] = _submeshSpans.Count;
            _submeshSpans.Add(new SubmeshSpan
            {
                Bounds = _graphicBounds ?? default,
                BoundsKnown = _graphicBounds.HasValue,
                Stencil = key.Stencil,
            });
            return submesh;
        }

        // everything opened after this span draws over it, reaching back is only safe when the current graphic covers
        // none of that and no stencil role changed, a mask writer has to stay in front of what it masks - xlinka
        private bool CanReachBack(int span)
        {
            if (!_graphicBounds.HasValue)
            {
                return false;
            }

            var bounds = _graphicBounds.Value;
            for (int i = span + 1; i < _submeshSpans.Count; i++)
            {
                var later = _submeshSpans[i];
                if (later.Stencil != _stencilRole || !later.BoundsKnown || later.Bounds.Overlaps(bounds))
                {
                    return false;
                }
            }

            return true;
        }

        // grow a span's box by what the current graphic just put in it. once anything unmeasured lands in a span its
        // box is a lie, so it stays unknown and nothing reaches back past it -xlinka
        private void CoverSpan(int index)
        {
            var span = _submeshSpans[index];
            if (!span.BoundsKnown)
            {
                return;
            }

            if (_graphicBounds.HasValue)
            {
                span.Bounds = span.Bounds.Encapsulate(_graphicBounds.Value);
            }
            else
            {
                span.Bounds = default;
                span.BoundsKnown = false;
            }

            _submeshSpans[index] = span;
        }

        public T AttachPropertyBlock<T>() where T : Component, IAssetProvider<MaterialPropertyBlockAsset>, new()
        {
            _chunk.SetupComponents();
            return _chunk.ChunkSlot.AddLocalSlot("PropertyBlock").AttachComponent<T>();
        }

        // static, no capture, a stable delegate reference keeps same-texture submeshes batching
        public static readonly SurfaceMapper ImageTexture =
            (rd, baseMaterial, key, usingDefault) =>
            {
                // a texture destroyed between emit and submit, a rebuilt row taking its preview with it, throws on bind
                // and kills the whole submit cycle, so it goes out bare once and the next rebuild drops it - xlinka
                if (key is not IAssetProvider<TextureAsset> texture || texture.IsDestroyed)
                {
                    return new SurfaceMap(baseMaterial);
                }

                return usingDefault
                    ? new SurfaceMap(rd.GetSharedImageMaterial(texture))
                    : new SurfaceMap(baseMaterial, rd.GetSharedImageBlock(texture));
            };

        // same for an animated picture shown still, first frame from a material that doesnt play it
        public static readonly SurfaceMapper ImageTextureStill =
            (rd, baseMaterial, key, usingDefault) =>
            {
                if (key is not IAssetProvider<TextureAsset> texture || texture.IsDestroyed)
                    return new SurfaceMap(baseMaterial);
                return usingDefault
                    ? new SurfaceMap(rd.GetSharedImageMaterial(texture, still: true))
                    : new SurfaceMap(baseMaterial, rd.GetSharedImageBlock(texture));
            };

        public static readonly SurfaceMapper TextAtlas =
            (rd, baseMaterial, key, usingDefault) =>
                key is TextureAsset atlas ? new SurfaceMap(rd.GetSharedTextMaterial(atlas)) : new SurfaceMap(baseMaterial);

        public UITextMaterial GetSharedTextMaterial(TextureAsset atlas) => _chunk.GetSharedTextMaterial(atlas);

        public BaseTexturePropertyBlock GetSharedImageBlock(IAssetProvider<TextureAsset> texture) => _chunk.GetSharedImageBlock(texture);

        public UIUnlitMaterial GetSharedImageMaterial(IAssetProvider<TextureAsset> texture, bool still = false) => _chunk.GetSharedImageMaterial(texture, still);

        internal void SubmitChanges(int sortingOrder)
        {
            _chunk.SetupComponents();
            EnsureComponents();
            _chunk.OrderIndex = sortingOrder;
            _chunk.ApplyOrderToRenderer();
            AssignMaterials();

            _chunk.MeshRenderer!.PerSurfaceOrdering = Canvas.UnboundedRenderOrder;
            ApplyWallLead();
            _chunk.MeshRenderer.Enabled.Value = Mesh.VertexCount > 0 && _chunk.Canvas.Enabled.Value;
            _chunk.MeshProvider!.SetMesh(Mesh, TakeBuilt());

            // fucking godot wipes surface override materials on every ClearSurfaces + AddSurfaceFromArrays and the
            // SyncRef sees no change so flag it by hand or surfaces after frame 0 render bare. dont remove - xlinka
            _chunk.MeshRenderer.FlagSurfacesDirty();
        }

        private void AssignMaterials()
        {
            int count = PrepareSurfaces();
            var renderer = _chunk.MeshRenderer!;
            renderer.Materials.EnsureExactCount(count);
            renderer.SurfaceOverrides.EnsureExactCount(count);
            renderer.EnsureExactSurfaceRenderPriorityCount(count);

            System.Span<int> priorities = count <= 256 ? stackalloc int[count] : new int[count];
            BuildPerSurfacePriorities(priorities, _chunk.RenderOnTop, _chunk.OverlayLevel,
                _chunk.Canvas?.DrawsOverlay == true, _chunk.ContainsChunks, _hasWall);

            int index = 0;
            foreach (var submesh in Mesh.Submeshes)
            {
                if (submesh is not PhosTriangleSubmesh triangles || triangles.IndexCount == 0)
                    continue;
                if (!_spanOfSubmesh.TryGetValue(triangles, out int span))
                {
                    index++;
                    continue;
                }
                var map = _submeshSpans[span].Map;
                int priority = priorities[index];
                renderer.SetSurfaceRenderPriority(index, priority);
                var clone = _chunk.GetRenderPriorityMaterial(map.MappedMaterial, index, priority);
                SetMaterialTargets(index, new SurfaceMap(clone, map.MappedBlock));
                index++;
            }
        }

        private int PrepareSurfaces()
        {
            bool needsOrderCheck = false;
            int? commonQueue = null;
            _hasWall = false;
            _wallMap = default;
            var first = _chunk.IsSheet && Mesh.Submeshes.Count > 0 ? Mesh.Submeshes[0] : null;
            foreach (var pair in _requestedMaterials)
            {
                var map = SurfaceMapFor(pair.Key);
                int queue = GetLogicalRenderQueue(map.MappedMaterial);
                foreach (var submesh in pair.Value)
                {
                    int index = _spanOfSubmesh[submesh];
                    var span = _submeshSpans[index];
                    span.Map = map;
                    span.Queue = submesh.IndexCount > 0 ? queue : DefaultLogicalRenderQueue;
                    _submeshSpans[index] = span;
                    commonQueue ??= span.Queue;
                    needsOrderCheck |= span.Queue != commonQueue || span.Stencil == StencilRole.Write;
                    if (submesh.IndexCount == 0)
                        continue;
                    if (ReferenceEquals(submesh, first) && pair.Key.Stencil == StencilRole.None
                        && map.MappedMaterial is UIUnlitMaterial material && material.DepthWrite.Value == ZWrite.On)
                    {
                        _hasWall = true;
                        _wallMap = map;
                    }
                }
            }

            var surfaces = Mesh.Submeshes;
            int count = 0;
            foreach (var surface in surfaces)
                if (surface is PhosTriangleSubmesh { IndexCount: > 0 })
                    count++;
            // Most rows have one queue and no stencil writers.
            if (!needsOrderCheck)
                return count;
            for (int i = 1; i < surfaces.Count; i++)
            {
                if (CompareSurfaces(surfaces[i - 1], surfaces[i]) <= 0)
                    continue;
                surfaces.Sort(CompareSurfaces);
                break;
            }
            return count;
        }

        // Join moves the surviving triangles to the later span, so span order still breaks ties.
        private int CompareSurfaces(PhosSubmesh left, PhosSubmesh right)
        {
            return DrawOrder(left).CompareTo(DrawOrder(right));
        }

        private (int Layer, int Queue, int Index) DrawOrder(PhosSubmesh surface)
        {
            if (surface is not PhosTriangleSubmesh triangles || !_spanOfSubmesh.TryGetValue(triangles, out int index))
                return (2, DefaultLogicalRenderQueue, int.MaxValue);
            var span = _submeshSpans[index];
            int layer = _hasWall && index == 0 ? 0 : span.Stencil == StencilRole.Write ? 1 : 2;
            return (layer, span.Queue, index);
        }

        // the canvas moved this sheet's wall among the walls, only that surface's priority and clone change
        internal void ApplyWallPriority()
        {
            var renderer = _chunk.MeshRenderer;
            if (!_hasWall || renderer == null || renderer.IsDestroyed || renderer.Materials.Count == 0)
                return;
            int priority = _chunk.WallPriority;
            renderer.SetSurfaceRenderPriority(0, priority);
            var clonedMaterial = _chunk.GetRenderPriorityMaterial(_wallMap.MappedMaterial, 0, priority);
            SetMaterialTargets(0, new SurfaceMap(clonedMaterial, _wallMap.MappedBlock));
            ApplyWallLead();
        }

        // per-surface order has no bands, the wall goes down by its key which the canvas put ahead of every sheets
        // own surfaces, nearest sheet first - xlinka
        private void ApplyWallLead()
        {
            var renderer = _chunk.MeshRenderer;
            if (renderer == null || renderer.IsDestroyed)
                return;
            float? lead = Canvas.UnboundedRenderOrder && _hasWall ? _chunk.WallSortKey : null;
            if (renderer.LeadSurfaceSortingOffset != lead)
                renderer.LeadSurfaceSortingOffset = lead;
        }

        // transparent priorities are -128..127, root and wall bands below 0, nested 0..63, overlays 64..111, overlay
        // canvases 112..123, top canvases 124..127. nested backings pack low, userspace composites stay at 111 - xlinka
        private void BuildPerSurfacePriorities(System.Span<int> result, bool renderOnTop, int overlayLevel, bool overlayCanvas, bool containsChunks,
            bool hasWall)
        {
            int materialCount = result.Length;
            if (materialCount == 0) return;

            int first = 0;
            if (hasWall)
            {
                result[0] = _chunk.WallPriority;
                first = 1;
            }
            int count = materialCount - first;
            if (count == 0) return;

            bool topOverlay = overlayCanvas && _chunk.Canvas?.TopOverlay == true;
            int overlayLo = topOverlay ? TopOverlayBandLow : OverlayCanvasBandLow;
            int overlayHi = topOverlay ? GodotRenderPriorityMax : TopOverlayBandLow - 1;
            if (overlayCanvas && !renderOnTop)
            {
                for (int i = 0; i < count; i++)
                    result[first + i] = System.Math.Min(overlayHi, overlayLo + i);
                return;
            }

            int lo, hi;
            if (overlayCanvas)
            {
                lo = overlayLo; hi = overlayHi;
            }
            else if (!renderOnTop)
            {
                lo = GodotRenderPriorityMin; hi = -(_chunk.Canvas?.WallSlots ?? WallSlotsMin) - 1;  // root chunk
            }
            else if (overlayLevel <= 0)
            {
                lo = 0; hi = 63;                                // normal nested chunk
            }
            else if (overlayLevel == 1)
            {
                lo = 64; hi = 71;                               // overlay backdrop
            }
            else if (overlayLevel == 2)
            {
                lo = 72; hi = 87;                               // overlay panel
            }
            else
            {
                lo = 88; hi = OverlayCanvasBandLow - 1;         // overlay content
            }

            // surfaces past the band width saturate at hi so coplanar quads share a priority and godot falls back to
            // its shitty distance sort. warn once per RenderData, near-exhaustion is debug-only - xlinka
            int bandWidth = hi - lo + 1;
            if (count > bandWidth)
            {
                if (!_loggedBandExhaustion)
                {
                    _loggedBandExhaustion = true;
                    Logger.Warn($"[Helio] Render-priority band exhausted on chunk #{_chunk.OrderIndex} of canvas " +
                        $"'{_chunk.Canvas?.Slot?.Name?.Value ?? "?"}' " +
                        $"(renderOnTop={renderOnTop}, overlayLevel={overlayLevel}): {count} surfaces > band width " +
                        $"{bandWidth} [{lo}..{hi}]. {count - bandWidth} surface(s) saturate at {hi}, so coplanar " +
                        $"z-order goes ambiguous. Reduce overlay nesting / material count, or move this canvas to unbounded render order.");
                }
            }
            else if (count > bandWidth - 2 && Logger.EnableDebug)
            {
                Logger.Debug($"[Helio] Render-priority band near exhaustion on chunk #{_chunk.OrderIndex}: " +
                    $"{count}/{bandWidth} in [{lo}..{hi}].");
            }

            int start = renderOnTop && !overlayCanvas && overlayLevel <= 0 && containsChunks ? lo : hi - count + 1;
            if (start < lo) start = lo;
            for (int i = 0; i < count; i++)
            {
                result[first + i] = System.Math.Min(hi, start + i);
            }
        }

        private static int GetLogicalRenderQueue(IAssetProvider<MaterialAsset>? material)
        {
            int queue = material switch
            {
                UIUnlitMaterial ui => ui.RenderQueue.Value,
                UITextMaterial text => text.RenderQueue.Value,
                { IsAssetAvailable: true } => material.Asset.RenderQueue,
                _ => DefaultLogicalRenderQueue,
            };

            return queue >= 0 ? queue : DefaultLogicalRenderQueue;
        }

        private void SetMaterialTargets(int index, in SurfaceMap map)
        {
            var materialRef = _chunk.MeshRenderer!.Materials.GetElement(index);
            var material = map.MappedMaterial;
            if (!ReferenceEquals(materialRef.Target, material))
            {
                materialRef.Target = material!;
            }

            var propertyBlockRef = _chunk.MeshRenderer.SurfaceOverrides.GetElement(index);
            var propertyBlock = map.MappedBlock;
            if (!ReferenceEquals(propertyBlockRef.Target, propertyBlock))
            {
                propertyBlockRef.Target = propertyBlock!;
            }
        }

        private void EnsureComponents()
        {
            _chunk.MeshProvider ??= _chunk.ChunkSlot.GetComponent<LocalMeshSource>() ?? _chunk.ChunkSlot.AttachComponent<LocalMeshSource>();
            if (_chunk.MeshRenderer == null)
            {
                _chunk.MeshRenderer = _chunk.ChunkSlot.GetComponent<MeshRenderer>() ?? _chunk.ChunkSlot.AttachComponent<MeshRenderer>();

                _chunk.MeshRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
                _chunk.Canvas.ApplyViewDistance(_chunk.MeshRenderer);
            }
            _chunk.MeshRenderer.Mesh.Target = _chunk.MeshProvider;
        }

        private SurfaceMap SurfaceMapFor(in SurfaceKey key)
        {
            var baseMaterial = key.BaseMaterial ?? _chunk.FallbackMaterial();
            bool usingDefault = key.BaseMaterial == null;

            SurfaceMap map;
            if (key.Mapper != null)
            {
                map = key.Mapper(this, baseMaterial, key.Key, usingDefault);
            }
            else
            {
                map = new SurfaceMap(baseMaterial);
            }

            if (key.Stencil != StencilRole.None)
            {
                // Write = mask shape, Test = stencil-tested content. shader-variant clone with the inherited rect
                // clip folded in as an AABB bound next to the stencil shape - xlinka
                return new SurfaceMap(
                    _chunk.GetStencilMaterial(map.MappedMaterial, key.Stencil, key.ClipRect),
                    map.MappedBlock);
            }

            if (!key.ClipRect.HasValue)
            {
                return map;
            }

            return new SurfaceMap(_chunk.GetClippedMaterial(map.MappedMaterial, key.ClipRect.Value), map.MappedBlock);
        }

        private void PrepareMesh()
        {
            Mesh.HasColors = true;
            Mesh.SetHasUV(0, true);
        }

        // Bounds only ever grow per surface, any unmeasured graphic clears BoundsKnown
        private struct SubmeshSpan
        {
            public Rect Bounds;
            public bool BoundsKnown;
            public StencilRole Stencil;
            public int Queue;
            public SurfaceMap Map;
        }
    }

    public Canvas Canvas { get; }
    public RectTransform Root { get; }
    public Slot ChunkSlot { get; private set; } = null!;
    public LocalMeshSource? MeshProvider { get; private set; }
    public MeshRenderer? MeshRenderer { get; private set; }
    public RenderData ContentRenderData { get; }

    public bool RenderOnTop { get; set; }

    public bool ContainsChunks { get; set; }
    internal Rect? WindowAtBuild;
    internal Rect? RidingAtBuild;

    internal const int WallSlotsMin = 16;
    internal const int WallSlotsMax = 96;

    // root has a StackLayer, its depth-writing backing draws first and is the sheet's wall
    public bool IsSheet { get; set; }

    // band priority and per-surface sort key among the canvas walls, ranked by Canvas.ApplyPlacements
    public int WallPriority { get; private set; } = -1;
    public float WallSortKey { get; private set; }

    internal void SetWallPriority(int priority, float sortKey)
    {
        if (WallPriority == priority && WallSortKey == sortKey)
            return;
        WallPriority = priority;
        WallSortKey = sortKey;
        ContentRenderData.ApplyWallPriority();
    }

    // canvas pixels in the canvas-local frame, ScrollRect slides content with it without touching the rect and the
    // canvas counter-translates the clip so the viewport stays fixed - xlinka
    public float2 ComputeOffset { get; private set; }

    // StackLayer offset on top of the baked position, x/y slide across the canvas and z lifts toward the viewer
    // canvas units, set by Canvas.ApplyPlacements - xlinka
    public float3 Placement { get; private set; }

    public float PlacementScale { get; private set; } = 1f;

    internal bool SetPlacement(in float3 placement, float scale = 1f)
    {
        if (Placement == placement && PlacementScale == scale)
            return false;
        Placement = placement;
        PlacementScale = scale;
        if (ChunkSlot != null && !ChunkSlot.IsDestroyed)
            ApplyFacing();
        return true;
    }

    public void SetComputeOffset(float2 offset)
    {
        if (ComputeOffset == offset && ChunkSlot != null && !ChunkSlot.IsDestroyed)
            return;
        ComputeOffset = offset;
        SetupComponents();
        ApplyFacing();
    }

    private static readonly floatQ HalfTurn = floatQ.AxisAngle(float3.Up, System.MathF.PI);

    // Canvas.FaceBackward turns each chunk 180 degrees about the slot's up axis, the render offset turns with it
    internal void ApplyFacing()
    {
        if (ChunkSlot == null || ChunkSlot.IsDestroyed)
            return;
        bool backward = Canvas.FaceBackward.Value;
        var rotation = backward ? HalfTurn : floatQ.Identity;
        if (ChunkSlot.LocalRotation.Value != rotation)
            ChunkSlot.LocalRotation.Value = rotation;
        float k = PlacementScale;
        float unit = Canvas.SlotPerUnit;
        var position = Canvas.CanvasToLocal(ComputeOffset * k + new float2(Placement.x, Placement.y));
        if (Placement.z != 0f)
            position = new float3(position.x, position.y, (backward ? -Placement.z : Placement.z) * unit);
        if (ChunkSlot.LocalPosition.Value != position)
            ChunkSlot.LocalPosition.Value = position;
        var size = k == 1f && unit == 1f ? float3.One : new float3(k * unit, k * unit, unit);
        if (ChunkSlot.LocalScale.Value != size)
            ChunkSlot.LocalScale.Value = size;
    }

    // 0 = normal nested chunk, > 0 = overlay layer with its own render-priority band above all normal chunks so a
    // modal draws on top, see BuildPerSurfacePriorities -xlinka
    public int OverlayLevel { get; set; }

    public int OrderIndex { get; set; }

    private UIUnlitMaterial? _defaultMaterial;
    private MaterialCloneCache? _materialCloneCache;
    private float2 _lastClipOffset;
    private bool _hasClipOffset;

    public DrawBatch(Canvas canvas, RectTransform root)
    {
        Canvas = canvas;
        Root = root;
        ContentRenderData = new RenderData(this);
    }

    public void SetupComponents()
    {
        if (ChunkSlot != null)
            return;
        ChunkSlot = Canvas.Slot.AddLocalSlot("DrawBatch");
        if (Canvas.FaceBackward.Value || Placement != default || PlacementScale != 1f || Canvas.SlotPerUnit != 1f)
            ApplyFacing();
    }

    // persist=false = live scroll, direct shader param write
    // persist=true = after a structural rebuild, also writes the material Sync so its update doesnt reset the offset -xlinka
    public void SetClipOffset(float2 offset, bool persist)
    {
        if (!persist && _hasClipOffset && _lastClipOffset == offset)
            return;
        _lastClipOffset = offset;
        _hasClipOffset = true;
        _materialCloneCache?.SetClipOffset(offset, persist);
    }

    // per-chunk caches would duplicate every atlas material and its render-priority clones once per row - xlinka
    public UITextMaterial GetSharedTextMaterial(TextureAsset atlas) => Canvas.GetSharedTextMaterial(atlas);

    public BaseTexturePropertyBlock GetSharedImageBlock(IAssetProvider<TextureAsset> texture) => Canvas.GetSharedImageBlock(texture);

    public UIUnlitMaterial GetSharedImageMaterial(IAssetProvider<TextureAsset> texture, bool still = false) => Canvas.GetSharedImageMaterial(texture, still);

    public IAssetProvider<MaterialAsset> FallbackMaterial()
    {
        if (Canvas.SharesMaterials && Canvas.World is { } world)
            return SharedUIMaterials.Of(world).Plain(Canvas.DrawsOverlay, Canvas.Culling.Value);
        SetupComponents();
        var zTest = Canvas.DrawsOverlay ? ZTest.Always : ZTest.LessOrEqual;
        if (_defaultMaterial != null && !_defaultMaterial.IsDestroyed
            && (_defaultMaterial.Culling.Value != Canvas.Culling.Value || _defaultMaterial.DepthTest.Value != zTest))
        {
            _defaultMaterial.Culling.Value = Canvas.Culling.Value;
            _defaultMaterial.DepthTest.Value = zTest;
            _defaultMaterial.ForceUpdate();
        }
        if (_defaultMaterial == null || _defaultMaterial.IsDestroyed)
        {
            _defaultMaterial = ChunkSlot.GetComponent<UIUnlitMaterial>() ?? ChunkSlot.AttachComponent<UIUnlitMaterial>();
            _defaultMaterial.Culling.Value = Canvas.Culling.Value;
            _defaultMaterial.DepthWrite.Value = ZWrite.Off;
            _defaultMaterial.RenderQueue.Value = 3000;
            _defaultMaterial.DepthTest.Value = zTest;
        }
        return _defaultMaterial;
    }

    public void SnapshotState()
    {
        ContentRenderData.SnapshotState();
    }

    public void SubmitChanges(int sortingOrder = 0) => SubmitChanges(sortingOrder, null);

    internal void SubmitChanges(int sortingOrder, float2? scrollOffset)
    {
        // Until submission, scrolling still has to reach the previous mesh's materials.
        if (_materialCloneCache != null)
        {
            _materialCloneCache.BeginFrame();
            _materialCloneCache.ScrollOffset = scrollOffset;
        }
        bool updateOffset = !_hasClipOffset || _lastClipOffset != scrollOffset || _materialCloneCache == null;
        ContentRenderData.SubmitChanges(sortingOrder);
        _materialCloneCache?.EndFrame();
        if (!scrollOffset.HasValue)
            _hasClipOffset = false;
        else if (updateOffset)
            SetClipOffset(scrollOffset.Value, persist: true);
    }

    public void ApplyOrderToRenderer()
    {
        if (MeshRenderer != null && !MeshRenderer.IsDestroyed)
        {
            MeshRenderer.SortingOrder.Value = OrderIndex;
            MeshRenderer.TransparencySortRoot = Canvas.DrawsOverlay ? null : Canvas.TransparencySortRoot;
            MeshRenderer.TransparencySortFirst = Canvas.SortsFirst;
        }
    }

    // hide disables the chunk slot and keeps its mesh so a re-show is instant. disposing and re-tessellating pops the
    // content in a frame late - xlinka
    public void SetActive(bool active)
    {
        if (ChunkSlot != null && !ChunkSlot.IsDestroyed)
            ChunkSlot.ActiveSelf.Value = active;
    }

    public void Dispose()
    {
        ContentRenderData.DropBuilt();
        _materialCloneCache?.Destroy();
        _materialCloneCache = null;
        ChunkSlot?.Destroy();
    }

    private IAssetProvider<MaterialAsset>? GetClippedMaterial(IAssetProvider<MaterialAsset>? source, in Rect clipRect)
    {
        if (source == null)
        {
            return null;
        }

        SetupComponents();
        _materialCloneCache ??= new MaterialCloneCache(ChunkSlot);
        return _materialCloneCache.GetClippedMaterial(source, clipRect);
    }

    // clone that swaps to the stencil write/test shader variant and folds in the inherited rect clip. shaped masking
    // only, the rect-clip path doesn't go through here -xlinka
    private IAssetProvider<MaterialAsset>? GetStencilMaterial(IAssetProvider<MaterialAsset>? source, StencilRole role, Rect? clipRect)
    {
        if (source == null)
        {
            return null;
        }

        SetupComponents();
        _materialCloneCache ??= new MaterialCloneCache(ChunkSlot);
        return _materialCloneCache.GetStencilMaterial(source, role, clipRect);
    }

    // clone per surface cause MeshRendererHook mutates Material.RenderPriority in place. a shared material collapses
    // to the last write and coplanar UI quads fall to distance sort and flip as the camera rotates, lovely -xlinka
    internal IAssetProvider<MaterialAsset>? GetRenderPriorityMaterial(IAssetProvider<MaterialAsset>? source, int surfaceIndex, int renderPriority)
    {
        if (source == null) return null;
        if (Canvas.SharesMaterials && Canvas.World is { } world)
            return SharedUIMaterials.Of(world).Priority(source, renderPriority);
        SetupComponents();
        _materialCloneCache ??= new MaterialCloneCache(ChunkSlot);
        return _materialCloneCache.GetRenderPriorityMaterial(source, surfaceIndex, renderPriority);
    }
}
