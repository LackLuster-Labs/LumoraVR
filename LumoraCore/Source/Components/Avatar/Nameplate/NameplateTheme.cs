// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed class NameplateTheme : Component
{
    public const string ThemeSlotName = "Nameplate Theme";

    private const string FallbackFontPath = "res://Assets/Fonts/FiraCode/FiraCode-SemiBold.ttf";
    private const string IconRoot = "res://Assets/Textures/Icons/";
    private const string IconSlotPrefix = "Icon ";

    // THE PLATE PALETTE
    // DashTheme stores linear and vertex colours reach the shader untouched, tokens go on mesh corners as written
    // only a material tint goes through DashTheme.MeshTint because source_color linearises, cheers godot
    // no screen blur behind a plate, a room of twenty users would pay twenty blur passes -xlinka
    public static readonly color PlateFill =
        new color(DashTheme.Panel.r, DashTheme.Panel.g, DashTheme.Panel.b, 0.68f);

    // the dash hairline is 6% white because it sits on an opaque dark panel. a plate ring has the room behind it so
    // it needs more alpha or its not a line at all -xlinka
    public static readonly color PlateEdge =
        new color(DashTheme.OutlineStrong.r, DashTheme.OutlineStrong.g, DashTheme.OutlineStrong.b, 0.22f);

    public static readonly color PlateHoverFill =
        new color(DashTheme.SurfaceHover.r, DashTheme.SurfaceHover.g, DashTheme.SurfaceHover.b, 0.86f);
    public static readonly color PlateHoverEdge =
        new color(DashTheme.Accent.r, DashTheme.Accent.g, DashTheme.Accent.b, 0.75f);

    public static readonly color ChipFill = DashTheme.Field;
    public static readonly color ChipInk = DashTheme.TextDim;
    public static readonly color NameInk = DashTheme.Text;

    public static readonly color GuestInk = DashTheme.TextDim;

    public static readonly color SupporterAccent = new color(0.96f, 0.38f, 0.55f, 1f).ToLinear();

    // platform staff, cool ring carrying the moving light plus the light crossing the name. tinted not white since
    // most names already are white
    public static readonly color StaffRim = new color(0.36f, 0.84f, 0.92f, 0.95f).ToLinear();
    public static readonly colorHDR StaffGlint = new colorHDR(0.3f, 0.86f, 1f, 1f);

    // staff tab under the plate, the rings cyan lit up, word in the body navy
    public static readonly color StaffTabFill = new color(0.45f, 0.9f, 0.98f, 1f).ToLinear();
    public static readonly color StaffTabInk = new color(0.03f, 0.06f, 0.16f, 1f).ToLinear();

    private const string StaffRimShader = "res://Shaders/Nameplate_StaffRim.gdshader";
    private const string StaffPanelShader = "res://Shaders/Nameplate_StaffPanel.gdshader";
    private const string StaffAccentShader = "res://Shaders/Nameplate_StaffAccent.gdshader";
    private const string FlowRimShader = "res://Shaders/Nameplate_FlowRim.gdshader";
    private const string FlowAccentShader = "res://Shaders/Nameplate_FlowAccent.gdshader";
    // the profile picture's circle, cover fit and frame sheet on the card so a moving picture costs nothing per frame
    public const string PictureShader = "res://Shaders/Nameplate_Picture.gdshader";
    // a bare badge icon with its soft dark halo, the quad runs BadgeSpan times the icon so the halo has room
    private const string BadgeShader = "res://Shaders/Nameplate_Badge.gdshader";
    public const float BadgeSpan = 1.4f;
    // the december snow round a plate, flakes and frost both in the shader, one quad per plate wearing it
    public const string SnowShader = "res://Shaders/Nameplate_Snow.gdshader";

    // faint not a black keyline, the plate does most of the contrast and the ring only matters where the plate has
    // faded out from under the name
    public static readonly color NameOutline = new color(0f, 0f, 0f, 0.6f);

    public static readonly color Accent = DashTheme.Accent;

    public FontProvider? Font { get; private set; }
    public UnlitMaterial? PlateMaterial { get; private set; }

    private readonly Dictionary<string, CustomShaderMaterial> _iconMaterials = new();
    private CustomShaderMaterial? _staffRim;
    private CustomShaderMaterial? _staffAccent;
    private CustomShaderMaterial? _staffPanel;
    private CustomShaderMaterial? _flowRim;
    private readonly Dictionary<string, TitledSet> _titled = new();
    private CustomShaderMaterial? _flowAccent;

    // staff and tiers the accounts service marks animated get a moving ring and accent bar
    public CustomShaderMaterial? StaffRimMaterial => Shared(ref _staffRim, "Staff Rim", StaffRimShader);
    public CustomShaderMaterial? StaffAccentMaterial => Shared(ref _staffAccent, "Staff Accent", StaffAccentShader);
    public CustomShaderMaterial? StaffPanelMaterial => Shared(ref _staffPanel, "Staff Panel", StaffPanelShader);
    public readonly record struct TitledSet(CustomShaderMaterial? Rim, CustomShaderMaterial? Panel, CustomShaderMaterial? Accent);

    // the staff shaders in a titles colours, one set per pair of titles a room shows, nothing new to compile
    public TitledSet Titled(string first, string? second)
    {
        string key = second == null ? first : first + "+" + second;
        if (_titled.TryGetValue(key, out var made) && made.Rim is { IsDestroyed: false })
            return made;
        var paint = StaffTitleLook.Of(first);
        var deep = second != null ? StaffTitleLook.Of(second).Hue : paint.Deep;
        CustomShaderMaterial? rim = null, panel = null, accent = null;
        Tinted(ref rim, "Rim " + key, StaffRimShader, ("tail_color", paint.Tail), ("deep_color", deep));
        Tinted(ref panel, "Panel " + key, StaffPanelShader, ("top_color", paint.Top), ("bottom_color", paint.Bottom),
            ("edge_color", paint.Tail), ("sheen_color", paint.Tail));
        Tinted(ref accent, "Accent " + key, StaffAccentShader, ("glint_color", paint.Sheen));
        return _titled[key] = new TitledSet(rim, panel, accent);
    }

    public CustomShaderMaterial? FlowRimMaterial => Shared(ref _flowRim, "Flow Rim", FlowRimShader);
    public CustomShaderMaterial? FlowAccentMaterial => Shared(ref _flowAccent, "Flow Accent", FlowAccentShader);

    // set before the shader arrives, the parse keeps a value already under the uniforms name
    private CustomShaderMaterial? Tinted(ref CustomShaderMaterial? material, string name, string shader, params (string Name, float4 Value)[] colours)
    {
        if (material != null && !material.IsDestroyed)
            return material;
        var made = Shared(ref material, name, shader);
        if (made == null)
            return null;
        foreach (var (uniform, value) in colours)
        {
            var param = made.Parameters.Add();
            param.Name.Value = uniform;
            param.Type.Value = ShaderUniformType.Vec4;
            param.IsColor.Value = true;
            param.Value.Value = value;
        }
        return made;
    }

    private CustomShaderMaterial? Shared(ref CustomShaderMaterial? material, string name, string shader)
    {
        if (material != null && !material.IsDestroyed)
            return material;
        if (Slot == null || Slot.IsDestroyed)
            return null;
        material = Slot.AddSlot(name).AttachComponent<CustomShaderMaterial>();
        material.ShaderPath.Value = shader;
        material.BlendMode.Value = BlendMode.Alpha;
        material.Culling.Value = Culling.None;
        return material;
    }

    public override void OnStart()
    {
        base.OnStart();
        Build();
    }

    private void Build()
    {
        if (Slot == null || Font != null)
            return;

        var fontSlot = Slot.AddSlot("Font");
        Font = fontSlot.AttachComponent<FontProvider>();
        // text with no font renders fuck all, a headless run or a template spawning a user root has no dash -xlinka
        Font.URL.Value = DashTheme.FontSemibold;
        var registered = ImportPanel.ResolveFontUrl(World);
        if (registered != null && registered != DashTheme.FontSemibold)
            Font.FallbackURLs.Add(registered);
        Font.FallbackURLs.Add(new Uri(FallbackFontPath));

        var materialSlot = Slot.AddSlot("Plate");
        PlateMaterial = materialSlot.AttachComponent<UnlitMaterial>();
        PlateMaterial.BaseColor.Value = colorHDR.White;
        PlateMaterial.UseVertexColor.Value = true;
        PlateMaterial.BlendMode.Value = BlendMode.Alpha;
        PlateMaterial.Culling.Value = Culling.None;
    }

    // one material and texture per ICON KIND per world, twenty muted users draw off one mute texture
    // NO material colour, badge ink rides icon mesh vertex colours so badges sharing an icon cant fight a tint -xlinka
    // no chip under it any more, the shader lays the soft halo that keeps a bare icon readable
    public CustomShaderMaterial? IconMaterial(string icon)
    {
        if (Slot == null || Slot.IsDestroyed || string.IsNullOrEmpty(icon))
            return null;

        if (_iconMaterials.TryGetValue(icon, out var cached) && cached != null && !cached.IsDestroyed)
            return cached;

        var slot = Slot.AddSlot(IconSlotPrefix + icon);
        Uri url;
        try
        {
            url = new Uri(IconRoot + icon + ".svg");
        }
        catch (UriFormatException)
        {
            slot.Destroy();
            return null;
        }

        var provider = slot.AttachComponent<ImageProvider>();
        // mips now there is no chip, a bare icon a few pixels wide across a room has to average not sparkle
        provider.GenerateMipmaps.Value = true;
        provider.URL.Value = url;

        var material = slot.AttachComponent<CustomShaderMaterial>();
        material.ShaderPath.Value = BadgeShader;
        material.BlendMode.Value = BlendMode.Alpha;
        material.Culling.Value = Culling.None;
        var art = material.Parameters.Add();
        art.Name.Value = "icon";
        art.Type.Value = ShaderUniformType.Texture2D;
        art.Texture.Target = provider;

        _iconMaterials[icon] = material;
        return material;
    }

    // find-or-build on a local slot under the world root. every peer builds its own, nothing replicates or saves
    public static NameplateTheme? For(World? world)
    {
        var root = world?.RootSlot;
        if (root == null || root.IsDestroyed)
            return null;

        var slot = root.FindChild(ThemeSlotName, recursive: false);
        var theme = slot?.GetComponent<NameplateTheme>();
        if (theme != null && !theme.IsDestroyed)
            return theme;

        slot?.Destroy();
        slot = root.AddLocalSlot(ThemeSlotName);
        slot.Persistent.Value = false;
        theme = slot.AttachComponent<NameplateTheme>();
        // OnStart gets deferred a tick and the first plate needs the font the moment its built
        theme.Build();
        return theme;
    }
}
