#version 450
layout(location=0) out vec2 uv;
layout(location=1) out vec4 tint;
// GameMaker surface quad, top-left UV origin; use the same diagonal as sprite draws.
const vec2 corners[6]=vec2[](vec2(0,0),vec2(1,0),vec2(0,1),vec2(0,1),vec2(1,0),vec2(1,1));
void main(){
    tint=vec4(1);
    uv=corners[gl_VertexIndex];
    gl_Position=vec4(2.0*uv.x-1.0,1.0-2.0*uv.y,0.0,1.0);
}
