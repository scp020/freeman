Shader "Freeman/Gekkou Open Water"
{
    Properties
    {
        [NoScaleOffset][NonModifiableTextureData] _WindSlope("Wind slope (linear RG)", 2D) = "gray" {}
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

            TEXTURE2D(_WindSlope); SAMPLER(sampler_WindSlope);
            TEXTURE2D(_Caustics_Atlas); SAMPLER(sampler_Caustics_Atlas);
            TEXTURECUBE(_WaterSky); SAMPLER(sampler_WaterSky);
            CBUFFER_START(UnityPerMaterial)
                float _Swell_Height, _Swell_Length, _Swell_Speed, _Swell_Choppiness;
                float _Swell_Irregularity, _Surface_Exposure;
                float4 _SkyParams;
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
                float4 uv : TEXCOORD0;
                half3 toEye : TEXCOORD1;
                half4 normalCrest : TEXCOORD2;
                half2 basis : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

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
                float3 world = TransformObjectToWorld(v.positionOS.xyz + wave.offset);
                o.positionCS = TransformWorldToHClip(world);
                o.toEye = GetCameraPositionWS() - world;
                half3 normal = TransformObjectToWorldNormal(cross(wave.dz, wave.dx));
                o.normalCrest = half4(normal, wave.offset.y / max(.01, _Swell_Height));

                o.basis = TransformObjectToWorldDir(float3(1,0,0)).xz;
                // Warp the short ripples around the moving crest, not the viewer.
                float2 drift = p + wave.offset.xz * .76 + wave.offset.y * float2(.24, -.16);
                o.uv.xy = drift * .235 + _Time.y * float2(.047, .018);
                float2 chop = drift + float2(wave.dx.y, wave.dz.y) * .040;
                o.uv.zw = float2(.28*chop.x-.96*chop.y, .96*chop.x+.28*chop.y) * 1.74 + _Time.y * float2(.031,.163);

                return o;
            }

            // Original atlas layout, with a four-texel gutter on every edge.
            half Focus(float2 uv, float frame)
            {
                float2 tile = float2(fmod(frame, 8.0), 3.0 - floor(frame * .125));
                float2 atlas = (tile * 264 + 4.5 + frac(uv) * 256) / float2(2112,1056);
                return SAMPLE_TEXTURE2D_LOD(_Caustics_Atlas, sampler_Caustics_Atlas, atlas, 0).r;
            }

            half3 Transmit(Varyings i, float3 perturbation, half facing)
            {
                float eye = i.positionCS.w;
                float2 uv = UnityStereoTransformScreenSpaceTex(GetNormalizedScreenSpaceUV(i.positionCS));
                // Check the undistorted ray first. A dry foreground edge must
                // not slide across the waterline as waves pass through it.
                float bedZ = SAMPLE_TEXTURE2D_X_LOD(_GekkouBedDepth, sampler_PointClamp, uv, 0).r;
                float behind = LinearEyeDepth(bedZ, _ZBufferParams);
                float gap = behind - eye;
                half3 lightThroughWater = 0;
                UNITY_BRANCH if (gap > 0 && gap < 5.0)
                {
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
                    lightThroughWater = (bed * transmission * (1.0h + caustic) + half3(.001h,.010h,.012h) * (1-absorption)) * mask;
                }
                return lightThroughWater;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Undo the UV rotation on the short slopes, then rotate both
                // bands with the moving stage before computing the reflection.
                half2 a = SAMPLE_TEXTURE2D(_WindSlope, sampler_WindSlope, i.uv.xy).rg * 2.0h - 1.0h;
                half2 b = SAMPLE_TEXTURE2D(_WindSlope, sampler_WindSlope, i.uv.zw).rg * 2.0h - 1.0h;
                half2 ripple = .080h*a + .036h*half2(.28h*b.x+.96h*b.y,.28h*b.y-.96h*b.x);
                half2 slope = ripple.x * i.basis + ripple.y * half2(-i.basis.y, i.basis.x);
                half3 wind = half3(slope.x,0,slope.y);
                half3 n = normalize(i.normalCrest.xyz + wind);
                half3 v = normalize(float3(i.toEye));
                half grazing = 1 - saturate(dot(n,v));
                half rim = grazing * grazing;
                half3 reflected = reflect(-v, n);
                half3 water = half3(.00065h,.0025h,.0056h);
                UNITY_BRANCH if (_SkyParams.z > 0)
                {
                    half3 ray = reflected;
                    ray.y = abs(ray.y);
                    ray.xz = ray.xz * _SkyParams.x + half2(ray.z, -ray.x) * _SkyParams.y;
                    half3 sky = SAMPLE_TEXTURECUBE_LOD(_WaterSky, sampler_WaterSky, ray, 0).rgb * _SkyParams.z;
                    water += sky * (.016h + .164h * rim * rim + .035h * rim);
                }
                half3 light = _MainLightColor.rgb;
                UNITY_BRANCH if (i.normalCrest.w > .44h)
                {
                    half mass = i.normalCrest.w + .18h * (a.x - a.y) - .13h * dot(a,a);
                    half foam = smoothstep(.74h,1.65h,mass);
                    half pores = saturate(1.57h * dot(b,b) + .14h*b.y);
                    half3 tint = light / max(1.0h, Max3(light.r, light.g, light.b));
                    water += foam * (half3(.014h,.023h,.026h) + .06h*tint) * (.095h + pores) * saturate(.58h + .59h*(a.x+a.y));
                }
                // Squared distance between unit vectors avoids subtracting
                // nearly equal half values at the center of a sharp glint.
                half3 delta = reflected - _MainLightPosition.xyz;
                half d = dot(delta,delta);
                half core = rcp(1.0h + 1340.0h*d);
                half tail = rcp(1.0h + 99.0h*d);
                water += light * (1.52h*core*core + .143h*tail*tail);
                #if defined(_SUBMERGED)
                    water += Transmit(i, float3(i.normalCrest.xyz) - float3(0,1,0) + wind * .78, 1-grazing);
                #endif
                return half4(water * _Surface_Exposure, 1);
            }
            ENDHLSL
        }
    }
}
