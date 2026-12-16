shader_type spatial;
render_mode cull_disabled, depth_draw_never, diffuse_burley, specular_schlick_ggx;

uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
uniform sampler2D coast : filter_linear, repeat_disable;
uniform vec3 coast_uv;
uniform float sea_level;
uniform float display_time;
uniform float daylight;
uniform bool temperate = false;
uniform float wind;
uniform vec3 sun_dir;

// Short circular capillary waves left by a shower, in a staggered world-space lattice.
vec2 ripples(vec2 p, float t) {
    vec2 id = floor(p);
    vec2 hash = fract(vec2(dot(id, vec2(.3587, .8251)), dot(id, vec2(.4637, .1175))));
    float age = fract(t * 2.16 + hash.x * 19. + hash.y * 4.);
    vec2 offset = fract(p) - (.31 + .38 * hash);
    float distance_m = length(offset);
    float radius = distance_m - age * .264;
    float ridge = cos(radius * 105.) * (1. - smoothstep(.012, .055, abs(radius)));
    return ridge * offset / max(.025, distance_m) * (1. - age);
}
varying vec3 water_position;
varying float water_depth;
varying vec2 ridge;

// Elevation of the opposite shore along this bearing, in sine units. Walk the
// static height field at the water vertices, then disturb the silhouette per pixel.
// Widely spaced distant samples fade into the reflected sky through the mist.
vec2 shore_horizon(vec2 point, vec2 bearing) {
    float elevation = 0.;
    float near_land = 0.;
    float d = 3.;
    for (int i = 0; i < 16; ++i) {
        vec2 uv = (point + d * bearing + coast_uv.z) * coast_uv.xy;
        float h = max(textureLod(coast, uv, 0.).r, 0.);
        float rise = h / d;
        elevation = max(elevation, rise);
        near_land = max(near_land, smoothstep(.1, 3., h) * (1. - smoothstep(25., 500., d)));
        d = d * 1.37 + 1.4;
    }
    return vec2(elevation * inversesqrt(1. + elevation * elevation), near_land);
}

void vertex() {
    // The bottom and its projection share exactly the same triangle boundaries.
    water_depth = sea_level - VERTEX.y;
    VERTEX.y = sea_level;
    water_position = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz;
    vec3 offset = water_position - CAMERA_POSITION_WORLD;
    float distance_xz = length(offset.xz);
    ridge = vec2(0.);
    if (offset.y <= 0. && offset.y > -185. && distance_xz < 860.) {
        ridge = shore_horizon(water_position.xz, offset.xz / max(.01, distance_xz));
        ridge *= (1. - smoothstep(112., 185., -offset.y)) * (1. - smoothstep(555., 860., distance_xz));
    }
    NORMAL = vec3(0., 1., 0.);
}

