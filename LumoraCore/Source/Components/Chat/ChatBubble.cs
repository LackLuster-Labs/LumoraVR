// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Chat;

[ComponentCategory("Hidden")]
// after the plate is put for the frame, or it rides last frames plate -xlinka
[DefaultUpdateOrder(3100)]
public sealed class ChatBubble : Component
{
    public const string RootSlotName = "Chat Bubble";

    // THE SHAPE, metres at bubble scale 1
    private const float TextSize = 0.042f;
    private const float MaxTextWidth = 0.46f;
    private const int MaxLines = 4;
    private const float PadX = 0.026f;
    private const float PadY = 0.02f;
    private const float CornerRadius = 0.03f;
    private const float RimWidth = 0.0018f;
    private const float DotSize = 0.0135f;
    private const float DotPitch = 0.024f;
    private const float DotRowHeight = 0.024f;
    private const float DotBounce = 0.0075f;
    private const float DotRate = 1.25f;
    private const float DotStagger = 0.16f;
    private const float TrailNear = 0.018f;
    private const float TrailFar = 0.011f;
    private const float TrailGap = 0.005f;
    private const float PanelDepth = -0.004f;
    private const float InkDepth = -0.002f;

    // beside the plate on the viewers right, bottom on the plates bottom, near edge this far off the plates side,
    // room for the tail
    // metres at bubble scale 1 -xlinka
    private const float SideGap = 0.04f;
    // no plate up = bottom this far over the top of the head, that top no lower than this over the eyes. metres at
    // user scale 1 -xlinka
    private const float Lift = 0.03f;
    private const float EyesToCrown = 0.12f;

    // grows past GrowFrom up to MaxGrow, stops drawing at ViewDistance
    private const float GrowFrom = 3f;
    private const float MaxGrow = 2f;
    private const float ViewDistance = 25f;

    // how long a line stays up, base plus per char, capped at HoldMax
    private const float HoldBase = 3.5f;
    private const float HoldPerChar = 0.055f;
    private const float HoldMax = 12f;
    private const float FadeSeconds = 0.6f;
    private const float PopSeconds = 0.14f;
    private const float PopFrom = 0.82f;

    // dots outlive the typing flag this long. the flag drops as the line is sent but the line can lag behind on send
    // pacing
    // without this the bloody bubble blinks out and pops back in with the line
    private const float TypingGrace = 0.7f;

    private static readonly color Fill = new color(DashTheme.Panel.r, DashTheme.Panel.g, DashTheme.Panel.b, 0.86f);
    private static readonly color Ink = NameplateTheme.NameInk;
    private static readonly color DotInk = DashTheme.TextDim;

    private User? _user;
    private WorldChat? _chat;
    private NameplateTheme? _theme;
    private readonly TextShaper _shaper = new();

    private Slot? _visual;
    private RenderLayerOverride? _layer;
    private RoundedQuadMesh? _body;
    private RoundedQuadRingMesh? _rim;
    private TextRenderer? _label;
    private TextMaterial? _labelStyle;
    private readonly RoundedQuadMesh?[] _dots = new RoundedQuadMesh?[3];
    private readonly Slot?[] _dotSlots = new Slot?[3];
    private readonly RoundedQuadMesh?[] _trail = new RoundedQuadMesh?[2];
    private readonly Slot?[] _trailSlots = new Slot?[2];

    private WorldChatLine? _shown;
    private double _shownAt;
    private double _typingUntil;
    private float _hold;
    private string _wrapped = string.Empty;
    private float2 _estimate;
    private int _wrappedFor = -1;
    private bool _visible;
    private double _poppedAt;
    private float _appliedAlpha = -1f;
    private float2 _laidOutFor = new float2(-1f, -1f);
    private bool _laidOutDots;
    private float2 _size;

