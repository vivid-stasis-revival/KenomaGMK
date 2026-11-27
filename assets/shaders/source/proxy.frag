#version 450
// SDL GPU 片段资源集 2 用于采样器，集 3 用于 uniform。
layout(set=2,binding=0) uniform sampler2D image;
layout(set=3,binding=0) uniform Parameters {
    vec4 waveX;
    vec4 waveY;
    vec4 maskStart;
    vec4 maskFade;
} settings;
layout(location=0) in vec2 uv;
layout(location=1) in vec4 tint;
layout(location=0) out vec4 color;
void main() {
    // 遮罩使用未变形的源坐标，四边顺序为上、下、左、右。
    vec4 distances = vec4(uv.y, 1.-uv.y, uv.x, 1.-uv.x) - settings.maskStart;
    vec4 edge = clamp(distances / max(settings.maskFade, vec4(.0001)), 0., 1.);
    const float pi = 3.1415927;
    float time = settings.waveX.w;
    float x = sin(time * settings.waveX.x * pi + 180.*pi*uv.y/settings.waveX.y) * settings.waveX.z / 320.;
    float y = cos(time * settings.waveY.x * pi + 180.*pi*uv.x/settings.waveY.y) * settings.waveY.z / 180.;
    color = texture(image, uv + vec2(x, y));
    if (settings.waveY.w > .5 && color.a > 0.) color.rgb /= color.a;
    color *= tint;
    color.a *= edge.x * edge.y * edge.z * edge.w;
}
