#version 450
// 输入位置已经变换到 320×180 逻辑画布，左上角是原点。
layout(location=0) in vec2 position;
layout(location=1) in vec2 texcoord;
layout(location=2) in vec4 color;
layout(location=0) out vec2 uv;
layout(location=1) out vec4 tint;
void main() {
    gl_Position = vec4(position / vec2(160., -90.) + vec2(-1., 1.), 0., 1.);
    uv = texcoord;
    tint = color;
}