    public bool IsShowing => _visible;
    public bool ShowsDots => _visible && _dotSlots[0] is { IsDestroyed: false } dot && dot.ActiveSelf.Value;
    public string ShownText => _visible && _label != null && !_label.IsDestroyed && _label.Slot.ActiveSelf.Value ? _label.Text.Value ?? string.Empty : string.Empty;
    public Slot? Visual => _visual;
    public User? Owner => _user;

    // this user's bubble, null until one is made
    public static ChatBubble? Of(User? user)
    {
        var root = user?.Root?.Slot;
        if (root == null || root.IsDestroyed)
            return null;
        foreach (var child in root.Children)
        {
            if (child.GetComponent<AvatarEquipManager>() == null)
                continue;
            foreach (var inner in child.LocalChildren)
            {
                if (inner.GetComponent<ChatBubble>() is { IsDestroyed: false } found)
                    return found;
            }
        }
        return null;
    }

    public bool Crosses(in float3 origin, in float3 direction, out float distance)
    {
        distance = 0f;
        var visual = _visual;
        if (!_visible || visual == null || visual.IsDestroyed || _size.x <= 0f || _size.y <= 0f)
            return false;
        var from = visual.GlobalPointToLocal(origin);
        var along = visual.GlobalPointToLocal(origin + direction) - from;
        if (System.MathF.Abs(along.z) < 1e-6f)
            return false;
        float t = -from.z / along.z;
        if (t <= 0f)
            return false;
        var hit = from + along * t;
        if (System.MathF.Abs(hit.x) > _size.x * 0.5f || System.MathF.Abs(hit.y) > _size.y * 0.5f)
            return false;
        distance = (visual.LocalPointToGlobal(hit) - origin).Length;
        return true;
    }

    // one per user root, beside the name plate
    public static ChatBubble? Ensure(AvatarEquipManager manager)
    {
        var slot = manager?.Slot;
        if (slot == null || slot.IsDestroyed || manager!.World == null || manager.World.IsUserspace)
            return null;

        // a local slot under a synced one is filed with the bloody local children, under a local one with the rest
        foreach (var child in slot.LocalChildren)
        {
            if (child.GetComponent<ChatBubble>() is { IsDestroyed: false } found)
                return found;
        }
        foreach (var child in slot.Children)
        {
            if (child.IsLocalElement && child.GetComponent<ChatBubble>() is { IsDestroyed: false } found)
                return found;
        }

        var root = slot.AddLocalSlot(RootSlotName);
        root.Persistent.Value = false;
        root.GetOrAttachComponent<ImmutableComponent>();
        return root.AttachComponent<ChatBubble>();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var world = World;
        if (Slot == null || world == null)
            return;

        var root = Slot.ActiveUserRoot;
        _user = root?.ActiveUser;
        if (root == null || root.IsDestroyed || _user == null || _user.IsDestroyed)
        {
            SetVisible(false);
            return;
        }

        _chat ??= WorldChat.For(world);
        double now = world.Time.TotalTime;

        var latest = _chat?.LatestFor(_user);
        if (latest != null && !ReferenceEquals(latest, _shown))
        {
            _shown = latest;
            _shownAt = now;
            _hold = System.Math.Min(HoldMax, HoldBase + HoldPerChar * latest.Text.Length);
            _typingUntil = 0.0;
            _wrappedFor = -1;
        }

        float age = (float)(now - _shownAt);
        bool line = _shown != null && age < _hold + FadeSeconds;
        if (_user.ChatTyping.Value)
            _typingUntil = now + TypingGrace;
        bool typing = now < _typingUntil;
        var head = root.HeadSlot;
        var view = AvatarViewLod.Look(root.Slot);
        bool want = EngineSettings.ShowChatBubbles && !_user.IsBlockedByMe && (line || typing)
            && head != null && !head.IsDestroyed && head.IsActive && view.Distance <= ViewDistance + 2f;
        if (!want)
        {
            SetVisible(false);
            return;
        }
        if (_visible && view.Level == AvatarViewLod.Level.Hidden && !view.RunsThisFrame(world.Time.UpdateIndex))
            return;

        if (!Build())
            return;
        if (!_visible)
        {
            _poppedAt = now;
            SetVisible(true);
        }

        if (line && _wrappedFor != _shown!.Seq)
            Rewrap();
        if (line && _wrappedFor >= 0 && FontGeneration() != _fontGeneration)
            Rewrap();

        bool showText = line;
        bool showDots = typing;
        if (_label != null && !_label.IsDestroyed && _label.Slot.ActiveSelf.Value != showText)
        {
            _label.Slot.ActiveSelf.Value = showText;
            _laidOutFor = new float2(-1f, -1f);
        }
        for (int i = 0; i < _dotSlots.Length; i++)
        {
            var dot = _dotSlots[i];
            if (dot != null && !dot.IsDestroyed && dot.ActiveSelf.Value != showDots)
                dot.ActiveSelf.Value = showDots;
        }

        Layout(showText, showDots);
        float alpha = typing ? 1f : 1f - System.Math.Clamp((age - _hold) / FadeSeconds, 0f, 1f);
        ApplyAlpha(alpha);
        if (showDots)
            BounceDots(now);
        int band = root.IsLocalUserRoot && !UserInputState.FocusedExternalCameraActive
            ? RenderLayerOverride.OwnNameplateLayer : RenderLayerOverride.NameplateLayer;
        if (_layer != null && !_layer.IsDestroyed && _layer.Layer.Value != band)
            _layer.Layer.Value = band;
        Place(root, head!, now);
    }