void fragment() {
    vec2 p = water_position.xz;
    vec3 eye = CAMERA_POSITION_WORLD - water_position;
    float range_m = max(length(eye), .01);
    float angle = clamp(abs(eye.y) / range_m, 0., 1.);
    float grazing = pow(1. - angle, 3.);
    float t = display_time * (.53 + wind * .84);
    vec2 swell = mat2(vec2(.8, .6), vec2(-.6, .8)) * p;
    float trough = texture(grain, p * .0014 + vec2(t * .0014, -.31)).r;
    // Slow refraction deforms the wind field over a few hundred metres. Attenuate
    // short waves in the distance so a repeating patch cannot turn into a grid.
    float drift = texture(grain, p.yx * .0031 + vec2(.214, -.002 * t)).r;
    swell += vec2(trough - .5, drift - .5) * 6.6;
    float chop = texture(grain, swell * vec2(.038, .012) - t * .013).r;
    float surge = texture(grain, swell * vec2(.016, .052) + vec2(.011, -.025) * t).r;
    vec2 detail = vec2(texture(grain, p * vec2(.085, .21) + .044 * t).r,
        texture(grain, swell * vec2(.32, .11) - .031 * t).r);
    vec2 slope = (vec2(chop, surge) - .5) * (.29 + .26 * wind)
        + (detail - .5) * (.14 + .25 * wind);
    float far_water = smoothstep(68., 580., range_m);
    slope *= 1. - .79 * far_water;
    float shower = smoothstep(.65, .98, wind);
    if (wind > .65 && range_m < 32.) {
        slope += (ripples(p * 1.86, display_time) + ripples(p * 2.23 + .421, display_time + .42))
            * .225 * (1. - smoothstep(12., 32., range_m));
    }
    vec3 wave = normalize(vec3(slope.x, 1., slope.y));
    bool below = eye.y < 0.;
    NORMAL = (VIEW_MATRIX * vec4(below ? -wave : wave, 0.)).xyz;

    float depth = max(0., water_depth);
    float shelf = smoothstep(.2, 8.5, depth * (.75 + .5 * trough));
    vec3 lagoon = mix(vec3(.145, .66, .60), vec3(.025, .292, .43), shelf);
    if (temperate) lagoon = mix(vec3(.121, .348, .317), vec3(.052, .158, .203), shelf);
    vec3 body = lagoon * (.76 + .33 * trough + .15 * drift + (.15 - .13 * far_water) * (surge - .5));
    vec3 skyline = mix(vec3(.46, .67, .81), vec3(.49, .57, .62), wind);
    if (temperate) {
        skyline = mix(vec3(.31, .403, .47), vec3(.33, .38, .411), wind);
        grazing *= .8 + .3 * surge;
    }
    body = mix(body, skyline, grazing * .74);
    body = mix(body, vec3(.185,.295,.345) * (.83 + .43 * chop), shower * .57);
    // A broken, moving foam line follows the true intersection with the sand.
    float breaker = depth + .79 * (surge - .5) + .21 * sin(1.7 * t + chop * 7.);
    float lace = 1. - smoothstep(.065, .62, breaker + .62 * (detail.x - .5));
    float outer = (1. - smoothstep(.018, .19, abs(breaker - .87))) * smoothstep(.32, .69, chop);
    float foam = clamp((lace + .74 * outer) * (.17 + 1.15 * detail.y), 0., .92);
    vec3 mirror = reflect(-eye / range_m, wave);
    float shore = 0.;
    if (below) {
        body = mix(vec3(.055, .28, .34), vec3(.36, .72, .78), angle);
        foam *= .28;
    } else {
        float blur = .038 + wind * .037 + .039 * far_water;
        float rise = max(.006, mix(angle, mirror.y, .54));
        shore = smoothstep(rise - blur, rise + blur, ridge.x) * smoothstep(0., .036, ridge.x);
        shore *= (.31 + .53 * ridge.y) * (1. - .74 * shower) * (1. - foam);
        float light = dot(normalize(vec3(eye.x, .8, eye.z)), sun_dir);
        vec3 hillside = mix(vec3(.126,.172,.152), vec3(.385,.407,.257),
            clamp(.32 + .44 * light + .17 * drift, 0., 1.));
        body = mix(body, hillside * (.78 + .5 * surge), shore * (.35 + .55 * grazing));
    }
    ALBEDO = mix(body, vec3(.89, .96, .97), foam);
    METALLIC = below ? .04 : (.13 + grazing * .22) * (1. - .96 * shore);
    ROUGHNESS = mix(.12 + .14 * wind + .055 * chop, .66, foam);
    SPECULAR = .47 * (1. - .96 * shore);
    EMISSION = body * (.07 + .07 * daylight);
    if (!below) {
        float shine = max(0., dot(mirror, sun_dir));
        EMISSION += daylight * (1. - shore) * (1. - shower) * vec3(1., .82, .62) * (1. - foam)
            * (.12 * pow(shine, 37.) + 1.35 * pow(shine, 880.));
    }
    float opacity = below ? .65 : clamp(.42 + .46 * shelf + .43 * grazing + .16 * shower, .0, .98);
    ALPHA = mix(opacity, .91, foam);
}
