// ParticleShaderSource selects PR_MESH (otherwise unit quad), PR_LIT, PR_SOFT and at most one of PR_OPAQUE/PR_CUTOUT/PR_MULTIPLY/PR_PREMUL.
// Alpha/additive need no blend define. INSTANCE_CUSTOM: x=frame/count, y/w=cos/sin roll, z=velocity quad has no stretch direction.
// Keep quad facing identical to ParticleQuadMath.Face.

// 0 basis as packed, 1 face view, 2 face camera, 3 velocity, 4 axis
uniform int align_mode = 0;

// without a texture 0 soft dot, 1 disc, 2 ring, 3 spark, 4 square
uniform int quad_shape = 0;

uniform bool use_texture = false;
uniform sampler2D particle_texture : source_color, hint_default_white, filter_linear_mipmap, repeat_disable;

// x columns, y rows, z frame count, w 1 when the frames are read
uniform vec4 flipbook_sheet = vec4(1.0, 1.0, 1.0, 0.0);

// tiles a frames blend partner wraps within, a rows last tile crossfades back to that rows first. 0 = the whole
// sheet, which every material that never sets it gets
uniform float flipbook_span = 0.0;

uniform float emission = 0.0;
uniform float near_fade = 0.0;

// view height fractions 0 disables each bound take the larger side and scale round the centre before facing
// use abs of projection Y and head depth or the bloody eyes get different sizes - xlinka
uniform float min_screen = 0.0;
uniform float max_screen = 0.0;

#ifdef PR_SOFT
uniform float soft_edge = 0.0;
uniform sampler2D depth_texture : hint_depth_texture, filter_nearest, repeat_disable;
#endif

varying flat float pr_frame;

void vertex() {
    pr_frame = INSTANCE_CUSTOM.x * max(flipbook_sheet.z, 1.0);

    if (min_screen > 0.0 || max_screen > 0.0) {
        float size = max(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz));
        vec3 from_head = MODEL_MATRIX[3].xyz - MAIN_CAM_INV_VIEW_MATRIX[3].xyz;
        float depth = PROJECTION_MATRIX[3][3] > 0.5 ? 1.0 : max(-dot(from_head, MAIN_CAM_INV_VIEW_MATRIX[2].xyz), 0.0001);
        float screen = size * abs(PROJECTION_MATRIX[1][1]) * 0.5 / depth;
        float held = screen;
        if (min_screen > 0.0) {
            held = max(held, min_screen);
        }
        if (max_screen > 0.0) {
            held = min(held, max_screen);
        }
        if (screen > 0.0) {
            VERTEX *= held / screen;
        }
    }

#ifndef PR_MESH
    // faced by the main camera not the eye so in a headset both eyes agree on the shape
    if (align_mode != 0) {
        vec3 center = MODEL_MATRIX[3].xyz;
        vec3 cam_right = MAIN_CAM_INV_VIEW_MATRIX[0].xyz;
        vec3 cam_up = MAIN_CAM_INV_VIEW_MATRIX[1].xyz;
        vec3 cam_back = MAIN_CAM_INV_VIEW_MATRIX[2].xyz;
        vec3 cam_pos = MAIN_CAM_INV_VIEW_MATRIX[3].xyz;
        float width = length(MODEL_MATRIX[0].xyz);
        vec3 x_dir;
        vec3 y_dir;
        vec3 n_axis;
        float height;

        int mode = align_mode;
        if (mode == 3 && INSTANCE_CUSTOM.z > 0.5) {
            mode = 1;
        }

        if (mode == 1 || mode == 2) {
            height = length(MODEL_MATRIX[1].xyz);
            vec3 bx = cam_right;
            vec3 by = cam_up;
            n_axis = cam_back;
            if (mode == 2) {
                vec3 to_camera = cam_pos - center;
                float cam_dist = length(to_camera);
                if (cam_dist > 0.000001) {
                    n_axis = to_camera / cam_dist;
                }
                vec3 side = cross(vec3(0.0, 1.0, 0.0), n_axis);
                float side_length = length(side);
                if (side_length < 0.0001) {
                    side = cam_right - n_axis * dot(cam_right, n_axis);
                    side_length = max(length(side), 0.000001);
                }
                bx = side / side_length;
                by = cross(n_axis, bx);
            }
            float c = INSTANCE_CUSTOM.y;
            float s = INSTANCE_CUSTOM.w;
            x_dir = bx * c + by * s;
            y_dir = by * c - bx * s;
        } else {
            vec3 y_axis = MODEL_MATRIX[1].xyz;
            height = length(y_axis);
            vec3 across = cross(y_axis, cam_pos - center);
            float across_length = length(across);
            if (across_length < 0.000001) {
                across = cross(y_axis, cam_back);
                across_length = length(across);
            }
            if (across_length < 0.000001) {
                across = cam_right;
                across_length = 1.0;
            }
            x_dir = across / across_length;
            y_dir = cam_up;
            if (height > 0.0000000001) {
                y_dir = y_axis / height;
            }
            n_axis = cross(x_dir, y_dir);
        }

        MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
            vec4(x_dir * width, 0.0),
            vec4(y_dir * height, 0.0),
            vec4(n_axis, 0.0),
            vec4(center, 1.0));
        MODELVIEW_NORMAL_MATRIX = mat3(VIEW_MATRIX) * mat3(x_dir, y_dir, n_axis);
    }
