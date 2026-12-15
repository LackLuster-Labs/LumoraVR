// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Chat;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class WorldChatPanel : Component, IKeyboardPlacement, IKeepsTextFocus
{
    private const float PanelScale = 0.0009f;
    private static WorldChatPanel? _current;
    private SessionChatPanel? _chat;
    private PanelShell? _shell;
    private Canvas? _canvas;
    private World? _target;
    private bool _focusPending;
    private bool _keyboardMoved;

    public static WorldChatPanel? Current => _current is { IsDestroyed: false } panel ? panel : null;
    public TextInput? Input => _chat?.Input;
    public WorldChat? Chat => _chat?.Chat;

    public static void Open()
    {
        var root = Templates.Userspace.LocalRoot;
        if (root == null || root.IsDestroyed)
            return;
        root.World.RunInUpdates(1, () =>
        {
            if (root.IsDestroyed)
                return;
            var panel = Current ?? root.AddSlot("World Chat Panel").AttachComponent<WorldChatPanel>();
            _current = panel;
            panel.Build();
            panel.BindWorld();
            panel.PlaceInFront();
            panel._keyboardMoved = false;
            panel._focusPending = true;
        });
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_chat == null)
            return;
        BindWorld();
        _chat.Tick(delta, true);
        if (_focusPending && Input is { IsDestroyed: false } input && !input.ReadOnly.Value)
        {
            _focusPending = false;
            input.Focus();
            if (Engine.Current?.InputInterface?.IsVRActive == true)
                VrKeyboard.LocalInstance?.Show();
        }
    }

    public override void OnDestroy()
    {
        bool wasTyping = Input?.IsFocused == true;
        if (Input is { } input)
            VrKeyboard.PlaceFor(input, null);
        _chat?.Tick(0f, false);
        _chat?.Detach();
        if (wasTyping)
            VrKeyboard.LocalInstance?.Hide();
        if (ReferenceEquals(_current, this))
            _current = null;
        base.OnDestroy();
    }

    private void Build()
    {
        if (_shell != null)
            return;
        Slot.Persistent.Value = false;
        var dash = UserspaceDashboard.LocalInstance;
        var fonts = new SettingsFonts
        {
            Regular = dash?.Font.Target ?? Slot.GetOrAttachComponent<UITheme>().ThemeFont,
            Semibold = dash?.FontSemibold.Target,
            Bold = dash?.FontBold.Target,
        };
        _shell = Slot.AttachComponent<PanelShell>();
        _shell.Size.Value = new float2(640f, 440f);
        if (fonts.Medium is { } font)
            _shell.Font.Target = font;
        _shell.SetTitle(ChatLocale.Title);
        _shell.DrawOverWorld();
        var content = _shell.ContentSlot!;
        var layout = content.GetOrAttachComponent<VerticalLayout>();
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = true;
        _canvas = content.GetComponentInParents<Canvas>();
        if (_canvas != null)
        {
            _canvas.TopOverlay = true;
            _canvas.SortingOrder.Value = UserspaceRenderBands.PanelSortingOrder;
        }
        _chat = new SessionChatPanel(fonts);
        _chat.Attach(content, () => World.Time.TotalTime, () => _canvas?.MarkLayoutDirty(), inset: 12f);
        VrKeyboard.PlaceFor(_chat.Input!, this);
    }

    private void BindWorld()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (ReferenceEquals(world, _target))
            return;
        _target = world;
        _chat?.Bind(world);
        _keyboardMoved = false;
        PlaceInFront();
    }

    private void PlaceInFront()
    {
        if (!PanelPlacement.TryHeadFrame(out var eyes, out var yaw))
            return;
        float scale = PanelPlacement.UserspaceScale();
        Slot.GlobalPosition = eyes + yaw * new float3(0f, -0.08f, -0.85f) * scale;
        Slot.GlobalRotation = yaw;
        Slot.GlobalScale = float3.One * (PanelScale * scale);
    }

    public bool TryPlaceKeyboard(TextInput field, Slot head, float2 size, bool reachable, out float3 centre, out floatQ rotation)
    {
        centre = default;
        rotation = floatQ.Identity;
        if (!ReferenceEquals(field, Input) || _shell == null || (_keyboardMoved && reachable))
            return false;
        var eyes = head.GlobalPosition;
        var up = PanelPlacement.PersonFrame() * float3.Up;
        var foot = Slot.LocalPointToGlobal(new float3(0f, -_shell.Size.Value.y * 0.5f, 0f));
        var offset = foot - eyes;
        float scale = PanelPlacement.UserspaceScale();
        float distance = offset.Length;
        if (distance < 0.01f)
            return false;
        var top = eyes + offset * MathF.Min(1f, 0.65f * scale / distance) - up * (0.025f * scale);
        var facing = (eyes - top).Normalized;
        for (int i = 0; i < 2; i++)
        {
            var panelUp = (up - facing * float3.Dot(up, facing)).Normalized;
            centre = top - panelUp * (size.y * 0.5f);
            facing = (eyes - centre).Normalized;
        }
        rotation = LaserCarry.FacingRotation(facing, up);
        return float.IsFinite(centre.x) && float.IsFinite(centre.y) && float.IsFinite(centre.z);
    }

    public void KeyboardMoved(TextInput field)
    {
        if (ReferenceEquals(field, Input))
            _keyboardMoved = true;
    }
}
