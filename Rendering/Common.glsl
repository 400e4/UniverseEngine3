layout(set=0,binding=0,std140) uniform Frame {
    mat4 viewProjection;
    vec4 right;
    vec4 up;
    vec4 forward;
    vec4 eyeRadial;
    vec4 planetary;
    vec4 sun;
    vec4 hud;
    vec4 liquid;
    vec4 water;
    vec4 airGeometry;
    vec4 rayleigh;
    vec4 gasAbsorption;
    vec4 aerosolScattering;
    vec4 aerosolExtinction;
    vec4 lowCloud;
    vec4 highCloud;
    vec4 weather;
    vec4 celestial;
} frame;

float detailThreshold(vec2 pixel) {
    return fract(52.9829189*fract(dot(floor(pixel),vec2(.06711056,.00583715))));
}

vec3 reticle(vec3 color, vec2 pixel) {
    vec2 p = abs(pixel - frame.hud.xy);
    float arm = max(step(p.x, 1.15) * step(4.0,p.y) * step(p.y,9.0),
                    step(p.y, 1.15) * step(4.0,p.x) * step(p.x,9.0));
    vec3 ink = mix(vec3(.88,.98,1),vec3(.30,1,.79),frame.hud.w);
    return mix(color,ink,arm * frame.hud.z * .91);
}


