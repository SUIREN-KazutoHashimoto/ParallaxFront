shader_type sky;

uniform sampler2D cloud_noise : filter_linear_mipmap, repeat_enable;

// Layered cloud deck with slanted light and a hazy horizon.
float cloud(vec2 p) {
    return texture(cloud_noise, p).x * .73 + texture(cloud_noise, p*3.42 + .25).r * .21
        + texture(cloud_noise, p*10.75+.07).r * .06;
}
void sky() {
    vec3 dir = normalize(EYEDIR);
    vec3 sun = normalize(vec3(-.42, .62, .66));
    float h = max(dir.y, 0.0);
    float a = max(dot(dir,sun),0.0);
    vec3 horizon = vec3(.84,.895,.94);
    vec3 sky = mix(horizon,vec3(.153,.372,.613),smoothstep(-.05,.78,pow(h,.68)));
    vec2 pos = dir.xz / (.098 + h) * vec2(.153, .136) + vec2(.422,.309);
    float c = cloud(pos);
    float edge = c-cloud(pos+sun.xz*.016);
    float opacity = smoothstep(.439,.609,c) * smoothstep(.015,.27,h);
    vec3 clouds = mix(vec3(.58,.635,.68),vec3(1.03,1.02,.99),clamp(.74+edge*3.5+(a-.5)*.35,0.0,1.0));
    vec3 col = mix(sky, clouds, opacity);
    col += vec3(1.0,.87,.66) * (.155*pow(a,6.0) + .42*pow(a,150.0) + 3.0*smoothstep(.99992,.99999,a)) * (1.0-.77*opacity);
    COLOR = col;
}
