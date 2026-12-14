// ParticleShaderSource selects blend/depth modes and at most one of PR_OPAQUE/PR_CUTOUT/PR_MULTIPLY/PR_PREMUL; alpha/additive need none.
// UV.x=size in node units (0 hides), UV.y=HDR color divisor, UV2.x=frame/count.

// without a texture 0 soft dot, 1 disc, 2 square
uniform int point_shape = 0;

// HDR, not a source colour
uniform vec4 tint = vec4(1.0);

uniform bool use_texture = false;
uniform sampler2D particle_texture : source_color, hint_default_white, filter_linear_mipmap, repeat_disable;

// x columns, y rows, z frame count, w 1 when the frames are read
uniform vec4 flipbook_sheet = vec4(1.0, 1.0, 1.0, 0.0);

// tiles a frames blend partner wraps within, a rows last tile crossfades back to that rows first. 0 = the whole
// sheet, which every material that never sets it gets
uniform float flipbook_span = 0.0;

// Bounds are view-height fractions; 0 disables them. Use absolute projection Y scale and head depth for stereo agreement.
uniform float min_screen = 0.0;
uniform float max_screen = 0.0;

varying flat float pr_frame;
varying flat float pr_bright;

void vertex() {
    pr_frame = UV2.x * max(flipbook_sheet.z, 1.0);
    pr_bright = max(UV.y, 1.0);
    vec4 view_position = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
    if (UV.x <= 0.0) {
        // past the right edge of clip space so the point gets dropped before its rasterised
        POSITION = vec4(2.0, 2.0, 0.5, 1.0);
        POINT_SIZE = 1.0;
    } else {
        POSITION = PROJECTION_MATRIX * view_position;
        float node_scale = (length(MODEL_MATRIX[0].xyz) + length(MODEL_MATRIX[1].xyz) + length(MODEL_MATRIX[2].xyz)) / 3.0;
        bool ortho = PROJECTION_MATRIX[3][3] > 0.5;
        float size = UV.x * node_scale;
        float focal = abs(PROJECTION_MATRIX[1][1]) * 0.5;
        float screen = size * focal / (ortho ? 1.0 : max(-view_position.z, 0.0001));
        if (min_screen > 0.0 || max_screen > 0.0) {
            vec3 from_head = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - MAIN_CAM_INV_VIEW_MATRIX[3].xyz;
            float at_head = size * focal / (ortho ? 1.0 : max(-dot(from_head, MAIN_CAM_INV_VIEW_MATRIX[2].xyz), 0.0001));
            float held = at_head;
            if (min_screen > 0.0) {
                held = max(held, min_screen);
            }
            if (max_screen > 0.0) {
                held = min(held, max_screen);
            }
            screen *= held / max(at_head, 0.0000000001);
        }
        POINT_SIZE = max(screen * VIEWPORT_SIZE.y, 1.0);
    }
}

float point_mask(vec2 coord) {
    vec2 p = coord * 2.0 - 1.0;
    float r = length(p);
    if (point_shape == 0) {
        float t = clamp(1.0 - r * r, 0.0, 1.0);
        return t * t;
    }
    if (point_shape == 1) {
        return 1.0 - smoothstep(0.85, 1.0, r);
    }
    return 1.0;
}

// Crossfade both frames to avoid stepped animation strobing in a headset.
vec4 sample_point(vec2 uv, float frame) {
    if (flipbook_sheet.w < 0.5) {
        return texture(particle_texture, uv);
    }
    float columns = max(flipbook_sheet.x, 1.0);
    float rows = max(flipbook_sheet.y, 1.0);
    float count = max(flipbook_sheet.z, 1.0);
    vec2 tile = vec2(1.0 / columns, 1.0 / rows);
    float wrapped = mod(frame, count);
    float first = floor(wrapped);
    float blend = wrapped - first;
    float span = flipbook_span > 0.5 ? flipbook_span : count;
    float second = first - mod(first, span) + mod(mod(first, span) + 1.0, span);
    vec2 offset_a = vec2(mod(first, columns), floor(first / columns)) * tile;
    vec2 offset_b = vec2(mod(second, columns), floor(second / columns)) * tile;
    return mix(texture(particle_texture, uv * tile + offset_a), texture(particle_texture, uv * tile + offset_b), blend);
}

void fragment() {
    vec4 tex;
    if (use_texture) {
        tex = sample_point(POINT_COORD, pr_frame);
    } else {
        float mask = point_mask(POINT_COORD);
#ifdef PR_PREMUL
        tex = vec4(mask);
#else
        tex = vec4(1.0, 1.0, 1.0, mask);
#endif
    }

    vec3 rgb = COLOR.rgb * pr_bright * tint.rgb * tex.rgb;
    float alpha = COLOR.a * tint.a * tex.a;

#if defined(PR_OPAQUE)
    ALBEDO = rgb;
#elif defined(PR_CUTOUT)
    ALBEDO = rgb;
    ALPHA = alpha;
    ALPHA_SCISSOR_THRESHOLD = 0.5;
#elif defined(PR_MULTIPLY)
    rgb = mix(vec3(1.0), rgb, clamp(alpha, 0.0, 1.0));
    ALBEDO = rgb;
    ALPHA = alpha;
#elif defined(PR_PREMUL)
    ALBEDO = rgb * COLOR.a * tint.a;
    ALPHA = alpha;
#else
    ALBEDO = rgb;
    ALPHA = alpha;
#endif
}
