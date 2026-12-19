Shader "Freeman/Rome Outline Only"
{
    Properties
    {
        [HDR] _OutlineColor ("Outline Color", Color) = (0, 0, 0, 1)
        _OutlinePixels ("Outline Width (pixels)", Range(0, 6)) = 2
        _MaxExpansion ("Max Extrusion (metres)", Range(0, 0.25)) = 0.055
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "BuildingOutline"
            Cull Front
            ZWrite Off
            ZTest Less
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex OutlineVertex
            #pragma fragment OutlineFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _OutlineColor;
                float _OutlinePixels, _MaxExpansion;
            CBUFFER_END
            #define FREEMAN_OUTLINE_RGB _OutlineColor.rgb
            #include "RomeInkOutline.hlsl"
            ENDHLSL
        }
    }
}
