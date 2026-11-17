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

public sealed class GraphicsChunk
{
    public sealed class RenderData
    {
        private const int DefaultLogicalRenderQueue = 3000;
        private const int GodotRenderPriorityMin = -128;
        private const int GodotRenderPriorityMax = 127;
        private const int OverlayCanvasBandLow = 112;
        // Canvas.TopOverlay, over every other overlay canvas and the userspace surfaces under them at priority 111
        private const int TopOverlayBandLow = 124;

        private readonly Dictionary<MaterialKey, List<PhosTriangleSubmesh>> _requestedMaterials = new();
        // filled on main, drained on the worker in EmitQueued
        // worker never walks the live slot tree, Bounds gets measured on main -xlinka
        private readonly List<(Graphic Graphic, Rect? Clip, Rect? RidingClip, StencilRole Stencil, Rect? Bounds)> _emitQueue = new();
        private readonly GraphicsChunk _chunk;
        // every submesh this chunk opened this pass in creation order, with the box its geometry covers so far and
        // its stencil role
        // surface order IS draw order, GetSubmesh needs both to tell whether a graphic can drop back into an earlier
        // surface -xlinka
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
        private MaterialMap _wallMap;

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

        public RenderData(GraphicsChunk chunk)
        {
            _chunk = chunk;
            PrepareMesh();
        }

        public void SetClipRect(Rect? clipRect, Rect? ridingClipRect = null)
        {
            _clipRect = clipRect;
            _ridingClipRect = ridingClipRect;
        }

        public void PrepareCompute()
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

        public void QueueGraphic(Graphic graphic, Rect? clip, Rect? ridingClip = null, StencilRole stencil = StencilRole.None, Rect? bounds = null)
        {
            _emitQueue.Add((graphic, clip, ridingClip, stencil, bounds));
        }

        // WORKER, build geometry for every queued graphic. no slot/datamodel access, materials are keyed by identity
        // and resolved at submit, no tree walk
        // only each graphics ComputeGraphic reading its snapshot + stable LocalComputeRect into this chunks mesh
        public void EmitQueued()
        {
            for (int i = 0; i < _emitQueue.Count; i++)
            {
                var (graphic, clip, ridingClip, stencil, bounds) = _emitQueue[i];
                BeginGraphic(bounds);
                SetClipRect(clip, ridingClip);
                _stencilRole = stencil;
                _graphicTrims = graphic.TrimsGeometryToClip;
                graphic.ComputeGraphic(this);
            }
            _graphicTrims = false;
            PushForward();
        }

        // merge forward only across non-overlapping surfaces while retaining sheet walls first - xlinka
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
            => GetSubmesh(new MaterialKey(material, null, null, MaterialClip, _stencilRole));

        public PhosTriangleSubmesh GetSubmesh(IAssetProvider<MaterialAsset>? material, MaterialMapper mapper)
            => GetSubmesh(new MaterialKey(material, null, mapper, MaterialClip, _stencilRole));

        public PhosTriangleSubmesh GetSubmesh(IAssetProvider<MaterialAsset>? material, object? key, MaterialMapper? mapper)
            => GetSubmesh(new MaterialKey(material, key, mapper, MaterialClip, _stencilRole));

