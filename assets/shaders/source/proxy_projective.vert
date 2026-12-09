#version 450
// 齐次 4×4 行向量投影，将 W 保留至 GPU 裁剪与透视 UV 插值阶段。
layout(set=1,binding=0) uniform Projection {
    vec4 rowX;
    vec4 rowY;
    vec4 rowW;
} transform;
layout(location=0) in vec2 position;
layout(location=1) in vec2 texcoord;
layout(location=2) in vec4 color;
layout(location=0) out vec2 uv;
layout(location=1) out vec4 tint;
void main() {
    vec4 source = vec4(position, 0., 1.);
    vec2 p = vec2(dot(source, transform.rowX), dot(source, transform.rowY));
    float w = dot(source, transform.rowW);
    gl_Position = vec4(p.x / 160. - w, w - p.y / 90., 0., w);
    uv = texcoord;
    tint = color;
}
