// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// a world's vignette, film grain and colour fringes over the eye's view. quads just past the near clip on the eyes'
// layer like PostProcessingEffect's, so reflections, portals, cameras and probes never see them, but drawn last of the
// world's see-through things: glass, particles and the room's own panels get them, the dash, userspace panels, lasers
// and hands land on top untouched. the fringes read the view's copy and lay on only the difference, so see-through
// things drawn before them still show. one quad per effect, each only while it does something - xlinka
internal static class ScreenEffectQuads
{
    // world content reaches priority 111 with sorting offsets up to about 10000, userspace panels sit at 111 from 20000
    // up, see UserspaceRenderBands
    private const int Priority = 111;
    private const float FirstSort = 15000f;
    // twice the near clip away and this many times that distance out each way, as PostProcessingEffectHook does
    private const float Reach = 8f;

    private const string Modes = "unshaded, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled";

    // the eye's own centre of view, off the middle of the picture in most headsets
    private const string Centre = @"
vec2 view_centre(mat4 projection) {
	vec4 axis = projection * vec4(0.0, 0.0, -1.0, 1.0);
	return axis.xy / axis.w * 0.5 + 0.5;
}
";

    // red pulled outward and blue inward from the centre of view. the add pass lays on what the shifted colour has over
    // the view, the take pass takes off what it lacks, so nothing the view's copy missed gets painted over
    private const string Fringe = @"
uniform sampler2D screen_tex : hint_screen_texture, filter_linear, repeat_disable;
uniform float spread = 0.0;
uniform float side = 1.0;
" + Centre + @"
void fragment() {
	vec2 shift = (SCREEN_UV - view_centre(PROJECTION_MATRIX)) * spread;
	vec3 here = texture(screen_tex, SCREEN_UV).rgb;
	float red = texture(screen_tex, SCREEN_UV - shift).r;
	float blue = texture(screen_tex, SCREEN_UV + shift).b;
	ALBEDO = max(vec3(red - here.r, 0.0, blue - here.b) * side, vec3(0.0));
	ALPHA = 1.0;
}
";

    // multiplied into the view. both eyes get the same speckle at the same spot so it sits flat on the view
    private const string Grain = @"
uniform float amount = 0.0;
uniform float speck = 1.0;
uniform bool colored = false;

uint mix_bits(uint x) {
	x ^= x >> 16u;
	x *= 2146121005u;
	x ^= x >> 15u;
	x *= 2221713035u;
	x ^= x >> 16u;
	return x;
}

float speckle(uvec2 cell, uint frame, uint channel) {
	uint h = mix_bits(cell.x + mix_bits(cell.y + mix_bits(frame * 3u + channel)));
	return float(h) / 4294967295.0 * 2.0 - 1.0;
}

void fragment() {
	uvec2 cell = uvec2(FRAGCOORD.xy / max(speck, 1.0));
	// a new speckle 24 times a second, film running through a gate
	uint frame = uint(TIME * 24.0);
	float grey = speckle(cell, frame, 0u);
	vec3 noise = colored ? vec3(grey, speckle(cell, frame, 1u), speckle(cell, frame, 2u)) : vec3(grey);
	ALBEDO = vec3(1.0) + noise * amount * 0.5;
	ALPHA = 1.0;
}
";