        // surface order is draw order and the renderer drops surfaces beyond 256
        // reuse earlier same-material surfaces only across non-overlapping later bounds, with no stencil barrier
        // unmeasurable bounds need a separate surface; preserve triangle emission order within each surface - xlinka
        public PhosTriangleSubmesh GetSubmesh(in MaterialKey key)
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
                // a multi-material graphic keeps hopping surfaces and re-testing each hop would open a surface per
                // hop
                // its own parts dont overlap so order inside one graphic is safe -xlinka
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
                Stencil = _stencilRole,
            });
            return submesh;
        }

        // everything opened after this span draws over it. reaching back is only safe when the current graphic covers
        // none of that and no stencil role changed on the way
        // a mask writer has to stay in front of what it masks, so a role change counts as an overlap and stops it dead -xlinka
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
        public static readonly MaterialMapper ImageTexture =
            (rd, baseMaterial, key, usingDefault) =>
            {
                // a texture destroyed between emit and submit, like a rebuilt row taking its preview with it, is
                // keyed on a submesh the next rebuild drops
                // binding it to a material throws and kills the whole submit cycle so it goes out bare for this one submit -xlinka
                if (key is not IAssetProvider<TextureAsset> texture || texture.IsDestroyed)
                {
                    return new MaterialMap(baseMaterial);
                }

                return usingDefault
                    ? new MaterialMap(rd.GetSharedImageMaterial(texture))
                    : new MaterialMap(baseMaterial, rd.GetSharedImageBlock(texture));
            };

        // same for an animated picture shown still, first frame from a material that doesnt play it
        public static readonly MaterialMapper ImageTextureStill =
            (rd, baseMaterial, key, usingDefault) =>
            {
                if (key is not IAssetProvider<TextureAsset> texture || texture.IsDestroyed)
                    return new MaterialMap(baseMaterial);
                return usingDefault
                    ? new MaterialMap(rd.GetSharedImageMaterial(texture, still: true))
                    : new MaterialMap(baseMaterial, rd.GetSharedImageBlock(texture));
            };

        public static readonly MaterialMapper TextAtlas =
            (rd, baseMaterial, key, usingDefault) =>
                key is TextureAsset atlas ? new MaterialMap(rd.GetSharedTextMaterial(atlas)) : new MaterialMap(baseMaterial);

        public UITextMaterial GetSharedTextMaterial(TextureAsset atlas) => _chunk.GetSharedTextMaterial(atlas);

        public MainTexturePropertyBlock GetSharedImageBlock(IAssetProvider<TextureAsset> texture) => _chunk.GetSharedImageBlock(texture);

        public UIUnlitMaterial GetSharedImageMaterial(IAssetProvider<TextureAsset> texture, bool still = false) => _chunk.GetSharedImageMaterial(texture, still);

        internal void SubmitChanges(int sortingOrder)
        {
            _chunk.SetupComponents();
            EnsureComponents();
            AssignMaterials();

            _chunk.MeshRenderer!.SortingOrder.Value = sortingOrder;
            _chunk.MeshRenderer.PerSurfaceOrdering = Canvas.UnboundedRenderOrder;
            ApplyWallLead();
            _chunk.MeshRenderer.Enabled.Value = Mesh.VertexCount > 0;
            _chunk.MeshProvider!.SetMesh(Mesh, TakeBuilt());

            // fucking godot wipes the surface override materials whenever MeshHook does ClearSurfaces +
            // AddSurfaceFromArrays on the ArrayMesh, and the MeshRenderer's SyncRef sees no change
            // so flag it by hand or every surface past frame 0 renders bare. do not remove -xlinka
            _chunk.MeshRenderer.FlagSurfacesDirty();
        }

        private void AssignMaterials()
        {
            var requests = BuildMaterialRequests(out var submeshQueues);
            var wall = FindWall(requests);
            SortSubmeshesByRenderQueue(submeshQueues, wall);

            var surfaceIndexes = BuildSurfaceIndexes();
            int materialCount = surfaceIndexes.Count;
            _chunk.MeshRenderer!.Materials.EnsureExactCount(materialCount);
            _chunk.MeshRenderer.MaterialPropertyBlocks.EnsureExactCount(materialCount);
            _chunk.MeshRenderer.EnsureExactSurfaceRenderPriorityCount(materialCount);

            _hasWall = wall != null && surfaceIndexes.TryGetValue(wall, out int wallIndex) && wallIndex == 0;
            var perSurfacePriorities = BuildPerSurfacePriorities(materialCount, _chunk.RenderOnTop, _chunk.OverlayLevel,
                _chunk.Canvas?.DrawsOverlay == true, _chunk.ContainsChunks, _hasWall);
            // every surface of a key gets its clone each submit, a skipped one keeps an older clip window and chops
            // geometry off -xlinka
            foreach (var request in requests)
            {
                foreach (var submesh in request.Submeshes)
                {
                    if (!surfaceIndexes.TryGetValue(submesh, out int surfaceIndex))
                    {
                        continue;
                    }

                    int priority = perSurfacePriorities[surfaceIndex];
                    _chunk.MeshRenderer.SetSurfaceRenderPriority(surfaceIndex, priority);
                    var clonedMaterial = _chunk.GetRenderPriorityMaterial(request.Map.FilteredMaterial, surfaceIndex, priority);
                    SetMaterialTargets(surfaceIndex, new MaterialMap(clonedMaterial, request.Map.FilteredPropertyBlock));
                    if (_hasWall && ReferenceEquals(submesh, wall))
                        _wallMap = request.Map;
                }
            }
        }

        // a sheets wall is what its root draws first when that writes depth, the window backing. has to be the first
        // surface opened before any stencil or clip or it isnt the roots
        private PhosTriangleSubmesh? FindWall(List<MaterialRequest> requests)
        {
            if (!_chunk.IsSheet || Mesh.Submeshes.Count == 0 || Mesh.Submeshes[0] is not PhosTriangleSubmesh first || first.IndexCount <= 0)
                return null;
            foreach (var request in requests)
            {
                if (!request.Submeshes.Contains(first))
                    continue;
                bool writesDepth = request.Map.FilteredMaterial is UIUnlitMaterial material && material.ZWrite.Value == ZWrite.On;
                return writesDepth && request.Key.Stencil == StencilRole.None ? first : null;
            }
            return null;
        }

        // the canvas moved this sheet's wall among the walls, only that surface's priority and clone change
        internal void ApplyWallPriority()
        {
            var renderer = _chunk.MeshRenderer;
            if (!_hasWall || renderer == null || renderer.IsDestroyed || renderer.Materials.Count == 0)
                return;
            int priority = _chunk.WallPriority;
            renderer.SetSurfaceRenderPriority(0, priority);
            var clonedMaterial = _chunk.GetRenderPriorityMaterial(_wallMap.FilteredMaterial, 0, priority);
            SetMaterialTargets(0, new MaterialMap(clonedMaterial, _wallMap.FilteredPropertyBlock));
            ApplyWallLead();
        }

        // per-surface order has no bands, the wall goes down by its key which the canvas put ahead of every sheets
        // own surfaces, nearest sheet first
        private void ApplyWallLead()
        {
            var renderer = _chunk.MeshRenderer;
            if (renderer == null || renderer.IsDestroyed)
                return;
            float? lead = Canvas.UnboundedRenderOrder && _hasWall ? _chunk.WallSortKey : null;
            if (renderer.LeadSurfaceSortingOffset != lead)
                renderer.LeadSurfaceSortingOffset = lead;
        }

        // transparent priorities are -128..127 with root and wall bands below zero
        // nested uses 0..63, overlays 64..111, overlay canvases 112..123 and top canvases 124..127
        // nested backings pack low and userspace composites remain at 111 - xlinka
        private int[] BuildPerSurfacePriorities(int materialCount, bool renderOnTop, int overlayLevel, bool overlayCanvas, bool containsChunks,
            bool hasWall)
        {
            var result = new int[materialCount];
            if (materialCount == 0) return result;

            int first = 0;
            if (hasWall)
            {
                result[0] = _chunk.WallPriority;
                first = 1;
            }
            int count = materialCount - first;
            if (count == 0) return result;

            bool topOverlay = overlayCanvas && _chunk.Canvas?.TopOverlay == true;
            int overlayLo = topOverlay ? TopOverlayBandLow : OverlayCanvasBandLow;
            int overlayHi = topOverlay ? GodotRenderPriorityMax : TopOverlayBandLow - 1;
            if (overlayCanvas && !renderOnTop)
            {
                for (int i = 0; i < count; i++)
                    result[first + i] = System.Math.Min(overlayHi, overlayLo + i);
                return result;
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
            // its shitty distance sort
            // warn once per RenderData, near-exhaustion is debug-only -xlinka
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
            return result;
        }

        private List<MaterialRequest> BuildMaterialRequests(
            out Dictionary<PhosTriangleSubmesh, int> submeshQueues)
        {
            var requests = new List<MaterialRequest>(_requestedMaterials.Count);
            submeshQueues = new Dictionary<PhosTriangleSubmesh, int>();

            foreach (var pair in _requestedMaterials)
            {
                var map = GetMaterialMap(pair.Key);
                int logicalQueue = GetLogicalRenderQueue(map.FilteredMaterial);

                foreach (var submesh in pair.Value)
                {
                    if (submesh.IndexCount > 0)
                    {
                        submeshQueues[submesh] = logicalQueue;
                    }
                }

                requests.Add(new MaterialRequest(pair.Key, pair.Value, in map, logicalQueue));
            }

            return requests;
        }

        // sheet wall sorts first, it draws in its own band and the hook reads the chunk's sort offset off the first surface
        private void SortSubmeshesByRenderQueue(Dictionary<PhosTriangleSubmesh, int> submeshQueues, PhosTriangleSubmesh? wall)
        {
            // stencil writes draw before stencil-tested content whatever the render queue says, or compare_equal bins it -xlinka
            HashSet<PhosTriangleSubmesh>? writeSubmeshes = null;
            foreach (var pair in _requestedMaterials)
            {
                if (pair.Key.Stencil != StencilRole.Write)
                {
                    continue;
                }

                writeSubmeshes ??= new HashSet<PhosTriangleSubmesh>();
                foreach (var submesh in pair.Value)
                {
                    writeSubmeshes.Add(submesh);
                }
            }

            if (Mesh.Submeshes.Count < 2 || (submeshQueues.Count < 2 && writeSubmeshes == null))
            {
                return;
            }

            var originalIndexes = new Dictionary<PhosSubmesh, int>(Mesh.Submeshes.Count);
            for (int i = 0; i < Mesh.Submeshes.Count; i++)
            {
                originalIndexes[Mesh.Submeshes[i]] = i;
            }

            Mesh.Submeshes.Sort((left, right) =>
            {
                if (wall != null && !ReferenceEquals(left, right) && (ReferenceEquals(left, wall) || ReferenceEquals(right, wall)))
                {
                    return ReferenceEquals(left, wall) ? -1 : 1;
                }

                bool leftWrite = writeSubmeshes != null && left is PhosTriangleSubmesh lw && writeSubmeshes.Contains(lw);
                bool rightWrite = writeSubmeshes != null && right is PhosTriangleSubmesh rw && writeSubmeshes.Contains(rw);
                if (leftWrite != rightWrite)
                {
                    return leftWrite ? -1 : 1;
                }

                int leftQueue = left is PhosTriangleSubmesh leftTriangle
                    && submeshQueues.TryGetValue(leftTriangle, out int lq)
                        ? lq
                        : DefaultLogicalRenderQueue;
                int rightQueue = right is PhosTriangleSubmesh rightTriangle
                    && submeshQueues.TryGetValue(rightTriangle, out int rq)
                        ? rq
                        : DefaultLogicalRenderQueue;

                int queueCompare = leftQueue.CompareTo(rightQueue);
                return queueCompare != 0
                    ? queueCompare
                    : originalIndexes[left].CompareTo(originalIndexes[right]);
            });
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

        private Dictionary<PhosTriangleSubmesh, int> BuildSurfaceIndexes()
        {
            var indexes = new Dictionary<PhosTriangleSubmesh, int>();
            int surfaceIndex = 0;
            foreach (var submesh in Mesh.Submeshes)
            {
                if (submesh is not PhosTriangleSubmesh triangleSubmesh || triangleSubmesh.IndexCount <= 0)
                {
                    continue;
                }

                indexes[triangleSubmesh] = surfaceIndex++;
            }

            return indexes;
        }

        private void SetMaterialTargets(int index, in MaterialMap map)
        {
            var materialRef = _chunk.MeshRenderer!.Materials.GetElement(index);
            var material = map.FilteredMaterial;
            if (!ReferenceEquals(materialRef.Target, material))
            {
                materialRef.Target = material!;
            }

            var propertyBlockRef = _chunk.MeshRenderer.MaterialPropertyBlocks.GetElement(index);
            var propertyBlock = map.FilteredPropertyBlock;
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

        private MaterialMap GetMaterialMap(in MaterialKey key)
        {
            var baseMaterial = key.BaseMaterial ?? _chunk.GetDefaultUIMaterial();
            bool usingDefault = key.BaseMaterial == null;

            MaterialMap map;
            if (key.Mapper != null)
            {
                map = key.Mapper(this, baseMaterial, key.Key, usingDefault);
            }
            else
            {
                map = new MaterialMap(baseMaterial);
            }

            if (key.Stencil != StencilRole.None)
            {
                // Write = mask shape, Test = stencil-tested content. shader-variant clone with the inherited rect
                // clip folded in as an AABB bound next to the stencil shape
                return new MaterialMap(
                    _chunk.GetStencilMaterial(map.FilteredMaterial, key.Stencil, key.ClipRect),
                    map.FilteredPropertyBlock);
            }

            if (!key.ClipRect.HasValue)
            {
                return map;
            }

            return new MaterialMap(_chunk.GetClippedMaterial(map.FilteredMaterial, key.ClipRect.Value), map.FilteredPropertyBlock);
        }

        private void PrepareMesh()
        {
            Mesh.HasColors = true;
            Mesh.SetHasUV(0, true);
        }

        // Bounds grow monotonically per surface. Any unmeasured graphic clears BoundsKnown.
        private struct SubmeshSpan
        {
            public Rect Bounds;
            public bool BoundsKnown;
            public StencilRole Stencil;
        }

        private readonly struct MaterialRequest
        {
            public readonly MaterialKey Key;
            public readonly List<PhosTriangleSubmesh> Submeshes;
            public readonly MaterialMap Map;
            public readonly int LogicalRenderQueue;

            public MaterialRequest(
                in MaterialKey key,
                List<PhosTriangleSubmesh> submeshes,
                in MaterialMap map,
                int logicalRenderQueue)
            {
                Key = key;
                Submeshes = submeshes;
                Map = map;
                LogicalRenderQueue = logicalRenderQueue;
            }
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

    // render-space translation of the whole chunk mesh, applied on the chunk slot. canvas pixels, canvas-local frame
    // ScrollRect slides scrolled content with it without touching the rect, the canvas counter-translates the clip so
    // the viewport stays fixed -xlinka
    public float2 ComputeOffset { get; private set; }

    // offset from the StackLayers above the chunk root, on top of the baked position. x/y slide across the canvas, z
    // lifts toward the viewer
    // canvas units, set by Canvas.ApplyPlacements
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
        var position = Canvas.CanvasToLocal(ComputeOffset * k + new float2(Placement.x, Placement.y));
        if (Placement.z != 0f)
            position = new float3(position.x, position.y, backward ? -Placement.z : Placement.z);
        if (ChunkSlot.LocalPosition.Value != position)
            ChunkSlot.LocalPosition.Value = position;
        var size = k == 1f ? float3.One : new float3(k, k, 1f);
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

    public GraphicsChunk(Canvas canvas, RectTransform root)
    {
        Canvas = canvas;
        Root = root;
        ContentRenderData = new RenderData(this);
    }

    public void SetupComponents()
    {
        if (ChunkSlot != null)
            return;
        ChunkSlot = Canvas.Slot.AddLocalSlot("GraphicsChunk");
        if (Canvas.FaceBackward.Value || Placement != default || PlacementScale != 1f)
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

    public MainTexturePropertyBlock GetSharedImageBlock(IAssetProvider<TextureAsset> texture) => Canvas.GetSharedImageBlock(texture);

    public UIUnlitMaterial GetSharedImageMaterial(IAssetProvider<TextureAsset> texture, bool still = false) => Canvas.GetSharedImageMaterial(texture, still);

    public IAssetProvider<MaterialAsset> GetDefaultUIMaterial()
    {
        if (Canvas.SharesMaterials && Canvas.World is { } world)
            return SharedUIMaterials.Of(world).Plain(Canvas.DrawsOverlay, Canvas.Culling.Value);
        SetupComponents();
        if (_defaultMaterial != null && !_defaultMaterial.IsDestroyed && _defaultMaterial.Culling.Value != Canvas.Culling.Value)
        {
            _defaultMaterial.Culling.Value = Canvas.Culling.Value;
            _defaultMaterial.ForceUpdate();
        }
        if (_defaultMaterial == null)
        {
            _defaultMaterial = ChunkSlot.GetComponent<UIUnlitMaterial>() ?? ChunkSlot.AttachComponent<UIUnlitMaterial>();
            _defaultMaterial.Culling.Value = Canvas.Culling.Value;
            _defaultMaterial.ZWrite.Value = ZWrite.Off;
            _defaultMaterial.RenderQueue.Value = 3000;
            if (Canvas.DrawsOverlay)
                _defaultMaterial.ZTest.Value = ZTest.Always;
        }
        return _defaultMaterial;
    }

    public void PrepareCompute()
    {
        _materialCloneCache?.BeginFrame();
        ContentRenderData.PrepareCompute();
    }

    public void SubmitChanges(int sortingOrder = 0)
    {
        OrderIndex = sortingOrder;
        ContentRenderData.SubmitChanges(sortingOrder);
        _materialCloneCache?.EndFrame();
    }

    public void ApplyOrderToRenderer()
    {
        if (MeshRenderer != null && !MeshRenderer.IsDestroyed)
            MeshRenderer.SortingOrder.Value = OrderIndex;
    }

    // hide disables the chunk slot and keeps its mesh so a re-show is instant. disposing and re-tessellating pops the
    // content in a frame late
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
