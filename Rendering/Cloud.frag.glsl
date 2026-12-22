#version 450
//FRAME
//ATMOSPHERE
layout(location=0) in vec3 color;
layout(location=1) in vec3 relative;
layout(location=2) flat in vec4 fade;
layout(location=0) out vec4 outputColor;

float dither(uvec2 pixel) {
    // Four-by-four Bayer thresholds with no sampled texture and no blending pass.
    uvec2 p = pixel & 3u;
    uint a = ((p.x^p.y)&1u)*2u + (p.y&1u);
    uint b = (((p.x^p.y)>>1u)&1u)*2u + ((p.y>>1u)&1u);
    return (float(a*4u+b)+.5)/16.0;
}

float layerMask(float altitude, vec4 layer) {
    if (layer.w <= 0.0) return 0.0;
    float transition = (layer.y-layer.x)*.10;
    return smoothstep(layer.x-transition,layer.x+transition,altitude)
        *(1.0-smoothstep(layer.y-transition,layer.y+transition,altitude));
}

void main() {
    if (frame.celestial.y < 1.0 && detailThreshold(gl_FragCoord.xy) >= frame.celestial.y) discard;
    float distance = length(relative);
    float nearFade = smoothstep(fade.x*.11,max(fade.x*.85,.12),distance);
    float threshold = dither(uvec2(gl_FragCoord.xy));
    float grain = fract(52.9829189*fract(dot(floor(gl_FragCoord.xy),vec2(.06711056,.00583715))));
    float lod = fade.w > .5 ? 1.0-grain : grain;
    float altitude = length(eyePosition() + relative * frame.planetary.x);
    float density = max(layerMask(altitude,frame.lowCloud),layerMask(altitude,frame.highCloud));
    if (fade.y < lod || fade.z*nearFade*density < threshold) discard;
    if (frame.weather.w > .5) {
        vec2 deck = sphereInterval(eyePosition(),relative/distance,frame.airGeometry.w);
        if (deck.x > 0.0 && deck.x < distance*frame.planetary.x) discard;
    }
    outputColor = vec4(reticle(color,gl_FragCoord.xy),1.0);
}
