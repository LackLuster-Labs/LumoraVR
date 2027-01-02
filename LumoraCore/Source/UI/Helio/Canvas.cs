
// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Helio.UI;

[ComponentCategory("UI/Helio")]
public class Canvas : Component, ILaserPointerTarget, ILaserPreferredTarget, ILaserAxisTarget, ILaserSecondaryTarget, ITouchSurface
{
    // Local menus follow accessibility settings by default. Overlays scaled as a whole opt out.
    internal bool? FollowTextScale { get; set; }

    private sealed class PointerState
    {
        public IUIPointerTarget? Hovered;
        public IUIPointerTarget? Pressed;
        public UIInteractionContext LastContext;
        public bool IsPressed;
        // drag arbitration, where the press landed canvas-local and whether its already been handed to a scrolling
        // ancestor this gesture - xlinka
        public float2 PressPoint;
        public bool Transferred;
        // press went to whatever was under the pointer after the first pressed element stopped taking input. never a
        // click on what it landed on, so release doesnt submit - xlinka
        public bool HandedOff;
        // laser press a finger took over, held till the trigger comes up so the same squeeze cant re-press once the finger leaves
        public bool PressSuppressed;
        // trigger eased off its deep level and released a click but is still held, so the next deep squeeze presses
        // again, see StepDeepTrigger - xlinka
        public bool DeepRearmed;
        // world update a deep edge was last taken on, so a second pass in the same update can't take it twice
        public ulong DeepUpdate = ulong.MaxValue;
        public List<HoverSensor>? Areas;
    }

    private readonly Dictionary<int, PointerState> _pointers = new();
    // filled only by a pointer update's scan, null for every other scan
    private List<HoverSensor>? _areaScan;
    private readonly List<HoverSensor> _areaScratch = new();
    private RectTransform? _rootRect;
    private DrawBatchRoot? _chunkRoot;
    private DrawBatch? _rootChunk;
    // physical collider sized to the aggregated UI bounds, for grab/physics raycasts against the surface. only with
    // SizeCollider on, default off -xlinka
    private BoxCollider? _uiCollider;

    public readonly Sync<int> SortingOrder = new();

    // Overlay skips world depth, otherwise the canvas sorts as one world surface - xlinka
    public readonly Sync<bool> Overlay = new();

    // null Exclusive lets everyone hit it, otherwise only the owner's lasers and fingers. with Overlay depth is only
    // bypassed on the owner's machine and tested everywhere else - xlinka
    public readonly SyncRef<User> Exclusive = new();

    // no user = this machine's own
    public bool AcceptsPointerFrom(User? actor)
    {
        if (Exclusive.Value.IsNull)
            return true;
        var owner = Exclusive.Target;
        return owner != null && ReferenceEquals(owner, actor ?? World?.LocalUser);
    }

    // Overlay as this machine draws it
    public bool DrawsOverlay => Overlay.Value && AcceptsPointerFrom(null);
    private bool _drawsOverlay;

    private void RefreshRenderMode()
    {
        bool overlay = DrawsOverlay;
        if (_drawsOverlay == overlay)
            return;
        _drawsOverlay = overlay;
        MarkDirty();
    }

    // local, never synced. Overlay draws over nearer stuff but the beam still stops on that, so without this a button
    // in plain view cant be pressed, ffs - xlinka
    public bool TakesBeamFirst { get; set; }

    bool ILaserPreferredTarget.PreferLaserHit(InteractionBeam laser) => TakesBeamFirst && DrawsOverlay;

    // local, never synced. every beam and ray on this machine goes straight through, for a canvas this machine doesnt
    // draw. Exclusive cant do it, thats one answer for every machine - xlinka
    public bool IgnoresPointers { get; set; }

    // local, never synced. canvas units a press can be off a click control and still land on it, the control grown
    // to this across. 0 lands exact, only the phone dash sets it - xlinka
    public float TouchTarget { get; set; }

    private readonly Dictionary<Slot, HashSet<object>> _locallyExcluded = new();
    private ulong _exclusionRevision;
    private ulong _cycleExclusionRevision;
    private Canvas? _exclusionParent;
    private Slot? _exclusionParentSlot;
    private ulong _exclusionParentAt = ulong.MaxValue;
    private bool _wholeCanvasExcluded;

    internal void SetLocallyExcluded(Slot subtree, bool excluded, object owner)
    {
        if (excluded)
        {
            if (!_locallyExcluded.TryGetValue(subtree, out var owners))
                _locallyExcluded[subtree] = owners = new HashSet<object>();
            if (!owners.Add(owner) || owners.Count > 1)
                return;
        }
        else
        {
            if (!_locallyExcluded.TryGetValue(subtree, out var owners) || !owners.Remove(owner) || owners.Count > 0)
                return;
            _locallyExcluded.Remove(subtree);
        }
        InvalidateLocalExclusion(subtree, excluded);
        foreach (var nested in subtree.GetComponentsInChildren<Canvas>())
            if (!ReferenceEquals(nested, this))
                nested.InvalidateLocalExclusion(subtree, excluded);
    }

    private void InvalidateLocalExclusion(Slot subtree, bool excluded)
    {
        _exclusionRevision++;
        _exclusionParentAt = ulong.MaxValue;
        MarkDirty();
        if (!excluded)
            return;
        HideChunk(_rootChunk);
        foreach (var pair in _chunkMap)
            if (IsLocallyExcluded(pair.Key.Slot) || IsSlotDescendantOf(subtree, pair.Key.Slot))
                HideChunk(pair.Value);
        if (TextInput.Focused is { } typing && IsLocallyExcluded(typing.Slot))
            typing.Cancel();
        foreach (var pointer in new List<KeyValuePair<int, PointerState>>(_pointers))
        {
            var state = pointer.Value;
            if (state.Pressed is Component pressed && IsLocallyExcluded(pressed.Slot))
                CancelPress(state, in state.LastContext);
            if (state.Hovered is Component hovered && IsLocallyExcluded(hovered.Slot))
            {
                state.Hovered.NotifyHoverExit(in state.LastContext);
                state.Hovered = null;
            }
            if (state.Areas is { } areas)
                for (int i = areas.Count - 1; i >= 0; i--)
                    if (IsLocallyExcluded(areas[i].Slot))
                    {
                        areas[i].PointerLeft(pointer.Key);
                        areas.RemoveAt(i);
                    }
        }
    }

    internal bool IsLocallyExcluded(Slot? slot)
    {
        if (_locallyExcluded.Count > 0)
            for (var at = slot; at != null; at = at.Parent)
                if (_locallyExcluded.ContainsKey(at))
                    return true;
        ulong update = World?.Time.UpdateIndex ?? 0UL;
        if (_exclusionParentAt != update || !ReferenceEquals(_exclusionParentSlot, Slot.Parent)
            || _exclusionParent is { IsDestroyed: true })
        {
            _exclusionParentAt = update;
            _exclusionParentSlot = Slot.Parent;
            _exclusionParent = Slot.Parent?.GetComponentInParents<Canvas>();
        }
        return _exclusionParent?.IsLocallyExcluded(slot) == true;
    }

    // local, never synced. the keyboard's flag, an overlay drawn over every other overlay including the hand menu and
    // held cards. it gets the top four priorities and the rest share the band under it. set before it first draws -xlinka
    public bool TopOverlay { get; set; }

    // counted from the reading side, Back is default and draws the reading side only, None both, Front only the back
    // a graphic with its own material keeps that materials culling, text always draws the reading side only - xlinka
    public readonly Sync<Culling> Culling = new(Lumora.Core.Assets.Culling.Back);

    // read from the slots -Z side not +Z, the canvas turns half a turn about its up axis, graphics colliders and
    // pointers alike. package-imported canvases read this way cause of course they do -xlinka
    public readonly Sync<bool> FaceBackward = new();

    // small distance-field dilate keeps fine strokes readable at panel scale without widening the shader's
    // screen-space AA edge. 0 gives the original face -xlinka
    public readonly Sync<colorHDR> TextOutlineColor = new();
    public readonly Sync<float> TextOutlineThickness = new();
    public readonly Sync<float> TextFaceDilate = new(0.035f);
    public readonly Sync<float> TextFaceSoftness = new();
    public readonly Sync<colorHDR> TextUnderlayColor = new();
    public readonly Sync<float2> TextUnderlayOffset = new();
    public readonly Sync<float> TextUnderlaySoftness = new();

    // opt-in, sizes a BoxCollider on the canvas slot to the aggregated UI bounds for physical/grab interaction. off
    // leaves hit testing on the raycast path -xlinka
    public readonly Sync<bool> SizeCollider = new();

    // canvas units, centred on the slot
    // a zero axis leaves the root rect alone, above zero sizes root rect and box collider -xlinka
    public readonly Sync<float2> Size = new();

    // canvas units to one slot unit. 1 draws a unit as a slot unit. above 1 the layout runs in units and draws that
    // much smaller, Size and the box collider are then in slot units - xlinka
    public readonly Sync<float> UnitScale = new(1f);

    // slot units per canvas unit, exactly 1 without a unit scale
    public float SlotPerUnit => UnitScale.Value is var units && units > 0f && float.IsFinite(units) ? 1f / units : 1f;

    [OldName("AcceptPhysicalTouch")]
    public readonly Sync<bool> AcceptFingertipTouch = new(true);

    // metres. 0 = any distance. goes on every chunk renderer this canvas owns, later ones included -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance = new();

    public readonly Sync<bool> PerMetricPriority = new();

    // metres. dissolve band in front of the cut so a panel fades over the last 3 m and doesn't pop
    public const float ViewDistanceFadeMargin = 3f;

    // global kill switch for GPU stencil masking, per-Mask opt-in is Mask.StencilMasking, on by default. false forces
    // every mask back to the rect clip path -xlinka
    public static bool StencilMaskingEnabled = true;

    // scroll displacement and clipping share shader clip_offset while layout owns only size
    // remeshing resets the offset - xlinka
    public static readonly bool ScrollRenderOffset = true;

    // expand local cull bounds in canvas units before node transforms, including possible scroll displacement and thickness slack - xlinka
    private const float ChunkCullSlack = 8f;

    // each DrawBatchRoot owns its own mesh so an animating subtree like the FPS sparkline only re-uploads its small
    // mesh not the whole canvas. root chunk = everything not under a nested DrawBatchRoot - xlinka
    private readonly Dictionary<DrawBatchRoot, DrawBatch> _chunkMap = new();
    private readonly Dictionary<DrawBatchRoot, bool> _chunkBuilt = new();
    // canvas-space rect each chunk was last MESHED at, geometry is canvas-absolute so a moved rect means a re-mesh
    // an unchanged one skips it even after a structural change elsewhere so one pane rebuild spares the rest - xlinka
    private readonly Dictionary<DrawBatchRoot, Rect> _chunkMeshedRect = new();
    private readonly HashSet<DrawBatchRoot> _dirtyChunks = new();
    // this cycles captured dirty set. _dirtyChunks gets cleared BEFORE prepare so dirt raised DURING prepare survives
    // to the next cycle, order matters here - xlinka
    private readonly HashSet<DrawBatchRoot> _cycleDirtyChunks = new();
    // chunks whose subtree layout needs a recompute not just the mesh, scoped for self-contained changes like a
    // slider handle so the whole canvas doesnt re-lay-out - xlinka
    private readonly HashSet<DrawBatchRoot> _layoutDirtyChunks = new();
    // material clip window baked with a live scroll offset, only a scroll inside a scroll does this, has to re-mesh
    // when the ancestor scroll moves -xlinka
    private readonly HashSet<DrawBatchRoot> _offsetBakedClipChunks = new();
    private readonly HashSet<DrawBatchRoot> _seenChunkRoots = new();
    // same chunks as _seenChunkRoots in DISCOVERY order, tree order, so each gets an increasing SortingOrder and
    // later-in-tree chunks win ties on top -xlinka
    private readonly List<DrawBatchRoot> _chunkOrder = new();
    private readonly List<DrawBatchRoot> _chunkScratch = new();

    // one per atlas / texture for the whole canvas, per-chunk would multiply by the chunk count -xlinka
    private readonly Dictionary<TextureAsset, UITextMaterial> _sharedTextMaterials = new();
    private readonly Dictionary<IAssetProvider<TextureAsset>, BaseTexturePropertyBlock> _sharedImageBlocks = new();
    private readonly Dictionary<IAssetProvider<TextureAsset>, UIUnlitMaterial> _sharedImageMaterials = new();
    private readonly Dictionary<IAssetProvider<TextureAsset>, UIUnlitMaterial> _sharedStillImageMaterials = new();

    // set before drawing and never share scrolling materials because clip offsets would leak between canvases - xlinka
    public bool SharesMaterials { get; set; }

    // all text from the same atlas shares one material, one submesh per atlas per clip -xlinka
    internal UITextMaterial GetSharedTextMaterial(TextureAsset atlas)
    {
        if (SharesMaterials && World is { } world)
            return SharedUIMaterials.Of(world).Text(atlas, this);
        if (!_sharedTextMaterials.TryGetValue(atlas, out var material) || material.IsDestroyed)
        {
            material = Slot.AddLocalSlot("TextMaterial").AttachComponent<UITextMaterial>();
            SetUpTextMaterial(material, atlas);
            _sharedTextMaterials[atlas] = material;
        }
        else if (TextMaterialStale(material, atlas) || material.DepthTest.Value != (DrawsOverlay ? ZTest.Always : ZTest.LessOrEqual))
            SetUpTextMaterial(material, atlas);
        return material;
    }

    // atlas only flags its distance field after the first glyph so a material made earlier has the wrong text path
    // and every glyph quad fills solid, lovely -xlinka
    internal static bool TextMaterialStale(UITextMaterial material, TextureAsset atlas)
        => material.UseMSDF.Value != atlas.IsMSDF || (atlas.IsMSDF && material.PixelRange.Value != atlas.MsdfPixelRange);

    internal void SetUpTextMaterial(UITextMaterial material, TextureAsset atlas)
    {
        material.DirectTexture = atlas;
        // MSDF atlas, rebuild glyphs from the distance field else the shader falls back to coverage. the atlas
        // carries the flag so no FontAsset needed here -xlinka
        material.UseMSDF.Value = atlas.IsMSDF;
        if (atlas.IsMSDF)
            material.PixelRange.Value = atlas.MsdfPixelRange;
        material.DepthTest.Value = DrawsOverlay ? ZTest.Always : ZTest.LessOrEqual;
        ApplyTextStyle(material);
        material.ForceUpdate();
    }

    private void ApplyTextStyle(UITextMaterial material)
    {
        material.OutlineColor.Value = TextOutlineColor.Value;
        material.OutlineWidth.Value = TextOutlineThickness.Value;
        material.Weight.Value = TextFaceDilate.Value;
        material.EdgeSoftness.Value = TextFaceSoftness.Value;
        material.ShadowColor.Value = TextUnderlayColor.Value;
        material.ShadowOffset.Value = TextUnderlayOffset.Value;
        material.ShadowSoftness.Value = TextUnderlaySoftness.Value;
    }

    private void UpdateTextStyle()
    {
        // a sharing canvas keys its text material by style, a new style is a new material, so draw again
        if (SharesMaterials)
        {
            MarkDirty();
            return;
        }
        foreach (var material in _sharedTextMaterials.Values)
        {
            if (material.IsDestroyed) continue;
            ApplyTextStyle(material);
            material.ForceUpdate();
        }
        _renderRequested = true;
    }

    // all images with the same texture share one property block, one submesh per texture -xlinka
    internal BaseTexturePropertyBlock GetSharedImageBlock(IAssetProvider<TextureAsset> texture)
    {
        if (SharesMaterials && World is { } world)
            return SharedUIMaterials.Of(world).Block(texture);
        if (!_sharedImageBlocks.TryGetValue(texture, out var block) || block.IsDestroyed)
        {
            ForgetDestroyedTextures(_sharedImageBlocks);
            block = Slot.AddLocalSlot("ImageBlock").AttachComponent<BaseTexturePropertyBlock>();
            block.BaseTexture.Target = texture;
            _sharedImageBlocks[texture] = block;
        }
        return block;
    }

