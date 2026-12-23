#version 450
//FRAME
//ATMOSPHERE
layout(location=0) in vec3 relative;
layout(location=1) in vec3 facet;
layout(location=2) in vec4 material;
layout(location=3) in float liquidDepth;
layout(location=4) flat in float facetTint;
layout(location=5) in float shoreDistance;
layout(location=0) out vec4 outputColor;

float shoreHash(vec3 p) {
    return fract(sin(dot(p,vec3(127.1,311.7,74.7)))*43758.5453);
}

float shoreNoise(vec3 p) {
    vec3 cell = floor(p), f = fract(p);
    f = f*f*(3.0-2.0*f);
    float a = mix(shoreHash(cell), shoreHash(cell+vec3(1,0,0)), f.x);
    float b = mix(shoreHash(cell+vec3(0,1,0)), shoreHash(cell+vec3(1,1,0)), f.x);
    float c = mix(shoreHash(cell+vec3(0,0,1)), shoreHash(cell+vec3(1,0,1)), f.x);
    float d = mix(shoreHash(cell+vec3(0,1,1)), shoreHash(cell+vec3(1,1,1)), f.x);
    return mix(mix(a,b,f.y),mix(c,d,f.y),f.z);
}

void main() {
    if (frame.celestial.y < 1.0 && detailThreshold(gl_FragCoord.xy) >= frame.celestial.y) discard;
    vec3 eye = eyePosition();
    vec3 point = eye + relative*frame.planetary.x;
    vec3 radial = normalize(point);
    vec3 sun = frame.sun.xyz;
    // Fade triangle-to-triangle lighting when a terrain facet occupies only a few
    // screen pixels. Keep the authored low-poly normals at close range, where their
    // silhouettes and shading remain resolvable.
    float geometricDetail = material.a < .5
        ? 1.0-smoothstep(.5,8.0,length(fwidth(relative*frame.planetary.x))) : 1.0;
    vec3 n = normalize(mix(radial,normalize(facet),geometricDetail));
    vec3 view = normalize(-relative);
    float distance = length(relative);
    float waterDetail = 1.0-smoothstep(.35,1.6,length(fwidth(relative*.51)));
    float polar = dot(radial,n);
    float outdoor = clamp(.43 + .57*polar,.05,1);
    float headlamp = pow(max(0,dot(-view,frame.forward.xyz)),9) * exp(-distance*.09) * max(0,dot(n,view));
    vec3 lamp = vec3(.31,.38,.48)*headlamp;
    vec3 sunLight = sunIrradiance(point);
    vec3 skyLight = diffuseIllumination(point);
    float radius = length(point);
    float overcast = overcastTransmission(radius,frame.lowCloud)*overcastTransmission(radius,frame.highCloud);
    vec3 direct = sunLight*(overcast*max(0,dot(n,sun))/pi);
    vec3 diffuse = skyLight*outdoor;
    float depth = max(liquidDepth,0.0);
    vec3 albedo = pow(material.rgb,vec3(2.2));
    bool localLiquid = material.a >= 6.0;
    float liquidKind = localLiquid ? material.a - 3.0 : material.a;
    if ((material.a == 1.0 || material.a >= 3.0) && material.a != 8.0) {
        float deepWater = smoothstep(liquidKind == 3.0 ? .4 : 1.0,
            liquidKind == 3.0 ? 8.0 : 32.0,depth);
        vec3 shallowColor = liquidKind == 4.0 ? vec3(.34,.55,.57) :
            liquidKind == 5.0 ? vec3(.31,.76,.84) :
            liquidKind == 3.0 ? vec3(.30,.74,.84) : vec3(.32,.76,.85);
        vec3 deepColor = liquidKind == 4.0 ? vec3(.08,.23,.29) :
            liquidKind == 5.0 ? vec3(.06,.34,.56) :
            liquidKind == 3.0 ? vec3(.07,.36,.60) : vec3(.08,.36,.60);
        albedo = pow(mix(shallowColor,deepColor,deepWater),vec3(2.2));
    }
    albedo *= mix(1.0,facetTint,geometricDetail);
    vec3 color = albedo*(direct+diffuse+lamp);
    if (frame.celestial.x > 0.0)
        color += albedo * vec3(.010,.016,.029) * (1.0-smoothstep(-.10,.22,dot(radial,sun)));
    if (material.a == 1.0 || material.a >= 3.0) {
        float facing = dot(n,view);
        bool underwater = frame.liquid.w > 0;
        if ((!underwater && facing < 0) || (underwater && (facing > 0 || dot(-view,frame.eyeRadial.xyz) < 0)))
            discard;
        vec3 waterPoint = point/frame.planetary.x;
        vec3 cell = floor(waterPoint * 1.4);
        float facetWave = shoreNoise(cell*.42 + vec3(.08,-.06,.07)*frame.planetary.w);
        color *= mix(.68,1.28,facetWave);
        float broadWaveDetail = 1.0-smoothstep(.04,.3,length(fwidth(waterPoint*.004)));
        vec3 swell = vec3(
            sin(dot(waterPoint,vec3(.004,.002,.003))+frame.planetary.w*.24),
            sin(dot(waterPoint,vec3(.002,.006,-.003))-frame.planetary.w*.19),
            sin(dot(waterPoint,vec3(-.003,.004,.006))+frame.planetary.w*.16));
        vec3 wave = normalize(n +
            .05*broadWaveDetail*swell +
            .018*waterDetail*sin(relative*.14+frame.planetary.w*.35));
        float fresnel = .055 + .25*pow(1-clamp(abs(dot(wave,view)),0,1),5);
        if (!underwater && frame.planetary.z < .5) {
            vec3 reflection = reflect(-view,wave);
            if (dot(reflection,radial) < 0.0) reflection = reflect(-view,radial);
            float shine = pow(max(0,dot(reflect(-sun,wave),view)),32);
            vec3 reflectedLight = reflectedSky(point,reflection,sunLight,skyLight) + sunLight*(shine*.35*overcast);
            color = mix(color,reflectedLight,fresnel);
        }
        float noise = shoreNoise(waterPoint*.45 + vec3(.10,-.07,.08)*frame.planetary.w);
        float shoreWidth = mix(.25,1.3,noise);
        float shoreline = (1.0-smoothstep(shoreWidth*.35,shoreWidth,max(0.0,shoreDistance))) * smoothstep(.35,.6,noise);
        float foamStrength = material.a == 4.0 ? .24 : material.a == 5.0 ? .78 : .72;
        if (!localLiquid) color = mix(color,vec3(.82,.94,.92),shoreline*foamStrength);
    }
    if (frame.liquid.w <= 0.0) {
        float span = distance*frame.planetary.x;
        AirLight air = aerialPerspective(eye,-view,span,sunLight,skyLight);
        color = color*air.transmittance + air.radiance;
    }
    else if (frame.water.w > 0.0) {
        vec3 transmittance = exp(-frame.water.rgb*distance);
        vec3 scattering = pow(frame.liquid.rgb,vec3(2.2)) * (vec3(1.0)-transmittance) * frame.water.w;
        color = color*transmittance + scattering;
    }
    color = displayColor(color);
    outputColor = vec4(reticle(color,gl_FragCoord.xy),1.0);
}