    // BUILDING

    private bool Build()
    {
        if (_visual != null && !_visual.IsDestroyed)
            return true;
        _theme ??= NameplateTheme.For(World);
        if (_theme == null || _theme.PlateMaterial == null)
            return false;

        var visual = Slot.AddLocalSlot("Bubble");
        visual.Persistent.Value = false;
        visual.ActiveSelf.Value = false;
        _layer = visual.AttachComponent<RenderLayerOverride>();
        _layer.Layer.Value = RenderLayerOverride.NameplateLayer;
        _visual = visual;

        var rimSlot = visual.AddSlot("Rim");
        rimSlot.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _rim = rimSlot.AttachComponent<RoundedQuadRingMesh>();
        _rim.RimWidth.Value = RimWidth;
        _rim.Color = NameplateTheme.PlateEdge;
        AttachRenderer(rimSlot, _rim);

        var bodySlot = visual.AddSlot("Body");
        bodySlot.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _body = bodySlot.AttachComponent<RoundedQuadMesh>();
        _body.Color = Fill;
        AttachRenderer(bodySlot, _body);

        for (int i = 0; i < _trail.Length; i++)
        {
            var bead = visual.AddSlot("Trail");
            bead.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
            var mesh = bead.AttachComponent<RoundedQuadMesh>();
            float size = i == 0 ? TrailNear : TrailFar;
            mesh.Size.Value = new float2(size, size);
            mesh.CornerRadius.Value = size * 0.5f;
            mesh.Color = Fill;
            AttachRenderer(bead, mesh);
            _trail[i] = mesh;
            _trailSlots[i] = bead;
        }

        for (int i = 0; i < _dots.Length; i++)
        {
            var dot = visual.AddSlot("Dot");
            var mesh = dot.AttachComponent<RoundedQuadMesh>();
            mesh.Size.Value = new float2(DotSize, DotSize);
            mesh.CornerRadius.Value = DotSize * 0.5f;
            mesh.Color = DotInk;
            // draw after the glass, or the glass sorts over from some angles
            AttachRenderer(dot, mesh).SortingOrder.Value = 1;
            dot.ActiveSelf.Value = false;
            _dots[i] = mesh;
            _dotSlots[i] = dot;
        }

        var labelSlot = visual.AddSlot("Text");
        _label = labelSlot.AttachComponent<TextRenderer>();
        if (_theme.Font != null)
            _label.Font.Target = _theme.Font;
        _label.Size.Value = TextSize;
        _label.HorizontalAlign.Value = TextHorizontalAlignment.Left;
        _label.VerticalAlign.Value = TextVerticalAlignment.Top;
        _label.Color.Value = Ink;
        _label.MaxViewDistance.Value = ViewDistance;
        // alpha blend not clip, a clipped letter vanishes halfway through the fade instead of fading with the glass under it
        _labelStyle = labelSlot.AttachComponent<TextMaterial>();
        _labelStyle.UseAlphaCutoff.Value = false;
        _labelStyle.BlendMode.Value = BlendMode.Alpha;
        _labelStyle.Culling.Value = Culling.None;
        _labelStyle.OutlineWidth.Value = 0f;
        _label.Style.Target = _labelStyle;
        labelSlot.ActiveSelf.Value = false;

        _laidOutFor = new float2(-1f, -1f);
        _appliedAlpha = -1f;
        return true;
    }

