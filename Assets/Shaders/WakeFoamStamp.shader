// Copyright (c) 2026 Cyril Moron — EPL-2.0
//
// Foam stamp for the world-anchored wake, rendered as an HDRP
// water decal. WaterDecal expects a ShaderGraphTargetId tag, _Affect* culling
// floats, and a pass looked up BY NAME ("Foam"), slot format
// R16G16B16A16_SNorm.
//
// The Foam pass injects into HDRP's persistent, exponentially attenuated
// foam buffer: a stamp moved along the hull leaves a fading, world-anchored
// trail — the boat generates the wake, then the wake lives on the water.
Shader "LOTUSim/WakeFoamStamp"
{
    Properties
    {
        [HideInInspector] _AffectDeformation("Affect Deformation", Float) = 0
        [HideInInspector] _AffectFoam("Affect Foam", Float) = 1
    }

    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

    #pragma vertex Vert
    #pragma fragment Frag

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    static const float DEEP_FOAM_RATIO = 0.6;

    struct Attributes
    {
        uint vertexID : SV_VertexID;
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    // Same full-screen triangle over the atlas slot as HDRP's
    // WaterDecalShaderPass.template (y flip included).
    Varyings Vert(Attributes input)
    {
        Varyings output;
        output.positionCS = GetFullScreenTriangleVertexPosition(
            input.vertexID, UNITY_RAW_FAR_CLIP_VALUE);
        output.uv = output.positionCS.xy * 0.5 + 0.5;
    #if UNITY_UV_STARTS_AT_TOP
        output.uv.y = 1.0 - output.uv.y;
    #endif
        return output;
    }

    // Soft elliptical disk over the decal footprint: 1 at the centre,
    // ~0 at the edges (exp(-4) at the boundary).
    float StampDisk(float2 uv)
    {
        float2 p = uv * 2.0 - 1.0;
        return exp(-4.0 * dot(p, p));
    }
    ENDHLSL

    SubShader
    {
        // WaterDecal.IsValidMaterial() requires this tag pair.
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "ShaderGraphTargetId" = "WaterDecalSubTarget"
        }

        Pass
        {
            Name "Foam"

            Cull Off
            ZTest Always
            ZWrite Off

            HLSLPROGRAM
            float4 Frag(Varyings input) : SV_Target
            {
                float surface = StampDisk(input.uv);
                // (R unused-but-mirrored, G surface foam, B deep foam, A 0)
                return float4(surface, surface, DEEP_FOAM_RATIO * surface, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
