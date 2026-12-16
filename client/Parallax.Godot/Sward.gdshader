shader_type spatial;
render_mode cull_disabled, diffuse_lambert_wrap, specular_disabled;

// Grass blades use a stable upward normal on both sides. Each tip catches the light.
uniform float display_time;
uniform bool fine = false;
varying float tip;
varying float sun;
void vertex() {
    tip = clamp(VERTEX.y * 3.,0.,1.);
    vec3 p = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz;
    if (fine) {
        // Lower the tips into the turf before the cache replaces a tile.
        float fade = smoothstep(10., 15.7, length(p - CAMERA_POSITION_WORLD));
        VERTEX.y -= .55 * fade;
        tip *= 1. - fade;
    }
    float gust = sin(dot(p.xz, vec2(.59,.44)) - 2.1 * display_time);
    sun = .88 + .16 * gust;
    VERTEX.xz += tip * tip * vec2(.038, -.014) * (gust + .28 * sin(dot(p.xz, vec2(3.,1.)) + 3.9 * display_time));
}
void fragment() {
    ALBEDO = COLOR.rgb * mix(vec3(.47,.54,.45),vec3(.94,.98,.85),tip) * sun;
    EMISSION = COLOR.rgb * (.012 + .088 * tip);
    NORMAL = (VIEW_MATRIX * vec4(.0,1.,.0,.0)).xyz;
    ROUGHNESS = 1.0;
    SPECULAR = 0.0;
}
