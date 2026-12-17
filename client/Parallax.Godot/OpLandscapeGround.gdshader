shader_type spatial;
render_mode diffuse_lambert, specular_disabled;
#include "res://Soil.gdshaderinc"
uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform sampler2D shade : filter_linear_mipmap, repeat_disable;
uniform bool demolished = false;
varying vec3 surface_pos;
varying float rise;

void vertex() {
    surface_pos = VERTEX;
    rise = 1. - NORMAL.y;
}

float seed(vec2 cell) {
    vec3 h = fract(cell.xyx * vec3(.1031,.1137,.1379));
    h += dot(h, h.yzx + 19.19);
    return fract((h.x + h.y) * h.z);
}

void fragment() {
    vec2 p = surface_pos.xz;
    float altitude = surface_pos.y;
    float distance_m = length(VERTEX);
    float broad = texture(grain, p * vec2(.00094,.00131)).r;
    float cover = texture(grain, p * .0109 + .37).r;
    float stone = texture(grain, p * .126).r;
    float sand = texture(grain, p * .89).r;
    float sharp = texture(grain, p * 2.37).r;
    float contrast = .354 + .43 * stone + .49 * sand + .37 * sharp;
    float variation = .67 * cover + .33 * broad;
    float beach = 1. - smoothstep(.75, 3.1, altitude + .53 * (stone - .5) + 1.23 * (cover - .5));
    float forest = smoothstep(127., 330., abs(p.y - 2048.) - 215.);
    vec3 lime = vec3(.214,.28,.151);
    vec3 grass = mix(lime,vec3(.425,.373,.276),smoothstep(.28,.76,variation));
    vec3 grainland = grass;
    float footprint = length(fwidth(p));
    float detail = 1. - smoothstep(.11, .87, footprint);
    if (altitude > .0 && altitude < 120.) {
        // Slightly bowed farm plots with independent widths and furrow directions.
        float trail = 1610. + 30. * sin(p.x * .004) + 17. * sin(p.x * .011);
        float field_z = p.y - trail;
        vec2 crop = vec2((p.x + .24 * field_z) / 178., field_z / 96.25);
        crop.x += seed(vec2(floor(crop.y),21.));
        float farm = seed(floor(crop));
        vec2 field_edge = abs(fract(crop) - .5) * vec2(178.,96.);
        float edge = min(89. - field_edge.x,48. - field_edge.y);
        float f = 1. - smoothstep(.7,2.6 + .31 * footprint,edge + 1.7 * (stone - .5));
        float furrow = farm > .52 ? crop.x * 178. : crop.y * 96.;
        float crop_rows = cos(6.28318 * furrow / 1.48) * detail;
        float swathe = cos(6.28318 * furrow / 15.) * (1. - smoothstep(3.,10.,footprint));
        vec3 field = mix(vec3(.21,.31,.157),vec3(.518,.422,.268),farm);
        field = mix(field, vec3(.362,.321,.236),smoothstep(.86,.96,farm));
        field *= .81 + .29 * variation + .038 * crop_rows + .046 * swathe;
        field = mix(field,vec3(.254,.285,.138),f * .75);
        float strength = (1. - forest) * (.64 + .32 * cover);
        grainland = mix(grass,field,strength);
        // Clay double tracks, worn asphalt and chipped paint. Footprint fades markings at distance.
        float trail_m = min(abs(field_z), abs(field_z - 770.)) + .42 * (sand - .5);
        float rut = 1. - smoothstep(.17,.61,abs(trail_m - .89));
        vec3 clay = mix(vec3(.448,.391,.293),vec3(.67,.574,.42),rut);
        grainland = mix(clay,grainland,smoothstep(2.,3.5,trail_m + .68 * (stone - .5)));
        float road = abs(p.y - 2048.);
        vec3 tarmac = vec3(.258,.256,.236) * (.78 + .32 * stone + .12 * broad);
        tarmac *= .83 + .17 * smoothstep(.12,.43,abs(abs(road - 2.) - .80));
        float stripe = (1. - smoothstep(.05,.095,abs(road - 3.76))) +
            (1. - smoothstep(.055,.10,road)) * step(.50,fract(p.x / 9.));
        tarmac = mix(tarmac,vec3(.85,.809,.665),stripe * detail * smoothstep(.17,.58,sand));
        float verge = road + .84 * (stone - .5);
        grainland = mix(mix(tarmac,clay,smoothstep(3.98,4.62,verge)),grainland,smoothstep(4.6,6.5,verge));
        vec2 site = abs(p - vec2(2048.));
        float yard = max(site.x - 18.,site.y - 26.);
        vec3 cement = vec3(.441,.439,.412);
        vec2 joint = abs(fract(p / 4.) - .5);
        cement *= (.74 + .48 * cover) * (1. - .39 * smoothstep(.482,.499,max(joint.x,joint.y)) * detail);
        if (demolished) cement *= .24 + .76 * smoothstep(3.,17.,length(site) + 12. * (stone - .5));
        grainland = mix(cement,grainland,smoothstep(-.85,.4,yard + .63 * (stone - .5)));
    }
    float rock = smoothstep(.026,.25,rise + .19 * (cover - .5) + .19 * (stone - .5) + max(0.,altitude - 65.) * .002);
    vec3 cliff = mix(vec3(.167,.189,.132),vec3(.499,.437,.351),variation + .17 * (stone - .5));
    vec3 base = mix(grainland, cliff,rock);
    base = mix(base,vec3(.897,.908,.93),smoothstep(524.,795.,altitude + 159. * (cover - .5) - 379. * rise));
    base = mix(base,vec3(.678,.579,.427) * (.74 + .54 * variation),beach);
    base = mix(base * (1. - .32 * beach * (1. - smoothstep(0.,.59,altitude))),
        vec3(.021,.116,.128),smoothstep(.0,5.,-altitude));
    vec3 bump = vec3(.26 * (sharp - .5),0.,.19 * (sand - .5));
    base *= contrast * (.748 + .221 * cover + .26 * broad);
    if (distance_m < 36.) {
        scatter_soil(p, distance_m,(1. - beach) * (1. - rock),0.,base,bump);
    }
    float shadow = texture(shade,(p + 8.) / vec2(4112.,2576.)).r;
    ALBEDO = base * .884 * (1. - shadow);
    NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(bump,0.)).xyz);
    ROUGHNESS = .925;
}
