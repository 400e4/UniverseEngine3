const float pi = 3.14159265;
const vec3 sunlight = vec3(1.0,.98,.94);

struct AirLight {
    vec3 transmittance;
    vec3 radiance;
};

vec3 eyePosition() { return frame.eyeRadial.xyz * frame.eyeRadial.w; }

vec2 sphereInterval(vec3 origin, vec3 ray, float radius) {
    float toward = dot(origin,ray);
    // The perpendicular distance avoids subtracting the orbital distance squared from a near-tangent discriminant.
    vec3 perpendicular = cross(origin,ray);
    float discriminant = radius*radius - dot(perpendicular,perpendicular);
    if (discriminant < 0.0) return vec2(1e8,-1e8);
    float root = sqrt(discriminant);
    return vec2(-toward-root,-toward+root);
}

bool planetShadows(vec3 origin, vec3 direction) {
    if (dot(origin,direction) >= 0.0) return false;
    vec2 hit = sphereInterval(origin,direction,min(length(origin),frame.airGeometry.w));
    return hit.y > 0.0;
}

float exponentialColumn(float radius, float mu, float scaleHeight) {
    // Curvature limits the slant column at grazing incidence. For an unblocked dipping ray,
    // integrate both sides of the tangent and remove the part behind the sample.
    float upwardMu = abs(mu);
    float vertical = exp(clamp((1.0-radius)/scaleHeight,-45.0,2.0));
    float denominator = .5*(upwardMu + sqrt(upwardMu*upwardMu + 8.0*scaleHeight/(pi*radius)));
    float upward = vertical / denominator;
    if (mu >= 0.0) return upward;
    float tangent = radius*sqrt(max(0.0,1.0-mu*mu));
    float halfColumn = exp(clamp((1.0-tangent)/scaleHeight,-45.0,2.0)) * sqrt(pi*tangent/(2.0*scaleHeight));
    return max(0.0,2.0*halfColumn-upward);
}

float latticeHash(ivec3 point) {
    uvec3 p = uvec3(point);
    uint bits = (p.x * 0x9e3779b9u) ^ (p.y * 0x85ebca6bu) ^ (p.z * 0xc2b2ae35u);
    bits ^= bits >> 16;
    bits *= 0x7feb352du;
    bits ^= bits >> 15;
    bits *= 0x846ca68bu;
    bits ^= bits >> 16;
    return float(bits >> 8)*(1.0/16777216.0);
}

float cloudNoise(vec3 point) {
    ivec3 cell = ivec3(floor(point));
    vec3 f = fract(point);
    f = f*f*(3.0-2.0*f);
    vec4 a = vec4(latticeHash(cell),latticeHash(cell+ivec3(1,0,0)),
        latticeHash(cell+ivec3(0,1,0)),latticeHash(cell+ivec3(1,1,0)));
    vec4 b = vec4(latticeHash(cell+ivec3(0,0,1)),latticeHash(cell+ivec3(1,0,1)),
        latticeHash(cell+ivec3(0,1,1)),latticeHash(cell+ivec3(1,1,1)));
    vec4 v = mix(a,b,f.z);
    return mix(mix(v.x,v.y,f.x),mix(v.z,v.w,f.x),f.y);
}

vec3 sunIrradiance(vec3 position) {
    vec3 sun = frame.sun.xyz;
    if (planetShadows(position,sun)) return vec3(0.0);
    if (frame.airGeometry.x <= 0.0) return sunlight;
    float radius = length(position);
    float mu = clamp(dot(position,sun)/radius,-1.0,1.0);
    float gasColumn = exponentialColumn(radius,mu,frame.airGeometry.x);
    float aerosolColumn = exponentialColumn(radius,mu,frame.airGeometry.z);
    return sunlight*exp(-(frame.rayleigh.rgb+frame.gasAbsorption.rgb)*gasColumn -
        frame.aerosolExtinction.rgb*aerosolColumn);
}

