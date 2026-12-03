shader_type spatial;
render_mode blend_mix, cull_back, diffuse_burley, specular_schlick_ggx;

#include "res://Renderer/LowPoly3D/Shaders/common.gdshaderinc"

uniform vec3 civ_col[8];
uniform sampler2D tile_state : filter_nearest;
uniform sampler2D overlay_state : filter_nearest;
uniform sampler2D e3_overlay_state : filter_nearest;
uniform sampler2D forest_overlay_state : filter_nearest;
uniform vec2 map_size = vec2(1.0);
uniform bool beacon_preview_enabled = false;
uniform vec2 beacon_preview_axial = vec2(-10000.0);
uniform vec2 beacon_preview_uv = vec2(-1.0);
uniform float beacon_preview_fit = -1.0;
uniform sampler2D beacon_site_state : filter_nearest;
uniform float territory_strength = 1.0;
uniform float claim_overlay_strength = 0.0;
uniform float overlay_forecast = 0.0;
uniform int overlay_mode = 0; // 0 none, 1 claims, 2 food, 3 methods, 4 deposits, 5 trade, 6 cohesion, 7 forest
uniform float health_dim = 0.0; // the Health layer: the land greys and darkens so the sickness stands out (0 off, 1 full)
uniform float terrain_detail = 1.0;
uniform vec4 villages[48];      // x, z, radius
uniform int village_count = 0;

varying vec3 wpos;
varying vec3 wnorm;
varying vec2 tuv;
	varying vec2 tile_uv;

void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wnorm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	tuv = UV;
	tile_uv = UV2;
}

