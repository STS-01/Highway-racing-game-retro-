Shader "TOUGE/PeripheralSpeedBlur"
{
    Properties
    {
        _Strength("Acceleration blur", Range(0,.12))=0
        _Ink("Ink", Float)=0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Ink and peripheral speed blur"
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Strength;
                float _Ink;
            CBUFFER_END

            float EyeDepth(float2 uv)
            {
                return LinearEyeDepth(SampleSceneDepth(uv),_ZBufferParams);
            }

            half3 PrintScene(half3 color,float2 pixel)
            {
                // A one-sided second difference puts ink on the near object
                // and rejects the steady depth gradient along the asphalt.
                float2 size=GetScaledScreenParams().xy;
                float2 uv=pixel/size;
                float2 dx=float2(max(1,round(size.y/940)),0)/size;
                float2 dy=float2(0,max(1,round(size.y/940)))/size;
                float z=EyeDepth(uv);
                float jump=max(EyeDepth(uv-dx)+EyeDepth(uv+dx),EyeDepth(uv-dy)+EyeDepth(uv+dy))-2*z;
                float ink=smoothstep(.018,.072,jump/max(z,.2));
                float nearWeight=1-smoothstep(14,95,z);
                ink*=nearWeight;

                // Work in perceptual tones. Keep the deep blacks, distant
                // haze, bright lamp cores and red trailing lights continuous.
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color=LinearToSRGB(max(color,0));
                #endif
                float luma=dot(color,half3(.25,.65,.10));
                float influence=smoothstep(.025,.09,luma)*(1-smoothstep(.58,.88,luma));
                float level=.045+.058*smoothstep(.066,.086,luma)
                    +.091*smoothstep(.13,.16,luma)+.13*smoothstep(.235,.275,luma)
                    +.17*smoothstep(.38,.44,luma)+.23*smoothstep(.56,.66,luma);
                float high=max(color.r,max(color.g,color.b));
                float protect=1-smoothstep(.75,1.2,high);
                float tone=influence*nearWeight*protect;
                color*=lerp(1,level/max(.025,luma),.48*tone);
                color*=lerp(half3(1,1,1),half3(.93,.99,1.10),tone*(1-smoothstep(.16,.40,luma)));

                // Rotated screen tone sticks to the image. Restrict it to
                // middle shadows so it doesn't crawl across the road ahead.
                float2 cell=float2(pixel.x+pixel.y,pixel.y-pixel.x)*.707107/max(4,size.y/205);
                float2 d=frac(cell)-.5;
                float dots=1-smoothstep(.016,.115,dot(d,d));
                color*=1-.18*dots*tone*(1-smoothstep(.21,.34,luma));
                color=lerp(color,half3(.012,.015,.035),ink*protect*.81);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    color=SRGBToLinear(color);
                #endif
                return color;
            }

            half3 Smear(float2 uv,float2 delta,half3 source)
            {
                half3 sum=source*.24;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.17).rgb*.20;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.34).rgb*.18;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.50).rgb*.15;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.67).rgb*.11;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta*.84).rgb*.08;
                sum+=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv-delta).rgb*.04;
                return sum;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv=i.texcoord;
                float2 center=float2(.5,.5)*_BlitScaleBias.xy+_BlitScaleBias.zw;
                float2 local=(uv-center)/max(_BlitScaleBias.xy,float2(.001,.001));
                float mask=smoothstep(.22,.60,length(local));
                half4 source=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv);
                if(mask>=.001 && _Strength>=.001)
                    source.rgb=Smear(uv,(uv-center)*_Strength*mask,source.rgb);
                if(_Ink>.5) source.rgb=PrintScene(source.rgb,i.positionCS.xy);
                return source;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
