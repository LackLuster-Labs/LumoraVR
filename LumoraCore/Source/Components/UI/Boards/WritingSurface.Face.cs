// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// local slots on every machine, nothing in here is synced or saved
public abstract partial class WritingSurface
{
    public const float PanelScale = 0.00065f;

    private const float BackingMargin = 0.008f;
    private const float HandleSize = 26f;
    private const float LargestSide = 2600f;
    private const double SettleTime = 8.0;
    private const int StillFor = 6;

    private protected BoardParts Parts = null!;

    private Slot? _face;
    private Slot? _content;
    private Slot? _fonts;
    private Slot? _backing;
    private RectTransform? _faceRect;
    private RoundedPanel? _ground;
    private RoundedQuadMesh? _backingMesh;
    private BoxCollider? _backingBox;
    private float2 _built;
    private string _language = string.Empty;
    private int _dirty;
    private bool _stale;
    private int _letters;
    private int _laidWith;
    private int _still;
    private double _settles;

    internal Slot? Face => _face;

    protected virtual float Depth => 0.004f;
    protected virtual float Thickness => 0.010f;

    protected virtual color Ground => DashTheme.GlassBackdrop;

    // laid out from scratch for every size, anything that has to survive that lives on the board and not in the slots
    protected abstract void BuildFace(Slot content, float2 size);

    // only refreshes values, the slots from BuildFace stay
    protected abstract void RefreshFace();

    protected virtual void TickFace() { }

    protected virtual void DropFace() => DropBars();

    // called on destroy so nothing may be written here, only unhook what listens elsewhere
    protected virtual void LetGo() { }

    private float2 CleanSize
    {
        get
        {
            var size = Size.Value;
            var least = LeastSize;
            if (!float.IsFinite(size.x) || !float.IsFinite(size.y))
                size = StartSize;
            return new float2(System.Math.Clamp(size.x, least.x, LargestSide), System.Math.Clamp(size.y, least.y, LargestSide));
        }
    }

    // 2 frames. an entry the host makes again is gone for a frame in between, refresh straight away and the bloody thing
    // flickers
    internal void Dirty()
    {
        if (_dirty == 0)
            _dirty = 2;
    }

    internal void Rebuild() => _stale = true;

    public override void OnChanges()
    {
        base.OnChanges();
        _asked = double.NegativeInfinity;
        Dirty();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        Keep();
        if (_face == null)
        {
            if (!IsExecutionAllowed || Slot == null || Slot.IsDestroyed)
                return;
            MakeFace();
        }
        _ = MayWrite;
        var size = CleanSize;
        if (_stale || size != _built || _language != LocaleManager.CurrentLocale)
        {
            _settles = World!.Time.TotalTime + SettleTime;
            LayAgain(size);
        }
        else if (LettersCame())
            LayAgain(size);
        else if (_dirty > 0 && --_dirty == 0)
            RefreshFace();
        TickFace();
    }

    private void LayAgain(float2 size)
    {
        Lay(size);
        _laidWith = _letters = Parts.Generation;
        _still = 0;
        _dirty = 0;
        RefreshFace();
    }

    // of course glyphs only land a few frames after they get asked for, so the first layout cuts its buttons to guessed
    // widths. lay it out once more when they are all in. ones that come later, typing in another script say, only get
    // measured again - xlinka
    private bool LettersCame()
    {
        int letters = Parts.Generation;
        if (letters != _letters)
        {
            _letters = letters;
            _still = 0;
            Parts.Measure();
            Dirty();
            return false;
        }
        if (_laidWith == letters || ++_still < StillFor)
            return false;
        bool again = World!.Time.TotalTime < _settles && (TextInput.Focused is not { IsDestroyed: false } field || !field.Slot.IsDescendantOf(_face!));
        if (!again)
            _laidWith = letters;
        return again;
    }

    public override void OnDestroy()
    {
        LetGo();
        base.OnDestroy();
    }

