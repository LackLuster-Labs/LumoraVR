// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class TextureRefMemberEditor : MemberEditor, IProxyReceiver, IProxySource
{
    private readonly SyncRef<RawImage> _preview;
    private readonly SyncRef<Text> _targetText;
    private readonly SyncRef<IField<color>> _frameTint;

    public TextureRefMemberEditor()
    {
        _preview = new SyncRef<RawImage>(this);
        _targetText = new SyncRef<Text>(this);
        _infoText = new SyncRef<Text>(this);
        _frameTint = new SyncRef<IField<color>>(this);
    }

    private ISyncRef? Ref => TargetMember.Target as ISyncRef;

    private readonly SyncRef<Text> _infoText;

    protected override void BuildUI(UIBuilder ui)
    {
        ui.PushStyle();
        ui.MinWidth(92f);
        ui.PreferredWidth(92f);
        ui.FlexibleWidth(0f);
        var previewSlot = ui.Next("Preview");
        var frame = previewSlot.AttachComponent<BorderedImage>();
        frame.Tint.Value = PreviewFrameColor;
        frame.BorderTint.Value = new color(0.45f, 0.38f, 0.80f, 0.6f);
        frame.BorderThickness.Value = 1.5f;
        // the preview frame shows field state here, driven magenta, linked cyan, broken gray, same as the readout
        // button on a plain ref row -xlinka
        _frameTint.Target = frame.Tint;
        BindStateTint(frame.Tint, PreviewFrameColor);
        previewSlot.AttachComponent<Button>().SetAction(OnPreviewPressed);

        _preview.Target = InspectorUI.TextureWell(previewSlot);
        ui.PopStyle();

        // info column, line 1 = what the texture is, line 2 = dimensions, muted
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var infoSlot = ui.Next("Info");
        var infoLayout = infoSlot.AttachComponent<Helio.UI.Layout.VerticalLayout>();
        infoLayout.Spacing.Value = 2f;
        infoLayout.PaddingLeft.Value = 6f;
        infoLayout.ForceExpandWidth.Value = true;
        infoLayout.ForceExpandHeight.Value = false;
        var infoUi = new UIBuilder(infoSlot);
        InspectorUI.ApplyTheme(infoUi, Slot);

        infoUi.PushStyle();
        infoUi.MinHeight(24f);
        _targetText.Target = infoUi.Text("null", InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(_targetText.Target.RectTransform!);
        _targetText.Target.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _targetText.Target.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _targetText.Target.RichText.Value = true;
        infoUi.PopStyle();

        infoUi.PushStyle();
        infoUi.MinHeight(20f);
        _infoText.Target = infoUi.Text("---", InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(_infoText.Target.RectTransform!);
        _infoText.Target.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _infoText.Target.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        infoUi.PopStyle();
        ui.PopStyle();

        // pulls the current texture back out as a card
        ui.PushStyle();
        ui.MinWidth(28f);
        ui.PreferredWidth(28f);
        ui.FlexibleWidth(0f);
        ui.TextColor(InspectorUI.AccentColor);
        ui.Button("≡", OnPullPressed);
        ui.PopStyle();

        ui.PushStyle();
        ui.MinWidth(28f);
        ui.PreferredWidth(28f);
        ui.FlexibleWidth(0f);
        ui.TextColor(InspectorUI.DangerColor);
        ui.Button("Ø", OnClearPressed);
        ui.PopStyle();
    }

    // preview frame backing while the member is in its ordinary, undriven state
    private static readonly color PreviewFrameColor = new color(0.03f, 0.03f, 0.06f, 1f);

    protected override void RefreshDisplay()
    {
        var provider = Ref?.Target as IAssetProvider<TextureAsset>;

        // the row's tint component does steady-state recolors
        // this covers a fresh row where a drive is already attached before the tint's first update
        var frameTint = _frameTint.Target;
        if (frameTint != null && !frameTint.IsDestroyed)
            InspectorUI.ApplyStateTint(frameTint, FieldStateColor(PreviewFrameColor));

        var preview = _preview.Target;
        if (preview != null && !preview.IsDestroyed)
        {
            // empty means disable the RawImage so its default-white sample doesnt draw a blank square, checkerboard
            // reads as an empty slot
            // null is intentional, clears to the checkerboard, Targets setter handles null like SyncRef.Clear() -xlinka
            preview.Texture.Target = provider!;
            preview.Enabled.Value = provider != null;
        }

        var text = _targetText.Target;
        var info = _infoText.Target;
        if (provider is Component component)
        {
            if (text != null && !text.IsDestroyed)
            {
                LocaleTextRegistry.Bind(text, InspectorPartsLocale.On(component.GetType().Name, component.Slot?.SlotName.Value ?? ""));
                text.Color.Value = InspectorUI.TextColor;
            }
            if (info != null && !info.IsDestroyed)
            {
                var asset = provider.Asset;
                info.Content.Value = InspectorStats.TextureLine(asset);
            }
        }
        else
        {
            if (text != null && !text.IsDestroyed)
            {
                LocaleTextRegistry.Bind(text, InspectorPartsLocale.TextureNull);
                text.Color.Value = InspectorUI.MutedColor;
            }
            if (info != null && !info.IsDestroyed)
                info.Content.Value = "---";
        }
    }

    // nothing held = nothing; use ≡ to pull one out
    [SyncMethod]
    public void OnPreviewPressed(Button button, UIInteractionContext context)
    {
        HeldTexture.OfferHeldBy(context.Actor, this);
    }

    [SyncMethod]
    public void OnPullPressed(Button button, UIInteractionContext context)
    {
        var target = Ref?.Target;
        if (target == null || target.IsDestroyed || World == null)
            return;
        var head = World.LocalUser?.Root?.HeadSlot;
        float3 point = context.WorldPoint;
        float3 offset = head != null && (head.GlobalPosition - point).LengthSquared > 1e-6f
            ? (head.GlobalPosition - point).Normalized * 0.25f
            : float3.Up * 0.1f;
        ReferenceProxy.Spawn(World, target, point + offset);
    }

    // grip on the preview block hands over a card for the texture currently assigned
    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        var target = Ref?.Target;
        if (target == null || target.IsDestroyed || World == null)
            return null;
        return ReferenceProxy.Spawn(World, target, spawnPoint);
    }

    [SyncMethod]
    public void OnClearPressed(Button button, UIInteractionContext context)
    {
        var reference = Ref;
        if (reference == null)
            return;
        if (DropRefusal() is { } refused)
        {
            ShowDropRefusal(refused);
            return;
        }
        object? before = Field?.BoxedValue;
        reference.Clear();
        if (Field is { } field)
            InspectorUndo.RecordEdit(this, field, before, field.BoxedValue);
        RefreshDisplay();
    }

    // grip released or primary pressed over the preview holding a texture card or textured object
    // assign its texture by the same rule as a shader card's texture slot
    public bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        var reference = Ref;
        if (reference == null)
            return false;
        // a driven reference belongs to its drive, a drop would get silently reverted
        if (DropRefusal() is { } refused)
        {
            if (HoldsCard(held))
                ShowDropRefusal(refused);
            return false;
        }

        bool taken = HeldTexture.Offer(held, grabber, texture =>
        {
            object? before = Field?.BoxedValue;
            if (!TryAssign(reference, texture))
                return false;

            if (Field is { } field && !Equals(before, field.BoxedValue))
                InspectorUndo.RecordEdit(this, field, before, field.BoxedValue);
            RefreshDisplay();
            return true;
        });
        if (!taken && HoldsCard(held))
            ShowDropRefusal(ValueCardConversion.Refused.Resolve());
        return taken;
    }

    // plain ref row assignment for its type check and guard, a texture from another world or local-only fails here
    // with no throw out of the release
    private static bool TryAssign(ISyncRef reference, IWorldElement element)
        => RefMemberEditor.TryAssign(reference, element);
}
