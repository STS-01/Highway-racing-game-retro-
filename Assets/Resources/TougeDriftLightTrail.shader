Shader "TOUGE/DriftLightTrail"
{
    Properties
    {
        _Intensity("Glow Intensity", Range(0,4)) = 2.5
        _Ink("Ink", Float)=0
    }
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
                float _Ink;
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
                float y=i.uv.y*2.0-1.0;
                float edge=abs(y);
                float soft=1.0-smoothstep(.14,1.0,edge);
                float core=1.0-smoothstep(.03,.42,edge);
                // Split the glowing ribbon into a tapered brush stroke and
                // a broken fine stroke. Both stay on the actual lamp path.
                float aa=clamp(fwidth(y),.035,.55);
                float brush=1-smoothstep(.31-aa,.31+aa,edge);
                float tip=1-smoothstep(.085-aa,.085+aa,abs(y-.65));
                float broken=smoothstep(.04,.16,i.uv.x)*(1-smoothstep(.48,.61,i.uv.x));
                float weight=lerp(soft,saturate(.33*soft+.76*brush+.60*tip*broken),_Ink);
                half3 pigment=i.color.rgb*(.71+.29*core)+half3(.09,.074,.025)*core*_Ink;
                return half4(pigment*_Intensity,i.color.a*weight);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