float overcastTransmission(float radius, vec4 layer) {
    float overcast = smoothstep(.72,1.0,layer.z) * (1.0-smoothstep(layer.x,max(layer.x+1e-6,layer.y),radius));
    return 1.0 - .88*overcast*(1.0-exp(-layer.w*(layer.y-layer.x)*.23));
}

vec3 diffuseIllumination(vec3 position) {
    if (frame.airGeometry.x <= 0.0) return vec3(0.0);
    float radius = length(position);
    float mu = dot(position,frame.sun.xyz)/radius;
    float gasColumn = exp(clamp((1.0-radius)/frame.airGeometry.x,-45.0,2.0));
    float aerosolColumn = exp(clamp((1.0-radius)/frame.airGeometry.z,-45.0,2.0));
    vec3 gas = frame.rayleigh.rgb*gasColumn;
    vec3 aerosol = frame.aerosolScattering.rgb*aerosolColumn;
    vec3 absorption = frame.gasAbsorption.rgb*gasColumn +
        (frame.aerosolExtinction.rgb-frame.aerosolScattering.rgb)*aerosolColumn;
    vec3 transport = 1.0 + .18*gas + .12*aerosol;
    return sunlight * (.32*smoothstep(-.17,.62,mu)) * (1.0-exp(-gas-aerosol))*exp(-.85*absorption)/transport;
}

float henyeyGreenstein(float mu, float g) {
    float d = 1.0 + g*g - 2.0*g*mu;
    return (1.0-g*g)/(4.0*pi*d*sqrt(d));
}

vec2 airDensity(float radius) {
    vec2 heights = frame.airGeometry.xz;
    float taper = smoothstep(0.0,heights.x*.75,frame.airGeometry.y-radius);
    return exp(clamp((1.0-radius)/heights,vec2(-45.0),vec2(2.0)))*taper/heights;
}

vec3 aerosolPhase(float mu) {
    // The narrow, wavelength-dependent dust lobe produces the Martian blue solar aureole.
    return mix(vec3(henyeyGreenstein(mu,frame.aerosolScattering.w)),
        vec3(henyeyGreenstein(mu,.93)),vec3(.015,.095,.43)*frame.aerosolExtinction.w);
}

AirLight scatterColumn(vec2 column, float molecularPhase, vec3 particlePhase, vec3 light, vec3 diffuse) {
    vec3 molecular = frame.rayleigh.rgb*column.x;
    vec3 particles = frame.aerosolScattering.rgb*column.y;
    vec3 depth = molecular + frame.gasAbsorption.rgb*column.x + frame.aerosolExtinction.rgb*column.y;
    vec3 scatter = (molecular*molecularPhase + particles*particlePhase)*light + (molecular+particles)*diffuse*.31;
    vec3 transmission = exp(-depth);
    return AirLight(transmission,scatter*(1.0-transmission)/max(depth,vec3(1e-6)));
}

AirLight integrateSky(vec3 origin, vec3 ray, float limit) {
    AirLight result = AirLight(vec3(1.0),vec3(0.0));
    if (frame.airGeometry.x <= 0.0) return result;
    vec2 interval = sphereInterval(origin,ray,frame.airGeometry.y);
    float start = max(0.0,interval.x);
    float end = min(limit,interval.y);
    if (start >= end) return result;

    float mu = clamp(dot(ray,frame.sun.xyz),-1.0,1.0);
    float rayleighPhase = 3.0*(1.0+mu*mu)/(16.0*pi);
    vec3 dust = aerosolPhase(mu);
    float closest = clamp(-dot(origin,ray),start,end);
    const int steps = 10;
    int nearSteps = closest <= start ? 0 : (closest >= end ? steps : steps/2);
    for (int i=0; i<steps; ++i) {
        float a, b;
        if (i < nearSteps) {
            float u = float(nearSteps-i)/float(nearSteps);
            float v = float(nearSteps-i-1)/float(nearSteps);
            a = closest-(closest-start)*u*u;
            b = closest-(closest-start)*v*v;
        } else {
            float u = float(i-nearSteps)/float(steps-nearSteps);
            float v = float(i-nearSteps+1)/float(steps-nearSteps);
            a = closest+(end-closest)*u*u;
            b = closest+(end-closest)*v*v;
        }
        vec3 p = origin+ray*((a+b)*.5);
        vec2 column = airDensity(length(p))*(b-a);
        if (max(column.x,column.y) < 1e-6) continue;
        AirLight stepLight = scatterColumn(column,rayleighPhase,dust,sunIrradiance(p),diffuseIllumination(p));
        result.radiance += result.transmittance*stepLight.radiance;
        result.transmittance *= stepLight.transmittance;
        if (max(max(result.transmittance.r,result.transmittance.g),result.transmittance.b) < .001) break;
    }
    return result;
}

