#version 450
//FRAME
layout(set=1,binding=0,std140) uniform Tile { vec4 offset; } tile;
layout(location=0) in vec3 position;
layout(location=1) in vec3 normal;
layout(location=2) in vec4 surface;
layout(location=3) in float liquidDepth;
layout(location=0) out vec3 relative;
layout(location=1) flat out vec3 facet;
layout(location=2) flat out vec4 material;
layout(location=3) out float depth;
layout(location=4) flat out float facetTint;
void main() {
    relative = position + tile.offset.xyz;
    facet = normal;
    material = surface;
    depth = liquidDepth;
    facetTint = 1.0;
    if (surface.a == 1.0 || surface.a >= 3.0) {
        vec3 eye = frame.eyeRadial.xyz*frame.eyeRadial.w;
        vec3 facePoint = (eye + relative*frame.planetary.x)/frame.planetary.x;
        uvec3 cell = uvec3(ivec3(floor(facePoint*.25)));
        uint hash = cell.x*0x8da6b343u ^ cell.y*0xd8163841u ^ cell.z*0xcb1ab31fu;
        hash ^= hash >> 16;
        hash *= 0x7feb352du;
        hash ^= hash >> 15;
        facetTint = .94 + .12*(float(hash & 0x00ffffffu)/16777216.0);
    }
    gl_Position = frame.viewProjection * vec4(relative,1);
}
