Shader "TOUGE/PeripheralSpeedBlur"
{
    Properties { _Strength("Acceleration blur", Range(0,.12))=0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Peripheral speed blur"
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Strength;
            CBUFFER_END
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv=i.texcoord;
                float2 center=float2(.5,.5)*_BlitScaleBias.xy+_BlitScaleBias.zw;
                float2 local=(uv-center)/max(_BlitScaleBias.xy,float2(.001,.001));
                float mask=smoothstep(.22,.60,length(local));
                half4 source=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv);
                if(mask<.001 || _Strength<.001) return source;
                float2 delta=(uv-center)*_Strength*mask;
                // Inward samples produce genuine scene smearing, not
                // drawn lines. The center (road/car) remains readable.
                half3 sum=source.rgb*.24;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.17).rgb*.20;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.34).rgb*.18;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.50).rgb*.15;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.67).rgb*.11;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.84).rgb*.08;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta).rgb*.04;
                return half4(sum,source.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
