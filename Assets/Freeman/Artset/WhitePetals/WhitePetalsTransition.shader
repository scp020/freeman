Shader "Freeman/White Petals Transition"
{
    Properties
    {
        [HDR] _Tint ("Petal White", Color) = (1,1,1,1)
        _Opacity ("Transition Opacity", Range(0, 1)) = 1
        _OutlinePixels ("Black Outline (pixels)", Range(0, 4)) = 1.4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _OutlinePixels;
                float _Opacity;
            CBUFFER_END
            struct Attributes
            {
                float3 position : POSITION;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                half4 color : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = TransformObjectToHClip(input.position);
                // Preserve the projected silhouette. Existing scene depth wins even when
                // URP schedules this forward-only pass after the opaque G-buffer or skybox.
                output.position.z = UNITY_RAW_FAR_CLIP_VALUE * output.position.w;
                output.color = half4(input.color.rgb * _Tint.rgb, input.color.a);
                return output;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                // One distance field per fan triangle, zero only on its outer edge.
                // Limit the ink to 30% of the radius for tiny or edge-on petals.
                float inside = i.color.a;
                float pixel = max(length(float2(ddx(inside), ddy(inside))), 0.0001);
                float width = min(_OutlinePixels * pixel, 0.30);
                float ink = saturate((width - inside) / pixel + 0.5)
                          * saturate(width / pixel);
                return half4(i.color.rgb * (1.0 - ink), _Opacity);
            }
            ENDHLSL
        }
    }
}
