#version 450
//FRAME
layout(set=1,binding=0,std140) uniform Tile { vec4 offset; } tile;
layout(location=0) in vec3 position;
layout(location=1) in vec3 normal;
layout(location=2) in vec4 surface;
layout(location=3) in float liquidDepth;
layout(location=4) in float vertexFacetTint;
layout(location=5) in float vertexShoreDistance;
layout(location=0) out vec3 relative;
layout(location=1) out vec3 facet;
layout(location=2) out vec3 surfaceColor;
layout(location=3) out float depth;
layout(location=4) flat out float facetTint;
layout(location=5) out float shoreDistance;
layout(location=6) flat out float materialType;
void main() {
    relative = position + tile.offset.xyz;
    facet = normal;
    surfaceColor = surface.rgb;
    materialType = surface.a;
    depth = liquidDepth;
    facetTint = vertexFacetTint;
    shoreDistance = vertexShoreDistance;
    gl_Position = frame.viewProjection * vec4(relative,1);
}
