Shader "TOUGE/DistantStreetlight"
{
    Properties { _Glow("Warm light", Color)=(.72,.39,.15,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One One
            ZTest LEqual
            ZWrite Off
            Cull Off
            Offset -2,-2
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Glow;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float strength : TEXCOORD1; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS=TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS=TransformWorldToHClip(o.positionWS);
                o.strength=v.color.a;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float distanceToCamera=length(i.positionWS-_WorldSpaceCameraPos);
                float fog=exp(-pow(distanceToCamera*.0025,2.0));
                // Stable, visible pool at every distance. Real-time lights
                // supplement it, but cannot switch off the road glow.
                const float intensity=.46;
                return half4(_Glow.rgb*i.strength*intensity*fog,0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
