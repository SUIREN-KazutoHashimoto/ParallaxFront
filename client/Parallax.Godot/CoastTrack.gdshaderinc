// One texel at each stop stores the four connected half-segments, with matching
// endpoints in the next texel. Paint the path on the ground itself on both presets.
uniform sampler2D lanes : filter_nearest, repeat_disable, hint_default_black;
uniform sampler2D yards : filter_nearest, repeat_disable, hint_default_black;
uniform sampler2D groves : filter_linear_mipmap, repeat_disable, hint_default_black;
uniform float lane_spacing = 16.0;

// Yard texels are centred between stops. Sample the same triangles as the ground
// for all terrain resolutions, including irregular cuts at the sides of a cell.
vec3 cultivate(vec3 grass, vec2 pos, float coarse, float grit, float gravel, float footprint) {
    vec2 cell = floor(pos / lane_spacing);
    vec2 size = vec2(textureSize(yards, 0));
    if (any(lessThan(cell, vec2(0.))) || any(greaterThanEqual(cell, size))) return grass;
    vec3 lot = texture(yards, (cell + .5) / size).rgb;
    vec2 local = pos - (cell + .5) * lane_spacing;
    if (lot.g > .01) {
        vec2 wall = lot.gb * (255. / 32.);
        float d = length(max(abs(local) - wall, vec2(0.)));
        float path = 1. - smoothstep(.32, 1.4, d + .61 * (coarse - .5) + .27 * (grit - .5));
        vec3 worn = mix(grass, vec3(.53,.44,.32) * (.48 + grit), .69 * path);
        return worn * (.47 + .53 * smoothstep(.0,.98 + footprint,d));
    }
    if (lot.r < .01) return grass;
    float noise = .38 * (coarse - .5) + .32 * (grit - .5) + .16 * (gravel - .5);
    vec2 edge = abs(local);
    float d = max(edge.x, edge.y) + noise;
    float mask = 1. - smoothstep(4.77 - footprint, 5.15 + footprint, d);
    float variety = step(.6, lot.r);
    vec2 along = mix(local, local.yx, variety);
    float detail = 1. - smoothstep(.07,.32,footprint);
    float phase = along.x * 9.6 + .04 * along.y + noise;
    float row = .5 + .5 * cos(phase);
    float plant = mix(.54, smoothstep(.16,.78,row + noise * .68), detail);
    plant *= 1. - smoothstep(4.22 - footprint, 4.80 + footprint, d);
    vec3 loam = vec3(.357,.276,.181) * (.72 + coarse * .21 + grit * .36);
    vec3 leaf = mix(vec3(.395,.474,.198), vec3(.706,.526,.225), variety);
    leaf *= (.61 + .37 * grit + .35 * gravel + .25 * (coarse - .5));
    leaf *= .95 + .112 * sin(along.x * 2.14 + .067 * along.y + .46 * coarse);
    return mix(grass, mix(loam, leaf, plant), mask);
}

vec3 unpaved(vec3 grass, vec2 pos, float coarse, float grit, float gravel, float footprint) {
    vec2 shade_uv = (pos + lane_spacing * .5) / vec2(textureSize(groves, 0));
    float shade = texture(groves, shade_uv).r;
    shade *= 1. - smoothstep(.49,.51, max(abs(shade_uv.x-.5), abs(shade_uv.y-.5)));
    grass *= 1. - shade * vec3(.91,.82,.67);
    grass = cultivate(grass, pos, coarse, grit, gravel, footprint);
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
