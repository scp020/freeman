#ifndef FREEMAN_WATER_OCEAN_INCLUDED
#define FREEMAN_WATER_OCEAN_INCLUDED

// All wave coordinates are in the undeformed mesh's local metres. Both meshes
// share the same origin; neither the eye position nor a per-tile seed is used.
float OceanHash(float2 p)
{
    float3 q = frac(p.xyx * float3(.1031, .1030, .0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

// Signed value noise and both partial derivatives. The derivatives bend the
// lighting normal along with the crest when the wave fronts change direction.
float3 OceanNoise(float2 p, float frequency)
{
    p *= frequency;
    float2 cell = floor(p), f = frac(p);
    float2 u = f*f*(3.0-2.0*f);
    float2 du = 6.0*f*(1.0-f)*frequency;
    float a = OceanHash(cell), b = OceanHash(cell + float2(1,0));
    float c = OceanHash(cell + float2(0,1)), d = OceanHash(cell + 1);
    float crossTerm = a - b - c + d;
    float value = a + (b-a)*u.x + (c-a)*u.y + crossTerm*u.x*u.y;
    return float3(value-.5, du*(float2(b-a,c-a) + crossTerm*u.yx));
}

struct OceanFrame
{
    float3 offset;
    float3 dx;
    float3 dz;
    float2 residual;
    float footprint;
};

void OceanBand(inout OceanFrame frame, float2 p, float t, float2 direction,
               float wavelength, float amplitude, float phaseOffset, float chop, float3 warp)
{
    // Filter out wavelengths below about four outer-ring edges. The first
    // ring starts at 6 m and has the exact same boundary vertices as the centre.
    float radius = max(length(p), .001);
    float transition = max(wavelength * 4.0, 1.0);
    float fade = saturate((radius - (6.0 + wavelength*2.0)) / transition);
    float weight = 1.0 - fade*fade*(3.0 - 2.0*fade);
    float2 dw = (-6.0*fade*(1.0-fade) / (radius*transition)) * p;
    float k = 6.283185307 / wavelength;
    float2 dir = normalize(direction);
    float phase = k * dot(dir,p) - sqrt(9.81*k)*t + phaseOffset + warp.x;
    float2 gradient = k*dir + warp.yz;
    float s,c;
    sincos(phase,s,c);

    // Limit total horizontal compression even for unusually tall, short waves.
    float horizontal = chop * min(amplitude, .055 / k);
    float3 delta = float3(dir.x*horizontal*c, amplitude*s, dir.y*horizontal*c);
    float3 deriv = float3(-dir.x*horizontal*s, amplitude*c, -dir.y*horizontal*s);
    // As geometry fades, transfer its missing slope to the pixel normal.
    // The pixel footprint suppresses sub-pixel glints near the horizon.
    float filterWeight = 1.0-smoothstep(.16,.48,frame.footprint / wavelength);
    frame.residual -= amplitude*c*gradient*((1.0-weight)*filterWeight);
    frame.offset += delta * weight;
    frame.dx += deriv*(weight*gradient.x) + delta*dw.x;
    frame.dz += deriv*(weight*gradient.y) + delta*dw.y;
}

OceanFrame OceanSpectrum(float2 p, float Time, float Height, float Length, float Speed,
                         float Chop, float Irregularity, float footprint)
{
    float L = max(Length,.5);
    float H = max(Height,0.0);
    float t = Time * Speed * .56;
    float3 a = OceanNoise(p - float2(.31,.09)*t, .42/L);
    float3 b = OceanNoise(p + float2(.07,-.24)*t + 13.7, .76/L);
    float3 w = Irregularity * (2.9*a + 1.6*b);
    float3 v = Irregularity * (2.1*b - 1.8*a);
    OceanFrame f;
    f.residual = 0;
    f.footprint = footprint;
    f.offset = 0;
    f.dx = float3(1,0,0);
    f.dz = float3(0,0,1);
    // Long cross-swell, the prevailing wave group, then shorter wind chop.
    OceanBand(f,p,t,float2(  .83, .55),L*3.71,H*.40, .31,Chop,w*.58);
    OceanBand(f,p,t,float2(  .48,-.88),L*2.47,H*.32,3.73,Chop,v*.76);
    OceanBand(f,p,t,float2(  .99, .12),L*1.73,H*.45,5.15,Chop,-v);
    OceanBand(f,p,t,float2( -.24, .97),L*1.24,H*.27,2.64,Chop,w+v*.2);
    OceanBand(f,p,t,float2(  .93, .36),L,     H*.50,1.34,Chop,w-v*.6);
    OceanBand(f,p,t,float2(  .79,-.61),L*.817,H*.30,4.28,Chop,v*1.4);
    OceanBand(f,p,t,float2(  .52, .85),L*.655,H*.22, .86,Chop,-w*1.2);
    OceanBand(f,p,t,float2(  .98,-.17),L*.523,H*.20,5.74,Chop,v+w*.8);
    OceanBand(f,p,t,float2( -.67, .74),L*.418,H*.125,3.2,Chop,w*1.53);
    OceanBand(f,p,t,float2(  .88, .47),L*.331,H*.108,2.1,Chop,v*1.8);
    OceanBand(f,p,t,float2(  .27, .96),L*.263,H*.074,4.8,Chop,w-v);
    OceanBand(f,p,t,float2(  .92,-.39),L*.197,H*.061,1.7,Chop,-v-w);

    return f;
}

void WaterOceanWaves_float(float3 Rest, float3 RestTangent, float3 Previous, float3 PreviousNormal,
                           float Ripple, float Time, float Height, float Length, float Speed,
                           float Blend, float Chop, float Irregularity,
                           out float3 Position, out float3 Normal, out float3 Tangent)
{
    Position = Previous;
    Normal = PreviousNormal;
    Tangent = RestTangent;
    UNITY_BRANCH if (Blend <= 0.0) return;

    float2 p = Rest.xz;
    OceanFrame f = OceanSpectrum(p,Time,Height,Length,Speed,Chop,Irregularity,0);
    // The two pre-existing texture heights contribute only capillary detail.
    f.offset.y += Ripple * (1.0-smoothstep(5.0,15.0,length(p)));
    Position = lerp(Previous, Rest+f.offset, Blend);
    Normal = normalize(lerp(PreviousNormal, normalize(cross(f.dz,f.dx)), Blend));
    Tangent = normalize(lerp(Tangent,normalize(f.dx),Blend));
}

// PositionOS in the pixel stage is the actual interpolated, displaced surface.
// Retain the crest mask's original units and thresholds for existing materials.
void WaterOceanCrest_float(float3 PositionOS, float Previous, float Height, float Blend, out float Crest)
{
    float rise = saturate(PositionOS.y / max(.05, Height*1.8));
    Crest = lerp(Previous, .00113*rise + .13*Previous, Blend);
}

// Rotate the decoded slope back into the grid's tangent frame.
float2 OceanRipple(UnityTexture2D map, float2 uv, float2 axis)
{
    float2 ortho = float2(-axis.y,axis.x);
    float2 coords = float2(dot(axis,uv),dot(ortho,uv));
    float3 n = UnpackNormal(SAMPLE_TEXTURE2D(map.tex,map.samplerstate,coords));
    return (axis*n.x + ortho*n.y) / max(.42,n.z);
}

void WaterOceanDetail_float(UnityTexture2D Ripples, float2 UV1, float2 UV2, float4 GridUV,
                            float Time, float3 BaseNormal, float3 NormalWS, float Foam,
                            float Strength, float Blend, float Irregularity,
                            float Height, float Length, float Speed,
                            out float3 Normal, out float3 RefractionNormal)
{
    Normal = BaseNormal;
    RefractionNormal = BaseNormal;
    UNITY_BRANCH if (Blend <= 0.0) return;
    float2 p = (GridUV.xy-.5)*12.0;
    float2 warp = float2(OceanNoise(p-Time*float2(.09,.05),.32).x,
                         OceanNoise(p+Time*float2(.05,-.07)+21.1,.27).x)*Irregularity;
    float2 wind = OceanRipple(Ripples, UV1*1.731 + warp*.106, float2(.8,.6));
    float2 crossWind = OceanRipple(Ripples, UV2*3.117 - warp.yx*.158, float2(-.3846154,.9230769));
    float2 capillary = OceanRipple(Ripples, (UV1*.72 + UV2*.28)*5.39 + warp*.18, float2(.28,-.96));
    float nearWeight = 1.0-smoothstep(6.0,29.0,length(p));
    float2 slope = wind + nearWeight*(.68*crossWind+.39*capillary);
    float body = 1.0-smoothstep(.04,.58,Foam);
    float2 base = BaseNormal.xy/max(BaseNormal.z,.25);
    base = base*(1.0-.45*Blend*body) + slope*Strength*Blend*body*(.24+.76*nearWeight);
    float footprint = max(length(ddx(p)),length(ddy(p)));
    UNITY_BRANCH if (dot(p,p)>36.0)
    {
        OceanFrame farFrame = OceanSpectrum(p,Time,Height,Length,Speed,0,Irregularity,footprint);
        base += farFrame.residual * (Blend*body);
    }
    Normal = normalize(float3(base,1));
    RefractionNormal = Normal;
    #if !defined(SHADERGRAPH_PREVIEW)
        float3 upWS = TransformObjectToWorldNormal(float3(0,1,0));
        float3 bend = mul((float3x3)UNITY_MATRIX_V, NormalWS-upWS);
        RefractionNormal.xy += bend.xy*Blend;
    #endif
}
#endif
