Shader "TOUGE/SoftContactShadow"
{
    Properties { _Opacity("Opacity", Range(0,1)) = .38 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-10" }
        Pass
        {
            Name "SoftContact"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Opacity;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS=TransformObjectToHClip(v.positionOS.xyz);
                o.uv=v.uv;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                // A rounded, feathered footprint, not a hard black oval.
                float2 p=abs(i.uv*2.0-1.0);
                float r=pow(pow(p.x,4.0)+pow(p.y,4.0),.25);
                float mask=1.0-smoothstep(.30,1.0,r);
                return half4(.018,.022,.026,mask*_Opacity);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
