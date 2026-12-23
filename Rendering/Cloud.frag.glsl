#version 450
//FRAME
//ATMOSPHERE
layout(location=0) flat in vec3 color;
layout(location=1) in vec3 relative;
layout(location=2) flat in vec4 fade;
layout(location=3) in vec3 localPoint;
layout(location=4) flat in vec3 localEye;
layout(location=5) flat in float cloudPhase;
layout(location=0) out vec4 outputColor;

float dither(uvec2 pixel) {
    // Four-by-four Bayer thresholds with no sampled texture and no blending pass.
    uvec2 p = pixel & 3u;
    uint a = ((p.x^p.y)&1u)*2u + (p.y&1u);
    uint b = (((p.x^p.y)>>1u)&1u)*2u + ((p.y>>1u)&1u);
    return (float(a*4u+b)+.5)/16.0;
}

float cloudDensity(vec3 p) {
    // Broad overlapping volumes with faceted, low-frequency internal variation.
    float body = max(1.0-length(p*vec3(.80,1.0,.90)),
        max(.74-length(p-vec3(-.48,.08,.06)), .73-length(p-vec3(.45,.10,-.10))));
    float detail = .86 + .14*sin(dot(floor(p*7.0),vec3(1.7,2.3,3.1))+cloudPhase);
    return smoothstep(-.12,.38,body)*detail;
}

void main() {
    if (frame.celestial.y < 1.0 && detailThreshold(gl_FragCoord.xy) >= frame.celestial.y) discard;
    float distance = length(relative);
    float threshold = dither(uvec2(gl_FragCoord.xy));
    float grain = fract(52.9829189*fract(dot(floor(gl_FragCoord.xy),vec2(.06711056,.00583715))));
    float lod = fade.w > .5 ? 1.0-grain : grain;
    vec3 ray = normalize(localPoint-localEye);
    float b = dot(localEye,ray);
    float discriminant = b*b-dot(localEye,localEye)+1.8*1.8;
    if (discriminant <= 0.0) discard;
    float root = sqrt(discriminant);
    float start = max(0.0,-b-root);
    float end = max(start,-b+root);
    float stepSize = (end-start)/8.0;
    float column = 0.0;
    for (int i=0; i<8; ++i)
        column += cloudDensity(localEye+ray*(start+(float(i)+.5)*stepSize))*stepSize;
    float density = 1.0-exp(-column*12.0*fade.z);
    // Compressed miniature atmospheres place clouds visibly high above the surface.
    // From orbit, soften their contribution beyond the planetary limb; the fade
    // disappears continuously during descent and leaves ground views unchanged.
    if (frame.planetary.x > .0001 && frame.weather.w < .5) {
        vec3 eye = eyePosition();
        float shellTop = max(frame.lowCloud.y, frame.highCloud.y);
        float orbitalView = smoothstep(shellTop + .05, shellTop + .45, length(eye));
        float impact = length(cross(eye, relative / distance));
        density *= 1.0 - orbitalView * smoothstep(1.02, 1.10, impact);
    }
    if (fade.y < lod || density < threshold) discard;
    if (frame.weather.w > .5) {
        vec2 deck = sphereInterval(eyePosition(),relative/distance,frame.airGeometry.w);
        if (deck.x > 0.0 && deck.x < distance*frame.planetary.x) discard;
    }
    outputColor = vec4(reticle(color,gl_FragCoord.xy),1.0);
}