void fragment() {
	vec3 c = COLOR.rgb;
	vec4 state = texture(tile_state, tile_uv);
	int owner = int(state.r * 255.0 + 0.5) - 1;
	int claimant = int(state.a * 255.0 + 0.5) - 1;
	float claim = state.g;
	float visibility = state.b;
	bool wall = tuv.x < -0.5;
	float veg = wall ? 0.0 : COLOR.a;
	float n1 = 0.5;
	float n2 = 0.5;
	float n3 = 0.5;
	if (!wall) {
		n1 = terrain_detail > 0.75 ? fbm(wpos.xz * 0.9) : vnoise(wpos.xz * 0.9);
		if (terrain_detail > 0.25) {
			n2 = vnoise(wpos.xz * 2.2) * 0.7 + vnoise(wpos.xz * 9.0) * 0.3;
			n3 = vnoise(wpos.xz * 23.0);
		} else {
			n2 = n1;
			n3 = n1;
		}
		// two-tone mottling (lusher / drier patches) plus fine grain so flat tops do not read as plastic
		float m = smoothstep(0.3, 0.7, n1);
		vec3 lush = c * vec3(0.82, 0.98, 0.78);
		vec3 dryp = c * vec3(1.08, 1.0, 0.86);
		c = mix(c, mix(lush, dryp, m), veg * 0.7);
		c *= 0.94 + 0.10 * n1 + 0.05 * (n3 - 0.5);
		vec3 g = season_grade(c, 2.0, 0.5, wpos);
		c = mix(c, g, veg);
		// keep lit ground a step darker and richer than the props standing on it
		c = mix(c, c * c / max(luma(c), 0.05) * 0.9, 0.35 * veg) * 0.86;
		// trampled earth around villages and camps
		float dmin = 1e3;
		for (int i = 0; i < village_count; i++) {
			dmin = min(dmin, length(wpos.xz - villages[i].xy) - villages[i].z);
		}
		float earth = 1.0 - smoothstep(-0.12, 0.06, dmin + (n2 - 0.5) * 0.18 + (n3 - 0.5) * 0.05);
		vec3 dirt = vec3(0.20, 0.13, 0.07) * (0.8 + 0.4 * n3);
		c = mix(c, dirt, earth * 0.85);
	} else {
		// faint strata on cliff walls
		float band = vnoise(vec2(wpos.y * 18.0, (wpos.x + wpos.z) * 2.0));
		c *= 0.85 + 0.25 * band;
	}
	// burnt ground: a char scar with ragged edges, embers while it is fresh, a green flush as it recovers
	float ember = 0.0;
	float scarred = 0.0;
	if (!wall) {
		vec4 bm = burn_at(wpos.xz);
		float scar = smoothstep(0.2, 0.5, bm.r + (n2 - 0.5) * 0.4 + (n3 - 0.5) * 0.1);
		scarred = scar;
		vec3 ash = mix(vec3(0.02, 0.018, 0.017), vec3(0.17, 0.155, 0.14), clamp(n1 * 0.9 + (1.0 - bm.r) * 0.6, 0.0, 1.0));
		c = mix(c, ash, scar * 0.96);
		float flush = bm.a <= 0.5 ? bm.a * 2.0 : 0.0;
		c = mix(c, c * vec3(0.78, 1.18, 0.66), clamp(flush, 0.0, 1.0) * 0.7 * veg * (1.0 - scar));
		ember = bm.a > 0.5 ? (bm.a - 0.5) * 2.0 * scar * scar : 0.0;
	}
	// snow
	if (wpos.y > -0.02) {
		float sn = 0.0;
		if (season_snow > 0.001) {
			sn = snow_amount(wpos, wall ? 0.0 : wnorm.y, n2) * (1.0 - 0.9 * scarred);
		}
		sn = max(sn, wall ? 0.0 : smoothstep(0.98, 1.06, wpos.y) * smoothstep(0.6, 0.9, wnorm.y));
		if (sn > 0.001) {
			// snow: slightly blue-grey with wind-swept patches where grass shows through
			float patchy = smoothstep(0.25, 0.6, vnoise(wpos.xz * 5.0) * 0.6 + n3 * 0.4);
			vec3 snowc = mix(vec3(0.70, 0.75, 0.84), vec3(0.84, 0.88, 0.95), patchy);
			c = mix(c, snowc, sn * mix(0.75, 1.0, patchy));
		}
	}
	// territory: soft tint, stronger with claim
	if (owner >= 0 && owner < 8 && wpos.y > -0.05) {
		vec3 cc = civ_col[owner];
		float k = territory_strength * (0.05 + 0.13 * claim) * (wall ? 0.4 : 1.0);
		c = mix(c, cc * (0.55 + 0.9 * luma(c) / max(luma(cc), 0.05)) , k);
	}
	if (overlay_mode == 1 && claimant >= 0 && claimant < 8 && claim > 0.001 && wpos.y > -0.05) {
		vec3 cc = civ_col[claimant];
		float k = min(0.72, claim_overlay_strength * claim * 0.66) * (wall ? 0.4 : 1.0);
		c = mix(c, cc * (0.55 + 0.9 * luma(c) / max(luma(cc), 0.05)), k);
	}
	if (overlay_mode == 2 || overlay_mode == 3) {
		vec4 overlay = texture(overlay_state, tile_uv);
		float code = overlay_mode == 2 ? mix(overlay.r, overlay.g, overlay_forecast) : overlay.b;
		if (code > 0.001 && visibility > 0.9 && !wall) {
			vec3 tint;
			if (overlay_mode == 2) {
				float band = floor(code * 255.0 + 0.5) - 1.0;
				tint = band < 0.5 ? vec3(0.20, 0.55, 0.22) : band < 1.5 ? vec3(0.78, 0.62, 0.16) : band < 2.5 ? vec3(0.83, 0.33, 0.12) : vec3(0.65, 0.08, 0.10);
			} else {
				float rung = clamp((code * 255.0 - 1.0) / 7.0, 0.0, 1.0);
				tint = overlay.a > 0.5 ? vec3(1.0, 0.54, 0.10) : mix(vec3(0.12, 0.42, 0.61), vec3(0.57, 0.25, 0.70), rung);
			}
			c = mix(c, tint, 0.43);
		}
	}
	if (overlay_mode >= 4 && overlay_mode <= 7 && visibility > 0.9 && !wall) {
		if (overlay_mode == 7) {
			float forest = texture(forest_overlay_state, tile_uv).r * 255.0;
			if (forest > 0.5) {
				// The legend's colours (#c98a3d, #65ab4d, #2e8747, #145f38) converted to linear, which is what the shader blends in.
				vec3 forest_tint = forest < 1.5 ? vec3(0.584, 0.254, 0.047) : forest < 2.5 ? vec3(0.130, 0.407, 0.074) : forest < 3.5 ? vec3(0.027, 0.242, 0.063) : vec3(0.007, 0.114, 0.040);
				c = mix(c, forest_tint, 0.85);
			}
		} else {
		vec4 e3 = texture(e3_overlay_state, tile_uv);
		float code = overlay_mode == 4 ? e3.r : overlay_mode == 5 ? e3.a : e3.b;
		if (code > 0.001) {
			vec3 tint = vec3(0.8, 0.8, 0.8);
			if (overlay_mode == 4) {
				float deposit = floor(code * 255.0 + 0.5) - 1.0;
				if (deposit == 8.0) tint = vec3(0.95, 0.68, 0.12);        // tin
				else if (deposit == 7.0) tint = vec3(0.66, 0.35, 0.78);   // arsenical copper
				else if (deposit == 5.0 || deposit == 6.0) tint = vec3(0.88, 0.43, 0.20); // copper
				else if (deposit == 22.0) tint = vec3(0.83, 0.72, 0.49); // unidentified geological clue
				else tint = vec3(0.40, 0.72, 0.86);
				// G is a bitfield (1 worked, 2 within mining reach, 4 depth >= 2, 8 exhausted): only the low two bits tint here
				float mine = mod(floor(e3.g * 255.0 + 0.5), 4.0);
				if (mine > 0.5) tint = mix(tint, mine == 1.0 ? vec3(0.96, 0.88, 0.35) : mine == 2.0 ? vec3(0.24, 0.91, 0.68) : vec3(1.0, 0.97, 0.65), 0.58);
			} else if (overlay_mode == 5) {
				float trade = floor(code * 255.0 + 0.5);
				tint = trade == 2.0 || trade == 4.0 ? vec3(0.98, 0.66, 0.12) : vec3(0.20, 0.78, 0.82);
			} else {
				float band = floor(code * 255.0 + 0.5) - 1.0;
				tint = band < 0.5 ? vec3(0.20, 0.67, 0.31) : band < 1.5 ? vec3(0.77, 0.70, 0.18)
					: band < 2.5 ? vec3(0.88, 0.42, 0.14) : vec3(0.70, 0.12, 0.16);
			}
			c = mix(c, tint, overlay_mode == 6 ? 0.58 : 0.62);
		}
		}
	}
	// Beacon planning field: site-fit heatmap inside the exact 15-hex influence field.
	if (beacon_preview_enabled && !wall) {
		vec2 cell = floor(tile_uv * map_size);
		float row = cell.y;
		float q = cell.x - floor(row * 0.5);
		float dq = q - beacon_preview_axial.x;
		float dr = row - beacon_preview_axial.y;
		float beacon_distance = max(max(abs(dq), abs(dr)), abs(dq + dr));
		if (beacon_distance <= 15.0) {
			float pull = clamp(1.0 - beacon_distance / 15.0, 0.0, 1.0);
			vec3 field_tint = mix(vec3(0.12, 0.49, 0.62), vec3(0.98, 0.73, 0.25), pull);
			c = mix(c, field_tint, 0.12 * pull);
			vec4 site_state = texture(beacon_site_state, tile_uv);
			if (site_state.a > 0.5) {
				float fit = site_state.r;
				float blocked = floor(site_state.g * 255.0 + 0.5);
				vec3 fit_tint = blocked > 0.5 ? vec3(0.62, 0.12, 0.20)
					: fit >= 0.845 ? vec3(0.30, 0.82, 0.48)
					: fit >= 0.595 ? vec3(0.96, 0.68, 0.22) : vec3(0.90, 0.32, 0.24);
				c = mix(c, fit_tint, 0.60);
			}
		}
		if (beacon_distance == 15.0) c = mix(c, vec3(0.78, 0.89, 0.79), 0.48);
		vec2 center_cell = floor(beacon_preview_uv * map_size);
		if (all(equal(cell, center_cell))) {
			vec3 fit_tint = beacon_preview_fit < 0.0 ? vec3(0.78, 0.85, 0.87)
				: beacon_preview_fit >= 0.845 ? vec3(0.30, 0.82, 0.48)
				: beacon_preview_fit >= 0.595 ? vec3(0.96, 0.68, 0.22) : vec3(0.90, 0.32, 0.24);
			c = mix(c, fit_tint, 0.52);
		}
	}
	// Keep the whole landform legible while suppressing details on unknown and explored tiles.
	if (visibility < 0.1) {
		c = mix(vec3(0.17, 0.23, 0.25), c, 0.24);
	} else if (visibility < 0.9) {
		c *= 0.78;
	}
	if (health_dim > 0.001 && wpos.y > -0.05) c = mix(c, vec3(luma(c)) * 0.72, health_dim * 0.62);
	ALBEDO = c * cloud_shadow(wpos, TIME);
	EMISSION = vec3(1.0, 0.3, 0.04) * ember * 0.7 * (0.5 + 0.5 * vnoise(wpos.xz * 14.0 + TIME * 3.0));
	ROUGHNESS = 0.92;
	SPECULAR = 0.25;
}
