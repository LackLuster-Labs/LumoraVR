// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using System;
using Lumora.Core;
using Lumora.Core.Components;
using LumoraEngine = Lumora.Core.Engine;

namespace Lumora.Source.Godot.UI;

public partial class WorldLoadOverlay : CanvasLayer
{
    private const int OverlayLayer = 99;
    private const float Width = 400f;
    private const float Margin = 18f;
    private const float Gap = 10f;
    private VBoxContainer _stack = null!;
    private LoadingNoticeCard _world = null!;
    private LoadingNoticeCard _item = null!;

    public ChatBoxOverlay? Chat;
    public Rect2? ShownRect => Visible ? new Rect2(_stack.Position, _stack.Size * _stack.Scale) : null;

    public override void _Ready()
    {
        // screen-space cards stay below the dash's layer 100 and never take clicks - xlinka
        Layer = OverlayLayer;
        Visible = false;
        _stack = new VBoxContainer
        {
            Name = "LoadingCards",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(Width, 0),
            Size = new Vector2(Width, 0),
        };
        _stack.AddThemeConstantOverride("separation", (int)Gap);
        AddChild(_stack);
        _world = new LoadingNoticeCard { Name = "World" };
        _item = new LoadingNoticeCard { Name = "Item" };
        _stack.AddChild(_world);
        _stack.AddChild(_item);
    }

    public void Tick(LumoraEngine? engine)
    {
        if (engine?.InputInterface is not { IsVRActive: false })
        {
            Visible = false;
            return;
        }
        var world = WorldLoadIndicator.DesktopReadout;
        var item = ModelImportIndicator.DesktopReadout;
        _world.SetReadout(world);
        _item.SetReadout(item);
        Visible = world != null || item != null;
        if (Visible)
            Place();
    }

    private void Place()
    {
        var window = GetViewport().GetVisibleRect().Size;
        if (window.X <= 0f || window.Y <= 0f)
            return;
        _stack.Size = new Vector2(Width, _stack.GetCombinedMinimumSize().Y);
        float availableHeight = MathF.Max(1f, window.Y * (1f - Lumora.Core.Input.KeyboardLift.Share));
        float design = SteamDeckPlatform.IsSteamDeck ? 800f : 1080f;
        float scale = Mathf.Clamp(window.Y / design, 0.3f, 3f) * Lumora.Core.EngineSettings.TextScale;
        scale = MathF.Min(scale, MathF.Min(window.X / (Width + Margin * 2f),
            availableHeight / (_stack.Size.Y + Margin * 2f)));
        var size = _stack.Size * scale;
        Span<Lumora.Core.Math.Rect> obstacles = stackalloc Lumora.Core.Math.Rect[1];
        int count = 0;
        if (Chat?.ShownRect is { } chat)
            obstacles[count++] = new Lumora.Core.Math.Rect(chat.Position.X, chat.Position.Y, chat.Size.X, chat.Size.Y);
        var placed = NoticePlacement.Place(new Lumora.Core.Math.float2(window.X, availableHeight),
            new Lumora.Core.Math.float2(size.X, size.Y), right: true, top: false,
            Margin * scale, Gap * scale, obstacles[..count]);
        _stack.Scale = new Vector2(scale, scale);
        _stack.Position = new Vector2(placed.x, placed.y);
    }
}
