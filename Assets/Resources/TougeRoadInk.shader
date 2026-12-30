Shader "TOUGE/Road Ink"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-30" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            ZTest LEqual
            Offset -1,-1
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "TougeBrush.hlsl"
            struct Attributes { float3 positionOS:POSITION; float2 uv:TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS:SV_POSITION;
                float3 positionWS:TEXCOORD0;
                float2 uv:TEXCOORD1;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS=TransformObjectToWorld(v.positionOS);
                o.positionCS=TransformWorldToHClip(o.positionWS);
                o.uv=v.uv;
                return o;
            }
            half4 Frag(Varyings i):SV_Target
            {
                // Arc length along the road gives natural perspective in
                // bumper view and keeps the strokes curving around hairpins.
                float2 p=i.uv*float2(77,3.7);
                float2 marks=BrushStrokes(p);
                float2 scratches=BrushStrokes(p*float2(1.73,1.94)+8.9);
                float distanceToEye=length(i.positionWS-_WorldSpaceCameraPos);
                float falloff=1-smoothstep(8,28,distanceToEye);
                float density=smoothstep(.01,.16,abs(i.uv.x-.5));
                float ink=marks.x*.64+scratches.x*.33;
                float glint=marks.y*.16+scratches.y*.11;
                float alpha=(ink+glint)*falloff*_TougeInkMotion.x*lerp(.32,1,density);
                half3 tint=lerp(half3(.008,.013,.031),half3(.53,.60,.7),glint/max(.001,ink+glint));
                return half4(tint,saturate(alpha));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
