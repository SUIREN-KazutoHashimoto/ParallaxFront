shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform vec4 team : source_color;
uniform vec4 stripe : source_color;
uniform ivec2 digits;
uniform vec4 halo;
// Score fraction, time since the visible round, card face, retired flag.
uniform vec4 round_state = vec4(1., 0., 0., 0.);
varying vec3 lamp;

void vertex() {
    float layer = COLOR.a;
    float t = round_state.y * .5;
    int card = int(round_state.z);
    bool offline = round_state.w > .5;
    vec3 light = card == 1 ? vec3(1., .68, .13) :
        card == 2 ? vec3(.15, .74, 1.) :
        card == 3 ? vec3(.49, 1., .22) : vec3(1., .32, .53);
    float flash = card == 0 ? 0. : (1. - smoothstep(.08, .81, t));
    vec3 tint = COLOR.rgb;
    lamp = vec3(0.);
    if (layer < .2) {
        // No wall-clock animation or particle history. Rewinding reconstructs the same fold.
        if (card == 0 || offline) {
            VERTEX = vec3(0.);
        } else {
            float seed = COLOR.r;
            float a = seed * TAU;
            float rise = sin(PI * t);
            float radius = .69 + .45 * t;
            float y = .14 + .42 * rise;
            if (card == 1) {
                radius = .46 + .91 * (1. - (1. - t) * (1. - t));
                y += .12 * cos(6. * a);
            } else if (card == 2) {
                a += 1.9 * t;
                y += .24 * sin(3. * a + TAU * t);
            } else if (card == 3) {
                a += 4.8 * t;
                radius += .16 * cos(a * 2.);
                y = .16 + .72 * t + .17 * sin(2. * a);
            } else {
                radius = 1.04 - .6 * t;
                y = .08 + .88 * t + .17 * cos(4. * a);
            }
            float turn = a + 2. * PI * t;
            float size = (.93 + .43 * sin(3. * a)) * (1. - smoothstep(.52, 1., t));
            vec3 local = VERTEX * size;
            local.xz = mat2(vec2(cos(turn), sin(turn)), vec2(-sin(turn), cos(turn))) * local.xz;
            VERTEX = halo.xyz + halo.w * (vec3(radius * cos(a), y, radius * sin(a)) + local);
            tint = light;
            lamp = light * (1. + .5 * cos(a * 5.));
        }
    } else if (layer < .47) {
        float slot = round(COLOR.r * 8.) * .125;
        bool on = !offline && slot < round_state.x;
        tint = on ? mix(vec3(1., .39, .19), vec3(.49, .94, .68), round_state.x) : vec3(.12, .17, .16);
        lamp = on ? tint * .54 : vec3(0.);
    } else if (layer < .62) {
        int value = COLOR.g > .5 ? digits.y : digits.x;
        int bit = 1 << int(round(COLOR.r * 8.));
        bool on = (value & bit) != 0;
        tint = on ? mix(vec3(.98, .97, .84), light, flash) : vec3(.078, .116, .117);
        if (on) lamp = tint * (.29 + .72 * flash);
    } else if (layer < .77) {
        tint = mix(stripe.rgb, light, flash);
        lamp = tint * (.16 + .96 * flash);
    } else if (layer < .93) {
        tint = team.rgb;
    }
    if (offline) {
        tint = vec3(dot(tint, vec3(.22, .7, .08))) * .46;
        lamp = vec3(0.);
    }
    COLOR.rgb = tint;
}

void fragment() {
    ALBEDO = COLOR.rgb;
    EMISSION = lamp;
    ROUGHNESS = .49;
    SPECULAR = .24;
}
