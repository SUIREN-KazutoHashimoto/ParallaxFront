shader_type canvas_item;
render_mode unshaded;

uniform bool compact_filter = false;

// Filter only the 3D image. Marker outlines, fonts and controls are composited afterward.
void fragment() {
    vec2 step_uv = TEXTURE_PIXEL_SIZE * .60;
    vec3 middle = texture(TEXTURE, UV).rgb;
    vec3 col = middle;
    if (!compact_filter) {
        vec3 ul = texture(TEXTURE, UV - step_uv).rgb;
        vec3 br = texture(TEXTURE, UV + step_uv).rgb;
        vec3 ur = texture(TEXTURE, UV + step_uv * vec2(1., -1.)).rgb;
        vec3 bl = texture(TEXTURE, UV + step_uv * vec2(-1., 1.)).rgb;
        vec3 lo = min(min(ul, br), min(ur, bl));
        vec3 hi = max(max(ul, br), max(ur, bl));
        vec3 luma = vec3(.24, .65, .11);
        float contrast = dot(hi - lo, luma);
        col = mix(middle, .25 * (ul + br + ur + bl), .22 + smoothstep(.04, .27, contrast) * .62);
    }
    float y = dot(col, vec3(.24,.65,.11));
    col = mix(vec3(y), col, .83);
    col = col * (.89 + .09 * col) - .037 * smoothstep(vec3(.0), vec3(.45), col);
    col += vec3(.007, .014, .025) * (1.0 - y);
    col *= mix(vec3(.96, 1., 1.04), vec3(1.01, 1., .96), y);
    vec2 p = UV - .5;
    col *= 1.01 - .33 * dot(p,p);
    COLOR = vec4(col, 1.);
}
