Shader "Freeman/Petal Screen Rush"
{
    Properties
    {
        _OutlinePixels ("Black outline (px)", Range(0, 5)) = 2.4
        [ToggleUI] _Backing ("Fullscreen backing", Float) = 0
        _Opacity ("Opacity", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Overlay" "RenderType"="Transparent" "DisableBatching"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _OutlinePixels, _Backing, _Opacity;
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
                half edge : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = _Backing > .5 ? float4(v.position.xy * 2, .5, 1)
                    : TransformObjectToHClip(v.position);
                o.edge = v.color.a;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                if (_Backing > .5) return half4(1, 1, 1, _Opacity);
                float pixel = max(length(float2(ddx(i.edge), ddy(i.edge))), .0001);
                float width = min(_OutlinePixels * pixel, .3);
                half white = 1 - saturate((width - i.edge) / pixel + .5) * saturate(width / pixel);
                return half4(white, white, white, 1);
            }
            ENDHLSL
        }
    }
}