AirLight aerialPerspective(vec3 origin, vec3 ray, float limit, vec3 incident, vec3 diffuse) {
    if (frame.airGeometry.x <= 0.0) return AirLight(vec3(1.0),vec3(0.0));
    vec3 attenuation = (frame.rayleigh.rgb+frame.gasAbsorption.rgb)/frame.airGeometry.x +
        frame.aerosolExtinction.rgb/frame.airGeometry.z;
    if (limit*max(max(attenuation.r,attenuation.g),attenuation.b) < .005) return AirLight(vec3(1.0),vec3(0.0));
    vec2 interval = sphereInterval(origin,ray,frame.airGeometry.y);
    float start = max(0.0,interval.x);
    float end = min(limit,interval.y);
    if (start >= end) return AirLight(vec3(1.0),vec3(0.0));

    float span = end-start;
    vec2 column;
    if (span < min(frame.airGeometry.x,frame.airGeometry.z)*.25) {
        column = airDensity(length(origin+ray*((start+end)*.5)))*span;
    } else {
        // Two samples biased toward the lower end of the ray, where the molecular column is concentrated.
        bool towardSurface = length(origin+ray*end) < length(origin+ray*start);
        float lower = towardSurface ? end : start;
        float direction = towardSurface ? -1.0 : 1.0;
        column = span*(.25*airDensity(length(origin+ray*(lower+direction*span*.07))) +
            .75*airDensity(length(origin+ray*(lower+direction*span*.48))));
    }
    float mu = clamp(dot(ray,frame.sun.xyz),-1.0,1.0);
    return scatterColumn(column,3.0*(1.0+mu*mu)/(16.0*pi),aerosolPhase(mu),incident,diffuse);
}

vec3 reflectedSky(vec3 position, vec3 ray, vec3 incident, vec3 diffuse) {
    if (frame.airGeometry.x <= 0.0) return vec3(0.0);
    float radius = length(position);
    float cosine = max(0.0,dot(ray,position)/radius);
    vec2 column = vec2(exponentialColumn(radius,cosine,frame.airGeometry.x),
        exponentialColumn(radius,cosine,frame.airGeometry.z));
    float mu = clamp(dot(ray,frame.sun.xyz),-1.0,1.0);
    return scatterColumn(column,3.0*(1.0+mu*mu)/(16.0*pi),aerosolPhase(mu),incident,diffuse).radiance;
}

vec3 spaceRadiance(vec3 ray, float skyLuminance) {
    float alignment = dot(ray,frame.sun.xyz);
    float disk = 1.0-smoothstep(.0038,.0055,length(cross(ray,frame.sun.xyz)));
    if (alignment < 0.0) disk = 0.0;
    vec3 cell = ray * 270.0;
    float stars = smoothstep(.997,1.0,latticeHash(ivec3(floor(cell)))) * (1.0-smoothstep(.08,.45,length(fract(cell)-.5)));
    return stars*vec3(.42,.57,.74)*exp(-skyLuminance*210.0) + (frame.celestial.x > 0.0 ? vec3(0.0) : sunlight*disk*55.0);
}

vec3 displayColor(vec3 radiance) {
    vec3 mapped = 1.0-exp(-max(vec3(0.0),radiance)*3.1);
    return mix(12.92*mapped,1.055*pow(mapped,vec3(1.0/2.4))-.055,step(vec3(.0031308),mapped));
}
