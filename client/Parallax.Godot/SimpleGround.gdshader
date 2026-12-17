shader_type spatial;
render_mode vertex_lighting, diffuse_lambert, specular_disabled;

#include "res://CoastTrack.gdshaderinc"

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform float level;
uniform bool road;
uniform float rain;
uniform float display_time;
varying vec3 world;
varying float steep;

void vertex() {
    world = (MODEL_MATRIX * vec4(VERTEX,1.)).xyz;
    steep = 1. - NORMAL.y;
}

void fragment() {
    vec2 p = world.xz + world.y * vec2(.30, -.48);
    float cover = texture(grain, p * .0024).r;
    float grit = texture(grain, p * .11).r;
    float sand = texture(grain, p * .86).r;
    vec3 earth = mix(vec3(.202,.256,.125), vec3(.65,.556,.352),
        smoothstep(.273,.756, cover + .28 * (grit - .5)));
    float rock = smoothstep(.073,.316, steep + .2 * (grit - .5));
    earth = mix(earth, vec3(.446,.422,.396), rock);
    float footprint = min(.72, .37 * length(fwidth(world.xz)));
    if (road) {
        float d = abs(world.x - 200.);
        float r = abs(world.z - level + .61 * (grit - .5)
            + smoothstep(210.,300.,d) * (sin(world.x * .016)*13. + sin(world.x * .029)*6.));
        float rut = 1. - smoothstep(.12,.65,abs(r - 1.1));
        vec3 lane = vec3(.463,.397,.331) + .08 * rut;
        earth = mix(lane, earth, max(smoothstep(2.6,3.7,r), smoothstep(420.,740.,d)));
        earth = mix(earth, vec3(.83,.86,.91), smoothstep(374.,520.,world.y - 116. * steep));
    } else {
        float h = world.y - level;
        float sandbar = (1. - smoothstep(.3,2.3,h + grit - .5)) * (1. - rock);
        earth = mix(earth, vec3(.678,.603,.479), sandbar);
        if (h > 0.) earth = unpaved(earth, world.xz, cover, grit, sand, footprint);
        if (h < 0.) {
            float ripple = texture(grain, p * .084 + display_time * .017).r;
            earth = mix(earth * vec3(.5,.82,.77), vec3(.036,.207,.248), smoothstep(.0,9.,-h)) * (.78 + .42 * ripple);
        }
    }
    ALBEDO = earth * (.62 + grit * .46 + sand * .28) * (1. - .17 * rain);
    ROUGHNESS = .92;
}
