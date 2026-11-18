uniform float emission_strength : hint_range(0.0, 6.0) = 1.4;

// Flipbook: x=columns, y=rows, z=count, w=bound. w=0 must retain the sheetless appearance of existing saves.
uniform vec4 flipbook_sheet = vec4(1.0, 1.0, 1.0, 0.0);

// tiles a frames blend partner wraps within, a rows last tile crossfades back to that rows first. 0 = the whole
// sheet, which every material that never sets it gets
uniform float flipbook_span = 0.0;

uniform sampler2D flipbook_texture : source_color, hint_default_white, filter_linear;

// Billboard textured particles unless the system supplies rotation; leave sphere fallbacks unmodified.
uniform bool sheet_billboard = false;

// INSTANCE_CUSTOM exists only in vertex(); carry the per-particle frame as a flat varying.
varying flat float sheet_frame;

void vertex() {
    // Store frame/count in 0-1; backends may clamp instance custom data outside that range.
    sheet_frame = INSTANCE_CUSTOM.x * max(flipbook_sheet.z, 1.0);

    if (sheet_billboard) {
        vec3 scale = vec3(
            length(MODEL_MATRIX[0].xyz),
            length(MODEL_MATRIX[1].xyz),
            length(MODEL_MATRIX[2].xyz));
        mat4 model_view = VIEW_MATRIX * MODEL_MATRIX;
        MODELVIEW_MATRIX = mat4(
            vec4(scale.x, 0.0, 0.0, 0.0),
            vec4(0.0, scale.y, 0.0, 0.0),
            vec4(0.0, 0.0, scale.z, 0.0),
            model_view[3]);
    }
}

void fragment() {
    vec3 rgb = COLOR.rgb;
    float alpha = COLOR.a;

    if (flipbook_sheet.w > 0.5) {
        float columns = max(flipbook_sheet.x, 1.0);
        float rows = max(flipbook_sheet.y, 1.0);
        float count = max(flipbook_sheet.z, 1.0);
        vec2 tile = vec2(1.0 / columns, 1.0 / rows);

        float wrapped = mod(sheet_frame, count);
        float first = floor(wrapped);
        float blend = wrapped - first;
        float span = flipbook_span > 0.5 ? flipbook_span : count;
        float second = first - mod(first, span) + mod(mod(first, span) + 1.0, span);

        // row major, first row at the top. V runs down the image in godot so the row scales in with no flip
        vec2 offset_a = vec2(mod(first, columns), floor(first / columns)) * tile;
        vec2 offset_b = vec2(mod(second, columns), floor(second / columns)) * tile;

        // Crossfade both frames to avoid stepped animation strobing in a headset.
        vec4 sheet = mix(
            texture(flipbook_texture, UV * tile + offset_a),
            texture(flipbook_texture, UV * tile + offset_b),
            blend);

        rgb *= sheet.rgb;
        alpha *= sheet.a;
    }

    ALBEDO = rgb;
    EMISSION = rgb * emission_strength;
    ALPHA = alpha;
}
