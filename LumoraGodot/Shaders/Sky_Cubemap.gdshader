shader_type sky;


uniform samplerCube sky_cubemap : source_color, filter_linear_mipmap;
uniform float sky_rotation = 0.0;
uniform float sky_exposure : hint_range(0.0, 8.0) = 1.0;
// tint from a 360 sky material, white for a plain cubemap
uniform vec4 sky_tint : source_color = vec4(1.0);

void sky() {
    vec3 dir = normalize(EYEDIR);

    float s = sin(sky_rotation);
    float c = cos(sky_rotation);
    dir = vec3(c * dir.x - s * dir.z, dir.y, s * dir.x + c * dir.z);

    COLOR = texture(sky_cubemap, dir).rgb * sky_tint.rgb * sky_exposure;
}
