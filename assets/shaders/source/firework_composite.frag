#version 450
#extension GL_GOOGLE_include_directive : require
#include "firework.glsl"
layout(set=2,binding=0) uniform sampler2D maskImage;
layout(set=3,binding=0) uniform Parameters { vec4 tint; } p;
layout(location=0) in vec2 uv;
layout(location=0) out vec4 result;
void main() { result = fireworkComposite(texture(maskImage,uv).rg,p.tint); }
