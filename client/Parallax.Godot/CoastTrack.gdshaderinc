// One texel at each stop stores the four connected half-segments, with matching
// endpoints in the next texel. Paint the path on the ground itself on both presets.
uniform sampler2D lanes : filter_nearest, repeat_disable, hint_default_black;
uniform float lane_spacing = 16.0;

vec3 unpaved(vec3 grass, vec2 pos, float coarse, float grit, float gravel, float footprint) {
    vec2 stop = floor(pos / lane_spacing + .5);
    vec2 area = vec2(textureSize(lanes, 0));
    if (any(lessThan(stop, vec2(0.))) || any(greaterThanEqual(stop, area))) return grass;
    vec4 links = texture(lanes, (stop + .5) / area);
    if (max(max(links.r,links.g),max(links.b,links.a)) < .5) return grass;
    vec2 offset = pos - stop * lane_spacing;
    // Round the shoulders of dead ends, let wheel ruts meet at bends and crossings.
    vec2 dist = max(vec2(0.), max(offset - links.rg * lane_spacing, -offset - links.ba * lane_spacing));
    vec2 bend = .24 * sin(.19 * pos.yx + .13 * pos.xy) + (coarse - .5) * .48;
    vec2 transverse = abs(offset + bend);
    float width = min(
        max(1. - max(links.r, links.b), .0) * 10. + length(vec2(dist.x, transverse.y)),
        max(1. - max(links.g, links.a), .0) * 10. + length(vec2(dist.y, transverse.x)));
    float noise = (coarse - .5) * .38 + (grit - .5) * .62 + (gravel - .5) * .40;
    float shoulder = 1. - smoothstep(1.01 - footprint, 1.79 + footprint, width + noise);
    if (dot(links, vec4(1.)) < 1.5) {
        // Worn tracks fade into grass at the last house, without a circular cap.
        float end_m = dot(offset, links.rg - links.ba);
        shoulder *= smoothstep(-.15, 6.2, end_m + 1.85 * noise);
    }
    float rut = 1. - smoothstep(.08, .39 + footprint, abs(width - .85) + .17 * noise);
    vec3 dirt = mix(vec3(.425,.373,.281),vec3(.653,.562,.432), rut);
    dirt *= .97 + noise * .51 + (gravel - .5) * .24;
    return mix(grass, dirt, shoulder * (.74 + .25 * rut));
}
