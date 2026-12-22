#version 450
//FRAME
//ATMOSPHERE
layout(location=0) in vec2 screen;
layout(location=0) out vec4 outputColor;
layout(early_fragment_tests) in;

struct CelestialDisc {
    vec4 directionRadius;
    vec4 lightKind;
    vec4 colorSeed;
    vec4 rotation;
};
layout(set=1,binding=0,std140) uniform CelestialField {
    vec4 info;
    CelestialDisc discs[96];
} field;

vec3 drawCelestialDiscs(vec3 background, vec3 ray) {
    for (int i = 0; i < int(field.info.x); i++) {
        CelestialDisc disc = field.discs[i];
        vec3 axis = disc.directionRadius.xyz;
        if (dot(ray,axis) <= 0.0) continue;
        float physicalRadius = disc.directionRadius.w;
        float radius = max(physicalRadius,field.info.y*.92);
        float angularOffset = length(cross(ray,axis));
        float fade = field.info.y*.62;
        if (angularOffset > radius+fade) continue;
        float coverage = 1.0-smoothstep(radius-fade,radius+fade,angularOffset);
        vec3 tint = disc.colorSeed.rgb;
        vec3 lateral = (ray-axis*dot(ray,axis))/radius;
        float depth = sqrt(max(0.0,1.0-dot(lateral,lateral)));
        vec3 normal = normalize(lateral-axis*depth);
        float light = max(0.0,dot(normal,disc.lightKind.xyz));
        float seed = disc.colorSeed.w;
        vec2 texturePlane = vec2(disc.rotation.y*normal.x-disc.rotation.x*normal.z,
            disc.rotation.x*normal.x+disc.rotation.y*normal.z);
        vec3 textureDirection = vec3(texturePlane.x,normal.y,texturePlane.y);
        float pattern = cloudNoise(textureDirection*9.0+seed)*.65+cloudNoise(textureDirection*26.0+seed*1.7)*.35;
        if (disc.lightKind.w > 1.5) {
            vec3 core = pow(tint,vec3(2.4))*mix(.75,2.8,depth)*mix(.76,1.45,pattern);
            background = mix(background,core,coverage);
            continue;
        }
        if (disc.lightKind.w > .5) pattern = .5+.43*sin(normal.y*45.0+pattern*4.0);
        vec3 albedo = pow(tint,vec3(2.2))*mix(.38,1.27,pattern);
        float rim = pow(1.0-depth,4.0)*smoothstep(-.25,.55,dot(normal,disc.lightKind.xyz));
        vec3 shade = albedo*(.022+.86*light) + mix(tint,vec3(.29,.58,.98),.55)*rim*.27*disc.rotation.z;
        if (physicalRadius < field.info.y*1.3) shade = max(shade,tint*.12);
        background = mix(background,shade,coverage);
    }
    return background;
}

void main() {
    vec3 ray = normalize(frame.forward.xyz + (screen.x-frame.right.w)*frame.right.xyz - screen.y*frame.up.xyz);
    vec3 eye = eyePosition();
    vec2 ground = sphereInterval(eye,ray,frame.airGeometry.w);
    float limit = ground.x > 0.0 && ground.x < ground.y ? ground.x : 1e8;
    AirLight air = integrateSky(eye,ray,limit);
    vec3 boundary = vec3(0.0);
    if (limit >= 1e8 || frame.celestial.y < 1.0) {
        boundary = spaceRadiance(ray,dot(air.radiance,vec3(.2126,.7152,.0722)));
        if (frame.celestial.x > 0.0) boundary = drawCelestialDiscs(boundary,ray);
    }
    else if (frame.weather.w > .5) {
        // Giant planets have an opaque lower cloud boundary at the reference sphere.
        vec3 p = eye+ray*limit;
        vec3 radial = normalize(p);
        // Visible-band reflectance of a deeper cloud with absorbing chromophores beneath ammonia belts.
        vec3 albedo = frame.weather.w > 1.5 ? vec3(.50,.35,.24) : vec3(.61);
        if (frame.lowCloud.w > 0.0) {
            float eddy = cloudNoise(radial*14.0+frame.weather.xyz);
            float band = smoothstep(.1,.87,.5+.5*sin(radial.y*55.0+2.7*eddy));
            albedo = mix(albedo,vec3(.74,.74,.70),band*(.68+.28*eddy));
        }
        boundary = albedo*(sunIrradiance(p)*max(0.0,dot(radial,frame.sun.xyz))/pi + diffuseIllumination(p));
    }
    vec3 color = displayColor(boundary*air.transmittance + air.radiance);
    if (frame.liquid.w > 0.0) {
        float upward = max(0.0,dot(ray,frame.eyeRadial.xyz));
        color = frame.liquid.rgb * (.32 + .38*upward*exp(-frame.liquid.w*.12));
    }
    outputColor = vec4(reticle(color,gl_FragCoord.xy),1);
}