    // texture on the material not a property block, a block variant gets cloned once and cached, misses clip_offset
    // writes and the image freezes while the text scrolls, absolute pain. still = held on its first frame - xlinka
    internal UIUnlitMaterial GetSharedImageMaterial(IAssetProvider<TextureAsset> texture, bool still = false)
    {
        if (SharesMaterials && World is { } world)
            return SharedUIMaterials.Of(world).Image(texture, DrawsOverlay, Culling.Value, still);
        var zTest = DrawsOverlay ? ZTest.Always : ZTest.LessOrEqual;
        var shared = still ? _sharedStillImageMaterials : _sharedImageMaterials;
        if (shared.TryGetValue(texture, out var material) && !material.IsDestroyed
            && (material.Culling.Value != Culling.Value || material.DepthTest.Value != zTest))
        {
            material.Culling.Value = Culling.Value;
            material.DepthTest.Value = zTest;
            material.ForceUpdate();
        }
        if (!shared.TryGetValue(texture, out material) || material.IsDestroyed)
        {
            ForgetDestroyedTextures(shared);
            material = Slot.AddLocalSlot("ImageMaterial").AttachComponent<UIUnlitMaterial>();
            material.BaseTexture.Target = texture;
            material.PlayFrames.Value = !still;
            material.Culling.Value = Culling.Value;
            material.DepthWrite.Value = ZWrite.Off;
            material.RenderQueue.Value = 3000;
            material.DepthTest.Value = zTest;
            material.ForceUpdate();
            shared[texture] = material;
        }
        return material;
    }

    private static void ForgetDestroyedTextures<T>(Dictionary<IAssetProvider<TextureAsset>, T> shared) where T : Component
    {
        List<IAssetProvider<TextureAsset>>? gone = null;
        foreach (var pair in shared)
        {
            if (pair.Key.IsDestroyed)
                (gone ??= new List<IAssetProvider<TextureAsset>>()).Add(pair.Key);
        }
        if (gone == null)
            return;
        foreach (var texture in gone)
        {
            var holder = shared[texture];
            if (!holder.IsDestroyed)
                holder.Slot.Destroy();
            shared.Remove(texture);
        }
    }
    // nested chunks tessellated this rebuild, submitted after the compute pass. split so the mesh build can run on a
    // worker while submit/upload stays on main, cause godot mesh/material ops are main thread only of course - xlinka
    private readonly List<DrawBatchRoot> _computedChunks = new();
    private bool _rootDirty = true;
    private bool _fullDirty = true;
    private bool _layoutDirty = true;
    // request one viewport render per mesh submit so unchanged UI stays idle - xlinka
    private bool _renderRequested;
    // fps of the fastest animated picture on this canvas, 0 for none, and when the host last captured for it. worked
    // out after each submit from what the chunks drew - xlinka
    private float _playingFps;
    private double _playedAt;
    // clip elision off, an item inside the viewport at bake scrolls out later and would spill
    // a mask inside the chunk clips as a geometry trim cause a material window cant move with the geometry -xlinka
    private bool _chunkRidesScroll;
    private bool _partitionFoundChunk;
    // main thread only, OnCommonUpdate + submit callback, no locking. a change mid-cycle keeps its dirty flag for the
    // next OnCommonUpdate - xlinka
    private bool _updateRunning;
    private bool _cycleRenderRoot;
    // any emit failure this cycle, written on the worker, read on main in FinishRebuildCycle
    private volatile bool _emitFailed;

    // overlay chunks outside any StackLayer. a root modal has to clear lifted sheets or the depth-writing backings
    // hide it -xlinka
    public float OverlayLift { get; set; }

    private bool _placementDirty;

    // a StackLayer moved or rose so only chunk transforms change, no layout and no mesh
    public void MarkPlacementDirty() => _placementDirty = true;

    // fires before the element acts on the press with what it landed on, null when nothing took it
    public event Action<IUIPointerTarget?, UIInteractionContext>? PressBegan;

    // full refresh, layout plus rebuild of the root chunk and every nested chunk -xlinka
    public void MarkDirty()
    {
        _fullDirty = true;
        _layoutDirty = true;
    }

    public void MarkLayoutDirty()
    {
        _layoutDirty = true;
        _fullDirty = true;
    }

    // no _fullDirty on purpose, built chunks just toggle back on with no re-tessellate or worker hop so re-show is instant
    public void MarkVisibilityDirty()
    {
        _rootDirty = true;
        _layoutDirty = true;
    }

    // no chunk reconcile here, it disables a panels nested row chunks and the content just fucking vanishes
    // falls back to the full path if the rect isnt inside a built chunk -xlinka
    public void MarkVisibilityDirty(RectTransform rect)
    {
        var root = FindChunkRoot(rect.Slot);
        // scoped path skips the reconcile so its only safe for leaf toggles, a subtree holding a nested chunk root
        // needs the render-root path or a hidden screens row chunks sit over the new one, piss easy to break - xlinka
        if (root == null || !_chunkMap.ContainsKey(root) || !(_chunkBuilt.TryGetValue(root, out var built) && built)
            || SubtreeHasChunkRoot(rect.Slot))
        {
            _rootDirty = true;
            _layoutDirty = true;
            return;
        }
        // layout skips a slot while it's off, so one shown again still holds the rect from when its parent was
        // elsewhere. its chunk gets a scoped relayout before it meshes - xlinka
        _layoutDirtyChunks.Add(root);
        _dirtyChunks.Add(root);
    }

    private bool SubtreeHasChunkRoot(Slot slot)
    {
        if (slot.GetComponent<DrawBatchRoot>() != null)
            return true;
        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
            if (SubtreeHasChunkRoot(children[i]))
                return true;
        var localChildren = slot.LocalChildren;
        for (int i = 0; i < localChildren.Count; i++)
            if (SubtreeHasChunkRoot(localChildren[i]))
                return true;
        return false;
    }

    public void MarkStructuralDirty(RectTransform rect)
    {
        _layoutDirty = true;
        _rootDirty = true;
        var root = FindChunkRoot(rect.Slot);
        if (root != null && _chunkMap.ContainsKey(root))
            _dirtyChunks.Add(root);
    }

    // has this chunks canvas-space rect changed since it was last meshed. geometry is canvas-absolute so a moved
    // chunk has to re-mesh and an unmoved one gets reused -xlinka
    private bool ChunkMoved(DrawBatchRoot root, bool checkMasks)
    {
        if (!_chunkMap.TryGetValue(root, out var chunk))
            return false;
        if (!_chunkMeshedRect.TryGetValue(root, out var last) || !last.Equals(chunk.Root.ArrangedRect))
            return true;
        // Widening a viewport can uncover a row without moving the row itself.
        if (!checkMasks)
            return false;
        var clips = ComputeInheritedClips(root, RidesScroll(root));
        return !Nullable.Equals(chunk.WindowAtBuild, clips.Window) || !Nullable.Equals(chunk.RidingAtBuild, clips.Riding);
    }

    // scoped layout for a self-contained change like a slider handle anchor inside a built chunk, re-lay-out and
    // re-mesh only that chunk, no whole-canvas layout - xlinka
    public void MarkLayoutDirty(RectTransform rect)
    {
        var root = FindChunkRoot(rect.Slot);
        if (root == null || !_chunkMap.ContainsKey(root) || !(_chunkBuilt.TryGetValue(root, out var built) && built))
        {
            // _rootDirty NOT _fullDirty, ChunkMoved catches nested chunks that moved and _fullDirty re-tessellates
            // every bloody chunk on any leaf move -xlinka
            _layoutDirty = true;
            _rootDirty = true;
            // known but unbuilt chunk still has to re-mesh, glyphs land mid-cycle before submit flips built and the
            // next root pass would skip the chunk and leave the row glyphless -xlinka
            if (root != null && _chunkMap.ContainsKey(root))
                _dirtyChunks.Add(root);
            return;
        }
        _layoutDirtyChunks.Add(root);
        _dirtyChunks.Add(root);
    }

    // unbuilt chunk not in _chunkMap only gets built by a root pass, so escalate or it stays invisible till the next
    // root-dirty event -xlinka
    public void MarkDirty(RectTransform rect)
    {
        var root = FindChunkRoot(rect.Slot);
        if (root == null || !_chunkMap.ContainsKey(root))
            _rootDirty = true;
        else
            _dirtyChunks.Add(root);
    }

    // external render triggers must NOT capture mid-cycle, old chunks visible and new ones unmeshed so you get
    // overlap and holes, right mess -xlinka
    public bool IsRebuildInProgress => _updateRunning;

    // true once after each rebuild/mesh submit. the dashboard host polls it each frame to render exactly ONE
    // offscreen frame per change, not the full-res capture every frame -xlinka
    public bool ConsumeRenderRequested()
    {
        if (!_renderRequested)
            return false;
        _renderRequested = false;
        return true;
    }

    // pixels changed without a mesh change, a texture updated in place or a desktop or video, so the host grabs one
    // more frame. mid-rebuild its left to the cycles own request which never catches the canvas half meshed - xlinka
    public void RequestRender()
    {
        if (!_updateRunning)
            _renderRequested = true;
    }

    public RectTransform? RootRectTransform => _rootRect;

    // canvas units, the size the meshes on screen were laid out at. the arranged rect runs ahead of it while a build is
    // on its way
    public float2 DrawnSize { get; private set; }

    private Slot? _transparencySortRoot;

    internal Slot TransparencySortRoot
    {
        get
        {
            if (_transparencySortRoot is not { IsDestroyed: false })
                _transparencySortRoot = Slot.AddLocalSlot("UI Sort");
            UpdateTransparencySortRoot();
            return _transparencySortRoot;
        }
    }

    private void UpdateTransparencySortRoot()
    {
        if (_transparencySortRoot is not { IsDestroyed: false } root || _rootRect == null)
            return;
        // a top-left pivot can sort in front of objects that are actually in front of the panel - xlinka
        var center = _rootRect.ArrangedRect.Center;
        if (!float.IsFinite(center.x) || !float.IsFinite(center.y))
            return;
        SetDerived(root.LocalPosition, CanvasToLocal(center));
        // its +Z faces whoever reads the canvas, the hook pushes a backed group's point out the other way - xlinka
        SetDerived(root.LocalRotation, FaceBackward.Value ? new floatQ(0f, 1f, 0f, 0f) : floatQ.Identity);
    }

    // local, never synced. an opaque thing the canvas doesnt draw sits right behind it, a script card's slab - xlinka
    internal bool OpaqueBehind { get; set; }

    private bool _rootWritesDepth;

    // a canvas with a solid backing draws like the solid thing it is, before every see-through thing, so depth decides
    // and not one sort point per object. anything behind fails the depth test and anything in front blends over it from
    // any side. no single point of a flat panel works, from some side a big see-through thing in front of it has its
    // middle farther than any point of the panel. a canvas without a backing is see-through itself and keeps sorting
    // from its middle - xlinka
    internal bool SortsFirst => !DrawsOverlay && (OpaqueBehind || _rootWritesDepth);

    private void ApplySortToChunks()
    {
        _rootChunk?.ApplyOrderToRenderer();
        foreach (var pair in _chunkMap)
            pair.Value.ApplyOrderToRenderer();
    }

    private bool RootWritesDepth()
    {
        var renderer = _rootChunk?.MeshRenderer;
        if (renderer == null || renderer.IsDestroyed)
            return false;
        for (int i = 0; i < renderer.Materials.Count; i++)
        {
            if (renderer.Materials[i] is UIUnlitMaterial { IsDestroyed: false } material && material.DepthWrite.Value == ZWrite.On)
                return true;
        }
        return false;
    }

    private const float HitBoundsMinMargin = 32f;
    private Rect _hitBounds;
    private bool _hitBoundsValid;
    private bool _hitBoundsStale = true;

    private bool PointCouldHit(in float2 localPoint)
    {
        // refreshed on demand not per layout, a scoped chunk relayout moves rects without the whole-canvas pass so
        // bounds can go stale. an unpointed canvas never pays the walk - xlinka
        if (_hitBoundsStale)
            RefreshHitBounds();
        return !_hitBoundsValid || _hitBounds.Contains(localPoint);
    }

