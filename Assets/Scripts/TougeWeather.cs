using UnityEngine;
using UnityEngine.Rendering;

public sealed class TougeWeather : MonoBehaviour
{
    Material sky;
    Cubemap skyMap;
    static Material particleMaterial;

    public static Material ParticleMaterial()
    {
        if (particleMaterial) return particleMaterial;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (!shader) shader = Shader.Find("Particles/Standard Unlit");
        var mat = new Material(shader);
        mat.SetFloat("_Surface",1); mat.SetFloat("_Blend",0);
        mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite",0); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetInt("_SrcBlendAlpha",(int)BlendMode.One);
        mat.SetInt("_DstBlendAlpha",(int)BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_Cull",(int)CullMode.Off);
        mat.SetOverrideTag("RenderType","Transparent");
        if(mat.HasProperty("_SoftParticlesEnabled"))
        {
            mat.SetFloat("_SoftParticlesEnabled",1);
            mat.SetFloat("_SoftParticlesNearFadeDistance",.025f);
            mat.SetFloat("_SoftParticlesFarFadeDistance",.48f);
            mat.SetVector("_SoftParticleFadeParams",new Vector4(.025f,1f/(.48f-.025f),0,0));
            mat.EnableKeyword("_SOFTPARTICLES_ON");
        }
        // A textured cloud, not a uniform circular speck. The overlapping
        // lobes and multiscale turbulent density rotate independently on
        // each particle, giving the plume a billowing, imperfect silhouette.
        const int n=128;
        var texture=new Texture2D(n,n,TextureFormat.RGBA32,true);
        var pixels=new Color[n*n];
        Vector2[] centers={new Vector2(-.29f,.06f),new Vector2(.28f,.10f),new Vector2(.06f,.33f),
            new Vector2(-.14f,-.28f),new Vector2(.24f,-.22f),Vector2.zero};
        float[] radii={.58f,.61f,.55f,.57f,.48f,.69f};
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            Vector2 p=new Vector2((x+.5f)*2/n-1,(y+.5f)*2/n-1);
            float coverage=0;
            for(int j=0;j<centers.Length;j++)
            {
                float lobe=1-Mathf.SmoothStep(0,1,Vector2.Distance(p,centers[j])/radii[j]);
                coverage=1-(1-coverage)*(1-lobe);
            }
            float broad=Mathf.PerlinNoise(p.x*2.8f+18,p.y*2.8f+11);
            float fine=Mathf.PerlinNoise(p.x*8.1f+41,p.y*8.1f+5);
            float edge=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.70f,1f,p.magnitude));
            float alpha=Mathf.Clamp01(Mathf.Pow(coverage,.75f)*(.60f+.55f*broad+.16f*fine))*edge;
            float shade=Mathf.Lerp(.70f,1f,broad*.72f+fine*.28f);
            pixels[y*n+x]=new Color(shade,shade,shade,alpha);
        }
        texture.SetPixels(pixels);texture.Apply(true);
        texture.wrapMode=TextureWrapMode.Clamp;
        texture.filterMode=FilterMode.Trilinear;
        mat.SetTexture("_BaseMap",texture);mat.SetTexture("_MainTex",texture);
        particleMaterial = mat;
        return mat;
    }

    static Vector3 FaceDirection(CubemapFace face, float u, float v)
    {
        switch (face)
        {
            case CubemapFace.PositiveX: return new Vector3(1,-v,-u).normalized;
            case CubemapFace.NegativeX: return new Vector3(-1,-v,u).normalized;
            case CubemapFace.PositiveY: return new Vector3(u,1,v).normalized;
            case CubemapFace.NegativeY: return new Vector3(u,-1,-v).normalized;
            case CubemapFace.PositiveZ: return new Vector3(u,-v,1).normalized;
            default: return new Vector3(-u,-v,-1).normalized;
        }
    }

    void MakeSky()
    {
        // The visible sky is evaluated from a continuous direction rather
        // than independently generated square faces. Keep a small cubemap
        // only for environmental reflections and the fallback sky.
        var procedural=Resources.Load<Shader>("TougeNightSky");
        var shader=procedural && procedural.isSupported ? procedural : Shader.Find("Skybox/Cubemap");
        if (!shader) return;
        const int size = 256;
        skyMap = new Cubemap(size, TextureFormat.RGBA32, true);
        Vector3 moon = new Vector3(.28f,.33f,.90f).normalized;
        var pixels = new Color[size*size];
        for (int f = 0; f < 6; f++)
        {
            var face = (CubemapFace)f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = 2*(x+.5f)/size-1, v = 1-2*(y+.5f)/size;
                Vector3 d = FaceDirection(face,u,v);
                float height = Mathf.Clamp01(d.y);
                Color horizon = new Color(.30f,.34f,.45f);
                Color zenith = new Color(.085f,.09f,.19f);
                Color c = Color.Lerp(horizon,zenith,Mathf.Pow(height,.55f));
                if (d.y < 0) c = Color.Lerp(horizon,new Color(.025f,.035f,.055f),Mathf.Clamp01(-d.y*3));
                float cloud = Mathf.PerlinNoise(d.x*7+d.y*2+31,d.z*7+d.y*3+17)*.7f
                    + Mathf.PerlinNoise(d.x*19+d.y*5+8,d.z*19+23)*.3f;
                float veil = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.50f,.78f,cloud))
                    * Mathf.Clamp01(d.y*8) * .58f;
                // Deterministic directional stars in the fallback reflection map.
                Vector3 cell=new Vector3(Mathf.Floor(d.x*180),Mathf.Floor(d.y*180),Mathf.Floor(d.z*180));
                float star=Mathf.Repeat(Mathf.Sin(Vector3.Dot(cell,new Vector3(17.13f,53.71f,93.43f)))*43758.5453f,1);
                if(d.y>.035f && star>.998f) c+=new Color(.40f,.48f,.62f)*(1-veil);
                float distance = Vector3.Distance(d,moon);
                float glow = Mathf.Exp(-distance*12)*.40f;
                c += new Color(.60f,.69f,.86f)*glow;
                if (distance < .045f)
                {
                    float craters = Mathf.PerlinNoise(d.x*180+9,d.y*180+5);
                    c = Color.Lerp(c,new Color(.75f,.82f,.94f)*(.78f+.22f*craters),
                        1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.041f,.045f,distance)));
                }
                c = Color.Lerp(c,new Color(.13f,.16f,.23f),veil);
                c.a = 1; pixels[y*size+x] = c;
            }
            skyMap.SetPixels(pixels,face);
        }
        skyMap.Apply(true,true);
        sky = new Material(shader);
        if(sky.HasProperty("_Tex")) sky.SetTexture("_Tex",skyMap);
        if(sky.HasProperty("_Tint")) sky.SetColor("_Tint",new Color(.5f,.5f,.5f,1));
        RenderSettings.skybox = sky;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.customReflectionTexture = skyMap;
        if (Camera.main) Camera.main.clearFlags = CameraClearFlags.Skybox;
    }

    void Start()
    {
        MakeSky();
        if (sky) sky.SetFloat("_Exposure",1.05f);
    }

    void OnDestroy()
    {
        if (RenderSettings.skybox == sky) RenderSettings.skybox = null;
        if (RenderSettings.customReflectionTexture == skyMap) RenderSettings.customReflectionTexture = null;
        if (sky) Destroy(sky);
        if (skyMap) Destroy(skyMap);
    }
}
