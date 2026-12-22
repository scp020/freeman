Shader "Freeman/Gekkou Open Water"
{
    Properties
    {
        [Normal] _Water_Normal("Swell", 2D) = "bump" {}
        [Normal] _Wave_Ripple_Normal("Ripples", 2D) = "bump" {}
        _Water_Map("Foam pattern", 2D) = "black" {}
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
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Open Sea"
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
            #include "Assets/WaterSystem/Shaders/Includes/WaterOcean.hlsl"

            TEXTURE2D(_Water_Normal); SAMPLER(sampler_Water_Normal);
            TEXTURE2D(_Wave_Ripple_Normal); SAMPLER(sampler_Wave_Ripple_Normal);
            TEXTURE2D(_Water_Map); SAMPLER(sampler_Water_Map);
            TEXTURECUBE(_WaterSky); SAMPLER(sampler_WaterSky);
            CBUFFER_START(UnityPerMaterial)
                float _Swell_Height, _Swell_Length, _Swell_Speed, _Swell_Choppiness;
                float _Swell_Irregularity, _Surface_Exposure;
                float4 _SkyParams;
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
                half3 sky : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o = (Varyings)0;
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
                o.uv = p.xyxy * float4(.21,.21,.78,.78) + _Time.y * float4(.024,.009,-.017,.032);

                // The sky is already a cubemap. Sample it on the mesh instead
                // of requesting a full-screen copy or a second scene camera.
                UNITY_BRANCH if (_SkyParams.z > 0)
                {
                    float3 ray = reflect(-normalize(o.toEye), normal);
                    ray.y = abs(ray.y);
                    ray.xz = ray.xz * _SkyParams.x + float2(ray.z, -ray.x) * _SkyParams.y;
                    o.sky = SAMPLE_TEXTURECUBE_LOD(_WaterSky, sampler_WaterSky, ray, 0).rgb * _SkyParams.z;
                }
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half2 a = UnpackNormal(SAMPLE_TEXTURE2D(_Water_Normal, sampler_Water_Normal, i.uv.xy)).xy;
                half2 b = UnpackNormal(SAMPLE_TEXTURE2D(_Wave_Ripple_Normal, sampler_Wave_Ripple_Normal, i.uv.zw)).xy;
                half2 ripple = .042h * a + .022h * b;
                float3 n = normalize(float3(i.normalCrest.xyz) + float3(ripple.x, 0, ripple.y));
                float3 v = normalize(float3(i.toEye));
                half grazing = 1 - saturate(dot(n,v));
                half rim = grazing * grazing;
                half3 water = half3(.0006h,.0025h,.0055h) + i.sky * (.015h + .135h * rim * rim);
                half3 light = _MainLightColor.rgb;
                // A UNorm foam map can lift the mask by at most .23. Keep
                // derivatives outside the crest branch for stable mip selection.
                float2 foamUV = i.uv.xy + .06h * b;
                float2 du = ddx(foamUV), dv = ddy(foamUV);
                UNITY_BRANCH if (i.normalCrest.w > .609h)
                {
                    half pattern = SAMPLE_TEXTURE2D_GRAD(_Water_Map, sampler_Water_Map, foamUV, du, dv).r;
                    half foam = smoothstep(.84h, 1.52h, i.normalCrest.w + .23h * pattern);
                    // Compress the sun's intensity without clipping its channels separately.
                    half3 tint = light / max(1.0h, Max3(light.r, light.g, light.b));
                    water += foam * (half3(.012h,.019h,.025h) + .083h * tint) * (.72h + .45h * pattern);
                }

                // Distinct glints break along the wave fronts. Use a full float
                // dot product to keep the narrow specular lobe smooth on mobile.
                float spec = saturate(dot(reflect(-v, n), _MainLightPosition.xyz));
                water += pow(spec, 780.0) * light * .52h;
                return half4(water * _Surface_Exposure, 1);
            }
            ENDHLSL
        }
    }
}
