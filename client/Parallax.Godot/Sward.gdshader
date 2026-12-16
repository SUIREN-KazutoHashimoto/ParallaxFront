shader_type spatial;
render_mode cull_disabled, diffuse_lambert_wrap, specular_disabled;

// Grass blades use a stable upward normal on both sides. Each tip catches the light.
varying float tip;
void vertex() {
    tip = clamp(VERTEX.y * 3.,0.,1.);
}
void fragment() {
    ALBEDO = COLOR.rgb * mix(vec3(.68,.74,.72),vec3(.83,.84,.81),tip);
    NORMAL = (VIEW_MATRIX * vec4(.0,1.,.0,.0)).xyz;
    ROUGHNESS = 1.0;
    SPECULAR = 0.0;
}