#endif
}

#ifndef PR_MESH
float shape_mask(vec2 uv) {
    vec2 p = uv * 2.0 - 1.0;
    float r = length(p);
    if (quad_shape == 0) {
        float t = clamp(1.0 - r * r, 0.0, 1.0);
        return t * t;
    }
    if (quad_shape == 1) {
        return 1.0 - smoothstep(0.9, 1.0, r);
    }
    if (quad_shape == 2) {
        return 1.0 - smoothstep(0.1, 0.2, abs(r - 0.75));
    }
    if (quad_shape == 3) {
        vec2 a = abs(p);
        float rays = max(max(0.0, 1.0 - a.y * 9.0) * (1.0 - a.x), max(0.0, 1.0 - a.x * 9.0) * (1.0 - a.y));
        float core = clamp(1.0 - r * 2.5, 0.0, 1.0);
        return clamp(max(rays, core * core), 0.0, 1.0);
    }
    return 1.0;
}
#endif

// Crossfade both frames to avoid stepped animation strobing in a headset.
vec4 sample_particle(vec2 uv, float frame) {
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
    vec4 tex = vec4(1.0);
    if (use_texture) {
        tex = sample_particle(UV, pr_frame);
    }
#ifndef PR_MESH
    else {
        float mask = shape_mask(UV);
#ifdef PR_PREMUL
        tex = vec4(mask);
#else
        tex = vec4(1.0, 1.0, 1.0, mask);
#endif
    }
#endif

    vec3 rgb = COLOR.rgb * tex.rgb;
    float alpha = COLOR.a * tex.a;

#if !defined(PR_OPAQUE) && !defined(PR_CUTOUT)
    float fade = 1.0;
    if (near_fade > 0.0) {
        fade *= smoothstep(0.0, near_fade, -VERTEX.z);
    }
#ifdef PR_SOFT
    if (soft_edge > 0.0) {
        float scene_depth = texture(depth_texture, SCREEN_UV).r;
        // opengl keeps depth 0 to 1 in the texture but runs clip z -1 to 1, vulkan runs both 0 to 1
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
        vec4 scene_view = INV_PROJECTION_MATRIX * vec4(vec3(SCREEN_UV, scene_depth) * 2.0 - 1.0, 1.0);
#else
        vec4 scene_view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, scene_depth, 1.0);
#endif
        float scene_distance = -scene_view.z / scene_view.w;
        fade *= clamp((scene_distance + VERTEX.z) / soft_edge, 0.0, 1.0);
    }
#endif
    alpha *= fade;
#endif

#if defined(PR_OPAQUE)
    ALBEDO = rgb;
#elif defined(PR_CUTOUT)
    ALBEDO = rgb;
    ALPHA = alpha;
    ALPHA_SCISSOR_THRESHOLD = 0.5;
#elif defined(PR_MULTIPLY)
    // alpha means nothing to a multiply, so it pulls the colour toward white instead
    rgb = mix(vec3(1.0), rgb, clamp(alpha, 0.0, 1.0));
    ALBEDO = rgb;
    ALPHA = alpha;
#elif defined(PR_PREMUL)
    rgb = COLOR.rgb * tex.rgb * COLOR.a * fade;
    ALBEDO = rgb;
    ALPHA = alpha;
#else
    ALBEDO = rgb;
    ALPHA = alpha;
#endif

#ifdef PR_LIT
    EMISSION = rgb * emission;
#ifdef PR_MESH
    ROUGHNESS = 0.8;
#endif
#endif
}
