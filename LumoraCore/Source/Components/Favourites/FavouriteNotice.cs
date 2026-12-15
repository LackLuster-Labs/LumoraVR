// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Helio.UI;
using LumoraMeshes = Lumora.Core.Components.Meshes;

namespace Lumora.Core.Components;

[ComponentCategory("Hidden")]
public sealed class FavouriteNotice : Component
{
    private const float Width = 0.46f;
    private const float LineHeight = 0.024f;
    private const float Pad = 0.022f;
    private const float StripeWidth = 0.008f;
    private const float Radius = 0.016f;
    private const float TitleSize = 0.019f;
    private const float BodySize = 0.015f;
    private const int LineChars = 46;
    private const float Linger = 6f;
    private const float Fold = 0.3f;
    private const float BelowEyes = 0.18f;
    private const float Ahead = 0.85f;
    private const float StripeLit = 0.013f;
    private const float Ease = 0.12f;
    private const float PillHeight = 0.03f;
    private const float PillGap = 0.01f;
    private const float PillPad = 0.016f;
    private const float PillText = 0.015f;
    private const float Depth = 0.006f;

    private static readonly color PanelColor = DashTheme.Panel.WithAlpha(0.95f);
    private static readonly color PanelLit = DashTheme.SurfaceHover.WithAlpha(0.97f);
    private static readonly color Pink = DashTheme.IconPink;

    public readonly record struct Pill(string Label, color Fill, color HoverFill, color Ink, Action Press);

    private float _age;
    private bool _shrunk;
    private Action? _open;
    private Pill? _pill;
    private Pill? _other;
    private NoticeTouch? _card;
    private NoticeTouch? _pillTouch;
    private NoticeTouch? _otherTouch;
    private LumoraMeshes.RoundedQuadMesh? _panel;
    private LumoraMeshes.RoundedQuadMesh? _stripe;
    private LumoraMeshes.RoundedQuadMesh? _pillFace;
    private LumoraMeshes.RoundedQuadMesh? _otherFace;
    private float _stripeEdge;
    private float _lit;
    private float _pillLit;
    private float _otherLit;
    private bool _used;
    private string _title = string.Empty;
    private string _text = string.Empty;

    public bool Clickable => _card != null || _pillTouch != null || _otherTouch != null;

    public bool Hovered => !_used && (_card is { Hovered: true } || _pillTouch is { Hovered: true } || _otherTouch is { Hovered: true });

    public static void Show(World? world, Slot? near, string title, string text)
    {
        Logging.Logger.Log($"Favourites: {title}. {text}");
        ShowLocal(world, near, title, text);
    }

    // a negative age keeps the card up that much longer
    internal static void ShowLocal(World? world, Slot? near, string title, string text, Action? open = null, Pill? pill = null,
        float age = 0f, Pill? other = null)
    {
        if (world?.RootSlot == null || world.IsDestroyed || world.LocalUser == null)
            return;
        if (OnScreen)
        {
            DesktopNotices.Post(title, text, open, pill, age, other);
            return;
        }
        var slot = world.RootSlot.AddLocalSlot("Favourite Notice");
        slot.Persistent.Value = false;
        slot.GlobalPosition = Where(world, near);
        var notice = slot.AttachComponent<FavouriteNotice>();
        notice._age = age;
        notice.Compose(title, text, open, pill, other);
    }

    private static bool OnScreen => Engine.Current?.InputInterface is { IsVRActive: false } && Engine.Current.WorldManager?.UserspaceWorld != null;

    private static float3 Where(World world, Slot? near)
    {
        var root = world.LocalUser?.Root;
        float3 eye = root?.HeadSlot != null ? root.HeadPosition : new float3(0f, 1.6f, 0f);
        float3 ahead = root?.HeadSlot != null ? root.HeadRotation * float3.Backward : float3.Backward;
        float3 spot = eye + ahead * Ahead;
        if (near != null && !near.IsDestroyed)
        {
            float3 toward = eye - near.GlobalPosition;
            float distance = toward.Length;
            if (distance > 0.05f)
                spot = near.GlobalPosition + toward / distance * MathF.Min(0.45f, distance * 0.6f);
        }
        return spot - float3.Up * BelowEyes;
    }

