// UV point from centre, UV2 start, sweep (radians), UV3 inner, outer radius, UV4 outline, corner rounding
// outline is outline_tint alone, a vertex tangent cant carry a colour since its direction is packed for the GPU -xlinka

#ifdef DEPTH_OFFSET
#include "res://Shaders/DepthOffset.gdshaderinc"
#endif

uniform vec4 fill_tint : source_color = vec4(1.0);
uniform vec4 outline_tint : source_color = vec4(1.0);
uniform vec4 overlay_tint : source_color = vec4(1.0, 1.0, 1.0, 0.73);

uniform bool rect_clip = false;
uniform vec4 rect = vec4(0.0);
uniform int color_mask = 15;

#ifdef SEGMENT_OVERLAY
uniform sampler2D scene_depth : hint_depth_texture, filter_nearest;
#endif

const float SEGMENT_PI = 3.14159265;
const float SEGMENT_TAU = 6.28318531;

varying vec2 segment_uv;
varying vec2 segment_angles;
varying vec4 segment_extent;
varying vec2 segment_local;

void vertex() {
	segment_angles = UV2;
	segment_extent = CUSTOM1;
	segment_local = VERTEX.xy;
	// rotate so the sweep middle sits opposite angle zero, where atan() is continuous
	float turn = UV2.x - (SEGMENT_PI - UV2.y * 0.5);
	float c = cos(turn);
	float s = sin(turn);
	segment_uv = vec2(UV.x * c - UV.y * s, UV.x * s + UV.y * c);
}

// distance inside the nearest edge in pixels, clamped 0..1
// within corner of two edges at once it measures to a rounded corner
float segment_coverage(float along_angle, float along_radius, float corner) {
	float dist;
	if (along_angle < corner && along_radius < corner) {
		dist = corner - length(vec2(corner - along_radius, corner - along_angle));
	} else {
		dist = min(along_angle, along_radius);
	}
	return clamp(dist / max(fwidth(dist), 1e-6), 0.0, 1.0);
}

void fragment() {
#ifdef ZTEST_NEVER
	discard;
#endif
	if (rect_clip && (segment_local.x < rect.x || segment_local.y < rect.y || segment_local.x > rect.z || segment_local.y > rect.w)) {
		discard;
	}

	float sweep = segment_angles.y;
	float inner = segment_extent.x;
	float outer = segment_extent.y;
	float thickness = segment_extent.z;

	float radius = length(segment_uv);
	// 0 at sweep start, sweep at its end, with the vertex turn undone
	float angle = atan(-segment_uv.y, segment_uv.x) + sweep * 0.5;
	// distance to the two straight edges (arc length at this radius) and to the two curved ones
	float along_angle = min(angle, sweep - angle) * radius;
	float along_radius = min(radius - inner, outer - radius);

	// the gap left past the sweep caps outline and rounding width, else a near-full ring eats its own gap
	float gap = (SEGMENT_TAU - sweep) * inner;
	float corner = min(segment_extent.w, gap);
	float outline = min(thickness, gap);
	along_angle += max(0.0, thickness - outline);

	float edge = segment_coverage(along_angle, along_radius, corner);
	if (edge <= 0.0) {
		discard;
	}
	float fill = segment_coverage(along_angle - outline, along_radius - thickness, corner);

	vec4 rim = outline_tint;
	rim.a *= edge;
	vec4 c = mix(rim, COLOR * fill_tint, fill);

#ifdef SEGMENT_OVERLAY
	float raw = texture(scene_depth, SCREEN_UV).r;
	vec4 unprojected = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw, 1.0);
	float scene_z = -(unprojected.z / unprojected.w);
	if (-VERTEX.z > scene_z) {
		c *= overlay_tint;
	}
#endif

	if ((color_mask % 2) == 0) c.r = 0.0;
	if (((color_mask / 2) % 2) == 0) c.g = 0.0;
	if (((color_mask / 4) % 2) == 0) c.b = 0.0;
	if (((color_mask / 8) % 2) == 0) c.a = 0.0;

	ALBEDO = c.rgb;
#ifdef TRANSPARENT_PASS
#ifdef BLEND_ADDITIVE
	ALPHA = 1.0;
#else
	ALPHA = c.a;
#endif
#endif

#ifdef DEPTH_OFFSET
	DEPTH = offset_depth(FRAGCOORD.z);
#endif
}
