Shader "Freeman/Gekkou Open Water"
{
    Properties
    {
        [NoScaleOffset][NonModifiableTextureData] _WindSlope("Wind slope (linear RG)", 2D) = "gray" {}
        [NoScaleOffset][NonModifiableTextureData] _ChopField("Slope, height and breakup (linear)", 2D) = "gray" {}
        _ChopScale("Short wave amplitude", Float) = 1
        _Contact_Width("Contact width", Float) = .14
        _Contact_Intensity("Contact foam", Float) = .85
        _Coastal_Width("Breaker depth", Float) = 1
        _Coastal_Intensity("Breaker foam", Float) = .32
        _Coastal_Frequency("Breaker frequency", Float) = 9
        _Coastal_Speed("Breaker speed", Float) = 1.1
        [NoScaleOffset] _Caustics_Atlas("Caustics", 2D) = "black" {}
        _Caustics_Strength("Caustics strength", Float) = .28
        _Caustics_Scale("Caustics scale", Float) = .25
        _Caustics_Speed("Caustics speed", Float) = .7
        _Caustics_Fade_Depth("Fade depth", Float) = 3
        _Depth_Density("Absorption", Float) = .42
        _Swell_Height("Height", Float) = .12
        _Swell_Length("Length", Float) = 4.2
        _Swell_Speed("Speed", Float) = .85
        _Swell_Choppiness("Chop", Float) = .83
        _Swell_Irregularity("Irregularity", Float) = .95
        _Surface_Exposure("Timeline exposure", Float) = 1
        [HideInInspector] _WaterSky("Performance sky", Cube) = "" {}
        [HideInInspector] _SkyParams("Cosine, sine and exposure", Vector) = (1,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry-1" }
        Pass
        {
            Name "Open Sea"
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local_fragment _ _SUBMERGED
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
            #include "Assets/WaterSystem/Shaders/Includes/WaterOcean.hlsl"

            TEXTURE2D_X(_GekkouBedColor);
            TEXTURE2D_X_FLOAT(_GekkouBedDepth);

            TEXTURE2D(_ChopField); SAMPLER(sampler_ChopField);
            TEXTURE2D(_WindSlope); SAMPLER(sampler_WindSlope);
            TEXTURE2D(_Caustics_Atlas); SAMPLER(sampler_Caustics_Atlas);
            TEXTURECUBE(_WaterSky); SAMPLER(sampler_WaterSky);
            CBUFFER_START(UnityPerMaterial)
                float _Swell_Height, _Swell_Length, _Swell_Speed, _Swell_Choppiness;
                float _Swell_Irregularity, _Surface_Exposure;
                float4 _SkyParams;
                float _ChopScale, _Contact_Width, _Contact_Intensity;
                float _Coastal_Width, _Coastal_Intensity, _Coastal_Frequency, _Coastal_Speed;
                float _Caustics_Strength, _Caustics_Scale, _Caustics_Speed, _Caustics_Fade_Depth, _Depth_Density;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 wind : TEXCOORD0;
                half3 toEye : TEXCOORD1;
                half4 normalCrest : TEXCOORD2;
                half4 basisNoise : TEXCOORD3;
                float4 fine : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Sample in a rotated local frame, then rotate each derivative
            // back before adding slopes. A uniform pan has no camera input.
            float2 BandUV(float2 p, float2 axis, float scale, float2 velocity)
            {
                return float2(dot(axis,p),dot(float2(-axis.y,axis.x),p)) * scale + _Time.y * velocity;
            }

            half2 RotateSlope(half2 s, half2 axis)
            {
                return s.x * axis + s.y * half2(-axis.y,axis.x);
            }

            static const float2 CrossSea = float2(.6, -.8);
            static const float2 SideWind = float2(-.28, .96);
            static const float2 Capillary = float2(.8, .6);
            static const float2 CrossCapillary = float2(.384615, -.923077);

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Both LOD meshes share the same undeformed coordinates. Evaluate
                // the authored waves once per vertex, including the outer ring.
                float2 p = v.positionOS.xz;
                OceanFrame wave = OceanSpectrum(p, _Time.y, _Swell_Height, _Swell_Length,
                    _Swell_Speed, _Swell_Choppiness, _Swell_Irregularity, 0);
                float2 drift = p + wave.offset.xz * .76 + wave.offset.y * float2(.24, -.16);
                float2 first = drift * .21 + _Time.y * float2(-.142, .013);
                float2 second = BandUV(drift, CrossSea, .326, float2(-.175, -.017));

                // B stores height, RG the matching negative gradient. The
                // 7.5 cm mesh can carry the first two bands. Suppress shorter
                // wavelengths in geometry, but retain them in the lighting.
                float fade = 1.0 - smoothstep(5.0,15.0,length(p));
                half4 longSea = SAMPLE_TEXTURE2D_LOD(_ChopField, sampler_ChopField, first, 1) * 2.0h - 1.0h;
                half4 shortSea = SAMPLE_TEXTURE2D_LOD(_ChopField, sampler_ChopField, second, 1) * 2.0h - 1.0h;
                wave.offset.y += dot(float2(longSea.b,shortSea.b), float2(.0068,.0025)) * fade * _ChopScale;

                // Two wind and two capillary layers retain their full eye
                // resolution. Use float UVs and implicit mip filtering so fine
                // ripples disappear continuously below a pixel.
                float2 wind = drift + float2(wave.dx.y,wave.dz.y) * .032;
                o.wind.xy = wind * .279 + _Time.y * float2(-.084, -.036);
                o.wind.zw = BandUV(wind, SideWind, .603, float2(-.132, -.053));
                float2 fine = wind + wave.offset.y * float2(-.086,.12);
                o.fine.xy = BandUV(fine, Capillary, 1.27, float2(-.176, -.115));
                o.fine.zw = BandUV(fine, CrossCapillary, 2.67, float2(-.247, -.216));
                float3 world = TransformObjectToWorld(v.positionOS.xyz + wave.offset);
                o.positionCS = TransformWorldToHClip(world);
                o.toEye = GetCameraPositionWS() - world;
                // Bake the two geometric slopes into the existing normal
                // varying. No second texture fetch per pixel for these bands.
                half2 grad = .054h*longSea.rg + .031h*RotateSlope(shortSea.rg,CrossSea);
                float3 localNormal = cross(wave.dz, wave.dx);
                localNormal.xz += grad * (fade * _ChopScale);
                half3 normal = TransformObjectToWorldNormal(localNormal);
                o.normalCrest = half4(normal, wave.offset.y / max(.01, _Swell_Height));

                o.basisNoise = half4(TransformObjectToWorldDir(float3(1,0,0)).xz, longSea.a, shortSea.a);
                return o;
            }

            // Original atlas layout, with a four-texel gutter on every edge.
            half Focus(float2 uv, float frame)
            {
                float2 tile = float2(fmod(frame, 8.0), 3.0 - floor(frame * .125));
                float2 atlas = (tile * 264 + 4.5 + frac(uv) * 256) / float2(2112,1056);
                return SAMPLE_TEXTURE2D_LOD(_Caustics_Atlas, sampler_Caustics_Atlas, atlas, 0).r;
            }

            half ShoreFoam(float gap, float depth, half2 noise, half grain)
            {
                // Use the unbent ray at the contact. Refraction must never
                // move the line onto dry stone or a foreground object.
                half width = max(.015h, _Contact_Width * (.71h + .25h*noise.x));
                half edge = 1.0h - smoothstep(.009h, width, depth + .025*gap);
                float phase = depth * _Coastal_Frequency + _Time.y * _Coastal_Speed + noise.x * 1.05;
                half front = smoothstep(.74h, .995h, sin(phase));
                half band = saturate(2.0 - 2.0*depth/max(.01,_Coastal_Width)) * smoothstep(.015,.10,depth);
                half contact = edge * _Contact_Intensity;
                half breaker = front * band * _Coastal_Intensity * saturate(.81h + noise.y);
                half lace = smoothstep(.21h,.83h, grain + noise.x*.18h);
                return (.78h * contact + breaker) * (.05h + lace);
            }

            half3 Transmit(Varyings i, float3 perturbation, half facing, half2 noise, half grain, half3 foamColor)
            {
                // SV_POSITION.w has backend-specific conventions in fragment
                // shaders. Compare the water and the receiver in eye metres.
                float eye = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                // GekkouWaterPass draws the bed with the same per-eye view and
                // projection as the surface. Use its raster coordinates directly.
                // URP's screen-texture helper flips Y on a direct Vulkan eye,
                // mirroring the bed while the visible stone stays in place.
                float2 uv = i.positionCS.xy * rcp(GetScaledScreenParams().xy);
                // Check the undistorted ray first. A dry foreground edge must
                // not slide across the waterline as waves pass through it.
                float bedZ = SAMPLE_TEXTURE2D_X_LOD(_GekkouBedDepth, sampler_PointClamp, uv, 0).r;
                float behind = LinearEyeDepth(bedZ, _ZBufferParams);
                float gap = behind - eye;
                half3 lightThroughWater = 0;
                UNITY_BRANCH if (gap > 0 && gap < 5.0)
                {
                    float depthAtEdge = max(0, i.toEye.y * gap / eye);
                    half fringe = 0;
                    UNITY_BRANCH if (depthAtEdge < max(_Coastal_Width, 1.2*_Contact_Width))
                        fringe = ShoreFoam(gap, depthAtEdge, noise, grain);
                    float2 bend = TransformWorldToViewDir(perturbation, false).xy * (-.24 * min(gap,.96) / behind);
                    float2 offset = bend * float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11);
                    #if UNITY_UV_STARTS_AT_TOP
                        offset.y = -offset.y;
                    #endif
                    float2 sampleUV = saturate(uv + offset * .5);
                    float raw = SAMPLE_TEXTURE2D_X_LOD(_GekkouBedDepth, sampler_PointClamp, sampleUV, 0).r;
                    float hit = LinearEyeDepth(raw, _ZBufferParams);
                    bool valid = hit > eye && abs(hit - behind) < .56 && all(sampleUV > 0) && all(sampleUV < 1);
                    sampleUV = valid ? sampleUV : uv;
                    bend = valid ? bend : 0;
                    behind = valid ? hit : behind;
                    gap = behind - eye;
                    half3 bed = SAMPLE_TEXTURE2D_X_LOD(_GekkouBedColor, sampler_LinearClamp, sampleUV, 0).rgb;
                    float3 ray = -float3(i.toEye) / eye + mul((float3x3)UNITY_MATRIX_I_V, float3(bend,0));
                    half depth = max(0,-ray.y * gap);
                    float path = gap * length(ray);
                    half mask = saturate(1.0 - path * .2) * (.54h + .21h*facing);
                    mask = lerp(1.0h, mask, saturate(path * 10));
                    half absorption = exp2(-path * _Depth_Density * 1.31h);
                    half3 transmission = half3(absorption,1,1.06h) * absorption;
                    // Anchor the caustics to the submerged surface in stage space.
                    // World-space projection would slide as the whole set rotates.
                    float3 receiver = TransformWorldToObject(GetCameraPositionWS() + ray * behind);
                    float2 projected = (receiver.xz - receiver.y * float2(.35,.2)) * _Caustics_Scale;
                    float frame = frac(_Time.y * (_Caustics_Speed * .125)) * 32;
                    half focus = lerp(Focus(projected, floor(frame)), Focus(projected, fmod(floor(frame)+1,32.0)), frac(frame));
                    half caustic = focus * (10.8h * _Caustics_Strength) * saturate(1-depth / max(.05, _Caustics_Fade_Depth)) * smoothstep(.02,.18,depth);
                    lightThroughWater = (bed * transmission * (1.0h + caustic)
                        + half3(.001h,.010h,.012h) * (1-absorption)) * mask + foamColor * fringe;
                }
                return lightThroughWater;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half2 a = SAMPLE_TEXTURE2D(_WindSlope, sampler_WindSlope, i.wind.xy).rg * 2.0h - 1.0h;
                half2 b = SAMPLE_TEXTURE2D(_WindSlope, sampler_WindSlope, i.wind.zw).rg * 2.0h - 1.0h;
                half2 c = SAMPLE_TEXTURE2D(_WindSlope, sampler_WindSlope, i.fine.xy).rg * 2.0h - 1.0h;
                half2 dFine = SAMPLE_TEXTURE2D(_WindSlope, sampler_WindSlope, i.fine.zw).rg * 2.0h - 1.0h;
                half2 ripple = .061h*a + .038h*RotateSlope(b,SideWind);
                ripple += .030h*RotateSlope(c,Capillary) + .019h*RotateSlope(dFine,CrossCapillary);
                half2 slope = RotateSlope(ripple, i.basisNoise.xy);
                half3 wind = half3(slope.x,0,slope.y);
                half3 n = normalize(i.normalCrest.xyz + wind);
                half3 v = normalize(i.toEye);
                half grazing = 1 - saturate(dot(n,v));
                half rim = grazing * grazing;
                half3 reflected = reflect(-v, n);
                half spark = saturate(.50h + i.normalCrest.w * .25h + (a.x + b.y) * .40h);
                half3 water = half3(.00066h,.00236h,.0056h) + half3(.0011h,.0028h,.0042h)*spark*spark;
                UNITY_BRANCH if (_SkyParams.z > 0)
                {
                    half3 ray = reflected;
                    ray.y = abs(ray.y);
                    ray.xz = ray.xz * _SkyParams.x + half2(ray.z, -ray.x) * _SkyParams.y;
                    half3 sky = SAMPLE_TEXTURECUBE_LOD(_WaterSky, sampler_WaterSky, ray, 0).rgb * _SkyParams.z;
                    water += sky * (.016h + .164h * rim * rim + .035h * rim);
                }
                half3 light = _MainLightColor.rgb;
                // Reuse independent breakup in A and filtered ripple energy
                // for bubbles. No extra lookups or high-frequency hash noise.
                half2 noise = i.basisNoise.zw;
                half grain = saturate(.43h + .34h*noise.y + .49h*b.x + .53h*c.y + .68h*dFine.x);
                half3 tint = light / max(1.0h, Max3(light.r, light.g, light.b));
                half3 foamColor = half3(.28h,.34h,.37h) + .31h*tint;
                UNITY_BRANCH if (i.normalCrest.w > .15h)
                {
                    half mass = i.normalCrest.w + .216h*noise.x + .15h*noise.y + .13h*(a.x - a.y);
                    half foam = smoothstep(.78h,1.65h,mass) * saturate(.45h + .59h*(a.x+a.y) + .53h*noise.x);
                    water += foamColor * (.106h * foam * grain);
                }
                // Squared distance between unit vectors avoids subtracting
                // nearly equal half values at the center of a sharp glint.
                half3 delta = reflected - _MainLightPosition.xyz;
                half d = dot(delta,delta);
                half core = rcp(1.0h + 1680.0h*d);
                half tail = rcp(1.0h + 99.0h*d);
                water += light * (1.95h*core*core + .150h*tail*tail);
                #if defined(_SUBMERGED)
                    water += Transmit(i, float3(i.normalCrest.xyz) - float3(0,1,0) + wind * .78, 1-grazing, noise, grain, foamColor);
                #endif
                return half4(water * _Surface_Exposure, 1);
            }
            ENDHLSL
        }
    }
}