    private void Compose(string title, string text, Action? open, Pill? pill, Pill? other)
    {
        var theme = NameplateTheme.For(World);
        Slot.AttachComponent<FaceLocalUser>();
        _open = open;
        _pill = pill;
        _other = pill != null ? other : null;
        _title = title;
        _text = text;

        var lines = Wrap(text, LineChars);
        float pillRow = _pill != null ? PillGap + PillHeight : 0f;
        float height = Pad * 2f + TitleSize * 1.4f + lines.Count * LineHeight + pillRow;
        float top = height * 0.5f - Pad;
        float left = -Width * 0.5f + Pad + StripeWidth;
        _stripeEdge = -Width * 0.5f + StripeWidth;

        var panel = AddQuad("Panel", new float2(Width, height), new float3(0f, 0f, -0.002f), PanelColor, Radius, theme);
        _panel = panel.GetComponent<LumoraMeshes.RoundedQuadMesh>();
        var stripe = AddQuad("Stripe", new float2(StripeWidth, height - Radius * 2f), new float3(_stripeEdge + StripeWidth * 0.5f, 0f, -0.001f),
            Pink, StripeWidth * 0.5f, theme);
        _stripe = stripe.GetComponent<LumoraMeshes.RoundedQuadMesh>();

        AddText("Title", title, new float3(left, top - TitleSize * 0.6f, 0f), TitleSize, Pink, theme);
        var body = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0)
                body.Append('\n');
            body.Append(lines[i]);
        }
        AddText("Body", body.ToString(), new float3(left, top - TitleSize * 1.4f - LineHeight * 0.5f, 0f), BodySize, DashTheme.Text, theme)
            .VerticalAlign.Value = TextVerticalAlignment.Top;

        if (_open != null)
            _card = Target(panel, new float2(Width, height), 0f, null);
        if (_pill is not { } wanted)
            return;
        float y = -height * 0.5f + Pad + PillHeight * 0.5f;
        float edge = Width * 0.5f - Pad;
        (_pillFace, _pillTouch) = AddPill("Pill", wanted, y, ref edge, theme);
        edge -= PillGap;
        if (_other is { } second)
            (_otherFace, _otherTouch) = AddPill("OtherPill", second, y, ref edge, theme);
    }

    // edge goes in as this pills right edge and comes out as its left edge
    private (LumoraMeshes.RoundedQuadMesh?, NoticeTouch) AddPill(string name, in Pill pill, float y, ref float edge, NameplateTheme? theme)
    {
        float width = System.Math.Clamp(Ems(pill.Label) * PillText + PillPad * 2f, 0.07f, 0.2f);
        var at = new float3(edge - width * 0.5f, y, -0.001f);
        edge -= width;
        var face = AddQuad(name, new float2(width, PillHeight), at, pill.Fill, PillHeight * 0.5f, theme);
        var label = AddText(name + "Label", pill.Label, new float3(at.x, at.y, 0f), PillText, pill.Ink, theme);
        label.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        return (face.GetComponent<LumoraMeshes.RoundedQuadMesh>(), Target(face, new float2(width, PillHeight), Depth * 0.5f, pill.Label));
    }

    private static NoticeTouch Target(Slot slot, in float2 size, float forward, string? label)
    {
        var box = slot.AttachComponent<BoxCollider>();
        box.Type.Value = ColliderType.Trigger;
        box.Size.Value = new float3(size.x, size.y, Depth);
        box.Offset.Value = new float3(0f, 0f, forward);
        var touch = slot.AttachComponent<NoticeTouch>();
        touch.Label = label;
        return touch;
    }

    private Slot AddQuad(string name, in float2 size, in float3 at, in color tint, float radius, NameplateTheme? theme)
    {
        var slot = Slot.AddSlot(name);
        slot.LocalPosition.Value = at;
        var mesh = slot.AttachComponent<LumoraMeshes.RoundedQuadMesh>();
        mesh.Size.Value = size;
        mesh.CornerRadius.Value = radius;
        mesh.Color = tint;
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        if (theme?.PlateMaterial != null)
            renderer.Material.Target = theme.PlateMaterial;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        return slot;
    }

    private TextRenderer AddText(string name, string content, in float3 at, float size, in color ink, NameplateTheme? theme)
    {
        var slot = Slot.AddSlot(name);
        slot.LocalPosition.Value = at;
        var text = slot.AttachComponent<TextRenderer>();
        if (theme?.Font != null)
            text.Font.Target = theme.Font;
        text.Size.Value = size;
        text.Color.Value = ink;
        text.HorizontalAlign.Value = TextHorizontalAlignment.Left;
        text.VerticalAlign.Value = TextVerticalAlignment.Middle;
        text.Text.Value = content;
        return text;
    }

    // rough width of a label in font sizes, chinese and korean take a whole one per character
    internal static float Ems(string label)
    {
        float ems = 0f;
        foreach (char c in label)
            ems += c >= 0x1100 ? 1f : 0.6f;
        return ems;
    }

    internal static List<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        int used = 0;
        void End()
        {
            lines.Add(line.ToString());
            line.Clear();
            used = 0;
        }
        foreach (var paragraph in text.Split('\n'))
        {
            foreach (var word in paragraph.Split(' '))
            {
                int size = 0;
                foreach (char c in word)
                    size += Cells(c);
                if (line.Length > 0 && used + 1 + size > width)
                    End();
                if (line.Length > 0)
                {
                    line.Append(' ');
                    used++;
                }
                foreach (char c in word)
                {
                    // chinese has no spaces to wrap at so a line breaks anywhere, just never before closing punctuation
                    if (used > 0 && used + Cells(c) > width && ClosingMarks.IndexOf(c) < 0)
                        End();
                    line.Append(c);
                    used += Cells(c);
                }
            }
            if (line.Length > 0)
                End();
        }
        return lines;
    }

    private const string ClosingMarks = "\u3002\uFF0C\u3001\uFF1A\uFF1B\uFF01\uFF1F\uFF09\u201D.,:;!?)";

    private static int Cells(char c) => c >= 0x1100 ? 2 : 1;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_used && OnScreen)
        {
            _used = true;
            DesktopNotices.Post(_title, _text, _open, _pill, _age, _other);
            Slot.Destroy();
            return;
        }
        if (Clickable)
        {
            TakePress();
            Light(delta);
        }
        if (Hovered)
            _age = MathF.Min(_age, Linger);
        else
            _age += delta;
        if (_age < Linger)
        {
            if (_shrunk)
            {
                Slot.LocalScale.Value = float3.One;
                _shrunk = false;
            }
            return;
        }
        float left = 1f - (_age - Linger) / Fold;
        if (left <= 0f)
        {
            Slot.Destroy();
            return;
        }
        Slot.LocalScale.Value = new float3(1f, left, 1f);
        _shrunk = true;
    }

    private void TakePress()
    {
        // defer actions until we are out of the touch scope - xlinka
        if (_used)
            return;
        Action? run = _pillTouch is { Pressed: true } ? _pill?.Press : _otherTouch is { Pressed: true } ? _other?.Press
            : _card is { Pressed: true } ? _open : null;
        if (run == null)
            return;
        _used = true;
        _age = MathF.Max(_age, Linger);
        foreach (var touch in new[] { _card, _pillTouch, _otherTouch })
        {
            if (touch == null || touch.IsDestroyed)
                continue;
            touch.Enabled.Value = false;
            var box = touch.Slot.GetComponent<BoxCollider>();
            if (box != null)
                box.Enabled.Value = false;
        }
        try
        {
            run();
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Notice: the click threw: {ex.Message}");
        }
    }

    private void Light(float delta)
    {
        float step = delta / Ease;
        float lit = Toward(_lit, !_used && _card is { Hovered: true } ? 1f : 0f, step);
        if (lit != _lit)
        {
            _lit = lit;
            if (_panel is { IsDestroyed: false } panel)
                panel.Color = color.Lerp(PanelColor, PanelLit, lit);
            if (_stripe is { IsDestroyed: false } stripe)
            {
                float width = StripeWidth + (StripeLit - StripeWidth) * lit;
                stripe.Size.Value = new float2(width, stripe.Size.Value.y);
                stripe.CornerRadius.Value = width * 0.5f;
                var at = stripe.Slot.LocalPosition.Value;
                stripe.Slot.LocalPosition.Value = new float3(_stripeEdge + width * 0.5f, at.y, at.z);
            }
        }
        LightPill(_pill, _pillFace, _pillTouch, ref _pillLit, step);
        LightPill(_other, _otherFace, _otherTouch, ref _otherLit, step);
    }

    private void LightPill(in Pill? wanted, LumoraMeshes.RoundedQuadMesh? face, NoticeTouch? touch, ref float shown, float step)
    {
        if (wanted is not { } pill || face is not { IsDestroyed: false })
            return;
        float lit = Toward(shown, !_used && touch is { Hovered: true } ? 1f : 0f, step);
        if (lit == shown)
            return;
        shown = lit;
        face.Color = color.Lerp(pill.Fill, pill.HoverFill, lit);
    }

    private static float Toward(float from, float to, float step)
        => from < to ? MathF.Min(to, from + step) : MathF.Max(to, from - step);
}