    private void RefreshHitBounds()
    {
        _hitBoundsStale = false;
        if (_rootRect == null)
        {
            _hitBoundsValid = false;
            return;
        }

        _rootRect.UpdateBounds();
        var b = _rootRect.BoundingRect;
        if (b.IsEmpty)
        {
            _hitBoundsValid = false;
            return;
        }

        // margin cause scrolled content is tested in content space, so a hit point can sit just outside the
        // unscrolled union -xlinka
        float mx = MathF.Max(b.width * 0.25f, HitBoundsMinMargin);
        float my = MathF.Max(b.height * 0.25f, HitBoundsMinMargin);
        _hitBounds = Rect.FromMinMax(
            new float2(b.Min.x - mx, b.Min.y - my),
            new float2(b.Max.x + mx, b.Max.y + my));
        _hitBoundsValid = true;
    }
    public DrawBatchRoot? ChunkRoot => _chunkRoot;
    public DrawBatch? RootChunk => _rootChunk;
    public int InteractionTargetPriority => 1000;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser)
    {
        return new InteractionDescription
        {
            Name = HoveredTip(GetInteractionSource(laser), GetPointerId(laser)) ?? Slot?.SlotName.Value,
            Cursor = LaserCursor.Default,
        };
    }

    // true for a control this beam hovers or holds down, also when that control went away mid press. bare panel doesnt count
    public bool HasControlUnder(InteractionBeam laser)
        => _pointers.TryGetValue(PointerKey(GetInteractionSource(laser), GetPointerId(laser)), out var state)
            && (state.Pressed != null || state.Hovered != null);

    public string? LaserTip(InteractionBeam laser) => HoveredTip(GetInteractionSource(laser), GetPointerId(laser));

    // callers must pass the same interaction source and pointer id that feed the canvas
    public string? HoveredTip(UIInteractionSource source, int pointerId)
    {
        if (!_pointers.TryGetValue(PointerKey(source, pointerId), out var state))
            return null;
        if (state.Hovered is not PointerElement { IsDestroyed: false } element || IsLocallyExcluded(element.Slot))
            return null;
        var tip = element.Tip.Value;
        return string.IsNullOrEmpty(tip) ? null : tip;
    }

    public bool TryGetLaserDragPoint(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection, out float3 point)
    {
        point = default;
        if (!TryRayToCanvasPoint(rayOrigin, rayDirection, out var context, GetInteractionSource(laser), GetPointerId(laser), GetInteractionActor(laser)))
            return false;
        point = context.WorldPoint;
        return true;
    }

    public bool TryGetLaserPointerHit(
        InteractionBeam laser,
        in float3 rayOrigin,
        in float3 rayDirection,
        float maxDistance,
        out LaserPointerHit hit)
    {
        hit = default;
        if (IgnoresPointers || !AcceptsPointerFrom(GetInteractionActor(laser)) || !MightReach(rayOrigin, rayDirection, maxDistance))
        {
            return false;
        }
        var source = GetInteractionSource(laser);
        int pointerId = GetPointerId(laser);

        if (!TryRayToCanvasPoint(rayOrigin, rayDirection, out var context, source, pointerId, GetInteractionActor(laser)))
        {
            return false;
        }

        if (context.Distance > maxDistance || !PointCouldHit(context.LocalPoint))
        {
            return false;
        }

        // from behind only the surface stops the beam, so a grip there takes the panel and never a row on it
        var candidate = default(HitCandidate);
        if (FacesRay(rayDirection))
            ScanHitSlot(Slot, in context, ref candidate, null, float2.Zero);
        if (candidate.Interactable == null && !IsSurfaceAt(Slot, in context.LocalPoint, null, float2.Zero))
        {
            return false;
        }

        hit = new LaserPointerHit(context.Distance, context.WorldPoint);
        return true;
    }

    // a pointer works the side the controls are drawn on, the side the ray comes in from decides. that's the camera's
    // ray on a screen in third person or the free camera, not where the body stands. a canvas culled None draws both
    // sides so both work, Front culling draws only the back. picking tools that select from either side dont ask -xlinka
    public bool FacesRay(in float3 rayDirection)
    {
        var culling = Culling.Value;
        if (culling == Lumora.Core.Assets.Culling.None || Slot == null)
            return true;
        float z = Slot.GlobalDirectionToLocal(rayDirection).z;
        bool reading = FaceBackward.Value ? z > 0f : z < 0f;
        return culling == Lumora.Core.Assets.Culling.Front ? !reading : reading;
    }

    // a slot under this canvas that carries a canvas of its own, a panel standing up off another one, is that canvas's
    // to lay out, draw and hit. this one stops at it, or both lay out the same rects and draw them twice -xlinka
    private bool OwnCanvas(Slot slot) => !ReferenceEquals(slot, Slot) && slot.GetComponent<Canvas>() != null;

    private bool IsSurfaceAt(Slot slot, in float2 canvasPoint, Rect? clipRect, float2 scroll)
    {
        if (IsLocallyExcluded(slot))
            return false;
        if (slot != Slot && (!slot.ActiveSelf.Value || OwnCanvas(slot)))
            return false;
        if (clipRect.HasValue && !clipRect.Value.Contains(canvasPoint))
            return false;

        scroll += SlotHitStep(slot);
        var point = canvasPoint - scroll;
        var rect = slot.GetComponent<RectTransform>();
        var mask = slot.GetComponent<Mask>();
        bool isMask = mask != null && mask.Enabled.Value && rect != null;
        if (rect != null && rect.ArrangedRect.Contains(point))
        {
            var comps = slot.Components;
            for (int ci = 0; ci < comps.Count; ci++)
            {
                if (comps[ci] is Graphic graphic && graphic.Enabled.Value && (!isMask || mask!.ShowShape.Value))
                    return true;
                if (comps[ci] is PointerBlocker block && block.BlocksPoint(point))
                    return true;
            }
        }

        var nextClip = clipRect;
        if (isMask)
        {
            var maskRect = Translate(rect!.ArrangedRect, scroll);
            nextClip = nextClip.HasValue ? nextClip.Value.Intersection(maskRect) : maskRect;
            if (nextClip.Value.IsEmpty)
                return false;
        }

        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            if (IsSurfaceAt(children[i], in canvasPoint, nextClip, scroll))
                return true;
        }
        var localChildren = slot.LocalChildren;
        for (int i = 0; i < localChildren.Count; i++)
        {
            if (IsSurfaceAt(localChildren[i], in canvasPoint, nextClip, scroll))
                return true;
        }
        return false;
    }

    // headset beam keeps an element till its clearly past the edge, margin is an angle at the beams distance, mouse and
    // fingertip get none. never when the scan found another control or the hold reaches over a key gap - xlinka
    private const float HoverHoldAngle = 0.5f * MathF.PI / 180f;

    private bool HoldsHover(IUIPointerTarget held, IUIPointerTarget? found, in UIInteractionContext context)
    {
        if (held is Component component && IsLocallyExcluded(component.Slot))
            return false;
        if (found != null && !ReferenceEquals(found, held) && IsPressable(found))
            return false;
        if (context.Source is not (UIInteractionSource.VRLeft or UIInteractionSource.VRRight))
            return false;
        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive)
            return false;
        if (!held.CanInteract || held is not Component { Slot: { } heldSlot })
            return false;
        float scale = MathF.Abs(Slot.GlobalScale.x) * SlotPerUnit;
        if (scale <= 0.000001f)
            return false;
        float margin = context.Distance * HoverHoldAngle / scale;
        var point = CanvasPointToLocal(heldSlot, context.LocalPoint);
        if (held.HitsPoint(point))
            return false;
        if (held.HitsPoint(point + new float2(margin, 0f)) || held.HitsPoint(point - new float2(margin, 0f))
            || held.HitsPoint(point + new float2(0f, margin)) || held.HitsPoint(point - new float2(0f, margin)))
            return true;
        // diagonals, for a beam off a corner where two gaps cross
        float d = margin * 0.70710678f;
        return held.HitsPoint(point + new float2(d, d)) || held.HitsPoint(point + new float2(-d, d))
            || held.HitsPoint(point + new float2(d, -d)) || held.HitsPoint(point - new float2(d, d));
    }

    // controls a press lands on to do something, not a body, bar or list they sit in
    private static bool IsPressable(IUIPointerTarget element)
        => element is PointerElement { ClickControl: true } or Slider or TextInput or Pad2D;

    // two rings of looks around a press that met nothing, a list or a bare body that only raises its window, the
    // nearest click control whose rect grown to TouchTarget across holds the press wins. a bar, grip or slider under
    // the press keeps it so drags still start where they did. nothing runs while TouchTarget is 0 - xlinka
    private static readonly float2[] PressLooks =
    {
        new(1f, 0f), new(0.7071068f, 0.7071068f), new(0f, 1f), new(-0.7071068f, 0.7071068f),
        new(-1f, 0f), new(-0.7071068f, -0.7071068f), new(0f, -1f), new(0.7071068f, -0.7071068f),
    };

    private static bool Backdrop(IUIPointerTarget found)
        => found is ScrollRect || found is PointerElement { PressIsClick: true } bare && bare.GetType() == typeof(PointerElement);

    private IUIPointerTarget? WidenPress(IUIPointerTarget? found, in UIInteractionContext context)
    {
        float reach = TouchTarget * 0.5f;
        if (!(reach > 0f) || found != null && !Backdrop(found))
            return found;
        PointerElement? best = null;
        float bestGap = float.MaxValue;
        for (int ring = 1; ring <= 2; ring++)
        {
            float radius = reach * ring * 0.5f;
            for (int i = 0; i < PressLooks.Length; i++)
            {
                var look = new UIInteractionContext(this, context.Source, context.PointerId,
                    context.LocalPoint + PressLooks[i] * radius, context.WorldPoint, context.RayOrigin, context.RayDirection,
                    context.Distance, context.Actor);
                if (!PointCouldHit(look.LocalPoint))
                    continue;
                var candidate = default(HitCandidate);
                ScanHitSlot(Slot, in look, ref candidate, null, float2.Zero);
                if (candidate.Interactable is not PointerElement { ClickControl: true } element
                    || ReferenceEquals(element, best) || element.RectTransform is not { } rect)
                    continue;
                var box = rect.ArrangedRect;
                var point = CanvasPointToLocal(element.Slot, context.LocalPoint);
                float dx = MathF.Max(0f, MathF.Max(box.xMin - point.x, point.x - box.xMax));
                float dy = MathF.Max(0f, MathF.Max(box.yMin - point.y, point.y - box.yMax));
                float gap = MathF.Sqrt(dx * dx + dy * dy);
                if (gap <= reach - MathF.Min(box.width, box.height) * 0.5f && gap < bestGap)
                {
                    best = element;
                    bestGap = gap;
                }
            }
        }
        return best ?? found;
    }

    // how far a press can wander before its a drag in canvas units, a headset beam takes it as an angle at the beams
    // distance since a squeeze jolts the aim by an angle whatever the scale, mouse and fingertip keep units - xlinka
    private const float DragSlopAngle = 2f * MathF.PI / 180f;

    private float DragSlop(in UIInteractionContext context)
    {
        if (context.Source is UIInteractionSource.VRLeft or UIInteractionSource.VRRight)
        {
            var input = Engine.Current?.InputInterface;
            float scale = MathF.Abs(Slot.GlobalScale.x) * SlotPerUnit;
            if ((input == null || input.IsVRActive) && scale > 0.000001f && context.Distance > 0f)
                return context.Distance * DragSlopAngle / scale;
        }
        return PointerElement.DragPassThreshold;
    }

    // a release-acting click whose beam slid off it during the squeeze, but not far enough to be a drag
    private bool ReleasedInPlace(PointerState state, IUIPointerTarget pressed, in UIInteractionContext context)
    {
        if (state.Transferred || pressed is not PointerElement { ClickControl: true })
            return false;
        var travel = context.LocalPoint - state.PressPoint;
        float slop = DragSlop(in context);
        return MathF.Abs(travel.x) <= slop && MathF.Abs(travel.y) <= slop;
    }

    public void UpdateLaserPointer(
        InteractionBeam laser,
        int pointerId,
        in float3 rayOrigin,
        in float3 rayDirection,
        bool isPressed)
    {
        UpdatePointer(GetInteractionSource(laser), pointerId, rayOrigin, rayDirection, isPressed, GetInteractionActor(laser));
    }

    public void ClearLaserPointer(InteractionBeam laser, int pointerId)
    {
        ClearPointer(GetInteractionSource(laser), pointerId, GetInteractionActor(laser));
    }

    public bool ProcessLaserAxis(InteractionBeam laser, int pointerId, in float2 axis)
    {
        return HandleScroll(GetInteractionSource(laser), pointerId, axis);
    }

    public bool TriggerLaserSecondary(InteractionBeam laser, int pointerId)
    {
        return HandleSecondary(GetInteractionSource(laser), pointerId);
    }

    public UIHit? HitTest(float3 rayOrigin, float3 rayDirection)
    {
        return TryHitTest(rayOrigin, rayDirection, out var hit) ? hit : null;
    }

    // deepest rect interactable or not, labels and containers arent IUIPointerTarget so press hit tests miss rows
    public bool TryResolveUISlot(float3 rayOrigin, float3 rayDirection, out Slot? slot, out float3 worldPoint)
    {
        slot = null;
        worldPoint = float3.Zero;
        if (IgnoresPointers || !AcceptsPointerFrom(null) || !TryRayToCanvasPoint(rayOrigin, rayDirection, out var context, UIInteractionSource.Unknown, 0))
        {
            return false;
        }
        worldPoint = context.WorldPoint;
        slot = FindDeepestRectAt(Slot, context.LocalPoint, null, float2.Zero);
        return slot != null;
    }

    // depth first, respects active state and mask clips like ScanHitSlot, later siblings win ties like later-drawn
    // content renders on top. scroll composition matches ScanHitSlot, see the two-space rule there - xlinka
    private Slot? FindDeepestRectAt(Slot slot, in float2 canvasPoint, Rect? clipRect, float2 scroll)
    {
        if (IsLocallyExcluded(slot))
            return null;
        if (slot != Slot && (!slot.ActiveSelf.Value || OwnCanvas(slot)))
        {
            return null;
        }
        if (clipRect.HasValue && !clipRect.Value.Contains(canvasPoint))
        {
            return null;
        }

        scroll += SlotHitStep(slot);
        var point = canvasPoint - scroll;

        var rect = slot.GetComponent<RectTransform>();
        var nextClip = clipRect;
        var mask = slot.GetComponent<Mask>();
        if (mask != null && mask.Enabled.Value && rect != null)
        {
            var maskRect = Translate(rect.ArrangedRect, scroll);
            nextClip = nextClip.HasValue
                ? nextClip.Value.Intersection(maskRect)
                : maskRect;
            if (nextClip.Value.IsEmpty)
            {
                return null;
            }
        }

        Slot? deepest = null;
        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var found = FindDeepestRectAt(children[i], in canvasPoint, nextClip, scroll);
            if (found != null)
            {
                deepest = found;
            }
        }
        var localChildren = slot.LocalChildren;
        for (int i = 0; i < localChildren.Count; i++)
        {
            var found = FindDeepestRectAt(localChildren[i], in canvasPoint, nextClip, scroll);
            if (found != null)
            {
                deepest = found;
            }
        }
        if (deepest != null)
        {
            return deepest;
        }

        return rect != null && rect.ArrangedRect.Contains(point) ? slot : null;
    }

    public bool TryHitTest(float3 rayOrigin, float3 rayDirection, out UIHit hit)
    {
        return TryHitTest(rayOrigin, rayDirection, UIInteractionSource.Unknown, 0, out hit);
    }

    public bool TryHitTest(
        float3 rayOrigin,
        float3 rayDirection,
        UIInteractionSource source,
        int pointerId,
        out UIHit hit,
        User? actor = null)
    {
        hit = default;
        if (IgnoresPointers || !AcceptsPointerFrom(actor) || !FacesRay(rayDirection)
            || !TryRayToCanvasPoint(rayOrigin, rayDirection, out var context, source, pointerId, actor))
        {
            return false;
        }

        if (!PointCouldHit(context.LocalPoint))
        {
            return false;
        }

        var candidate = default(HitCandidate);
        ScanHitSlot(Slot, in context, ref candidate, null, float2.Zero);
        if (candidate.Interactable == null)
        {
            return false;
        }

        hit = new UIHit(candidate.Interactable, context);
        return true;
    }

    // pressBegan = press went down this frame. null = read from the pointers hand via PressBeganNow
    // a handless caller passes it - xlinka
    public void UpdatePointer(
        UIInteractionSource source,
        int pointerId,
        float3 rayOrigin,
        float3 rayDirection,
        bool isPressed,
        User? actor = null,
        bool? pressBegan = null)
    {
        if (IgnoresPointers || !AcceptsPointerFrom(actor) || !TryRayToCanvasPoint(rayOrigin, rayDirection, out var context, source, pointerId, actor))
        {
            ClearPointer(source, pointerId, actor);
            return;
        }

        // skip the scan NOT the context, a pointer that presses inside and drags off the panel keeps driving its
        // pressed element below, so fall through with hovered = null and dont clear the pointer - xlinka
        // from behind nothing hovers or takes a new press, a drag started on the face carries on
        var candidate = default(HitCandidate);
        _areaScratch.Clear();
        if (PointCouldHit(context.LocalPoint) && FacesRay(rayDirection))
        {
            _areaScan = _areaScratch;
            try
            {
                ScanHitSlot(Slot, in context, ref candidate, null, float2.Zero);
            }
            finally
            {
                _areaScan = null;
            }
        }
        var hovered = candidate.Interactable;
        int key = PointerKey(source, pointerId);

        bool known = true;
        if (!_pointers.TryGetValue(key, out var state))
        {
            known = false;
            state = new PointerState();
            _pointers[key] = state;
        }
        var previousPoint = state.LastContext.LocalPoint;
        state.LastContext = context;
        if (state.Pressed is Component hiddenPress && IsLocallyExcluded(hiddenPress.Slot))
            CancelPress(state, in context);

        // finger owns that hands press, the laser hovers but its press drops without submit the frame the poke lands
        // one pressed flag per element so a late laser release would clear the fingers press, annoying as hell - xlinka
        if (state.PressSuppressed)
        {
            if (isPressed)
                isPressed = false;
            else
                state.PressSuppressed = false;
        }
        if (isPressed && TouchPressSuppressesLaser(source))
        {
            isPressed = false;
            CancelPress(state, in context);
        }
        else if (source == UIInteractionSource.Touch && isPressed && !state.IsPressed)
        {
            CancelLaserPress(CanvasTouchSource.SideOf(pointerId), in context);
        }

        if (state.Hovered != null && !ReferenceEquals(state.Hovered, hovered) && HoldsHover(state.Hovered, hovered, in context))
            hovered = state.Hovered;
        if (!ReferenceEquals(state.Hovered, hovered))
        {
            state.Hovered?.NotifyHoverExit(in context);
            state.Hovered = hovered;
            // arrived = the pointer was outside it last update. one showing up under a still pointer, ring opening,
            // page swap, a list scrolled or rebuilt under the beam, didnt arrive and doesnt tick the hand - xlinka
            if (state.Hovered is PointerElement entered)
                entered.NotifyHoverEnter(in context, known && !entered.HitsPoint(CanvasPointToLocal(entered.Slot, previousPoint)));
            else
                state.Hovered?.NotifyHoverEnter(in context);
        }
        state.Hovered?.NotifyHoverMove(in context);
        UpdateAreas(state, key, _areaScratch);

        bool deepPress = isPressed && state.IsPressed && pressBegan == null && StepDeepTrigger(state, source, hovered, in context);

        if (isPressed && (!state.IsPressed || deepPress))
        {
            // buttons act as the press lands so one already held when it got here presses nothing till released
            // like a panel opened under its trigger, a beam swung in mid-press, a carry dropped trigger down - xlinka
            bool began = deepPress || (pressBegan ?? PressBeganNow(source, pointerId, null));
            if (began && !deepPress)
                hovered = WidenPress(hovered, in context);
            state.Pressed = began ? hovered : null;
            // record the press before callbacks so a throwing handler cannot leave the control stuck - xlinka
            state.IsPressed = true;
            state.PressPoint = context.LocalPoint;
            state.Transferred = false;
            state.HandedOff = false;
            state.DeepRearmed = false;
            // canvas gets the press before the element
            // or a dash window raised by the press comes back after its own Close or Minimize, bloody stupid - xlinka
            if (began)
            {
                var pressedSlot = (hovered as Component)?.Slot ?? Slot;
                TextInput.PressedAt(pressedSlot, actor);
                Dropdown.PressedAt(pressedSlot, actor);
                PressBegan?.Invoke(hovered, context);
                state.Pressed?.NotifyPress(in context);
            }
        }
        else if (isPressed && state.Pressed != null)
        {
            if (!state.Pressed.CanInteract && state.Pressed is not Component { IsDestroyed: true })
            {
                var lost = state.Pressed;
                lost.NotifyRelease(in context);
                bool steppedAside = lost is Component { Slot.IsActive: true };
                state.Pressed = steppedAside && hovered != null && !ReferenceEquals(hovered, lost) ? hovered : null;
                state.PressPoint = context.LocalPoint;
                state.Transferred = true;
                state.HandedOff = true;
                state.Pressed?.NotifyPressTakenOver(in context);
            }

            if (!state.Transferred && state.Pressed is PointerElement pressedElement)
            {
                var dragDelta = (context.LocalPoint - state.PressPoint) * (PointerElement.DragPassThreshold / DragSlop(in context));
                if (pressedElement.PassDragToParent(in dragDelta))
                {
                    var scroll = FindScrollAncestor(pressedElement);
                    if (scroll != null)
                    {
                        pressedElement.NotifyRelease(in context); // give up the press, no submit
                        state.Pressed = scroll;
                        state.Transferred = true;
                        scroll.NotifyPressTakenOver(in context);  // re-anchors the scroll at the current point
                    }
                }
            }
            state.Pressed?.NotifyDrag(in context);
        }
        else if (!isPressed && state.IsPressed)
        {
            var pressed = state.Pressed;
            state.Pressed = null;
            state.IsPressed = false;
            state.DeepRearmed = false;
            pressed?.NotifyRelease(in context);

            if (pressed != null && !state.HandedOff && (ReferenceEquals(pressed, hovered) || ReleasedInPlace(state, pressed, in context)))
            {
                pressed.NotifySubmit(in context);
            }
        }

        state.IsPressed = isPressed;
    }

    // trigger rested past its press point so a full squeeze crosses no edge, deep edges stand in on click presses
    // drags ignore both edges, a drag at full pull cant drop on easing off. returns whether a press lands -xlinka
    private bool StepDeepTrigger(PointerState state, UIInteractionSource source, IUIPointerTarget? hovered, in UIInteractionContext context)
    {
        var (deepPressed, deepReleased) = DeepTriggerEdges(source);
        if (!deepPressed && !deepReleased)
            return false;
        if (!state.DeepRearmed && (state.Transferred || state.HandedOff
            || state.Pressed != null && state.Pressed is not PointerElement { PressIsClick: true }))
            return false;
        // going deep on the element the rest already pressed adds nothing, that press acts anyway and again would flip
        // a toggle straight back. a deliberate second click eases off the deep level first which re-arms - xlinka
        if (deepPressed && !state.DeepRearmed && state.Pressed != null && ReferenceEquals(state.Pressed, hovered))
            return false;
        ulong update = World?.Time.UpdateIndex ?? 0UL;
        if (state.DeepUpdate == update)
            return false;
        state.DeepUpdate = update;

        var pressed = state.Pressed;
        state.Pressed = null;
        pressed?.NotifyRelease(in context);
        if (deepReleased)
        {
            if (pressed != null && (ReferenceEquals(pressed, hovered) || ReleasedInPlace(state, pressed, in context)))
                pressed.NotifySubmit(in context);
            state.DeepRearmed = true;
            return false;
        }
        return true;
    }

    // this frame's deep trigger edges behind a headset pointer, read like PressBeganNow reads the press. off for any
    // other pointer and for a hand whose primary isnt bound to the trigger - xlinka
    private static (bool Pressed, bool Released) DeepTriggerEdges(UIInteractionSource source)
    {
        var side = source switch
        {
            UIInteractionSource.VRLeft => Chirality.Left,
            UIInteractionSource.VRRight => Chirality.Right,
            _ => Chirality.None,
        };
        if (side == Chirality.None)
            return default;
        var actions = Engine.Current?.InputInterface?.Actions;
        if (actions == null || !actions.HasEvaluated)
            return default;
        var primary = actions.Interaction(side).Primary;
        return (primary.DeepPressed, primary.DeepReleased);
    }

    public bool HandleScroll(UIInteractionSource source, int pointerId, in float2 axis)
    {
        if (axis == float2.Zero)
        {
            return false;
        }

        int key = PointerKey(source, pointerId);
        if (!_pointers.TryGetValue(key, out var state) || state.Hovered == null)
        {
            return false;
        }

        return DispatchAxis(state.Hovered, in state.LastContext, in axis);
    }

    // desktop dash hovers under a VR* source but the raw OS wheel has no matching source, so a fixed (Desktop,0) feed
    // finds no hover and the wheel does fuck all -xlinka
    public bool ProcessAxisAnyPointer(in float2 axis)
    {
        if (axis == float2.Zero)
            return false;
        foreach (var state in _pointers.Values)
        {
            if (state.Hovered != null && DispatchAxis(state.Hovered, in state.LastContext, in axis))
                return true;
        }
        return false;
    }

    // scroll an axis from this pointer would move, for callers that drive it themselves
    public ScrollRect? ScrollUnder(UIInteractionSource source, int pointerId)
    {
        if (!_pointers.TryGetValue(PointerKey(source, pointerId), out var state) || state.Hovered == null)
            return null;
        foreach (var receiver in GetInteractionReceivers<IUIScrollHandler>(state.Hovered))
        {
            if (receiver is ScrollRect scroll && scroll.CanInteract && scroll.WantsAxis(in state.LastContext))
                return scroll;
        }
        return null;
    }

    public ScrollRect? ScrollUnderLaser(InteractionBeam laser, int pointerId)
        => ScrollUnder(GetInteractionSource(laser), pointerId);

    public ScrollRect? ScrollUnderRay(in float3 rayOrigin, in float3 rayDirection)
    {
        if (!TryHitTest(rayOrigin, rayDirection, out var hit) || hit.Interactable == null)
            return null;
        foreach (var receiver in GetInteractionReceivers<IUIScrollHandler>(hit.Interactable))
        {
            if (receiver is ScrollRect scroll && scroll.CanInteract && scroll.WantsAxis(in hit.Context))
                return scroll;
        }
        return null;
    }

    public bool HandleSecondary(UIInteractionSource source, int pointerId)
    {
        int key = PointerKey(source, pointerId);
        if (!_pointers.TryGetValue(key, out var state) || state.Hovered == null)
        {
            return false;
        }

        return DispatchSecondary(state.Hovered, in state.LastContext);
    }

    public IGrabbable? TryGrab(UIInteractionSource source, int pointerId)
    {
        int key = PointerKey(source, pointerId);
        if (!_pointers.TryGetValue(key, out var state) || state.Hovered == null)
        {
            return null;
        }

        foreach (var receiver in GetInteractionReceivers<IUIGrabSource>(state.Hovered))
        {
            var item = receiver.TryGrab(in state.LastContext);
            if (item != null)
            {
                return item;
            }
        }
        return null;
    }

    public bool TryReceive(IReadOnlyList<IGrabbable> items, UIInteractionSource source, int pointerId)
    {
        if (items == null || items.Count == 0)
        {
            return false;
        }
        int key = PointerKey(source, pointerId);
        if (!_pointers.TryGetValue(key, out var state) || state.Hovered == null)
        {
            return false;
        }

        foreach (var receiver in GetInteractionReceivers<IUIDropTarget>(state.Hovered))
        {
            if (receiver.TryReceive(items, in state.LastContext))
            {
                return true;
            }
        }
        return false;
    }

    public void ClearPointer(UIInteractionSource source, int pointerId, User? actor = null)
    {
        int key = PointerKey(source, pointerId);
        if (!_pointers.TryGetValue(key, out var state))
        {
            return;
        }

        // release where the pointer was last seen not the canvas origin, a window bar dragged off the side of the
        // curved dash ends its drag there, at 0,0 it lands mid desk - xlinka
        var context = state.LastContext.Canvas != null
            ? state.LastContext
            : new UIInteractionContext(this, source, pointerId, float2.Zero, float3.Zero, float3.Zero, float3.Zero, 0f, actor);
        state.Hovered?.NotifyHoverExit(in context);
        state.Pressed?.NotifyRelease(in context);
        UpdateAreas(state, key, null);
        _pointers.Remove(key);
    }

    private static void UpdateAreas(PointerState state, int key, List<HoverSensor>? over)
    {
        var areas = state.Areas;
        if (areas != null)
        {
            for (int i = areas.Count - 1; i >= 0; i--)
            {
                if (over != null && over.Contains(areas[i]))
                    continue;
                areas[i].PointerLeft(key);
                areas.RemoveAt(i);
            }
        }
        if (over == null || over.Count == 0)
            return;
        areas = state.Areas ??= new List<HoverSensor>();
        for (int i = 0; i < over.Count; i++)
        {
            if (areas.Contains(over[i]))
                continue;
            areas.Add(over[i]);
            over[i].PointerEntered(key);
        }
    }

    public static void Move(Slot subtree, Slot newParent)
    {
        if (subtree == null || subtree.IsDestroyed || newParent == null || newParent.IsDestroyed)
            return;
        var from = subtree.GetComponentInParents<Canvas>();
        from?.ReleaseAllPointers();
        subtree.SetParent(newParent, preserveGlobalTransform: false);
        Forget(subtree);
        subtree.GetComponent<RectTransform>()?.MarkChangeDirty();
        from?.MarkDirty();
        var to = newParent.GetComponentInParents<Canvas>();
        if (to != null && !ReferenceEquals(to, from))
            to.MarkDirty();
    }

    private static void Forget(Slot slot)
    {
        slot.GetComponent<RectTransform>()?.SetRegisteredCanvas(null);
        foreach (var child in slot.Children)
            Forget(child);
        foreach (var child in slot.LocalChildren)
            Forget(child);
    }

    // true when the first canvas above the slot is this one
    private bool Holds(Slot? slot)
    {
        for (var s = slot; s != null; s = s.Parent)
        {
            if (ReferenceEquals(s, Slot))
                return true;
            if (s.GetComponent<Canvas>() != null)
                return false;
        }
        return false;
    }

    // cancels presses without submit, a trigger down on a key at pickup cant fire it
    // pointers re-register on the next update -xlinka
    public void ReleaseAllPointers()
    {
        if (_pointers.Count == 0)
            return;
        foreach (var pointer in _pointers)
        {
            var context = pointer.Value.LastContext.Canvas != null
                ? pointer.Value.LastContext
                : new UIInteractionContext(this, UIInteractionSource.Unknown, pointer.Key, float2.Zero, float3.Zero, float3.Zero, float3.Zero, 0f);
            pointer.Value.Hovered?.NotifyHoverExit(in context);
            pointer.Value.Pressed?.NotifyRelease(in context);
            UpdateAreas(pointer.Value, pointer.Key, null);
        }
        _pointers.Clear();
    }

    private static void CancelPress(PointerState state, in UIInteractionContext context)
    {
        state.PressSuppressed = true;
        state.DeepRearmed = false;
        if (!state.IsPressed)
            return;
        state.Pressed?.NotifyRelease(in context);
        state.Pressed = null;
        state.IsPressed = false;
    }

    // lasers hover under VRLeft/1 and VRRight/2 per InteractionBeam.GetPointerId whatever surface routed them here, dash included
    private void CancelLaserPress(Chirality side, in UIInteractionContext context)
    {
        if (side == Chirality.None)
            return;
        var laserSource = side == Chirality.Left ? UIInteractionSource.VRLeft : UIInteractionSource.VRRight;
        int laserId = side == Chirality.Left ? 1 : 2;
        if (_pointers.TryGetValue(PointerKey(laserSource, laserId), out var laser))
            CancelPress(laser, in context);
    }

    private bool TouchPressSuppressesLaser(UIInteractionSource source)
    {
        var side = source switch
        {
            UIInteractionSource.VRLeft => Chirality.Left,
            UIInteractionSource.VRRight => Chirality.Right,
            _ => Chirality.None,
        };
        if (side == Chirality.None)
            return false;
        return _pointers.TryGetValue(PointerKey(UIInteractionSource.Touch, CanvasTouchSource.PointerIdFor(side)), out var touch)
            && touch.IsPressed;
    }

    public bool IsTouchPressed(Chirality side)
        => _pointers.TryGetValue(PointerKey(UIInteractionSource.Touch, CanvasTouchSource.PointerIdFor(side)), out var touch) && touch.IsPressed;

    bool ITouchSurface.AcceptsPhysicalTouch => AcceptFingertipTouch.Value && !IgnoresPointers && AcceptsPointerFrom(null);

    // a panel scaled flat to nothing is hidden, the usual way imported UI closes. its inverse falls back to no transform
    // at all so world rays read as panel points and the invisible panel answered hit tests from anywhere - xlinka
    private bool Collapsed()
    {
        var scale = Slot.GlobalScale;
        return !(MathF.Abs(scale.x) > 1e-6f) || !(MathF.Abs(scale.y) > 1e-6f);
    }

    // finger line against the z=0 plane into the readable face, +Z, inside the root rect. distance is the rays own
    // parameter so the source reads depth in metres whatever the panel scale -xlinka
    public bool TryTouchProject(in float3 rayOrigin, in float3 rayDirection, float rayLength, out TouchSurfaceHit hit)
    {
        hit = default;
        if (IgnoresPointers || !AcceptsPointerFrom(null))
            return false;
        EnsureRoot();
        if (_rootRect == null || Slot == null || !Slot.IsActive)
            return false;

        if (Collapsed())
            return false;
        var localOrigin = Slot.GlobalPointToLocal(rayOrigin);
        var localDirection = Slot.GlobalDirectionToLocal(rayDirection);
        bool backward = FaceBackward.Value;
        if (backward ? !(localDirection.z > 0.000001f) : !(localDirection.z < -0.000001f))
            return false;

        float t = -localOrigin.z / localDirection.z;
        if (t < 0f || t > rayLength)
            return false;

        var localPoint3 = localOrigin + localDirection * t;
        var localPoint = LocalToCanvas(localPoint3);
        var face = _rootRect.ArrangedRect;
        if (face.IsEmpty)
        {
            _rootRect.UpdateBounds();
            face = _rootRect.BoundingRect;
        }
        if (face.IsEmpty || !face.Contains(localPoint))
            return false;

        float3 normal = backward ? -Slot.Forward : Slot.Forward;
        float normalLength = normal.Length;
        normal = normalLength > 0.000001f ? normal / normalLength : float3.Forward;
        hit = new TouchSurfaceHit(t, Slot.LocalPointToGlobal(localPoint3), normal, localPoint);
        return true;
    }

    public void UpdateTouchPointer(int pointerId, in TouchSurfaceHit hit, bool pressed, User? actor)
    {
        UpdatePointer(UIInteractionSource.Touch, pointerId, hit.Point + hit.Normal * CanvasTouchSource.PointerLift, -hit.Normal, pressed, actor);
    }

    public void ClearTouchPointer(int pointerId, User? actor)
    {
        ClearPointer(UIInteractionSource.Touch, pointerId, actor);
    }

    private static bool PressBeganNow(UIInteractionSource source, int pointerId, bool? stated)
    {
        if (stated.HasValue)
            return stated.Value;
        var side = source switch
        {
            UIInteractionSource.VRLeft => Chirality.Left,
            UIInteractionSource.VRRight => Chirality.Right,
            UIInteractionSource.Desktop => pointerId == 1 ? Chirality.Left : pointerId == 2 ? Chirality.Right : Chirality.None,
            _ => Chirality.None,
        };
        if (side == Chirality.None)
            return true;
        var actions = Engine.Current?.InputInterface?.Actions;
        if (actions == null || !actions.HasEvaluated)
            return true;
        return actions.Interaction(side).Primary.Pressed;
    }

    // nearest scrolling ancestor of a pressed element for drag pass-through. ScrollRect is a PointerElement so
    // the press transfers cleanly, its OnPress re-anchors the scroll -xlinka
    private static ScrollRect? FindScrollAncestor(PointerElement from)
    {
        for (var slot = from.Slot?.Parent; slot != null; slot = slot.Parent)
        {
            var scroll = slot.GetComponent<ScrollRect>();
            if (scroll != null && scroll.CanInteract)
                return scroll;
        }
        return null;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        MaxViewDistance.OnChanged += _ => PushViewDistanceToChunks();
        TextFaceDilate.OnChanged += _ => UpdateTextStyle();
        TextFaceSoftness.OnChanged += _ => UpdateTextStyle();
        TextOutlineColor.OnChanged += _ => UpdateTextStyle();
        TextOutlineThickness.OnChanged += _ => UpdateTextStyle();
        TextUnderlayColor.OnChanged += _ => UpdateTextStyle();
        TextUnderlayOffset.OnChanged += _ => UpdateTextStyle();
        TextUnderlaySoftness.OnChanged += _ => UpdateTextStyle();
        Culling.OnChanged += _ => MarkDirty();
        FaceBackward.OnChanged += _ => ApplyFacing();
        // chunks drawn before the unit scale arrived are placed again at it - xlinka
        UnitScale.OnChanged += _ => ApplyFacing();
        PerMetricPriority.OnChanged += _ => RemeasureAll();
    }

    // cached metrics were combined under the other priority rule
    private void RemeasureAll()
    {
        if (Slot == null)
            return;
        foreach (var rect in Slot.GetComponentsInChildren<RectTransform>())
            rect.MarkChangeDirty();
        MarkLayoutDirty();
    }

    // turned canvases rotate every chunk half a turn and read pointers mirrored, colliders and hit bounds move with them
    private void ApplyFacing()
    {
        _rootChunk?.ApplyFacing();
        foreach (var pair in _chunkMap)
            pair.Value.ApplyFacing();
        _hitBoundsStale = true;
        UpdateCanvasBounds();
        _renderRequested = true;
    }

    // canvas space <-> slot local. the canvas lies in the slot's z=0 plane, FaceBackward flips X
    public float3 CanvasToLocal(in float2 point)
    {
        float k = SlotPerUnit;
        return new float3((FaceBackward.Value ? -point.x : point.x) * k, point.y * k, 0f);
    }

    public float2 LocalToCanvas(in float3 local)
    {
        float k = SlotPerUnit;
        return new float2((FaceBackward.Value ? -local.x : local.x) / k, local.y / k);
    }

    public override void OnStart()
    {
        base.OnStart();
        EnsureRoot();
    }

    internal void ApplyViewDistance(MeshRenderer renderer)
    {
        if (renderer == null || renderer.IsDestroyed)
            return;
        float distance = MathF.Max(0f, MaxViewDistance.Value);
        float margin = distance > 0f ? ViewDistanceFadeMargin : 0f;
        if (renderer.MaxViewDistance == distance && renderer.ViewDistanceFadeMargin == margin)
            return;
        renderer.MaxViewDistance = distance;
        renderer.ViewDistanceFadeMargin = margin;
        renderer.MarkChangeDirty();
    }

    private void PushViewDistanceToChunks()
    {
        if (_rootChunk?.MeshRenderer != null)
            ApplyViewDistance(_rootChunk.MeshRenderer);
        foreach (var pair in _chunkMap)
        {
            if (pair.Value.MeshRenderer != null)
                ApplyViewDistance(pair.Value.MeshRenderer);
        }
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        _fullDirty = true;
    }

    // a switched off canvas draws nothing, the beam already passes it. a package hud whose animator switches its
    // canvas off at rest stayed on screen. the rebuild on switching back on turns the chunks back on - xlinka
    public override void OnDisabled()
    {
        base.OnDisabled();
        HideChunk(_rootChunk);
        foreach (var pair in _chunkMap)
            HideChunk(pair.Value);
    }

    private static void HideChunk(DrawBatch? chunk)
    {
        if (chunk?.MeshRenderer is { IsDestroyed: false } renderer && renderer.Enabled.Value)
            renderer.Enabled.Value = false;
    }

    // parts come from the machine that made the canvas, sent a frame before the parts exist, so everyone else waits
    // a viewer adding its own puts a second chunk root on another users slot, refused in a frozen world -xlinka
    public override void OnChanges()
    {
        base.OnChanges();
        ApplySize();
    }

    private void ApplySize()
    {
        var size = Size.Value;
        if (!(size.x > 0f) && !(size.y > 0f))
            return;
        EnsureRoot();
        if (_rootRect == null)
            return;
        var min = _rootRect.OffsetMin.Value;
        var max = _rootRect.OffsetMax.Value;
        var anchorMin = _rootRect.AnchorMin.Value;
        var anchorMax = _rootRect.AnchorMax.Value;
        var units = size / SlotPerUnit;
        if (size.x > 0f)
        {
            anchorMin.x = anchorMax.x = 0.5f;
            min.x = -units.x * 0.5f;
            max.x = units.x * 0.5f;
        }
        if (size.y > 0f)
        {
            anchorMin.y = anchorMax.y = 0.5f;
            min.y = -units.y * 0.5f;
            max.y = units.y * 0.5f;
        }
        SetDerived(_rootRect.AnchorMin, anchorMin);
        SetDerived(_rootRect.AnchorMax, anchorMax);
        SetDerived(_rootRect.OffsetMin, min);
        SetDerived(_rootRect.OffsetMax, max);

        if (SizeCollider.Value || Slot.GetComponent<BoxCollider>() is not { } collider)
            return;
        var box = collider.Size.Value;
        var sized = new float3(size.x > 0f ? size.x : box.x, size.y > 0f ? size.y : box.y, box.z);
        if (box != sized)
            SetDerived(collider.Size, sized);
    }

    public void EnsureRoot()
    {
        if (_rootRect == null || _chunkRoot == null)
        {
            bool mayAdd = IsMintedHere;
            var rect = _rootRect ?? Slot.GetComponent<RectTransform>() ?? (mayAdd ? Slot.AttachComponent<RectTransform>() : null);
            var chunkRoot = _chunkRoot ?? Slot.GetComponent<DrawBatchRoot>() ?? (mayAdd ? Slot.AttachComponent<DrawBatchRoot>() : null);
            if (rect == null || chunkRoot == null)
                return;
            _rootRect = rect;
            _chunkRoot = chunkRoot;
        }
        if (_rootChunk == null)
        {
            _rootChunk = new DrawBatch(this, _rootRect);
            _rootChunk.SnapshotState();
            _rootChunk.SubmitChanges();
        }
        if (SizeCollider.Value)
            _uiCollider ??= Slot.GetComponent<BoxCollider>() ?? (IsMintedHere ? Slot.AttachComponent<BoxCollider>() : null);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        RefreshRenderMode();
        bool excluded = IsLocallyExcluded(Slot);
        if (_wholeCanvasExcluded != excluded)
        {
            _wholeCanvasExcluded = excluded;
            InvalidateLocalExclusion(Slot, excluded);
        }
        Text.PollFonts(World);
        if (_placementDirty)
            ApplyPlacements();
        RequestPlayingFrames();
        bool dirty = _rootDirty || _fullDirty || _layoutDirty || _dirtyChunks.Count > 0 || _layoutDirtyChunks.Count > 0;
        if (!dirty)
            return;
        // one rebuild cycle at a time. a change mid-cycle keeps its dirty flag, not cleared here, so the next
        // OnCommonUpdate after the cycle re-triggers - xlinka
        if (_updateRunning)
            return;
        StartRebuildCycle();
    }

    public override void OnDestroy()
    {
        foreach (var pointer in _pointers)
        {
            var context = new UIInteractionContext(this, UIInteractionSource.Unknown, pointer.Key, float2.Zero, float3.Zero, float3.Zero, float3.Zero, 0f);
            pointer.Value.Hovered?.NotifyHoverExit(in context);
            pointer.Value.Pressed?.NotifyRelease(in context);
        }
        _pointers.Clear();
        if (_transparencySortRoot is { IsDestroyed: false })
            _transparencySortRoot.Destroy();
        _transparencySortRoot = null;
        base.OnDestroy();
    }

    private readonly List<DrawBatchRoot> _relayoutScratch = new();

    private void RelayoutDirtyChunks()
    {
        _relayoutScratch.Clear();
        _relayoutScratch.AddRange(_layoutDirtyChunks);
        _layoutDirtyChunks.Clear();
        foreach (var root in _relayoutScratch)
        {
            if (root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed)
                continue;
            RelayoutChunkSubtree(root);
            if (_chunkMap.TryGetValue(root, out var batch) && batch.ContainsChunks)
                _rootDirty = true;
            // a scroll's content is its own chunk, once re-fitted here it gets placed against its viewport again
            ApplyScrollRects(root.Slot);
        }
        _relayoutScratch.Clear();
    }

    // rects a RectLerp moved this layout pass
    private readonly List<RectTransform> _blended = new();
    private readonly List<RectTransform> _blendScratch = new();

    internal void NoteBlended(RectTransform rect) => _blended.Add(rect);

    // a blend reads its target as placed then, one placed later in the pass has moved so re-blend
    // a second round settles a blend toward a rect thats itself blended - xlinka
    private void SettleBlends()
    {
        for (int round = 0; round < 2 && _blended.Count > 0; round++)
        {
            _blendScratch.Clear();
            _blendScratch.AddRange(_blended);
            _blended.Clear();
            bool moved = false;
            foreach (var rect in _blendScratch)
            {
                if (rect.IsDestroyed || rect.Slot == null || rect.BlendedBy is not { TargetMoved: true })
                    continue;
                moved = true;
                rect.SetArrangedRect(rect.PlacedRect);
                var slot = rect.Slot;
                if (SlotRunsLayout(slot))
                {
                    ApplyLayout(slot, rect);
                }
                else
                {
                    foreach (var c in slot.Children) ReanchorAndDescend(c, rect);
                    foreach (var c in slot.LocalChildren) ReanchorAndDescend(c, rect);
                }
            }
            if (!moved)
                break;
        }
        _blended.Clear();
        _blendScratch.Clear();
    }

    // text and wrapping layouts whose laid-out width changed this layout pass
    private readonly List<RectTransform> _rewrapped = new();

    internal void NoteWidthChanged(RectTransform rect)
    {
        if ((rect.Slot?.GetComponent<Text>() is { } text && text.WordWrap.Value)
            || rect.Slot?.GetComponent<WrapLayout>() != null)
            _rewrapped.Add(rect);
    }

    private bool SettleWrapping()
    {
        bool any = false;
        for (int i = 0; i < _rewrapped.Count; i++)
        {
            var rect = _rewrapped[i];
            if (rect.IsDestroyed || rect.Slot == null)
                continue;
            float width = rect.PlacedRect.width;
            if ((rect.Slot.GetComponent<Text>() is { } text && text.MeasuredAtOtherWidth(width))
                || (rect.Slot.GetComponent<WrapLayout>() is { } wrap && wrap.MeasuredAtOtherWidth(width)))
            {
                rect.DirtyVertical();
                any = true;
            }
        }
        _rewrapped.Clear();
        return any;
    }

    // MAIN does layout + prepare for each dirty chunk, snapshot graphics, rasterize glyphs, queue geometry, find nested
    // chunks, then the geometry build goes to a worker and submit comes back on main - xlinka
    private void StartRebuildCycle()
    {
        EnsureRoot();
        if (_rootRect == null || _rootChunk == null)
        {
            return;
        }

        bool layoutChanged = _layoutDirty || _layoutDirtyChunks.Count != 0;
        if (_layoutDirty)
        {
            // MEASURE bottom-up before ARRANGE top-down, cache each rects metrics so a parents arrange sees its
            // childrens fully propagated min/preferred/flexible -xlinka
            _rewrapped.Clear();
            _blended.Clear();
            MeasureRects(Slot);
            ComputeRects(Slot, null);
            // wrapped height only holds for the width it was measured at, so re-measure movers and lay out once more
            if (SettleWrapping())
            {
                MeasureRects(Slot);
                ComputeRects(Slot, null);
                _rewrapped.Clear();
            }
            SettleBlends();
            ApplyScrollRects(Slot);
            UpdateCanvasBounds();
            _layoutDirty = false;
            _layoutDirtyChunks.Clear();
        }
        else if (_layoutDirtyChunks.Count > 0)
        {
            // scoped, re-lay-out touched subtrees against unchanged chunk-root rects
            // already in _dirtyChunks so meshes re-render - xlinka
            _rewrapped.Clear();
            _blended.Clear();
            RelayoutDirtyChunks();
            _hitBoundsStale = true;
            // wrapping content that moved gets measured at its new width and laid out again this cycle
            if (SettleWrapping())
            {
                RelayoutDirtyChunks();
                _rewrapped.Clear();
            }
            SettleBlends();
        }

        // capture and clear dirt after the layout branch so its rect dirt gets used this cycle, and before prepare
        // cause dirt raised during prepare has to survive to the next one. order matters, dont shuffle it - xlinka
        bool fullDirty = _fullDirty;
        bool renderRoot = _fullDirty || _rootDirty;
        _cycleRenderRoot = renderRoot;
        _cycleExclusionRevision = _exclusionRevision;
        _cycleDirtyChunks.Clear();
        foreach (var dirty in _dirtyChunks)
            _cycleDirtyChunks.Add(dirty);
        _rootDirty = false;
        _fullDirty = false;
        _dirtyChunks.Clear();

        // PREPARE PASS on main, clear meshes + queue graphics with snapshot + glyph raster, find nested chunks
        // the EmitGeometry geometry build is queued not run here - xlinka
        _computedChunks.Clear();
        if (renderRoot)
        {
            _seenChunkRoots.Clear();
            _chunkOrder.Clear();
            _rootChunk.SnapshotState();
            RenderPartition(_rootChunk.ContentRenderData, Slot, null, null, null);

            // Both discovery paths append each root once. Scanning the whole set per row was quadratic.
            for (int i = 0; i < _chunkOrder.Count; i++)
            {
                var root = _chunkOrder[i];
                bool built = _chunkBuilt.TryGetValue(root, out var b) && b;
                // re-mesh only chunks that are new, explicitly dirty, moved, or on a real full refresh, NOT every
                // chunk on any structural change -xlinka
                if ((fullDirty || _cycleDirtyChunks.Contains(root) || !built || ChunkMoved(root, layoutChanged)) && ComputeChunk(root))
                {
                    _computedChunks.Add(root);
                }
                else
                    // built + unchanged so re-mesh skipped, but nested chunks still have to register as seen or
                    // CleanupChunks disables them and the panels nested content vanishes on a control toggle -xlinka
                    RegisterNestedChunkRoots(root.Slot);
            }
        }
        else
        {
            // only nested chunks changed, like the sparkline, re-mesh just those
            foreach (var root in _cycleDirtyChunks)
            {
                if (!root.IsDestroyed && _chunkMap.ContainsKey(root) && ComputeChunk(root))
                    _computedChunks.Add(root);
            }
        }

        _emitFailed = false;
        _updateRunning = true;

        // Emit runs on a worker, values glyph lines font metrics and texture sizes get snapshotted on main in prepare
        // so the worker never calls godot. mid-cycle changes gated by _updateRunning - xlinka
        if (UseWorker)
        {
            Task.Run(() =>
            {
                try
                {
                    EmitCycle();
                }
                catch (Exception ex)
                {
                    _emitFailed = true;
                    Lumora.Core.Logging.Logger.Error($"Canvas graphics worker failed: {ex}");
                }
                finally
                {
                    World?.RunSynchronously(FinishRebuildCycle);
                }
            });
        }
        else
        {
            EmitCycle();
            FinishRebuildCycle();
        }
    }

    // master switch for the off-main-thread emit. static readonly not const so both branches compile without the
    // compiler whining about unreachable code - xlinka
    private static readonly bool UseWorker = true;

    // off by default, it ghosts during screen + modal transitions cause per-surface instances dont get torn down
    // with the chunk. on = one MeshInstance3D per surface so SortingOffset goes past godots 256 priorities - xlinka
    public static bool UnboundedRenderOrder = false;

    // WORKER, drain each dirty chunks emit queue into its already-cleared mesh. reads only snapshotted graphic state
    // + stable ArrangedRect, writes only managed PhosMesh data - xlinka
    private void EmitCycle()
    {
        if (IsDestroyed)
            return;
        // exceptions isolated PER CHUNK so one poisoned chunk cant abort the rest mid-emit, any failure flags the cycle
        // so FinishRebuildCycle retries and doesnt submit half-built empty meshes and latch them as built - xlinka
        if (_cycleRenderRoot)
        {
            try
            {
                _rootChunk?.ContentRenderData.EmitQueued();
                _rootChunk?.ContentRenderData.BuildSurfaces();
            }
            catch (Exception ex)
            {
                _emitFailed = true;
                Lumora.Core.Logging.Logger.Error($"Canvas root chunk emit failed: {ex}");
            }
        }
        foreach (var root in _computedChunks)
        {
            if (!_chunkMap.TryGetValue(root, out var chunk))
                continue;
            try
            {
                chunk.ContentRenderData.EmitQueued();
                chunk.ContentRenderData.BuildSurfaces();
            }
            catch (Exception ex)
            {
                _emitFailed = true;
                Lumora.Core.Logging.Logger.Error($"Canvas chunk emit failed ({root.Slot?.Name?.Value}): {ex}");
            }
        }
    }

    // MAIN, push the worker-built meshes + materials to the renderers then drop the guard
    private void FinishRebuildCycle()
    {
        if (!IsDestroyed)
        {
            if (_emitFailed || _cycleExclusionRevision != _exclusionRevision)
            {
                // failed emit means no submit, empty chunks would latch as built and stay blank. renderers keep the
                // last good mesh so re-flag everything touched this cycle and retry next update -xlinka
                foreach (var root in _computedChunks)
                    _dirtyChunks.Add(root);
                if (_cycleRenderRoot)
                    _rootDirty = true;
            }
            else
            {
                try
                {
                    SubmitCycle();
                }
                catch
                {
                    _updateRunning = false;
                    MarkDirty();
                    throw;
                }
            }
        }
        else
        {
            _rootChunk?.ContentRenderData.DropBuilt();
            foreach (var root in _computedChunks)
                if (_chunkMap.TryGetValue(root, out var chunk))
                    chunk.ContentRenderData.DropBuilt();
        }
        // a change that arrived mid-cycle left its dirty flag set, so the next OnCommonUpdate starts a fresh cycle
        _updateRunning = false;
        _playingFps = MeasurePlayingFps();
        _renderRequested = true;
    }

    // frame sheets change pixels with no mesh change so a capture-on-change host just freezes while one draws
    // capture at twice its rate, max 30 a second. in-world canvases only set a flag - xlinka
    private const float MaxPlayingCaptures = 30f;

    private float MeasurePlayingFps()
    {
        float fps = _rootChunk?.ContentRenderData.PlayingFps ?? 0f;
        foreach (var pair in _chunkMap)
        {
            var chunk = pair.Value;
            if (chunk.ContentRenderData.PlayingFps > fps && !pair.Key.IsDestroyed && chunk.ChunkSlot is { IsDestroyed: false } slot && slot.IsActive)
                fps = chunk.ContentRenderData.PlayingFps;
        }
        return fps;
    }

    private void RequestPlayingFrames()
    {
        if (_playingFps <= 0f || _updateRunning || World == null)
            return;
        double now = World.Time.TotalTime;
        if (now - _playedAt < 1.0 / System.Math.Min(_playingFps * 2f, MaxPlayingCaptures))
            return;
        _playedAt = now;
        _renderRequested = true;
    }

    private void SubmitCycle()
    {
        if (_rootChunk == null)
            return;

        UpdateTransparencySortRoot();
        if (_rootRect != null)
            DrawnSize = new float2(_rootRect.ArrangedRect.width, _rootRect.ArrangedRect.height);
        int baseOrder = Overlay.Value && !DrawsOverlay ? 0 : SortingOrder.Value;

        if (_cycleRenderRoot)
        {
            _rootChunk.OrderIndex = baseOrder;
            for (int i = 0; i < _chunkOrder.Count; i++)
            {
                if (_chunkMap.TryGetValue(_chunkOrder[i], out var ch))
                {
                    ch.OrderIndex = baseOrder + 1 + i;
                    ch.ApplyOrderToRenderer();
                }
            }
            ApplyCullMargin(_rootChunk, ChunkCullSlack);
            _rootChunk.SubmitChanges(_rootChunk.OrderIndex);
            bool writes = RootWritesDepth();
            if (writes != _rootWritesDepth)
            {
                _rootWritesDepth = writes;
                ApplySortToChunks();
            }
        }

        foreach (var root in _computedChunks)
        {
            if (_chunkMap.TryGetValue(root, out var chunk))
            {
                // scroll chunks displace verts in the shader so the baked AABB doesnt bound the pixels, size the cull
                // margin BEFORE submit or godot frustum-culls the bloody thing at glancing angles and up close - xlinka
                bool scrolled = ScrollRenderOffset &&
                    (root.ScrollContent || FindScrollContentAncestor(root.Slot) != null);
                ApplyCullMargin(chunk, ChunkCullMargin(root));

                chunk.SubmitChanges(chunk.OrderIndex, scrolled ? CumulativeScrollOffset(root) : null);
                _chunkBuilt[root] = true;
            }
        }

        if (_cycleRenderRoot)
        {
            foreach (var root in _chunkOrder)
                if (_chunkMap.TryGetValue(root, out var chunk))
                    chunk.SetActive(true);
            CleanupChunks();
            ApplyPlacements();
        }
        else
            DisposeDeadChunks();
    }

    private readonly List<DrawBatch> _sheets = new();

    private void ApplyPlacements()
    {
        _placementDirty = false;
        bool moved = false;
        if (_rootChunk != null)
            moved |= _rootChunk.SetPlacement(PlacementOf(Slot, 0, out float rootScale, out _), rootScale);
        _sheets.Clear();
        foreach (var pair in _chunkMap)
        {
            if (pair.Key.IsDestroyed || pair.Key.Slot == null)
                continue;
            var chunk = pair.Value;
            moved |= chunk.SetPlacement(PlacementOf(pair.Key.Slot, pair.Key.OverlayLevel, out float scale, out bool sheet), scale);
            // a layer added to or removed from a chunk root changes what its first surface is, needs a re-mesh
            if (sheet != chunk.IsSheet)
                _dirtyChunks.Add(pair.Key);
            if (chunk.IsSheet && chunk.ChunkSlot != null && !chunk.ChunkSlot.IsDestroyed && chunk.ChunkSlot.ActiveSelf.Value)
                _sheets.Add(chunk);
        }
        RankWalls();
        if (moved)
            _renderRequested = true;
    }

    // walls draw before all sheet content, highest lift first, each lays depth that cuts away lower sheets under it
    // per-surface order, walls take the last keys of the root chunks stride, after the root and before every sheet -xlinka
    public int WallSlots { get; private set; } = DrawBatch.WallSlotsMin;

    private void RankWalls()
    {
        int slots = System.Math.Clamp(_sheets.Count, DrawBatch.WallSlotsMin, DrawBatch.WallSlotsMax);
        if (slots != WallSlots)
        {
            WallSlots = slots;
            MarkDirty();
        }
        if (_sheets.Count == 0)
            return;
        _sheets.Sort(NearestSheetFirst);
        int rootOrder = _rootChunk?.MeshRenderer?.SortingOrder.Value ?? 0;
        float leadBase = (rootOrder + 1) * MeshRenderer.PerSurfaceSortStride - _sheets.Count;
        for (int i = 0; i < _sheets.Count; i++)
            _sheets[i].SetWallPriority(System.Math.Min(-1, -slots + i), leadBase + i);
    }

    private static readonly Comparison<DrawBatch> NearestSheetFirst = (a, b) =>
    {
        int lift = b.Placement.z.CompareTo(a.Placement.z);
        return lift != 0 ? lift : a.OrderIndex.CompareTo(b.OrderIndex);
    };

    // StackLayers from the chunk root up, inner to outer, each scales whats under it about its pivot then slides it. a
    // chunk no layer carries is flat unless its an overlay level, which takes OverlayLift - xlinka
    private float3 PlacementOf(Slot? slot, int overlayLevel, out float scale, out bool sheet)
    {
        float2 offset = float2.Zero;
        float lift = 0f;
        bool layered = false;
        scale = 1f;
        sheet = false;
        for (var s = slot; s != null; s = s.Parent)
        {
            var layer = s.GetComponent<StackLayer>();
            if (layer != null && layer.Enabled.Value)
            {
                float k = layer.Scale.Value;
                var pivot = layer.Pivot.Value;
                offset = layer.Offset.Value + pivot + (offset - pivot) * k;
                scale *= k;
                lift += layer.Lift.Value;
                layered = true;
                sheet |= ReferenceEquals(s, slot);
            }
            if (ReferenceEquals(s, Slot))
                break;
        }
        if (!layered && overlayLevel > 0)
            lift = OverlayLift;
        return new float3(offset.x, offset.y, lift);
    }

    // chunk slots sit flat under the canvas so a destroyed row keeps its mesh, sweep dead chunks every cycle
    // CleanupChunks not-seen deactivate stays root-only, a scoped pass has no complete seen-set -xlinka
    private void DisposeDeadChunks()
    {
        _chunkScratch.Clear();
        foreach (var pair in _chunkMap)
        {
            var root = pair.Key;
            if (root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed)
                _chunkScratch.Add(root);
        }
        foreach (var root in _chunkScratch)
        {
            _chunkMap[root].Dispose();
            _chunkMap.Remove(root);
            _chunkBuilt.Remove(root);
            _chunkMeshedRect.Remove(root);
            _offsetBakedClipChunks.Remove(root);
        }
    }

    // strictly above this slot, stops at canvas root. rows in scroll content are their own chunks, marks those
    // scrolled -xlinka
    private DrawBatchRoot? FindScrollContentAncestor(Slot start)
    {
        for (var s = start?.Parent; s != null && !ReferenceEquals(s, Slot); s = s.Parent)
        {
            var cr = s.GetComponent<DrawBatchRoot>();
            if (cr != null && cr.ScrollContent)
                return cr;
        }
        return null;
    }

    private float ChunkCullMargin(DrawBatchRoot root)
    {
        float margin = ChunkCullSlack;
        if (!ScrollRenderOffset || root == null)
            return margin;

        var content = root.ScrollContent ? root : FindScrollContentAncestor(root.Slot);
        while (content?.Slot != null)
        {
            float reach = 0f;
            var rect = content.Slot.GetComponent<RectTransform>();
            if (rect != null)
            {
                var r = rect.ArrangedRect;
                reach = MathF.Max(MathF.Abs(r.width), MathF.Abs(r.height));
            }
            // the rect can get read before the fitter sizes it, fresh = 100x100, viewport-sized = window height, and
            // a margin under the scroll cuts the list off. take the larger of rect and live offset -xlinka
            var off = content.RenderOffset;
            reach = MathF.Max(reach, MathF.Max(MathF.Abs(off.x), MathF.Abs(off.y)));
            margin += reach;
            content = FindScrollContentAncestor(content.Slot);
        }
        return margin;
    }

    // raiseOnly is for the live scroll path, it walks every chunk under the content each frame and the margin only
    // changes when content RESIZES, so compare first and keep change-queue traffic off the hot path - xlinka
    private static void ApplyCullMargin(DrawBatch chunk, float margin, bool raiseOnly = false)
    {
        var renderer = chunk?.MeshRenderer;
        if (renderer == null || renderer.IsDestroyed)
            return;
        if (raiseOnly ? margin <= renderer.ExtraCullMargin : margin == renderer.ExtraCullMargin)
            return;
        renderer.ExtraCullMargin = margin;
        renderer.MarkChangeDirty();
    }

    // total scroll offset a chunk renders at, its own RenderOffset if it IS scroll content plus every ScrollContent
    // ancestors. cumulative so nested scrolls compose linearly -xlinka
    private float2 CumulativeScrollOffset(DrawBatchRoot root)
    {
        float2 own = root.ScrollContent ? root.RenderOffset : float2.Zero;
        float2 total = own;
        for (var s = root.Slot?.Parent; s != null && !ReferenceEquals(s, Slot); s = s.Parent)
            total += SlotScrollStep(s);
        return total;
    }

    // a ScrollRect's content chunk gets slid by its RenderOffset and clip_offset moves verts AND clip test together, so
    // this slot and everything under it DRAWS that far from its layout rect. 0 for non-scroll slots - xlinka
    private static float2 SlotScrollStep(Slot? slot)
    {
        if (!ScrollRenderOffset || slot == null)
            return float2.Zero;
        var cr = slot.GetComponent<DrawBatchRoot>();
        return cr != null && cr.ScrollContent ? cr.RenderOffset : float2.Zero;
    }

    // what a hit sees of one slot, its scroll plus the slide of a StackLayer on it. the layer slide is a chunk
    // transform on the render side so it stays out of clip_offset but a pointer still has to undo it - xlinka
    private static float2 SlotHitStep(Slot? slot)
    {
        if (slot == null)
            return float2.Zero;
        var step = SlotScrollStep(slot);
        var layer = slot.GetComponent<StackLayer>();
        if (layer != null && layer.Enabled.Value)
            step += layer.Offset.Value;
        return step;
    }

    // rendering and every hit path must share this walk or the drawn pixel and the hit drift apart -xlinka
    public float2 ScrollOffsetOf(Slot? slot)
    {
        float2 total = float2.Zero;
        for (var s = slot; s != null && !ReferenceEquals(s, Slot); s = s.Parent)
            total += SlotHitStep(s);
        return total;
    }

    // anything comparing a pointer point to a RectTransform rect must use this, or it reads the rect at scroll 0
    public float2 CanvasPointToLocal(Slot? slot, in float2 canvasPoint) => canvasPoint - ScrollOffsetOf(slot);

    private bool IsSlotDescendantOf(Slot slot, Slot ancestor)
    {
        for (var s = slot?.Parent; s != null && !ReferenceEquals(s, Slot); s = s.Parent)
        {
            if (ReferenceEquals(s, ancestor))
                return true;
        }
        return false;
    }

    // tessellate a nested chunk's mesh without submitting, true if computed
    private bool RidesScroll(DrawBatchRoot root)
        => ScrollRenderOffset && (root.ScrollContent || FindScrollContentAncestor(root.Slot) != null);

    private bool ComputeChunk(DrawBatchRoot root)
    {
        if (!_chunkMap.TryGetValue(root, out var chunk))
            return false;
        // the level is a plain property that can get set after the chunk first registered, like a replicated panel
        // whose owner sets it on start, so read it on every re-mesh not just at creation - xlinka
        chunk.OverlayLevel = root.OverlayLevel;

        bool ridesScroll = RidesScroll(root);
        var clips = ComputeInheritedClips(root, ridesScroll);
        _chunkMeshedRect[root] = chunk.Root.ArrangedRect;
        chunk.WindowAtBuild = clips.Window;
        chunk.RidingAtBuild = clips.Riding;
        var stencil = ComputeInheritedStencil(root.Slot);

        // only a real nested case, scroll inside a scroll, bakes a live offset into the window which needs re-baking
        // when the ancestor moves. ApplyScrollOffset finds it through this set - xlinka
        if (clips.WindowRidesScroll)
            _offsetBakedClipChunks.Add(root);
        else
            _offsetBakedClipChunks.Remove(root);

        // clip_offset moves the verts in the shader not the chunk transform, slot stays at origin so position and
        // clip cant desync. clip rect is fixed in canvas space so it stays out of the material key -xlinka
        chunk.SetPlacement(PlacementOf(root.Slot, root.OverlayLevel, out float placedScale, out bool sheet), placedScale);
        chunk.IsSheet = sheet;
        chunk.SetComputeOffset(float2.Zero);

        chunk.SnapshotState();
        _chunkRidesScroll = ridesScroll;
        chunk.ContentRenderData.SuppressGeometryClip = ridesScroll;
        _partitionFoundChunk = false;
        RenderPartition(chunk.ContentRenderData, root.Slot, clips.Window, clips.Riding, root, stencil);
        chunk.ContainsChunks = _partitionFoundChunk;
        _chunkRidesScroll = false;
        return true;
    }

    public bool ApplyScrollOffset(DrawBatchRoot content, float2 pixelOffset)
    {
        if (content == null || !ScrollRenderOffset)
            return false;
        content.RenderOffset = pixelOffset;
        if (_chunkMap.TryGetValue(content, out var chunk) && chunk.ChunkSlot != null && !chunk.ChunkSlot.IsDestroyed)
        {
            // move + clip the content in one go via the shaders clip_offset, no re-mesh and no chunk transform
            // persist=false writes the param straight, no per-material rebuild, hot path every scroll frame - xlinka
            chunk.SetClipOffset(CumulativeScrollOffset(content), persist: false);

            float cullMargin = ChunkCullMargin(content);
            ApplyCullMargin(chunk, cullMargin, raiseOnly: true);

            // row chunks have their own material clones the contents uniform misses, push to each or they freeze
            // cumulative per chunk so an inner scroll keeps its own offset on top - xlinka
            foreach (var kv in _chunkMap)
            {
                if (ReferenceEquals(kv.Key, content))
                    continue;
                var nested = kv.Value;
                if (nested.ChunkSlot == null || nested.ChunkSlot.IsDestroyed)
                    continue;
                if (!IsSlotDescendantOf(kv.Key.Slot, content.Slot))
                    continue;
                nested.SetClipOffset(CumulativeScrollOffset(kv.Key), persist: false);
                ApplyCullMargin(nested, cullMargin, raiseOnly: true);
                if (_offsetBakedClipChunks.Contains(kv.Key))
                    _dirtyChunks.Add(kv.Key);
            }

            _renderRequested = true;   // repaint the offscreen dashboard capture this frame
            return true;
        }
        return false;
    }

    private void RegisterNestedChunkRoots(Slot slot)
    {
        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
            RegisterNestedChunkRootsRecursive(children[i]);
        var localChildren = slot.LocalChildren;
        for (int i = 0; i < localChildren.Count; i++)
            RegisterNestedChunkRootsRecursive(localChildren[i]);
    }

    private void RegisterNestedChunkRootsRecursive(Slot slot)
    {
        if (IsLocallyExcluded(slot))
            return;
        if (!slot.ActiveSelf.Value || OwnCanvas(slot))
            return;
        var cr = slot.GetComponent<DrawBatchRoot>();
        if (cr != null)
        {
            EnsureChunk(cr);
            if (_seenChunkRoots.Add(cr)) _chunkOrder.Add(cr);
            return; // chunk boundary
        }
        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
            RegisterNestedChunkRootsRecursive(children[i]);
        var localChildren = slot.LocalChildren;
        for (int i = 0; i < localChildren.Count; i++)
            RegisterNestedChunkRootsRecursive(localChildren[i]);
    }

    private void EnsureChunk(DrawBatchRoot root)
    {
        if (_chunkMap.ContainsKey(root))
            return;
        var rect = root.Slot.GetComponent<RectTransform>();
        if (rect == null)
            return;
        var chunk = new DrawBatch(this, rect);
        chunk.RenderOnTop = true;
        chunk.OverlayLevel = root.OverlayLevel;
        _chunkMap[root] = chunk;
        _chunkBuilt[root] = false;
    }

    // reconcile chunks not seen this cycle, root slot gone = really removed so dispose. hidden with the subtree
    // inactive = DISABLED but kept, so re-showing is an instant re-enable not a dispose + rebuild - xlinka
    private void CleanupChunks()
    {
        _chunkScratch.Clear();
        foreach (var pair in _chunkMap)
        {
            if (!_seenChunkRoots.Contains(pair.Key))
                _chunkScratch.Add(pair.Key);
        }
        foreach (var root in _chunkScratch)
        {
            var chunk = _chunkMap[root];
            // gone or moved under another canvas, either way nothing left to draw here
            bool removed = root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed || !Holds(root.Slot);
            if (removed)
            {
                chunk.Dispose();
                _chunkMap.Remove(root);
                _chunkBuilt.Remove(root);
                _chunkMeshedRect.Remove(root);
                _offsetBakedClipChunks.Remove(root);
            }
            else
            {
                chunk.SetActive(false);
            }
        }
    }

    // nearest DrawBatchRoot strictly below the canvas slot, null if the rect belongs to the root chunk. the canvas
    // slot's own DrawBatchRoot is the root marker, not a nested chunk -xlinka
    private DrawBatchRoot? FindChunkRoot(Slot? slot)
    {
        while (slot != null && !ReferenceEquals(slot, Slot))
        {
            var cr = slot.GetComponent<DrawBatchRoot>();
            if (cr != null)
                return cr;
            slot = slot.Parent;
        }
        return null;
    }

    // masks moving with the chunk need baked geometry trim
    // masks with different displacement require rebaking when scroll offset changes - xlinka
    private InheritedClips ComputeInheritedClips(DrawBatchRoot root, bool split)
    {
        Rect? window = null;
        Rect? riding = null;
        bool windowRides = false;

        // total displacement of this chunk's verts, and how many scrolls it comes from
        float2 total = float2.Zero;
        int totalScrolls = 0;
        for (var s = root.Slot; s != null; s = s.Parent)
        {
            var cr = ReferenceEquals(s, root.Slot) ? root : s.GetComponent<DrawBatchRoot>();
            if (cr != null && cr.ScrollContent)
            {
                total += cr.RenderOffset;
                totalScrolls++;
            }
            if (ReferenceEquals(s, Slot))
                break;
        }

        // walking up, crossed is the part of that displacement the mask does NOT share, so the masks own displacement
        // is total - crossed, exactly how far its window moves to sit on its pixels - xlinka
        float2 crossed = float2.Zero;
        int crossedScrolls = 0;
        for (var s = root.Slot; s != null; s = s.Parent)
        {
            var mask = ReferenceEquals(s, root.Slot) ? null : s.GetComponent<Mask>();
            var rect = s.GetComponent<RectTransform>();
            if (mask != null && mask.Enabled.Value && rect != null)
            {
                if (split && crossedScrolls == 0)
                {
                    // locked to the chunk, nothing scrolls between them so the relationship is fixed and the window
                    // can be baked into the geometry - xlinka
                    var maskRect = rect.ArrangedRect;
                    riding = riding.HasValue ? riding.Value.Intersection(maskRect) : maskRect;
                }
                else
                {
                    var maskRect = Translate(rect.ArrangedRect, total - crossed);
                    window = window.HasValue ? window.Value.Intersection(maskRect) : maskRect;
                    // structural not value-based, a nested scroll parked at 0 still moves later and a window baked as
                    // static would be wrong the moment it does -xlinka
                    windowRides |= totalScrolls - crossedScrolls > 0;
                }
            }
            var chunkRoot = ReferenceEquals(s, root.Slot) ? root : s.GetComponent<DrawBatchRoot>();
            if (chunkRoot != null && chunkRoot.ScrollContent)
            {
                crossed += chunkRoot.RenderOffset;
                crossedScrolls++;
            }
            if (ReferenceEquals(s, Slot))
                break;
        }
        return new InheritedClips(window, riding, windowRides);
    }

    private static Rect Translate(in Rect rect, in float2 offset)
        => new Rect(rect.x + offset.x, rect.y + offset.y, rect.width, rect.height);

    private readonly struct InheritedClips
    {
        // fixed canvas-space window, carried on the material and tested against the scroll-displaced position
        public readonly Rect? Window;
        // moves with the chunk's geometry, applied as a geometry trim at bake, never on a material
        public readonly Rect? Riding;
        // live scroll offset baked into Window, scroll inside a scroll, re-bake when it moves
        public readonly bool WindowRidesScroll;

        public InheritedClips(Rect? window, Rect? riding, bool windowRidesScroll)
        {
            Window = window;
            Riding = riding;
            WindowRidesScroll = windowRidesScroll;
        }
    }

    private StencilRole ComputeInheritedStencil(Slot start)
    {
        if (!StencilMaskingEnabled)
            return StencilRole.None;
        for (var s = start.Parent; s != null; s = s.Parent)
        {
            var mask = s.GetComponent<Mask>();
            if (mask != null && mask.Enabled.Value && mask.StencilMasking.Value && s.GetComponent<RectTransform>() != null)
            {
                return StencilRole.Test;
            }
            if (ReferenceEquals(s, Slot))
                break;
        }
        return StencilRole.None;
    }

    // post-order. must run before ComputeRects, which clears LayoutSubtreeDirty -xlinka
    private void MeasureRects(Slot slot)
    {
        if (slot != Slot && (!slot.ActiveSelf.Value || OwnCanvas(slot)))
        {
            return;
        }

        var rect = slot.GetComponent<RectTransform>();
        // a clean already measured subtree keeps its cache, same as the cached-layout skip in ComputeRects
        if (rect != null && rect.MetricsValid && !rect.LayoutSubtreeDirty)
        {
            return;
        }

        // children first, so a container measures over cached descendants
        foreach (var child in slot.Children)
        {
            MeasureRects(child);
        }
        foreach (var child in slot.LocalChildren)
        {
            MeasureRects(child);
        }

        if (rect != null)
        {
            rect.SetRegisteredCanvas(this);
            if (rect.MetricsDirty(LayoutDirection.Horizontal))
                rect.SetMeasuredMetrics(LayoutDirection.Horizontal, LayoutSizing.GetMetrics(rect, LayoutDirection.Horizontal));
            if (rect.MetricsDirty(LayoutDirection.Vertical))
                rect.SetMeasuredMetrics(LayoutDirection.Vertical, LayoutSizing.GetMetrics(rect, LayoutDirection.Vertical));
        }
    }

    private void ComputeRects(Slot slot, RectTransform? parent)
    {
        if (slot != Slot && (!slot.ActiveSelf.Value || OwnCanvas(slot)))
        {
            return;
        }

        var rect = slot.GetComponent<RectTransform>();
        var nextParent = parent;

        if (rect != null)
        {
            rect.SetRegisteredCanvas(this);
            rect.SetRectParent(parent);
            if (parent != null)
            {
                parent.AddRectChild(rect);
            }

            var computed = ComputeRect(rect, parent);

            // skip a clean subtree with an unchanged rect only under a non-layout parent, a LayoutController parent
            // can move this rect off a siblings change -xlinka
            bool parentRunsLayout = parent != null && SlotRunsLayout(parent.Slot);
            if (!parentRunsLayout && !rect.LayoutSubtreeDirty && RectUnchanged(computed, rect.PlacedRect))
            {
                return;
            }

            rect.ClearRectChildren();
            rect.SetArrangedRect(computed);
            rect.ClearLayoutDirty();
            nextParent = rect;
        }

        foreach (var child in slot.Children)
        {
            ComputeRects(child, nextParent);
        }
        foreach (var child in slot.LocalChildren)
        {
            ComputeRects(child, nextParent);
        }

        if (rect != null)
        {
            ApplyContentSizeFit(slot, rect);
            ApplyAspectRatio(slot, rect);
            ApplyLayout(slot, rect);
        }
    }

    private void ApplyContentSizeFit(Slot slot, RectTransform rect)
    {
        if (!FitToContent(slot, rect))
            return;
        foreach (var c in slot.Children) ReanchorAndDescend(c, rect);
        foreach (var c in slot.LocalChildren) ReanchorAndDescend(c, rect);
    }

    // sizes the rect to its content metric about its pivot, true if that changed it
    private static bool FitToContent(Slot slot, RectTransform rect)
    {
        var fitter = slot.GetComponent<Helio.UI.Layout.SizeToContent>();
        if (fitter == null || !fitter.Enabled.Value)
            return false;

        var hFit = fitter.Width.Value;
        var vFit = fitter.Height.Value;
        if (hFit == ContentFit.Off && vFit == ContentFit.Off)
            return false;

        var r = rect.PlacedRect;
        var pivot = rect.Pivot.Value;
        float w = r.width;
        float h = r.height;

        if (hFit != ContentFit.Off)
        {
            var m = LayoutSizing.Measured(rect, LayoutDirection.Horizontal);
            w = hFit == ContentFit.Min ? m.Min : m.Preferred;
        }
        if (vFit != ContentFit.Off)
        {
            var m = LayoutSizing.Measured(rect, LayoutDirection.Vertical);
            h = vFit == ContentFit.Min ? m.Min : m.Preferred;
        }

        if (w == r.width && h == r.height)
            return false;

        float pivotX = r.xMin + pivot.x * r.width;
        float pivotY = r.yMin + pivot.y * r.height;
        rect.SetArrangedRect(new Rect(pivotX - pivot.x * w, pivotY - pivot.y * h, w, h));
        return true;
    }

    // aspect-ratio lock, after content-fit adjust this rect to a target w/h ratio about its pivot and reflow
    // children. same path as ApplyContentSizeFit - xlinka
    private void ApplyAspectRatio(Slot slot, RectTransform rect)
    {
        var constraint = slot.GetComponent<Helio.UI.Layout.AspectRatioConstraint>();
        if (constraint == null || !constraint.Enabled.Value)
            return;

        float aspect = constraint.AspectRatio.Value;
        if (aspect <= 0f)
            return;

        var r = rect.PlacedRect;
        float w = r.width;
        float h = r.height;

        switch (constraint.Mode.Value)
        {
            case Helio.UI.Layout.AspectRatioConstraint.AspectMode.WidthControlsHeight:
                h = w / aspect;
                break;
            case Helio.UI.Layout.AspectRatioConstraint.AspectMode.HeightControlsWidth:
                w = h * aspect;
                break;
            case Helio.UI.Layout.AspectRatioConstraint.AspectMode.FitInParent:
                if (w / aspect > h) w = h * aspect; else h = w / aspect;
                break;
            case Helio.UI.Layout.AspectRatioConstraint.AspectMode.EnvelopeParent:
                if (w / aspect < h) w = h * aspect; else h = w / aspect;
                break;
        }

        if (w == r.width && h == r.height)
            return;

        var pivot = rect.Pivot.Value;
        float pivotX = r.xMin + pivot.x * r.width;
        float pivotY = r.yMin + pivot.y * r.height;
        rect.SetArrangedRect(new Rect(pivotX - pivot.x * w, pivotY - pivot.y * h, w, h));

        foreach (var c in slot.Children) ReanchorAndDescend(c, rect);
        foreach (var c in slot.LocalChildren) ReanchorAndDescend(c, rect);
    }

    private static bool SlotRunsLayout(Slot? slot)
    {
        var layout = slot?.GetComponent<LayoutController>();
        return layout != null && layout.Enabled.Value;
    }

    private static bool RectUnchanged(in Rect a, in Rect b)
        => a.Min.x == b.Min.x && a.Min.y == b.Min.y && a.Size.x == b.Size.x && a.Size.y == b.Size.y;

    // runs this slots layout if it has one and reflows each child subtree against the new rects -xlinka
    private void ApplyLayout(Slot slot, RectTransform rect)
    {
        var layout = slot.GetComponent<LayoutController>();
        if (layout == null || !layout.Enabled.Value) return;

        layout.SnapshotState();
        layout.ArrangeChildren(rect.RectChildren);

        foreach (var child in slot.Children) ReflowAfterParentChanged(child, rect);
        foreach (var child in slot.LocalChildren) ReflowAfterParentChanged(child, rect);
    }

    // a child's rect was overridden by its parent's layout, re-anchor descendants and re-run inner layout -xlinka
    private void ReflowAfterParentChanged(Slot slot, RectTransform parent)
    {
        if (OwnCanvas(slot))
            return;
        var rect = slot.GetComponent<RectTransform>();
        if (rect != null && LayoutSizing.IsIgnored(rect))
        {
            // layout skipped it so it still holds the rect from before the parent was placed, re-anchor
            ReanchorAndDescend(slot, parent);
            return;
        }
        if (rect != null)
        {
            // descend exactly once, ApplyLayout reflows the children or re-anchor when theres no layout, never both
            // both at every level is O(2^depth) relayout and freezes deep trees solid -xlinka
            if (SlotRunsLayout(slot))
            {
                ApplyLayout(slot, rect);
            }
            else
            {
                foreach (var c in slot.Children) ReanchorAndDescend(c, rect);
                foreach (var c in slot.LocalChildren) ReanchorAndDescend(c, rect);
            }
        }
        else
        {
            foreach (var c in slot.Children) ReflowAfterParentChanged(c, parent);
            foreach (var c in slot.LocalChildren) ReflowAfterParentChanged(c, parent);
        }
    }

    private void ReanchorAndDescend(Slot slot, RectTransform parent)
    {
        if (OwnCanvas(slot))
            return;
        var rect = slot.GetComponent<RectTransform>();
        if (rect != null)
        {
            rect.SetArrangedRect(ComputeRect(rect, parent));
            // re-anchoring undoes a content fit, which ComputeRects only applies on its own pass. fit again first so
            // the children get placed once, in the fitted rect - xlinka
            FitToContent(slot, rect);
            // descend once, a layout slot runs ApplyLayout and non-layout re-anchors. doing both is O(2^depth) -xlinka
            if (SlotRunsLayout(slot))
            {
                ApplyLayout(slot, rect);
            }
            else
            {
                foreach (var c in slot.Children) ReanchorAndDescend(c, rect);
                foreach (var c in slot.LocalChildren) ReanchorAndDescend(c, rect);
            }
        }
        else
        {
            foreach (var c in slot.Children) ReanchorAndDescend(c, parent);
            foreach (var c in slot.LocalChildren) ReanchorAndDescend(c, parent);
        }
    }

    // a moved root gets re-anchored against its parent first or new offsets never reach the computed rect
    // only when the parent runs no layout controller, under a layout the controller owns the rect -xlinka
    private void RelayoutChunkSubtree(DrawBatchRoot root)
    {
        var slot = root.Slot;
        if (slot != Slot && !slot.ActiveSelf.Value)
            return;
        var rect = slot.GetComponent<RectTransform>();
        if (rect == null)
            return;

        var parent = rect.RectParent;
        if (parent != null && (rect.DirtyFlags & RectTransform.RectDirty.Rect) != 0
            && !SlotRunsLayout(parent.Slot))
        {
            rect.SetArrangedRect(ComputeRect(rect, parent));
            rect.ClearDirtyFlags(RectTransform.RectDirty.Rect);
        }
        else if (rect.BlendedBy != null)
        {
            rect.SetArrangedRect(rect.PlacedRect);
        }

        // re-measure this subtrees metrics before re-arranging it, scoped mirror of the full pump
        MeasureRects(slot);

        rect.ClearRectChildren();
        foreach (var child in slot.Children)
            ComputeRects(child, rect);
        foreach (var child in slot.LocalChildren)
            ComputeRects(child, rect);
        // under a parent's layout the parent owns the root's size, same as the full pass where the parent's arrange
        // runs after the fit and overrides it - xlinka
        if (parent == null || !SlotRunsLayout(parent.Slot))
        {
            ApplyContentSizeFit(slot, rect);
            ApplyAspectRatio(slot, rect);
        }
        ApplyLayout(slot, rect);
    }

    private void ApplyScrollRects(Slot slot)
    {
        if (slot != Slot && (!slot.ActiveSelf.Value || OwnCanvas(slot)))
        {
            return;
        }

        // by index cause a scroll on its own content gives that slot its chunk root on the first pass, which adds to
        // the list mid-walk - xlinka
        var comps = slot.Components;
        for (int ci = 0; ci < comps.Count; ci++)
        {
            if (comps[ci] is not ScrollRect scroll || !scroll.Enabled.Value)
            {
                continue;
            }

            if (scroll.ApplyScroll(out var content) && content != null)
            {
                ApplyLayout(content.Slot, content);
            }
        }

        foreach (var child in slot.Children)
        {
            ApplyScrollRects(child);
        }
        foreach (var child in slot.LocalChildren)
        {
            ApplyScrollRects(child);
        }
    }

    private void UpdateCanvasBounds()
    {
        _hitBoundsStale = true;
        if (_rootRect == null || !SizeCollider.Value || _uiCollider == null) return;
        _rootRect.UpdateBounds();
        var b = _rootRect.BoundingRect;
        if (b.IsEmpty) return;
        // flat slab in canvas-local space, tiny z keeps the Godot box shape from being degenerate
        SetDerived(_uiCollider.Size, new float3(b.width * SlotPerUnit, b.height * SlotPerUnit, 0.001f));
        SetDerived(_uiCollider.Offset, CanvasToLocal(b.Center));
    }

    // peers compute the same box so skip if it matches or if this machine cant write it, like a panel in another hand
    // that write would get refused at the host and counted -xlinka
    private static void SetDerived<T>(Sync<T> field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field.Value, value) && field.IsWriteAllowedQuietly())
            field.Value = value;
    }

    private static Rect ComputeRect(RectTransform rect, RectTransform? parent)
    {
        if (parent == null)
        {
            return Rect.FromMinMax(rect.OffsetMin.Value, rect.OffsetMax.Value);
        }

        var parentRect = parent.ArrangedRect;
        var parentMin = parentRect.Min;
        var parentSize = parentRect.Size;
        var min = parentMin + parentSize * rect.AnchorMin.Value + rect.OffsetMin.Value;
        var max = parentMin + parentSize * rect.AnchorMax.Value + rect.OffsetMax.Value;
        return Rect.FromMinMax(min, max);
    }

    // sphere test before the plane test, a laser queries every canvas in the world every frame and the plane test
    // decomposes the slot transform twice. an open graph is one canvas per card -xlinka
    private bool MightReach(in float3 rayOrigin, in float3 rayDirection, float maxDistance)
    {
        EnsureRoot();
        if (_rootRect == null || Slot == null)
        {
            return false;
        }
        if (_hitBoundsStale)
        {
            RefreshHitBounds();
        }
        if (!_hitBoundsValid)
        {
            return true;
        }
        float length = rayDirection.Length;
        if (length <= 0.000001f)
        {
            return false;
        }
        var rect = _hitBounds;
        var scale = Slot.GlobalScale * SlotPerUnit;
        float largest = MathF.Max(MathF.Abs(scale.x), MathF.Max(MathF.Abs(scale.y), MathF.Abs(scale.z)));
        float radius = MathF.Sqrt(rect.width * rect.width + rect.height * rect.height) * 0.5f * largest;
        var center = Slot.LocalPointToGlobal(CanvasToLocal(rect.Center));
        var toward = center - rayOrigin;
        float along = float3.Dot(toward, rayDirection / length);
        if (along < -radius || along - radius > maxDistance)
        {
            return false;
        }
        return toward.LengthSquared - along * along <= radius * radius;
    }

    private bool TryRayToCanvasPoint(
        float3 rayOrigin,
        float3 rayDirection,
        out UIInteractionContext context,
        UIInteractionSource source,
        int pointerId,
        User? actor = null)
    {
        context = default;
        EnsureRoot();

        if (_rootRect == null || Slot == null || !Slot.IsActive || Collapsed())
        {
            return false;
        }

        float dirLength = rayDirection.Length;
        if (dirLength <= 0.000001f)
        {
            return false;
        }

        var normalizedDirection = rayDirection / dirLength;
        var localOrigin = Slot.GlobalPointToLocal(rayOrigin);
        var localDirection = Slot.GlobalDirectionToLocal(normalizedDirection);
        if (!(MathF.Abs(localDirection.z) > 0.000001f) || !float.IsFinite(localOrigin.x + localOrigin.y + localOrigin.z))
        {
            return false;
        }

        float t = -localOrigin.z / localDirection.z;
        if (t < 0f)
        {
            return false;
        }

        var localPoint3 = localOrigin + localDirection * t;
        var localPoint = LocalToCanvas(localPoint3);
        var worldPoint = Slot.LocalPointToGlobal(localPoint3);
        float distance = (worldPoint - rayOrigin).Length;

        context = new UIInteractionContext(
            this,
            source,
            pointerId,
            localPoint,
            worldPoint,
            rayOrigin,
            normalizedDirection,
            distance,
            actor);
        return true;
    }

    // two spaces. canvas-visible = pointer, pixels, accumulated clip windows. content = raw layout rects
    // rect tests use the pointer minus accumulated scroll, mask windows translate by the scroll at the mask -xlinka
    private void ScanHitSlot(Slot slot, in UIInteractionContext context, ref HitCandidate candidate, Rect? clipRect, float2 scroll)
    {
        if (IsLocallyExcluded(slot))
            return;
        if (slot != Slot && (!slot.ActiveSelf.Value || OwnCanvas(slot)))
        {
            return;
        }

        if (clipRect.HasValue && !clipRect.Value.Contains(context.LocalPoint))
        {
            return;
        }

        scroll += SlotHitStep(slot);
        var point = context.LocalPoint - scroll;

        // index loop not foreach so this per-frame per-slot scan doesnt allocate a bloody enumerator on the
        // IReadOnlyList -xlinka
        var comps = slot.Components;
        bool captured = false;
        for (int ci = 0; ci < comps.Count; ci++)
        {
            switch (comps[ci])
            {
                case PointerBlocker block when block.BlocksPoint(point):
                    candidate = HitCandidate.Blocked;
                    break;
                case IUIInteractionCapture capture when capture.CanInteract && capture.HitsPoint(point) && capture.CapturesSubtree(in context):
                    candidate = new HitCandidate(capture);
                    captured = true;
                    break;
                // a field's own button on the slot keeps the pointer whichever order they were added in, the field
                // opens off the button's press, see TextInput.HearSiblingPresses
                case TextInput when candidate.Interactable is Button { Slot: var buttonSlot } && ReferenceEquals(buttonSlot, slot):
                    break;
                case IUIPointerTarget interactable when interactable.CanInteract && interactable.HitsPoint(point):
                    candidate = new HitCandidate(interactable);
                    break;
                case HoverSensor area when _areaScan != null && area.Covers(point):
                    _areaScan.Add(area);
                    break;
            }
        }

        // a capturing element owns everything below its slot, the widget grid in edit mode takes the pointer over the
        // whole widget and its buttons and fields never see it -xlinka
        if (captured)
        {
            return;
        }

        var nextClip = clipRect;
        var mask = slot.GetComponent<Mask>();
        var rect = slot.GetComponent<RectTransform>();
        if (mask != null && mask.Enabled.Value && rect != null)
        {
            var maskRect = Translate(rect.ArrangedRect, scroll);
            nextClip = nextClip.HasValue
                ? nextClip.Value.Intersection(maskRect)
                : maskRect;
            if (nextClip.Value.IsEmpty)
            {
                return;
            }
        }

        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            ScanHitSlot(children[i], in context, ref candidate, nextClip, scroll);
        }
        var localChildren = slot.LocalChildren;
        for (int i = 0; i < localChildren.Count; i++)
        {
            ScanHitSlot(localChildren[i], in context, ref candidate, nextClip, scroll);
        }
    }

    private static int PointerKey(UIInteractionSource source, int pointerId)
    {
        return ((int)source << 24) ^ pointerId;
    }

    private bool DispatchAxis(IUIPointerTarget interactable, in UIInteractionContext context, in float2 axis)
    {
        foreach (var receiver in GetInteractionReceivers<IUIScrollHandler>(interactable))
        {
            if (receiver.HandleScroll(in context, in axis))
            {
                return true;
            }
        }

        return false;
    }

    private bool DispatchSecondary(IUIPointerTarget interactable, in UIInteractionContext context)
    {
        foreach (var receiver in GetInteractionReceivers<IUISecondaryHandler>(interactable))
        {
            if (receiver.HandleSecondary(in context))
            {
                return true;
            }
        }

        return false;
    }

    private IEnumerable<T> GetInteractionReceivers<T>(IUIPointerTarget interactable) where T : class
    {
        if (interactable is Component hidden && IsLocallyExcluded(hidden.Slot))
            yield break;
        var directReceiver = interactable as T;
        if (directReceiver != null)
        {
            yield return directReceiver;
        }

        if (interactable is not Component component || component.Slot == null)
        {
            yield break;
        }

        var current = component.Slot;
        bool first = true;
        while (current != null)
        {
            if (!first && current.GetComponent<SearchStop>() != null)
            {
                yield break;
            }

            foreach (var receiver in current.GetComponentsImplementing<T>())
            {
                if (ReferenceEquals(receiver, directReceiver))
                {
                    continue;
                }

                yield return receiver;
            }

            if (ReferenceEquals(current, Slot))
            {
                yield break;
            }

            first = false;
            current = current.Parent;
        }
    }

    private void RenderPartition(DrawBatch.RenderData rd, Slot slot, Rect? clipRect, Rect? ridingClip, DrawBatchRoot? ownRoot, StencilRole stencil = StencilRole.None)
    {
        if (IsLocallyExcluded(slot))
            return;
        if (slot != Slot && !slot.ActiveSelf.Value)
        {
            return;
        }

        if ((clipRect.HasValue && clipRect.Value.IsEmpty) || (ridingClip.HasValue && ridingClip.Value.IsEmpty))
        {
            return;
        }

        var mask = slot.GetComponent<Mask>();
        var rect = slot.GetComponent<RectTransform>();
        bool isMask = mask != null && mask.Enabled.Value && rect != null;
        bool stencilMask = isMask && mask!.StencilMasking.Value && StencilMaskingEnabled;
        bool showOwnGraphics = !isMask || mask!.ShowShape.Value;

        mask?.SnapshotState();

        if (stencilMask)
        {
            // a stencil mask stamps its SHAPE in the Write pass, queued BEFORE the children recurse. render_priority
            // follows submission order so the writer draws first and tested content after, invisible or not - xlinka
            EmitGraphics(rd, slot, clipRect, ridingClip, StencilRole.Write);
            // writers draw nothing and sort ahead of everything in the chunk, a visible one would sit under the
            // backgrounds, so a mask that shows its graphic draws it again as a normal graphic in tree order - xlinka
            if (showOwnGraphics)
                EmitGraphics(rd, slot, clipRect, ridingClip, stencil);
        }
        else if (showOwnGraphics)
        {
            EmitGraphics(rd, slot, clipRect, ridingClip, stencil);
        }

        var nextClip = clipRect;
        var nextRiding = ridingClip;
        if (isMask)
        {
            // a mask BELOW the chunk root always moves with the chunks geometry, so on a scroll-riding chunk it goes
            // in the riding window as a geometry trim. on a static chunk nothing moves and it stays in the material window -xlinka
            if (_chunkRidesScroll)
            {
                nextRiding = nextRiding.HasValue
                    ? nextRiding.Value.Intersection(rect!.ArrangedRect)
                    : rect!.ArrangedRect;
                if (nextRiding.Value.IsEmpty)
                {
                    return;
                }
            }
            else
            {
                nextClip = nextClip.HasValue
                    ? nextClip.Value.Intersection(rect!.ArrangedRect)
                    : rect!.ArrangedRect;
                if (nextClip.Value.IsEmpty)
                {
                    return;
                }
            }
        }

        // content under a stencil mask is stencil TESTED, otherwise it inherits our role
        var nextStencil = stencilMask ? StencilRole.Test : stencil;

        foreach (var child in slot.Children)
        {
            RenderChildPartition(rd, child, nextClip, nextRiding, ownRoot, nextStencil);
        }
        foreach (var child in slot.LocalChildren)
        {
            RenderChildPartition(rd, child, nextClip, nextRiding, ownRoot, nextStencil);
        }
    }

    // queue a slot's own enabled graphics for the worker emit pass, each tagged with its stencil role -xlinka
    private void EmitGraphics(DrawBatch.RenderData rd, Slot slot, Rect? clipRect, Rect? ridingClip, StencilRole stencil)
    {
        // indexed scan cause GetComponents allocates a LINQ iterator + a copy list PER SLOT PER REBUILD, fucking hell
        var comps = slot.Components;
        float turn = TurnOnArc(slot, out var pivot);
        for (int ci = 0; ci < comps.Count; ci++)
        {
            if (comps[ci] is not Graphic graphic || !graphic.Enabled.Value)
            {
                continue;
            }

            // MAIN, snapshot + glyph raster stay here cause they touch godot, the EmitGeometry geometry build goes
            // to the worker via the chunks emit queue - xlinka
            graphic.SnapshotState();
            if (graphic.NeedsMeshPrep)
            {
                var preGraphics = graphic.PrepareMeshAsync();
                if (!preGraphics.IsCompletedSuccessfully)
                {
                    preGraphics.AsTask().GetAwaiter().GetResult();
                }
            }

            // only sound for quads bounded by their rect, never text cause glyphs overflow, never stencil cause the
            // key keeps the shape -xlinka
            var effectiveClip = clipRect;
            var effectiveRiding = ridingClip;
            if (effectiveRiding.HasValue && !graphic.TrimsGeometryToClip)
            {
                // this graphic never trims its own geometry so a material window is the only clip it gets. fold the
                // riding half back in, it goes stale as the chunk scrolls but never ends up with LESS clipping - xlinka
                effectiveClip = effectiveClip.HasValue
                    ? effectiveClip.Value.Intersection(effectiveRiding.Value)
                    : effectiveRiding;
                effectiveRiding = null;
            }

            if (effectiveClip.HasValue && !_chunkRidesScroll && stencil == StencilRole.None && IsRectBoundedGraphic(graphic))
            {
                var grect = slot.GetComponent<RectTransform>();
                if (grect != null && effectiveClip.Value.Encloses(grect.ArrangedRect))
                {
                    effectiveClip = null;
                }
            }

            // measure here on main while the rect tree is walkable, the worker only reads what the queue carries and
            // the chunk needs this box to batch surfaces -xlinka
            var bounds = graphic.MeasureBounds();
            if (turn != 0f && bounds.HasValue)
                bounds = Turned(bounds.Value, turn, pivot);
            rd.QueueGraphic(graphic, effectiveClip, effectiveRiding, stencil, bounds, turn, pivot);
        }
    }

    // words and icons straight under an ArcSegment lean with their slots own roll, round the middle of their rect. anywhere
    // else on a canvas a slots rotation does nothing, people have turned slots in saved panels and they have to stay put - xlinka
    private static float TurnOnArc(Slot slot, out float2 pivot)
    {
        pivot = float2.Zero;
        var rotation = slot.LocalRotation.Value;
        if (rotation.z == 0f || slot.Parent?.GetComponent<ArcSegment>() == null || slot.GetComponent<RectTransform>() is not { } rect)
            return 0f;
        pivot = rect.ArrangedRect.Center;
        return 2f * MathF.Atan2(rotation.z, rotation.w);
    }

    private static Rect Turned(in Rect rect, float turn, in float2 pivot)
    {
        float cos = MathF.Cos(turn), sin = MathF.Sin(turn);
        var middle = rect.Center - pivot;
        var at = pivot + new float2(middle.x * cos - middle.y * sin, middle.x * sin + middle.y * cos);
        cos = MathF.Abs(cos) * 0.5f;
        sin = MathF.Abs(sin) * 0.5f;
        var half = new float2(rect.width * cos + rect.height * sin, rect.width * sin + rect.height * cos);
        return Rect.FromMinMax(at - half, at + half);
    }

    // geometry stays in the rect so an enclosing clip is a no-op. text excluded, glyphs can overflow the rect -xlinka
    private static bool IsRectBoundedGraphic(Graphic graphic)
        => graphic is Image or RawImage or TiledImage or BorderedImage;

    private void RenderChildPartition(DrawBatch.RenderData rd, Slot child, Rect? clip, Rect? ridingClip, DrawBatchRoot? ownRoot, StencilRole stencil = StencilRole.None)
    {
        if (IsLocallyExcluded(child))
            return;
        // inactive child must NOT register its chunk root as seen or CleanupChunks keeps it and a hidden canvas-root
        // modal draws over the next screen. same skip as RenderPartition and RegisterNestedChunkRoots -xlinka
        if (!child.ActiveSelf.Value || OwnCanvas(child))
            return;

        var childRoot = child.GetComponent<DrawBatchRoot>();
        if (childRoot != null && !ReferenceEquals(childRoot, ownRoot) && child.GetComponent<RectTransform>() != null)
        {
            // chunk boundary, register it and skip, it renders into its own mesh
            _partitionFoundChunk = true;
            EnsureChunk(childRoot);
            if (_seenChunkRoots.Add(childRoot)) _chunkOrder.Add(childRoot);
            return;
        }
        RenderPartition(rd, child, clip, ridingClip, ownRoot, stencil);
    }

    private static UIInteractionSource GetInteractionSource(InteractionBeam laser)
    {
        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive)
        {
            return UIInteractionSource.Desktop;
        }

        return laser.ControllerSide.Value == Chirality.Left
            ? UIInteractionSource.VRLeft
            : UIInteractionSource.VRRight;
    }

    private static int GetPointerId(InteractionBeam laser)
    {
        return laser.ControllerSide.Value == Chirality.Left ? 1 : 2;
    }

    private static User? GetInteractionActor(InteractionBeam laser)
    {
        return laser?.Slot?.ActiveUser ?? laser?.World?.LocalUser;
    }

    private readonly struct HitCandidate
    {
        public static readonly HitCandidate Blocked = new HitCandidate(null);

        public readonly IUIPointerTarget? Interactable;

        public HitCandidate(IUIPointerTarget? interactable)
        {
            Interactable = interactable;
        }
    }
}
