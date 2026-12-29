// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using System;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Godot.Hooks;
using LumoraEngine = Lumora.Core.Engine;

namespace Lumora.Source.Godot.UI;

public partial class NoticeOverlay : CanvasLayer
{
    private const int OverlayLayer = 100;
    private const string CompositeShader = "res://Shaders/ChatBoxScreen.gdshader";
    private const float DesignHeight = 1080f;
    private const float HandheldDesignHeight = 800f;
    private const float Margin = 18f;
    private const float Gap = 10f;

    public ChatBoxOverlay? Chat;
    public WorldLoadOverlay? Loading;

    private TextureRect _view = null!;
    private Texture2D? _boundTexture;

    public override void _Ready()
    {
        Layer = OverlayLayer;
        Visible = false;
        var material = new ShaderMaterial { Shader = GD.Load<Shader>(CompositeShader) };
        material.SetShaderParameter("opacity", 1f);
        _view = new TextureRect
        {
            Name = "NoticeView",
            StretchMode = TextureRect.StretchModeEnum.Scale,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = material,
        };
        AddChild(_view);
    }

    public void Tick(LumoraEngine? engine)
    {
        var notices = DesktopNotices.LocalInstance;
        if (notices == null || notices.IsDestroyed)
        {
            if (Visible)
                Visible = false;
            return;
        }
        var texture = ResolveTexture(engine, notices);
        if (!ReferenceEquals(_boundTexture, texture))
        {
            _boundTexture = texture;
            _view.Texture = texture;
        }
        bool show = texture != null;
        if (Visible != show)
            Visible = show;
        Place(notices);
        ReportPointer(engine, notices);
    }

    private static Texture2D? ResolveTexture(LumoraEngine? engine, DesktopNotices notices)
    {
        if (engine == null || !notices.IsShown || engine.InputInterface is not { IsVRActive: false })
            return null;
        var capture = notices.RenderTextureSource?.Asset;
        if (capture?.Hook is not IGodotTexture hook || !hook.IsValid)
            return null;
        return hook.GodotTexture2D;
    }

    private void Place(DesktopNotices notices)
    {
        var viewport = GetViewport();
        if (viewport == null)
            return;
        var window = viewport.GetVisibleRect().Size;
        if (window.X <= 0f || window.Y <= 0f)
            return;
        float design = SteamDeckPlatform.IsSteamDeck ? HandheldDesignHeight : DesignHeight;
        float scale = Mathf.Clamp(window.Y / design, 0.3f, 3f) * Lumora.Core.EngineSettings.TextScale;
        var canvas = notices.CanvasSize;
        float lift = Lumora.Core.Input.KeyboardLift.Share * window.Y;
        float availableHeight = MathF.Max(1f, window.Y - lift);
        scale = MathF.Min(scale, MathF.Min(window.X / (canvas.x + Margin * 2f), availableHeight / (canvas.y + Margin * 2f)));
        var size = new Vector2(canvas.x * scale, canvas.y * scale);
        var corner = EngineSettings.NoticeCorner;
        bool right = corner is EngineSettings.ScreenCorner.BottomRight or EngineSettings.ScreenCorner.TopRight;
        bool top = corner is EngineSettings.ScreenCorner.TopRight or EngineSettings.ScreenCorner.TopLeft;
        float stack = notices.StackHeight * scale;
        Span<Lumora.Core.Math.Rect> obstacles = stackalloc Lumora.Core.Math.Rect[3];
        int count = 0;
        if (Chat?.ShownRect is { } chat)
            obstacles[count++] = new Lumora.Core.Math.Rect(chat.Position.X, chat.Position.Y, chat.Size.X, chat.Size.Y);
        if (Loading?.ShownRect is { } loading)
            obstacles[count++] = new Lumora.Core.Math.Rect(loading.Position.X, loading.Position.Y, loading.Size.X, loading.Size.Y);
        if (notices.TryDockRect(out var dockMin, out var dockMax))
            obstacles[count++] = new Lumora.Core.Math.Rect(dockMin.x * window.X, dockMin.y * window.Y,
                (dockMax.x - dockMin.x) * window.X, (dockMax.y - dockMin.y) * window.Y);
        var used = NoticePlacement.Place(new Lumora.Core.Math.float2(window.X, availableHeight),
            new Lumora.Core.Math.float2(size.X, stack), right, top, Margin * scale, Gap * scale, obstacles[..count]);
        var position = new Vector2(used.x, top ? used.y : used.y + stack - size.Y);

        if (_view.Size != size)
            _view.Size = size;
        if (_view.Position != position)
            _view.Position = position;
        notices.SetScreenRect(position.X / window.X, position.Y / window.Y, size.X / window.X, size.Y / window.Y);
    }

    private void ReportPointer(LumoraEngine? engine, DesktopNotices notices)
    {
        var viewport = GetViewport();
        var input = engine?.InputInterface;
        if (viewport == null || input == null)
            return;
        var window = viewport.GetVisibleRect().Size;
        if (window.X <= 0f || window.Y <= 0f)
            return;
        var pad = input.PadCursor;
        if (pad.Active)
        {
            notices.SetPointer(pad.Position.x, pad.Position.y, true);
            return;
        }
        var at = viewport.GetMousePosition();
        bool loose = DisplayServer.WindowIsFocused() && global::Godot.Input.MouseMode != global::Godot.Input.MouseModeEnum.Captured;
        notices.SetPointer(at.X / window.X, at.Y / window.Y, loose);
    }
}
