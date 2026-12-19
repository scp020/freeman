Shader "Freeman/Gekkou Open Water"
{
    Properties
    {
        [Normal] _Water_Normal("Swell", 2D) = "bump" {}
        [Normal] _Wave_Ripple_Normal("Ripples", 2D) = "bump" {}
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

            TEXTURE2D(_Water_Normal); SAMPLER(sampler_Water_Normal);
            TEXTURE2D(_Wave_Ripple_Normal); SAMPLER(sampler_Wave_Ripple_Normal);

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
                half2 slope : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // The inner and outer tiles share one origin. Moving the stage
                // during Auto Play must not drag the ripples across the surface.
                float2 p = v.positionOS.xz;
                float2 phase = float2(dot(p, float2(1.4, .51)), dot(p, float2(-.62, 2.2)))
                             - _Time.y * float2(2.6, 3.4);
                float2 s, c;
                sincos(phase, s, c);
                float fade = saturate(1.4 - dot(p,p) * .035);
                v.positionOS.y += dot(s, float2(.056, .027)) * fade;
                float3 world = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(world);
                o.toEye = GetCameraPositionWS() - world;
                o.slope = -(c.x * half2(.078,.029) + c.y * half2(-.017,.059)) * fade;
                o.uv = p.xyxy * float4(.21,.21,.78,.78) + _Time.y * float4(.024,.009,-.017,.032);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half2 a = UnpackNormal(SAMPLE_TEXTURE2D(_Water_Normal, sampler_Water_Normal, i.uv.xy)).xy;
                half2 b = UnpackNormal(SAMPLE_TEXTURE2D(_Wave_Ripple_Normal, sampler_Wave_Ripple_Normal, i.uv.zw)).xy;
                half2 slope = i.slope + .11h * a + .055h * b;
                half3 n = TransformObjectToWorldNormal(half3(slope.x, 1, slope.y));
                half3 v = normalize(i.toEye);
                half grazing = 1 - saturate(dot(n, v));
                half rim = grazing * grazing;
                // Follow the authored light from the warm sunset to the white tree.
                half warm = saturate(_MainLightColor.r - _MainLightColor.b);
                half3 sky = lerp(half3(.016,.045,.074), half3(.14,.048,.036), warm);
                half3 water = half3(.002,.006,.013) + sky * (.075h + rim * rim * .49h);
                half glint = saturate(dot(reflect(-v, n), _MainLightPosition.xyz));
                water += pow(glint, 128.0h) * min(_MainLightColor.rgb * .22h, 1.0h);
                return half4(water, 1);
            }
            ENDHLSL
        }
    }
}
