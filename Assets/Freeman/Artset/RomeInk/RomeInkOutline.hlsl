#ifndef FREEMAN_ROME_INK_OUTLINE_INCLUDED
#define FREEMAN_ROME_INK_OUTLINE_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#ifndef FREEMAN_OUTLINE_RGB
    #define FREEMAN_OUTLINE_RGB half3(0, 0, 0)
#endif

struct InkVertex
{
    float3 positionOS : POSITION;
    float3 normalOS : NORMAL;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};
struct InkHull
{
    float4 positionCS : SV_POSITION;
    UNITY_VERTEX_OUTPUT_STEREO
};
InkHull OutlineVertex(InkVertex v)
{
    UNITY_SETUP_INSTANCE_ID(v);
    InkHull o = (InkHull)0;
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    // A disabled material collapses the hull before rasterization. Avoid
    // discarding fragments across every facade, including occluded interiors.
    if (min(_OutlinePixels, _MaxExpansion) < 0.000001)
    {
        o.positionCS = float4(0, 0, 0, 1);
        return o;
    }
    float3 pos = TransformObjectToWorld(v.positionOS);
    float3 normal = TransformObjectToWorldNormal(v.normalOS);
    float clipW = TransformWorldToHClip(pos).w;
    float pixelSize = 2.0 * max(clipW, 0.0) / max(abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y, 1.0);
    float width = min(pixelSize * _OutlinePixels, _MaxExpansion);
    o.positionCS = TransformWorldToHClip(pos + normal * width);
    return o;
}
half4 OutlineFragment(InkHull input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    #if defined(LOD_FADE_CROSSFADE)
        LODFadeCrossFade(input.positionCS);
    #endif
    return half4(FREEMAN_OUTLINE_RGB, 1);
}

#endif