    // the shade from the corners. its distance is 0 in the middle of the view and 1 in a corner, squarer as the
    // roundness drops. a mask picture crosses over from the shape by how far it has faded in
    private const string Shade = @"
uniform vec3 shade_color = vec3(0.0);
uniform float reach = 0.0;
uniform float softness = 0.4;
uniform float roundness = 1.0;
uniform bool rounded = false;
uniform vec2 middle = vec2(0.5);
uniform sampler2D mask : hint_default_white, filter_linear, repeat_disable;
uniform float masked = 0.0;
uniform float opacity = 1.0;
" + Centre + @"
void fragment() {
	vec2 p = (SCREEN_UV - view_centre(PROJECTION_MATRIX) - (middle - 0.5)) * 2.0;
	if (rounded) {
		p.x *= VIEWPORT_SIZE.x / VIEWPORT_SIZE.y;
	}
	float n = mix(6.0, 2.0, roundness);
	vec2 a = pow(abs(p), vec2(n));
	float r = pow((a.x + a.y) * 0.5, 1.0 / n);
	float start = 1.0 - reach;
	float shape = reach > 0.0 ? smoothstep(start, start + max(softness, 0.001), r) : 0.0;
	vec4 picture = texture(mask, SCREEN_UV);
	float shade = mix(shape, (1.0 - picture.r * picture.a) * opacity, masked);
	ALBEDO = shade_color;
	ALPHA = clamp(shade, 0.0, 1.0);
}
";

    private sealed class Quad
    {
        public readonly MeshInstance3D Node;
        public readonly ShaderMaterial Material;

        public Quad(Node3D holder, QuadMesh mesh, string name, string blend, string body, float sort)
        {
            Material = new ShaderMaterial
            {
                Shader = new Shader { Code = "shader_type spatial;\nrender_mode " + blend + ", " + Modes + ";\n" + body },
                RenderPriority = Priority,
            };
            Node = new MeshInstance3D
            {
                Name = name,
                Mesh = mesh,
                MaterialOverride = Material,
                SortingOffset = sort,
                Layers = (uint)Helpers.RenderHelper.EYES_ONLY_LAYER,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                GIMode = GeometryInstance3D.GIModeEnum.Disabled,
                IgnoreOcclusionCulling = true,
                Visible = false,
            };
            holder.AddChild(Node);
        }

        public void Show(bool on)
        {
            if (Node.Visible != on)
                Node.Visible = on;
        }
    }

    private static Node3D? _holder;
    private static QuadMesh? _mesh;
    private static Quad? _fringeAdd;
    private static Quad? _fringeTake;
    private static Quad? _grain;
    private static Quad? _shade;
    // what each material was last handed, a parameter write every frame uploads it again
    private static float? _fringeSent;
    private static SkyEnvironment.WorldGrade? _grainSent;
    private static SkyEnvironment.WorldGrade? _shadeSent;

    public static void Tend(SkyEnvironment.WorldGrade? grade, Camera3D? camera)
    {
        var look = grade.GetValueOrDefault();
        bool shade = grade != null && (look.VignetteReach > 0.0001f
            || (look.VignetteMask != null && look.VignetteMasked * look.VignetteOpacity > 0.0001f));
        bool grain = grade != null && look.GrainAmount > 0.0001f;
        // over a see-through view, passthrough in a headset, the fringe passes would write its alpha and cover it
        bool fringe = grade != null && look.Aberration > 0.0001f && camera?.GetViewport() is { TransparentBg: false };
        if (camera == null || !(shade || grain || fringe))
        {
            Hide();
            return;
        }
        if (!Ensure(camera))
            return;

        float distance = System.MathF.Max(camera.Near, 0.0001f) * 2f;
        float span = distance * Reach;
        if (camera.Projection == Camera3D.ProjectionType.Orthogonal)
            span = System.MathF.Max(span, camera.Size * 2f);
        // the view ignores a scaled camera, so the quads have to as well or a small avatar puts them inside the near clip
        var place = camera.GlobalTransform.Orthonormalized()
            * new Transform3D(Basis.FromScale(new Vector3(span, span, 1f)), new Vector3(0f, 0f, -distance));
        if (_holder!.GlobalTransform != place)
            _holder.GlobalTransform = place;

        if (fringe)
            SendFringe(look.Aberration);
        if (grain)
            SendGrain(look);
        if (shade)
            SendShade(look);
        _fringeAdd!.Show(fringe);
        _fringeTake!.Show(fringe);
        _grain!.Show(grain);
        _shade!.Show(shade);
    }

