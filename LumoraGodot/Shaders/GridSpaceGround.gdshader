shader_type spatial;

// uniform names are the GridSpaceGroundMaterial fields in snake_case
// palette tint goes through emission with no ambient or specular
render_mode cull_back, diffuse_lambert, specular_disabled, ambient_light_disabled;

// SURFACE
uniform vec4 base_near_color : source_color = vec4(0.110, 0.120, 0.145, 1.0);
uniform vec4 base_far_color : source_color = vec4(0.090, 0.100, 0.125, 1.0);
// self_lit scales the emission carrying the palette, light_response scales how much directional light (and so shadow
// contrast) goes on top
uniform float self_lit : hint_range(0.0, 2.0) = 1.0;
uniform float light_response : hint_range(0.0, 4.0) = 1.0;

// GRID
// world-space XZ by default so the grid is anchored to the world origin and independent of mesh UV scale, UV mode is
// for meshes that aren't a floor
uniform bool world_space_grid = true;
uniform vec2 grid_offset = vec2(0.0);
uniform float minor_scale : hint_range(0.1, 10.0) = 1.0;
uniform float major_scale : hint_range(1.0, 100.0) = 5.0;
uniform vec4 minor_line_color : source_color = vec4(0.200, 0.215, 0.250, 1.0);
uniform vec4 major_line_color : source_color = vec4(0.330, 0.370, 0.460, 1.0);
// widths and softness in screen pixels, constant at every distance
uniform float minor_line_width : hint_range(0.5, 4.0) = 1.0;
uniform float major_line_width : hint_range(0.5, 6.0) = 1.5;
uniform float line_softness : hint_range(0.25, 2.0) = 1.0;
// a level fades out per axis once its cell is under this many pixels across (gone at half that). minor fades first,
// major lasts major_scale/minor_scale times further
uniform float minor_fade_pixels : hint_range(2.0, 40.0) = 10.0;
uniform float major_fade_pixels : hint_range(2.0, 40.0) = 8.0;

// DEPTH
// grazing-angle lift in place of a specular lobe
uniform vec4 sheen_color : source_color = vec4(0.55, 0.62, 0.75, 1.0);
uniform float sheen_strength : hint_range(0.0, 1.0) = 0.05;
uniform float sheen_power : hint_range(1.0, 8.0) = 3.0;
// distance haze. set horizon_color to the sky's horizon so the floor's far edge dissolves into it
uniform vec4 horizon_color : source_color = vec4(0.5, 0.5, 0.5, 1.0);
uniform float horizon_start : hint_range(0.0, 500.0) = 12.0;
uniform float horizon_end : hint_range(1.0, 1000.0) = 90.0;

varying vec2 grid_uv;

void vertex()
{
    vec3 world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    grid_uv = (world_space_grid ? world_pos.xz : UV) + grid_offset;
}

vec2 grid_profile_area(vec2 distance, vec2 half_width, vec2 softness)
{
    vec2 t = clamp((distance - half_width) / softness, vec2(0.0), vec2(1.0));
    return min(distance, half_width) + softness * (t - t * t * t + 0.5 * t * t * t * t);
}

vec2 grid_integral(vec2 coord, vec2 half_width, vec2 softness)
{
    vec2 cell = floor(coord + 0.5);
    vec2 local = coord - cell;
    vec2 area = 2.0 * grid_profile_area(vec2(0.5), half_width, softness);
    return cell * area + sign(local) * grid_profile_area(abs(local), half_width, softness);
}

float grid_level(vec2 coord, vec2 fragment_pixels, float width_px, float soft_px, float fade_px)
{
    vec2 dx = abs(dFdx(coord));
    vec2 dy = abs(dFdy(coord));
    // foveation spreads neighbouring invocations across several pixels - xlinka
    // per real pixel and summed like fwidth, so a full rate pixel draws the line it did before foveation was handled.
    // the thinner profile left flat screen lines faint and broken in the distance - xlinka
    vec2 deriv = max(dx / fragment_pixels.x + dy / fragment_pixels.y, vec2(0.000001));
    vec2 dist = abs(fract(coord + 0.5) - 0.5);
    vec2 half_w = min(width_px * 0.5 * deriv, vec2(0.5));
    vec2 soft = soft_px * deriv;
    vec2 line = vec2(1.0) - smoothstep(half_w, half_w + soft, dist);
    if (fragment_pixels.x > 1.0001 || fragment_pixels.y > 1.0001)
    {
        // averages coverage over the coarse block, a point sample loses thin lines - xlinka
        vec2 span = max(dx + dy, vec2(0.000001));
        vec2 center = fract(coord + 0.5) - 0.5;
        vec2 coverage = (grid_integral(center + span * 0.5, half_w, soft)
            - grid_integral(center - span * 0.5, half_w, soft)) / span;
        line = mix(line, clamp(coverage, vec2(0.0), vec2(1.0)), step(deriv * 1.0001, span));
    }
    vec2 cell_px = vec2(1.0) / deriv;
    vec2 vis = smoothstep(vec2(fade_px * 0.5), vec2(fade_px), cell_px);
    line *= vis;
    return max(line.x, line.y);
}

void fragment()
{
    float cam_dist = length(VERTEX);
    float haze_end = max(horizon_end, horizon_start + 0.01);
    float haze = smoothstep(horizon_start, haze_end, cam_dist);
    float depth_t = smoothstep(0.0, haze_end, cam_dist);

    vec2 fragment_pixels = max(abs(vec2(dFdx(FRAGCOORD.x), dFdy(FRAGCOORD.y))), vec2(1.0));
    float minor = grid_level(grid_uv / minor_scale, fragment_pixels, minor_line_width, line_softness, minor_fade_pixels);
    float major = grid_level(grid_uv / major_scale, fragment_pixels, major_line_width, line_softness, major_fade_pixels);

    vec3 surface = mix(base_near_color.rgb, base_far_color.rgb, depth_t);
    surface = mix(surface, minor_line_color.rgb, minor);
    surface = mix(surface, major_line_color.rgb, major);

    float ndv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float sheen = pow(1.0 - ndv, sheen_power) * sheen_strength;
    vec3 lit = surface * self_lit + sheen_color.rgb * sheen;

    // haze takes the light response down with it, a fully hazed floor is atmosphere and atmosphere shows no shadow -xlinka
    ALBEDO = surface * light_response * (1.0 - haze);
    EMISSION = mix(lit, horizon_color.rgb, haze);
    ROUGHNESS = 1.0;
    METALLIC = 0.0;
    SPECULAR = 0.0;
}
