// Original-resolution group mask: red stores intensity, green stores coverage.
// Both channels use XOR blending; equal overlapping white texels cancel.
vec4 fireworkCutout(vec4 c) {
    if (c.a <= 1.0 / 255.0) discard;
    return vec4(c.r, c.a, 0.0, 1.0);
}
vec4 fireworkComposite(vec2 mask, vec4 tint) {
    return vec4(tint.rgb * mask.r, mask.g * tint.a);
}
