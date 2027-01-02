// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Components.Chat;
using Lumora.Godot.Hooks;
using LumoraEngine = Lumora.Core.Engine;

namespace Lumora.Source.Godot.UI;

public partial class ChatBoxOverlay : CanvasLayer
{
    // under the world-loading line 99, dash composite 100 and cursor 101
    private const int OverlayLayer = 98;
    private const string CompositeShader = "res://Shaders/ChatBoxScreen.gdshader";
    private const float DesignHeight = 1080f;
    // a Decks 7-inch screen is 800 lines so the box goes on at its design size there and the smallest text is 13 px
    // tall, not 9
    private const float HandheldDesignHeight = 800f;
    private const float Margin = 18f;

    private TextureRect _view = null!;
    private ShaderMaterial _material = null!;
    private Texture2D? _boundTexture;
    private float _appliedOpacity = -1f;

    // where the box is drawn while it shows, the corner notices keep clear of it
    public Rect2? ShownRect => Visible ? new Rect2(_view.Position, _view.Size) : null;

    public override void _Ready()
    {
        Layer = OverlayLayer;
        Visible = false;

        _material = new ShaderMaterial { Shader = GD.Load<Shader>(CompositeShader) };
        _view = new TextureRect
        {
            Name = "ChatView",
            StretchMode = TextureRect.StretchModeEnum.Scale,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = _material,
        };
        AddChild(_view);
    }

    // once a frame from the runner, next to the dash overlay tick
    public void Tick(LumoraEngine? engine)
    {
        var box = DesktopChatBox.LocalInstance;
        var texture = ResolveTexture(engine, box);
        bool show = texture != null;

        // re-read every tick like the dash overlay, a rebuilt viewport returns a new texture
        if (!ReferenceEquals(_boundTexture, texture))
        {
            _boundTexture = texture;
            _view.Texture = texture;
        }

        if (Visible != show)
            Visible = show;
        if (!show)
            return;

        Place(box!);
        float opacity = box!.Opacity;
        if (opacity != _appliedOpacity)
        {
            _appliedOpacity = opacity;
            _material.SetShaderParameter("opacity", opacity);
        }
    }

    private static Texture2D? ResolveTexture(LumoraEngine? engine, DesktopChatBox? box)
    {
        if (engine == null || box == null || box.IsDestroyed || !box.IsShown)
            return null;

        var input = engine.InputInterface;
        if (input == null || input.IsVRActive)
            return null;

        var capture = box.RenderTextureSource?.Asset;
        if (capture?.Hook is not IGodotTexture hook || !hook.IsValid)
            return null;

        return hook.GodotTexture2D;
    }

    private void Place(DesktopChatBox box)
    {
        var viewport = GetViewport();
        if (viewport == null)
            return;

        // visible rect is in canvas units the window stretch already scales, so a share of its height is the same
        // share of the window at any size
        var window = viewport.GetVisibleRect().Size;
        float design = Lumora.Core.SteamDeckPlatform.IsSteamDeck ? HandheldDesignHeight : DesignHeight;
        float scale = Mathf.Clamp(window.Y / design, 0.3f, 3f) * Lumora.Core.EngineSettings.TextScale;
        var canvas = box.CanvasSize;
        float available = Mathf.Max(1f, window.Y * (1f - Lumora.Core.Input.KeyboardLift.Share));
        scale = Mathf.Min(scale, Mathf.Min(window.X / (canvas.x + Margin * 2f), available / (canvas.y + Margin * 2f)));
        var size = new Vector2(canvas.x * scale, canvas.y * scale);
        // raised over a phone keyboard, the reported rect below moves with it so the pointer follows
        var position = new Vector2(Margin * scale, window.Y - Margin * scale - size.Y - Lumora.Core.Input.KeyboardLift.Share * window.Y);
        if (_view.Size != size)
            _view.Size = size;
        if (_view.Position != position)
            _view.Position = position;
        // the cursor ray finds the box by its window position, see ChatBoxPortal
        if (window.X > 0f && window.Y > 0f)
            box.SetScreenRect(position.X / window.X, position.Y / window.Y, size.X / window.X, size.Y / window.Y);
    }
}
