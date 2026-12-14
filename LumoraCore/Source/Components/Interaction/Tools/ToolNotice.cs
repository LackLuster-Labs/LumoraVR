// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Helio.UI;
using LumoraMeshes = Lumora.Core.Components.Meshes;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Hidden")]
public sealed class ToolNotice : Component
{
    private const string SlotName = "Tool Notice";
    private const float Width = 0.46f;
    private const float LineHeight = 0.024f;
    private const float Pad = 0.022f;
    private const float StripeWidth = 0.008f;
    private const float Radius = 0.016f;
    private const float TitleSize = 0.019f;
    private const float BodySize = 0.015f;
    private const int LineChars = 46;
    private const float Linger = 5f;
    private const float Fold = 0.3f;
    private const float BelowEyes = 0.14f;
    private const float Ahead = 0.85f;

    private const int PanelOrder = UserspaceRenderBands.Notice;
    private const int StripeOrder = PanelOrder + 1;
    private const int InkOrder = PanelOrder + 2;

    private static readonly color PanelColor = DashTheme.Panel;

    private readonly List<TextRenderer> _unlifted = new();
    private float _age;
    private float _linger = Linger;

    // world thread only
    public static void Refused(World? world, string? toolName)
    {
        if (world?.RootSlot == null || world.IsDestroyed || world.LocalUser == null)
            return;
        string what = string.IsNullOrWhiteSpace(toolName) ? InteractionLocale.ThatTool.Resolve() : toolName!;
        var mode = world.Mode;
        string title, text;
        if (!world.AllowsWorldEditing)
        {
            title = InteractionLocale.ToolsOffIn(DashTheme.ModeLabel(mode)).Resolve();
            text = (mode == WorldMode.Event ? InteractionLocale.EventPutAway(what) : InteractionLocale.SocialPutAway(what)).Resolve();
        }
        else
        {
            title = InteractionLocale.NotYourRole.Resolve();
            text = InteractionLocale.RolePutAway(what).Resolve();
        }
        Show(world, title, text, DashTheme.ModeTint(mode));
    }

    // same card for non-tool refusals (mostly protected items). world thread only
    public static void Say(World? world, string title, string text) => Say(world, title, text, DashTheme.Warning);

    // own stripe colour, for notices that aren't refusals
    public static void Say(World? world, string title, string text, color accent)
    {
        if (world?.RootSlot == null || world.IsDestroyed || world.LocalUser == null)
            return;
        Show(world, title, text, accent);
    }

    // a notice with more to read, or one the player cannot click away, stays up longer - xlinka
    public static void Say(World? world, string title, string text, color accent, float linger)
    {
        if (world?.RootSlot == null || world.IsDestroyed || world.LocalUser == null)
            return;
        Show(world, title, text, accent, linger);
    }

    private static void Show(World world, string title, string text, color accent, float linger = Linger)
    {
        foreach (var old in world.RootSlot.LocalChildren)
        {
            if (old.Name.Value == SlotName && old.GetComponent<ToolNotice>() != null && !old.IsDestroyed)
            {
                old.Destroy();
                break;
            }
        }
        var slot = world.RootSlot.AddLocalSlot(SlotName);
        slot.Persistent.Value = false;
        slot.GlobalPosition = Where(world);
        var notice = slot.AttachComponent<ToolNotice>();
        notice._linger = linger > Linger ? linger : Linger;
        notice.Compose(title, text, accent);
    }

    private static float3 Where(World world)
    {
        var root = world.LocalUser?.Root;
        float3 eye = root?.HeadSlot != null ? root.HeadPosition : new float3(0f, 1.6f, 0f);
        float3 ahead = root?.HeadSlot != null ? root.HeadRotation * float3.Backward : float3.Backward;
        return eye + ahead * Ahead - float3.Up * BelowEyes;
    }

    private void Compose(string title, string text, color accent)
    {
        var theme = NameplateTheme.For(World);
        Slot.AttachComponent<FaceLocalUser>();

        var lines = Wrap(text, LineChars);
        float height = Pad * 2f + TitleSize * 1.4f + lines.Count * LineHeight;
        float top = height * 0.5f - Pad;
        float left = -Width * 0.5f + Pad + StripeWidth;

        AddQuad("Panel", new float2(Width, height), new float3(0f, 0f, -0.002f), PanelColor, Radius, theme, PanelOrder);
        AddQuad("Stripe", new float2(StripeWidth, height - Radius * 2f), new float3(-Width * 0.5f + StripeWidth * 1.5f, 0f, -0.001f),
            accent, StripeWidth * 0.5f, theme, StripeOrder);

        AddText("Title", title, new float3(left, top - TitleSize * 0.6f, 0f), TitleSize, accent, theme);
        AddText("Body", string.Join("\n", lines), new float3(left, top - TitleSize * 1.4f - LineHeight * 0.5f, 0f), BodySize, DashTheme.Text, theme)
            .VerticalAlign.Value = TextVerticalAlignment.Top;
    }

    private void AddQuad(string name, in float2 size, in float3 at, in color tint, float radius, NameplateTheme? theme, int order)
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
        renderer.SetOverlayOrder(order, depthTest: false);
    }

    private TextRenderer AddText(string name, string content, in float3 at, float size, in color ink, NameplateTheme? theme)
    {
        var slot = Slot.AddSlot(name);
        slot.LocalPosition.Value = at;
        var label = slot.AttachComponent<TextRenderer>();
        if (theme?.Font != null)
            label.Font.Target = theme.Font;
        label.Size.Value = size;
        label.Color.Value = ink;
        label.HorizontalAlign.Value = TextHorizontalAlignment.Left;
        label.VerticalAlign.Value = TextVerticalAlignment.Middle;
        label.Text.Value = content;
        _unlifted.Add(label);
        return label;
    }

    // text renderer builds its mesh slot on start, lift each label once it exists
    private void LiftLabels()
    {
        for (int i = _unlifted.Count - 1; i >= 0; i--)
        {
            var label = _unlifted[i];
            var renderer = label.IsDestroyed ? null : label.Slot.FindChild("TextRenderer")?.GetComponent<MeshRenderer>();
            if (renderer == null && !label.IsDestroyed)
                continue;
            renderer?.SetOverlayOrder(InkOrder, depthTest: false);
            _unlifted.RemoveAt(i);
        }
    }

    private static List<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        foreach (var word in text.Split(' '))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                lines.Add(line.ToString());
                line.Clear();
            }
            if (line.Length > 0)
                line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0)
            lines.Add(line.ToString());
        return lines;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        LiftLabels();
        _age += delta;
        if (_age < _linger)
            return;
        float left = 1f - (_age - _linger) / Fold;
        if (left <= 0f)
        {
            Slot.Destroy();
            return;
        }
        Slot.LocalScale.Value = new float3(1f, left, 1f);
    }
}
