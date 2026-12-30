Shader "TOUGE/Night Enamel"
{
    Properties
    {
        [MainTexture] _BaseMap("Surface", 2D)="white" {}
        [MainColor] _BaseColor("Color", Color)=(1,1,1,1)
        _Smoothness("Polish", Range(0,1))=.47
        _Metallic("Metallic", Range(0,1))=0
        [HideInInspector] _Cull("Cull", Float)=2
        [HideInInspector] _ZWrite("Depth write", Float)=1
        [HideInInspector] _AlphaToMask("Alpha coverage", Float)=0
        [HideInInspector] _Cutoff("Cutoff", Float)=.5
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Night enamel"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "TougeBrush.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half fog : TEXCOORD3;
                float4 panel : TEXCOORD4;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS=TransformObjectToWorld(v.positionOS);
                o.positionCS=TransformWorldToHClip(o.positionWS);
                o.normalWS=TransformObjectToWorldNormal(v.normalOS);
                o.uv=TRANSFORM_TEX(v.uv,_BaseMap);
                o.fog=ComputeFogFactor(o.positionCS.z);
                o.panel=float4(v.positionOS,abs(v.normalOS.x));
                return o;
            }

            // Antialias both edges of a drawn reflection stripe.
            float Stripe(float x,float width)
            {
                float aa=max(.004,fwidth(x));
                return 1-smoothstep(width-aa,width+aa,abs(x));
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float3 n=normalize(i.normalWS);
                float3 eye=GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 r=reflect(-eye,n);
                half3 paint=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb*_BaseColor.rgb;
                float polish=smoothstep(.5,.75,_Smoothness);
                // Three planes of blue night fill. Preserve some continuous
                // roll over the fenders as the suspension takes a set.
                float sky=smoothstep(-.22,-.09,n.y)*.42+smoothstep(.46,.57,n.y)*.58;
                half3 fill=lerp(half3(.115,.12,.19),half3(.42,.49,.63),sky);
                half3 color=paint*(fill+.035*n.y);

                // The pass is lit by the real roadside spots. Compress
                // bright pools so the white roof keeps its silhouette.
                half3 pools=0;
                half3 glint=0;
                #if defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX)
                    uint count=GetAdditionalLightsCount();
                    for(uint j=0;j<count;++j)
                    {
                        Light lamp=GetAdditionalLight(j,i.positionWS);
                        half3 flux=lamp.color*min(3.0,lamp.distanceAttenuation);
                        half facing=saturate(dot(n,lamp.direction));
                        pools+=flux*facing;
                        float match=dot(r,lamp.direction);
                        glint+=flux*facing*(.22*smoothstep(.89,.92,match)+.65*smoothstep(.975,.986,match));
                    }
                #endif
                float amount=dot(pools,half3(.30,.59,.11));
                float band=.24*smoothstep(.065,.11,amount)+.55*smoothstep(.29,.36,amount);
                color+=paint*pools*(.42+band)/(1+amount);
                color+=glint/(1+glint);

                // Paired sweeps move with the viewing angle and the world
                // horizon, with a stronger reflection in the dark windows.
                float ridge=r.y+.32*r.x-.2*r.z;
                float sweep=.55*Stripe(ridge-.81,.038)+.30*Stripe(ridge-.885,.009);
                float rim=1-smoothstep(.09,.24,saturate(dot(eye,n)));
                float reflected=smoothstep(.08,.15,r.y)*(.035+.12*polish);
                color+=half3(.55,.79,1.0)*(reflected+sweep*(.21+.32*polish)+rim*.18);
                // In panel space the brush travels from the nose to the
                // hatch. Thin slashes follow the sides and roof at every
                // orbit angle, including the hood camera.
                if (_TougeInkMotion.x>.001)
                {
                    float3 p=i.panel.xyz;
                    float phase=_TougeInkMotion.y;
                    float2 roof=BrushStrokes(float2((p.x+.025*p.z)*19,(p.z+.72*p.y)*1.32+phase));
                    float2 flank=BrushStrokes(float2((p.y-.045*p.z)*24,p.z*1.08+phase));
                    float2 stroke=lerp(roof,flank,smoothstep(.48,.76,i.panel.w));
                    float amountInk=stroke.x*_TougeInkMotion.x;
                    color=lerp(color,half3(.009,.014,.033),amountInk*.76);
                    color+=half3(.53,.67,.81)*_TougeInkMotion.x*(stroke.y*.34+stroke.x*polish*.24);
                }
                return half4(MixFog(color,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Lit/MotionVectors"
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
    Fallback "Universal Render Pipeline/Lit"
}
