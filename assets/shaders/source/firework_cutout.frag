#version 450
#extension GL_GOOGLE_include_directive : require
#include "firework.glsl"
layout(set=2,binding=0) uniform sampler2D atlasNearest;
layout(set=2,binding=1) uniform sampler2D atlasLinear;
layout(location=0) in vec2 uv;
layout(location=1) in vec4 tint;
layout(location=2) in vec2 logicalPosition;
layout(location=3) flat in vec4 clipRect;
layout(location=4) flat in uint linearSampling;
layout(location=0) out vec4 result;
void main() {
    if (any(lessThan(logicalPosition, clipRect.xy)) || any(greaterThanEqual(logicalPosition, clipRect.zw))) discard;
    result = fireworkCutout((linearSampling != 0u ? texture(atlasLinear,uv) : texture(atlasNearest,uv))*tint);
}
