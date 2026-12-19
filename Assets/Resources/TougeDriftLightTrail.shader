Shader "TOUGE/DriftLightTrail"
{
    Properties { _Intensity("Glow Intensity", Range(0,4)) = 2.5 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+15" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Intensity;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS=TransformObjectToHClip(v.positionOS.xyz);
                o.color=v.color;
                o.uv=v.uv;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float edge=abs(i.uv.y*2.0-1.0);
                float soft=1.0-smoothstep(.14,1.0,edge);
                float core=1.0-smoothstep(.03,.42,edge);
                return half4(i.color.rgb*_Intensity*(.71+.29*core),i.color.a*soft);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
