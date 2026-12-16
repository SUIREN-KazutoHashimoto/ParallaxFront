shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://Soil.gdshaderinc"

uniform sampler2D grain : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float road_z;
varying vec3 world;
varying float incline;

void vertex() {
    world = (MODEL_MATRIX*vec4(VERTEX,1.)).xyz;
    incline = 1.0-NORMAL.y;
}

void fragment(){
    vec2 p = world.xz;
    float macro = texture(grain,p*.0013).r;
    float patch = texture(grain,p*.0146 + .1).r;
    float clump = texture(grain,p*.14).r;
    float detail = texture(grain,p*.56).r;
    float dust = texture(grain,p*2.3).r;
    float fades = smoothstep(210., 300.,abs(world.x-200.));
    float road = world.z - road_z + fades * (sin(world.x*.016)*13.0 + sin(world.x*.029)*6.0);
    float r = abs(road + .25*(patch-.5)+.15*(clump-.5));
    float rut = (1.-smoothstep(.12,.60,abs(r-1.12)+.23*(detail-.5)));
    float verge = smoothstep(2.60,3.55,r+(clump-.5)*1.83+(patch-.5)*1.6+(detail-.5)*.76);
    vec3 earth = mix(vec3(.233,.205,.175),vec3(.765,.659,.552),.38*detail+.37*clump+.25*patch);
    earth += vec3(.073,.059,.041)*rut;
    earth *= .83 + .28*dust + .135*texture(grain,vec2(p.x*.017,road*.55)).r;
    earth += smoothstep(.73,.93,detail)*.2;
    vec3 grass = mix(vec3(.20,.253,.152),vec3(.623,.558,.358),
        smoothstep(.215,.82, .53*macro+.35*patch+.12*clump));
    grass *= .61 + .4*patch + .23*clump + .24*detail;
    vec3 stone = mix(vec3(.22,.21,.19),vec3(.65,.63,.58), .3*macro+.4*detail+.3*clump);
    float cliff = smoothstep(.08,.30,incline+(clump-.5)*.16+max(0.,world.y-175.)*.003);
    // Long streaks and sparse lowland patches suggest an alpine valley seen from altitude.
    vec2 rotated = mat2(vec2(.87,.49),vec2(-.49,.87)) * p;
    float furrows = texture(grain, vec2(rotated.x * .002, rotated.y * .11)).r;
    vec3 meadow = grass * (.73 + .12 * furrows + .065 * macro);
    vec3 base = mix(earth,meadow,max(verge, smoothstep(420.,740.,abs(p.x-200.))));
    base = mix(base,stone * .78,cliff*smoothstep(2.5,4.,r));
    float snow = smoothstep(400.,510.,world.y+(patch-.5)*192.-incline*137.);
    float cloud_shade = smoothstep(.275,.74,texture(grain, p*.00067+.52).r);
    vec3 bump = vec3(detail-.5,.0,dust-.5)*.19;
    scatter_soil(p, length(VERTEX), verge * (1. - cliff), .0, base, bump);
    ALBEDO = mix(base, vec3(.80,.86,.91), snow) * mix(.74,1.,cloud_shade);
    ROUGHNESS = mix(.81,.98,verge);
    SPECULAR = .046;
    NORMAL = normalize(NORMAL+(VIEW_MATRIX*vec4(bump,0.0)).xyz);
}