    private static bool Ensure(Camera3D camera)
    {
        if (_holder != null && GodotObject.IsInstanceValid(_holder) && _holder.IsInsideTree())
            return true;
        var root = camera.GetTree()?.Root;
        if (root == null)
            return false;
        _mesh ??= new QuadMesh { Size = new Vector2(2f, 2f) };
        _holder = new Node3D { Name = "ScreenEffects" };
        root.AddChild(_holder);
        // fringes first so the grain and shade land on the fringed view, the shade last so its colour stays clean
        _fringeAdd = new Quad(_holder, _mesh, "Fringe", "blend_add", Fringe, FirstSort);
        _fringeTake = new Quad(_holder, _mesh, "FringeTake", "blend_sub", Fringe, FirstSort + 1f);
        _fringeTake.Material.SetShaderParameter("side", -1f);
        _grain = new Quad(_holder, _mesh, "Grain", "blend_mul", Grain, FirstSort + 2f);
        _shade = new Quad(_holder, _mesh, "Vignette", "blend_mix", Shade, FirstSort + 3f);
        _fringeSent = null;
        _grainSent = null;
        _shadeSent = null;
        return true;
    }

    private static void SendFringe(float aberration)
    {
        if (_fringeSent == aberration)
            return;
        // at 1 red and blue each move about 1.5% of the view at its edge, where the offset from the centre is about half
        float spread = aberration * 0.03f;
        _fringeAdd!.Material.SetShaderParameter("spread", spread);
        _fringeTake!.Material.SetShaderParameter("spread", spread);
        _fringeSent = aberration;
    }

    private static void SendGrain(in SkyEnvironment.WorldGrade look)
    {
        var material = _grain!.Material;
        var sent = _grainSent;
        if (sent?.GrainAmount != look.GrainAmount)
            material.SetShaderParameter("amount", look.GrainAmount);
        if (sent?.GrainSize != look.GrainSize)
            material.SetShaderParameter("speck", look.GrainSize);
        if (sent?.GrainColored != look.GrainColored)
            material.SetShaderParameter("colored", look.GrainColored);
        _grainSent = look;
    }

    private static void SendShade(in SkyEnvironment.WorldGrade look)
    {
        var material = _shade!.Material;
        var sent = _shadeSent;
        if (sent?.VignetteColor != look.VignetteColor)
            material.SetShaderParameter("shade_color", look.VignetteColor);
        if (sent?.VignetteReach != look.VignetteReach)
            material.SetShaderParameter("reach", look.VignetteReach);
        if (sent?.VignetteSoftness != look.VignetteSoftness)
            material.SetShaderParameter("softness", look.VignetteSoftness);
        if (sent?.VignetteRoundness != look.VignetteRoundness)
            material.SetShaderParameter("roundness", look.VignetteRoundness);
        if (sent?.VignetteRounded != look.VignetteRounded)
            material.SetShaderParameter("rounded", look.VignetteRounded);
        if (sent?.VignetteCenter != look.VignetteCenter)
            material.SetShaderParameter("middle", look.VignetteCenter);
        if (sent == null || !ReferenceEquals(sent.Value.VignetteMask, look.VignetteMask))
            material.SetShaderParameter("mask", look.VignetteMask!);
        // a mask still loading shades nothing, the shape stays as it is
        float masked = look.VignetteMask != null ? look.VignetteMasked : 0f;
        float? sentMasked = sent is { } before ? (before.VignetteMask != null ? before.VignetteMasked : 0f) : null;
        if (sentMasked != masked)
            material.SetShaderParameter("masked", masked);
        if (sent?.VignetteOpacity != look.VignetteOpacity)
            material.SetShaderParameter("opacity", look.VignetteOpacity);
        _shadeSent = look;
    }

    private static void Hide()
    {
        if (_holder == null || !GodotObject.IsInstanceValid(_holder))
            return;
        _fringeAdd?.Show(false);
        _fringeTake?.Show(false);
        _grain?.Show(false);
        _shade?.Show(false);
    }
}