    private void MakeFace()
    {
        _fonts = Slot.AddLocalSlot("Board Fonts");
        Parts = new BoardParts(_fonts);

        // behind the face, level with it the collider would nick the beam from every button
        _backing = Slot.AddLocalSlot("Board Backing");
        _backing.LocalPosition.Value = new float3(0f, 0f, -Depth);
        _backingMesh = _backing.AttachComponent<RoundedQuadMesh>();
        _backingMesh.CornerRadius.Value = 0.014f;
        _backingMesh.CornerSegments.Value = 4;
        _backingMesh.DoubleSided.Value = true;
        var renderer = _backing.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _backingMesh;
        var glass = DashGlass.Attach(_backing);
        // before the face's own ground, whose root priority is -1
        glass.RenderQueue.Value = 2872;
        renderer.Material.Target = glass;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        _backingBox = _backing.AttachComponent<BoxCollider>();

        _face = Slot.AddLocalSlot("Board Face");
        _face.LocalScale.Value = float3.One * PanelScale;
        _faceRect = _face.AttachComponent<RectTransform>();
        _faceRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        _faceRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        var canvas = _face.AttachComponent<Canvas>();
        canvas.MaxViewDistance.Value = 30f;
        _ground = SettingsUI.Panel(_face, Ground, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        // writes depth, or the words of another board further back draw over this one
        var wall = _face.AttachComponent<UIUnlitMaterial>();
        wall.DepthWrite.Value = ZWrite.On;
        _ground.Material.Target = wall;
        _stale = true;
    }

    private void Lay(float2 size)
    {
        _stale = false;
        _built = size;
        _language = LocaleManager.CurrentLocale;
        var half = size * 0.5f;
        SettingsUI.SetOffsets(_faceRect!, -half, half);
        var metres = size * PanelScale + float2.One * (BackingMargin * 2f);
        _backingMesh!.Size.Value = metres;
        _backingBox!.Size.Value = new float3(metres.x, metres.y, Thickness);
        _backingBox.Offset.Value = new float3(0f, 0f, -Thickness * 0.5f);

        DropFace();
        if (_content is { IsDestroyed: false })
            _content.Destroy();
        _content = SettingsUI.Fill(_face!, "Content");
        // needs a batch root of its own, batched into the parent one the bloody thing draws under the ground
        _content.AttachComponent<DrawBatchRoot>();
        BuildFace(_content, size);

        var corner = SettingsUI.Child(_content, "Resize", new float2(1f, 0f), new float2(1f, 0f),
            new float2(-HandleSize, 0f), new float2(0f, HandleSize));
        var handle = corner.AttachComponent<BoardResizeHandle>();
        handle.Surface = this;
        handle.HitOutset.Value = 6f;
        handle.Tip.Value = BoardLocale.Resize.Resolve();
        var icon = Parts.Icon(corner, "resize", DashTheme.TextMuted, 14f);
        icon.HitTarget.Value = false;
    }

    protected void PaintGround()
    {
        if (_ground is { IsDestroyed: false })
            SettingsUI.SetFill(_ground, Ground);
    }

    internal float2 Metres => CleanSize * PanelScale;

    // the top left corner stays put, the board grows from the bottom right
    internal void Resize(float2 size)
    {
        var least = LeastSize;
        size = new float2(System.Math.Clamp(size.x, least.x, LargestSide), System.Math.Clamp(size.y, least.y, LargestSide));
        var change = size - CleanSize;
        if (change == float2.Zero || !Allowed())
            return;
        try
        {
            using (UseOf(this))
            {
                if (!Slot.LocalPosition.IsWriteAllowedQuietly())
                    return;
                Size.Value = size;
                if (Slot.GetComponent<MagnetSheet>() is { } sheet)
                    sheet.Size.Value = size * PanelScale;
                var scale = Slot.GlobalScale;
                Slot.GlobalPosition += Slot.GlobalRotation
                    * new float3(change.x * 0.5f * PanelScale * scale.x, -change.y * 0.5f * PanelScale * scale.y, 0f);
            }
        }
        catch (UnauthorizedAccessException)
        {
            TellRefused(BoardLocale.NotYourRole);
        }
    }
}
