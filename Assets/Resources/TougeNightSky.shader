Shader "TOUGE/ContinuousNightSky"
{
    Properties { _Exposure("Exposure", Range(0,2)) = 1.05 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS=TransformObjectToHClip(v.positionOS.xyz);
                o.direction=v.positionOS.xyz;
                return o;
            }
            float Hash(float3 p)
            {
                p=frac(p*.1031);
                p+=dot(p,p.yzx+33.33);
                return frac((p.x+p.y)*p.z);
            }
            float Noise(float3 p)
            {
                float3 i=floor(p), f=frac(p);
                f=f*f*(3.0-2.0*f);
                float a=lerp(Hash(i),Hash(i+float3(1,0,0)),f.x);
                float b=lerp(Hash(i+float3(0,1,0)),Hash(i+float3(1,1,0)),f.x);
                float c=lerp(Hash(i+float3(0,0,1)),Hash(i+float3(1,0,1)),f.x);
                float d=lerp(Hash(i+float3(0,1,1)),Hash(i+float3(1,1,1)),f.x);
                return lerp(lerp(a,b,f.y),lerp(c,d,f.y),f.z);
            }
            float Stars(float3 dir,float scale,float threshold)
            {
                float3 p=dir*scale;
                float3 cell=floor(p);
                float h=Hash(cell+19.3);
                float3 center=.25+.5*float3(Hash(cell+7.7),Hash(cell+31.5),Hash(cell+83.2));
                float r=length(frac(p)-center);
                // The star lies completely within its 3D cell and therefore
                // never produces an edge or a cube-face seam.
                float size=lerp(.075,.18,Hash(cell+5.1));
                float aa=min(.06,max(.015,fwidth(r)));
                return step(threshold,h)*(1-smoothstep(size-aa,size+aa,r))*lerp(.40,1.0,h);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float3 d=normalize(i.direction);
                float height=saturate(d.y);
                float3 horizon=float3(.26,.31,.44);
                float3 zenith=float3(.026,.040,.115);
                float3 col=lerp(horizon,zenith,pow(height,.52));
                col=lerp(col,float3(.018,.025,.043),saturate(-d.y*3));
                // Two painted cloud planes and a narrow moon-facing rim.
                // Work in direction space so every face of the sky joins.
                float3 p=d*float3(4.0,13.0,4.0);
                float cloud=Noise(p+float3(31,17,8))*.72+Noise(p*2.9+float3(8,3,23))*.28;
                float mask=smoothstep(.015,.20,d.y)*(1-smoothstep(.52,.92,d.y));
                float veil=(.46*smoothstep(.53,.56,cloud)+.32*smoothstep(.635,.66,cloud))*mask;
                float stars=(Stars(d,125.0,.955)*.77+Stars(d,231.0,.978)*.37)*smoothstep(.005,.10,d.y)*(1-veil*.8);
                col+=stars*float3(.83,.90,1.0);
                float3 moon=normalize(float3(.28,.33,.90));
                float dist=length(d-moon);
                col+=float3(.32,.39,.56)*exp(-dist*13.0)*.32;
                float lunar=1-smoothstep(.020,.023,dist);
                col=lerp(col,float3(.82,.87,.97)*lerp(.80,1.0,Noise(d*420.0)),lunar);
                float edge=1-smoothstep(.004,.018,abs(cloud-.55));
                float silver=mask*edge*saturate(dot(d,moon));
                col=lerp(col,float3(.085,.115,.215),veil*(1-lunar));
                col+=float3(.055,.065,.095)*silver*(1-lunar);
                return half4(col*_Exposure,1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
