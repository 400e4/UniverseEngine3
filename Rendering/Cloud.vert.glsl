#version 450
//FRAME
//ATMOSPHERE
layout(location=0) in vec3 basePoint;
layout(location=1) in vec3 baseNormal;
layout(location=2) in vec3 alternatePoint;
layout(location=3) in vec3 alternateNormal;
layout(location=4) in vec4 centerWidth;
layout(location=5) in vec4 upHeight;
layout(location=6) in vec4 eastDepth;
layout(location=7) in vec4 colorPhase;
layout(location=8) in vec4 visibility;
layout(location=0) flat out vec3 color;
layout(location=1) out vec3 relative;
layout(location=2) flat out vec4 fade;
layout(location=3) out vec3 localPoint;
layout(location=4) flat out vec3 localEye;
layout(location=5) flat out float cloudPhase;

void main() {
    float phase = abs(colorPhase.w)*6.2831853;
    vec3 east = eastDepth.xyz;
    vec3 north = cross(east,upHeight.xyz);
    bool joined = colorPhase.w < 0.0;
    vec3 horizontal = joined ? east : east*cos(phase)+north*sin(phase);
    mat3 orientation = mat3(horizontal,upHeight.xyz,cross(horizontal,upHeight.xyz));
    vec3 scale = vec3(centerWidth.w,upHeight.w,eastDepth.w);
    // Both templates share the same angular topology. Interpolation and displacement keep the bank sealed.
    float shape = joined ? .96 : fract(colorPhase.w*7.183);
    vec3 point = mix(basePoint,alternatePoint,shape);
    vec3 normal = mix(baseNormal,alternateNormal,shape);
    float displacement = 1.0+.046*sin(dot(point,vec3(3.1,2.7,4.2))+phase+frame.planetary.w*.14)
        +.022*cos(dot(point,vec3(-4.5,3.0,2.8))-phase);
    relative = centerWidth.xyz + orientation*(point*scale*displacement);
    localPoint = point*displacement;
    localEye = transpose(orientation)*(-centerWidth.xyz)/scale;
    cloudPhase = phase;
    gl_Position = frame.viewProjection*vec4(relative,1.0);

    vec3 eye = eyePosition();
    vec3 center = eye+centerWidth.xyz*frame.planetary.x;
    vec3 incoming = sunIrradiance(center);
    vec3 ambient = diffuseIllumination(center);
    vec3 face = normalize(orientation*(normal/scale));
    float sunward = dot(face,frame.sun.xyz);
    float day = smoothstep(-.13,.33,dot(upHeight.xyz,frame.sun.xyz));
    float wrap = clamp((sunward+.42)/1.42,0.0,1.0);
    float upper = smoothstep(-.85,.75,dot(face,upHeight.xyz));
    vec3 skyBounce = mix(vec3(.014,.023,.055),vec3(.056,.057,.061),upper)*day;
    vec3 irradiance = incoming*(.036+.33*wrap) + ambient*(.40+.23*upper) + skyBounce;
    vec3 cloud = colorPhase.rgb*irradiance;
    float distance = length(centerWidth.xyz);
    if (distance > .001) {
        AirLight air = aerialPerspective(eye,centerWidth.xyz/distance,distance*frame.planetary.x,incoming,ambient);
        cloud = cloud*air.transmittance+air.radiance;
    }
    // Constant face lighting keeps each low-poly plane legible after tonemapping.
    color = displayColor(cloud) * (.68 + .32*clamp(.45*wrap+.55*upper,0.0,1.0));
    fade = vec4(upHeight.w,visibility.y,1.0-exp(-visibility.z*.85),visibility.w);
}
