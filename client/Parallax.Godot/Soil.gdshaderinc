// Keep surface detail world-locked when an observer moves between shots. A single
// packed, mipmapped sample contains normals and colour for both pebbles and straw.
uniform sampler2D loam : filter_linear_mipmap_anisotropic, repeat_enable;
void scatter_soil(vec2 point, float range_m, float grass, float wetness, inout vec3 base, inout vec3 bump) {
    vec4 chips = texture(loam, point * .25);
    float detail_weight = 1. - smoothstep(6., 32., range_m);
    float straw = smoothstep(.68, .93, chips.a);
    float stone = smoothstep(.16, .39, chips.a) * (1. - straw);
    vec3 tint = mix(base, vec3(.48,.443,.382), stone * (.61 - .24 * grass));
    tint = mix(tint, vec3(.525,.425,.226), straw * grass * .66);
    float scale = 1. + (chips.b - .488) * (1.03 + .36 * stone);
    base = mix(base, tint * scale, detail_weight);
    bump.xz += (chips.rg - .5) * detail_weight * (1.29 - .68 * wetness);
}
