// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// laser takes the highest priority hit, a Canvas at 1000 outranks a Grabbable so canvas wins out of edit mode,
// in edit mode the grab is boosted above it -xlinka
[ComponentCategory("Hidden")]
public sealed class WidgetPanel : Component
{
    public const float CanvasScale = 0.001f;
    // above Canvas at 1000 so the grab wins in edit mode, below zero otherwise so the canvas wins clicks
    private const int GrabActivePriority = 2000;
    private const int GrabIdlePriority = -1;

    // local userspace toggle, not synced. on makes every panel grabbable and every grid show its cells
    public static bool EditMode { get; set; }

    public readonly Sync<float2> CanvasSize;
    // tried before preferred size on re-placement. zero until first placed -xlinka
    public readonly Sync<float2> LastPlacedSize;
    public readonly AssetRef<FontSet> Font;

    private Slot? _bodySlot;
    private FontProvider? _fontProvider;
    private Grabbable? _grab;
    private bool _built;

    public WidgetPanel()
    {
        CanvasSize = new Sync<float2>(this, new float2(220f, 110f));
        LastPlacedSize = new Sync<float2>(this, float2.Zero);
        Font = new AssetRef<FontSet>(this);
    }

    public Slot? Body => _bodySlot != null && !_bodySlot.IsDestroyed ? _bodySlot : null;

    public Grabbable? GrabHandle => _grab != null && !_grab.IsDestroyed ? _grab : null;

    public Type? PresetType => Body?.GetComponent<WidgetPreset>()?.GetType();

    public Widget? ContentWidget => Body?.GetComponent<WidgetPreset>()?.EnsureBuilt();

    public static WidgetPanel? From(IGrabbable? item) => (item as Component)?.Slot?.GetComponent<WidgetPanel>();

    public override void OnStart()
    {
        base.OnStart();
        EnsureBuilt();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_grab != null && !_grab.IsDestroyed)
            _grab.InteractionPriority.Value = EditMode ? GrabActivePriority : GrabIdlePriority;
    }

    // idempotent, re-finds existing children so a persisted panel reloads without duplicating its subtree
    public WidgetPanel EnsureBuilt()
    {
        if (_built) return this;
        _built = true;

        EnsureFont();

        _grab = Slot.GetComponent<Grabbable>() ?? Slot.AttachComponent<Grabbable>();
        _grab.AllowGrab.Value = true;
        _grab.Scalable.Value = true;
        _grab.Droppable.Value = false;
        _grab.InteractionPriority.Value = GrabIdlePriority;

        _bodySlot = Slot.FindChild("Body", recursive: false) ?? Slot.AddSlot("Body");
        _bodySlot.LocalScale.Value = float3.One * CanvasScale;

        ApplyCanvasSize(CanvasSize.Value);

        (_bodySlot.GetComponent<Canvas>() ?? _bodySlot.AttachComponent<Canvas>()).FollowTextScale = true;

        return this;
    }

    // resizes around the centre. Spawn calls it once the preset is on, the default pill is clock-sized and a card
    // like
    // the account form needs its own size or it gets squashed into a strip -xlinka
    public void ApplyCanvasSize(in float2 size)
    {
        if (_bodySlot == null || _bodySlot.IsDestroyed || size.x <= 0f || size.y <= 0f)
            return;
        CanvasSize.Value = size;
        var rect = _bodySlot.GetComponent<RectTransform>() ?? _bodySlot.AttachComponent<RectTransform>();
        rect.OffsetMin.Value = new float2(-size.x * 0.5f, -size.y * 0.5f);
        rect.OffsetMax.Value = new float2(size.x * 0.5f, size.y * 0.5f);
    }

    // metres per canvas pixel, so a widget lifted off the dash keeps its surface size
    public void SetPixelScale(float metersPerPixel)
    {
        if (metersPerPixel <= 0f)
            return;
        Slot.GlobalScale = float3.One * (metersPerPixel / CanvasScale);
    }

    private void EnsureFont()
    {
        if (Font.Target != null)
            return;

        // provider must live in this panel's world, cross-world AssetRef targets are rejected
        _fontProvider ??= Slot.FindChild("WidgetFont", recursive: false)?.GetComponent<FontProvider>();
        if (_fontProvider == null)
        {
            var fontSlot = Slot.AddSlot("WidgetFont");
            _fontProvider = fontSlot.AttachComponent<FontProvider>();
            if (ImportPanel.DefaultFontUrl != null)
            {
                _fontProvider.URL.Value = ImportPanel.DefaultFontUrl;
                _fontProvider.FallbackURLs.Add(ImportPanel.DefaultFontUrl);
            }
        }

        Font.Target = _fontProvider;
    }

    public static WidgetPanel? Spawn<T>(float3 globalPosition, floatQ globalRotation)
        where T : WidgetPreset, new()
        => Spawn(typeof(T), globalPosition, globalRotation);

    // has to parent under the local userspace root, anywhere else is outside the pointers exclusive root and never
    // grabbable
    // grid only has the presets runtime type so the panel re-hosts it instead of moving the canvas subtree -xlinka
    public static WidgetPanel? Spawn(Type presetType, float3 globalPosition, floatQ globalRotation, float2? canvasSize = null)
    {
        var root = Templates.Userspace.LocalRoot;
        if (root == null || root.IsDestroyed)
            root = Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot;
        if (root == null || presetType == null)
            return null;

        var slot = root.AddSlot(presetType.Name);
        slot.GlobalPosition = globalPosition;
        slot.GlobalRotation = globalRotation;

        var panel = slot.AttachComponent<WidgetPanel>();
        panel.EnsureBuilt();

        var preset = panel.Body!.AttachComponent(presetType);
        if (preset is TextWidgetPreset text)
            text.Font.Target = panel.Font.Target;
        if (preset is WidgetPreset sized)
            panel.ApplyCanvasSize(canvasSize ?? sized.PreferredSize.Value);

        return panel;
    }
}