    private static MeshRenderer AttachRenderer(Slot slot, ProceduralMesh mesh, NameplateTheme theme)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = theme.PlateMaterial!;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        renderer.MaxViewDistance = ViewDistance;
        renderer.ViewDistanceFadeMargin = TextRenderer.ViewDistanceFadeMargin;
        renderer.MarkChangeDirty();
        return renderer;
    }

    private MeshRenderer AttachRenderer(Slot slot, ProceduralMesh mesh) => AttachRenderer(slot, mesh, _theme!);

    private void SetVisible(bool visible)
    {
        if (_visible == visible)
            return;
        _visible = visible;
        if (_visual != null && !_visual.IsDestroyed)
            _visual.ActiveSelf.Value = visible;
        if (!visible)
            _laidOutFor = new float2(-1f, -1f);
    }

    // TEXT

    private int _fontGeneration = -1;

    private int FontGeneration() => _theme?.Font?.Asset?.CacheGeneration ?? -1;

    // wrapped here, the bloody text renderer only breaks on explicit breaks
    private void Rewrap()
    {
        if (_shown == null || _label == null || _label.IsDestroyed)
            return;
        var font = _theme?.Font?.Asset;
        _fontGeneration = FontGeneration();
        _wrapped = ChatText.Wrap(_shaper, font, ChatText.Clean(_shown.Text), TextSize, MaxTextWidth, MaxLines,
            out float width, out int lines);
        float lineHeight = font != null && font.IsValid ? font.GetLineHeight(TextSize) : TextSize * 1.25f;
        _estimate = new float2(width, lines * lineHeight);
        if (!string.Equals(_label.Text.Value, _wrapped, StringComparison.Ordinal))
            _label.Text.Value = _wrapped;
        _wrappedFor = _shown.Seq;
        _laidOutFor = new float2(-1f, -1f);
    }

    // LAYOUT

    private void Layout(bool showText, bool showDots)
    {
        if (_body == null || _body.IsDestroyed || _rim == null || _rim.IsDestroyed)
            return;

        var text = float2.Zero;
        if (showText && _label != null && !_label.IsDestroyed)
        {
            text = _label.RenderedSize;
            if (text.x <= 0f || text.y <= 0f)
                text = _estimate;
        }

        var signature = new float2(text.x + (showDots ? 1000f : 0f), text.y + (showText ? 1000f : 0f));
        if ((signature - _laidOutFor).LengthSquared < 1e-10f && showDots == _laidOutDots)
            return;
        _laidOutFor = signature;
        _laidOutDots = showDots;

        float dotsWidth = DotPitch * 2f + DotSize;
        float contentWidth = System.MathF.Max(showText ? text.x : 0f, showDots ? dotsWidth : 0f);
        float contentHeight = (showText ? text.y : 0f) + (showDots ? DotRowHeight : 0f);
        float width = contentWidth + PadX * 2f;
        float height = System.MathF.Max(contentHeight + PadY * 2f, DotRowHeight + PadY * 2f);
        _size = new float2(width, height);

        float radius = System.MathF.Min(CornerRadius, height * 0.5f);
        _body.Size.Value = _size;
        _body.CornerRadius.Value = radius;
        _rim.Size.Value = _size;
        _rim.CornerRadius.Value = radius;

        float left = -width * 0.5f + PadX;
        float top = height * 0.5f - PadY;
        if (showText && _label != null && !_label.IsDestroyed)
            _label.Slot.LocalPosition.Value = new float3(left, top, 0f);

        float dotsY = -height * 0.5f + PadY + DotRowHeight * 0.5f;
        float dotsX = showText ? left + DotSize * 0.5f : -DotPitch;
        for (int i = 0; i < _dotSlots.Length; i++)
        {
            var dot = _dotSlots[i];
            if (dot != null && !dot.IsDestroyed)
                dot.LocalPosition.Value = new float3(dotsX + i * DotPitch, dotsY, InkDepth);
        }
        _dotsBaseY = dotsY;

        // two beads off the lower corner, toward the plate
        float inset = radius * (1f - 1f / System.MathF.Sqrt(2f));
        var corner = new float2(-width * 0.5f + inset, -height * 0.5f + inset);
        var toward = new float2(-1f, 0f);
        float along = TrailGap + TrailNear * 0.5f;
        for (int i = 0; i < _trailSlots.Length; i++)
        {
            var bead = _trailSlots[i];
            if (bead != null && !bead.IsDestroyed)
                bead.LocalPosition.Value = new float3(corner.x + toward.x * along, corner.y + toward.y * along, PanelDepth);
            along += (i == 0 ? TrailNear : TrailFar) * 0.5f + TrailGap + TrailFar * 0.5f;
        }
    }

    private float _dotsBaseY;

    // dots hop in turn off the world clock, up and down in the first half of the beat, rest for the second, each one
    // a little behind the last
    private void BounceDots(double now)
    {
        for (int i = 0; i < _dotSlots.Length; i++)
        {
            var dot = _dotSlots[i];
            if (dot == null || dot.IsDestroyed)
                continue;
            double beat = now * DotRate - i * DotStagger;
            float phase = (float)(beat - System.Math.Floor(beat));
            float hop = phase < 0.5f ? System.MathF.Sin(phase * 2f * System.MathF.PI) : 0f;
            var position = dot.LocalPosition.Value;
            float y = _dotsBaseY + hop * DotBounce;
            if (position.y != y)
                dot.LocalPosition.Value = new float3(position.x, y, position.z);
        }
    }

    // alpha goes on the corners and ink, quantised fine enough to read as a fade and coarse enough that a held bubble
    // re-meshes nothing
    private void ApplyAlpha(float alpha)
    {
        alpha = System.MathF.Round(System.Math.Clamp(alpha, 0f, 1f) * 48f) / 48f;
        if (alpha == _appliedAlpha)
            return;
        _appliedAlpha = alpha;
        if (_body != null && !_body.IsDestroyed)
            _body.Color = Fill.WithAlpha(Fill.a * alpha);
        if (_rim != null && !_rim.IsDestroyed)
            _rim.Color = NameplateTheme.PlateEdge.WithAlpha(NameplateTheme.PlateEdge.a * alpha);
        foreach (var bead in _trail)
        {
            if (bead != null && !bead.IsDestroyed)
                bead.Color = Fill.WithAlpha(Fill.a * alpha);
        }
        foreach (var dot in _dots)
        {
            if (dot != null && !dot.IsDestroyed)
                dot.Color = DotInk.WithAlpha(alpha);
        }
        if (_label != null && !_label.IsDestroyed)
            _label.Color.Value = Ink.WithAlpha(alpha);
    }

    // PLACEMENT

    private NameplateManager? _plates;

    // plate this rides, the one under the same equip slot
    private NameplateManager? Plates()
    {
        if (_plates is { IsDestroyed: false })
            return _plates;
        _plates = Slot?.Parent?.FindChild(NameplateManager.RootSlotName)?.GetComponent<NameplateManager>();
        return _plates;
    }

    // not off the head bones middle, that sits inside big and tall heads. beside the plate it takes the plates
    // turn, size and side edge, bottom on the plates
    // no plate up, it clears the real top of the head -xlinka
    private void Place(UserRoot root, Slot head, double now)
    {
        var visual = _visual;
        var parent = visual?.Parent;
        if (visual == null || visual.IsDestroyed || parent == null)
            return;
        if (!TryViewpoint(World, out var viewer))
            return;

        floatQ rotation;
        float3 corner;
        float size;
        var plates = Plates();
        var plate = plates?.PlateSlot;
        var face = plates?.FaceSize ?? float2.Zero;
        if (plate != null && !plate.IsDestroyed && plate.IsActive && face.x > 0f && face.y > 0f)
        {
            rotation = plate.GlobalRotation;
            size = System.MathF.Max(0.01f, System.MathF.Abs(plate.GlobalScale.x));
            corner = plate.GlobalPosition + rotation * new float3(face.x * 0.5f * size, -face.y * 0.5f * size, 0f);
        }
        else
        {
            var bone = root.GetRegisteredComponent<AvatarEquipManager>()?.AvatarHead is { IsDestroyed: false } avatarHead ? avatarHead : head;
            var anchor = bone.GlobalPosition;
            var toViewer = viewer - anchor;
            toViewer.y = 0f;
            if (toViewer.LengthSquared < 1e-6f)
            {
                toViewer = head.GlobalRotation * float3.Backward;
                toViewer.y = 0f;
                if (toViewer.LengthSquared < 1e-6f)
                    toViewer = float3.Backward;
            }
            // +Z at the viewer, +X is the viewer's right
            rotation = floatQ.AxisAngle(float3.Up, System.MathF.Atan2(toViewer.x, toViewer.z));
            size = System.MathF.Max(0.05f, root.GlobalScale);
            float top = plate?.GetComponent<AboveUserHead>() is { IsDestroyed: false } reader ? reader.HeadTopOf(bone) : anchor.y;
            top = System.MathF.Max(top, head.GlobalPosition.y + EyesToCrown * size);
            corner = new float3(anchor.x, top + Lift * size, anchor.z);
            // With a visible plate its global scale already includes the viewer's preference.
            size *= EngineSettings.TextScale;
        }

        float distance = (viewer - corner).Length;
        float grow = System.Math.Clamp(distance / GrowFrom, 1f, MaxGrow);
        float pop = (float)System.Math.Clamp((now - _poppedAt) / PopSeconds, 0.0, 1.0);
        float scale = size * grow * (PopFrom + (1f - PopFrom) * (1f - (1f - pop) * (1f - pop)));

        var right = rotation * float3.Right;
        var up = rotation * float3.Up;
        var near = corner + right * (SideGap * scale);
        var center = near + right * (_size.x * 0.5f * scale) + up * (_size.y * 0.5f * scale);

        float parentScale = parent.GlobalScale.x;
        if (System.MathF.Abs(parentScale) < 1e-6f)
            parentScale = 1f;

        // remote root isnt writable here but these are local slots so bypass the gate, same as a nameplate billboard
        using var bypass = World.DataModelPermissions?.EnterSystemBypass();
        visual.GlobalPosition = center;
        visual.GlobalRotation = rotation;
        var local = float3.One * (scale / parentScale);
        if (!visual.LocalScale.Value.Equals(local))
            visual.LocalScale.Value = local;
    }

    // local render viewpoint, free or orbit camera when one is up, else the users head
    private static bool TryViewpoint(World world, out float3 point)
    {
        var input = Engine.Current?.InputInterface;
        if (input != null && world.Focus == World.WorldFocus.Focused && UserInputState.FocusedExternalCameraActive)
        {
            point = input.DesktopCameraPosition;
            return true;
        }
        var head = world.LocalUser?.Root?.HeadSlot;
        if (head == null || head.IsDestroyed)
        {
            point = default;
            return false;
        }
        point = head.GlobalPosition;
        return true;
    }
}
