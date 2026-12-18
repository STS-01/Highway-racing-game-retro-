using UnityEngine;
using UnityEngine.Rendering;

public sealed class TougeWeather : MonoBehaviour
{
    ParticleSystem rain;
    Material sky;
    Cubemap skyMap;
    static Material particleMaterial;
    PrototypeWorld world;
    float wet = 1;
    public bool RainOn { get; private set; } = true;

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
        const int n = 32;
        var texture = new Texture2D(n,n,TextureFormat.RGBA32,false);
        var pixels = new Color[n*n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float d = Vector2.Distance(new Vector2(x,y), new Vector2(15.5f,15.5f)) / 16;
            pixels[y*n+x] = new Color(1,1,1,1-Mathf.SmoothStep(0,1,d));
        }
        texture.SetPixels(pixels); texture.Apply();
        mat.SetTexture("_BaseMap",texture); mat.SetTexture("_MainTex",texture);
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
        var shader = Shader.Find("Skybox/Cubemap");
        if (!shader) return;
        const int size = 256;
        skyMap = new Cubemap(size, TextureFormat.RGBA32, false);
        var random = new System.Random(8301);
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
                Color horizon = new Color(.16f,.21f,.30f);
                Color zenith = new Color(.018f,.028f,.085f);
                Color c = Color.Lerp(horizon,zenith,Mathf.Pow(height,.55f));
                if (d.y < 0) c = Color.Lerp(horizon,new Color(.025f,.035f,.055f),Mathf.Clamp01(-d.y*3));
                float cloud = Mathf.PerlinNoise(d.x*7+d.y*2+31,d.z*7+d.y*3+17)*.7f
                    + Mathf.PerlinNoise(d.x*19+d.y*5+8,d.z*19+23)*.3f;
                float veil = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.50f,.78f,cloud))
                    * Mathf.Clamp01(d.y*8) * .58f;
                if (d.y > .04f && random.NextDouble() < .0018 * (1-veil))
                    c += new Color(.40f,.48f,.62f) * (float)random.NextDouble();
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
        skyMap.Apply(false,true);
        sky = new Material(shader);
        sky.SetTexture("_Tex",skyMap);
        sky.SetColor("_Tint",new Color(.5f,.5f,.5f,1));
        RenderSettings.skybox = sky;
        if (Camera.main) Camera.main.clearFlags = CameraClearFlags.Skybox;
    }

    void Start()
    {
        world = GetComponent<PrototypeWorld>();
        MakeSky();
        var go = new GameObject("Rain"); go.transform.SetParent(transform,false);
        go.transform.localRotation = Quaternion.Euler(90,0,0);
        rain = go.AddComponent<ParticleSystem>();
        var main = rain.main; main.loop = true; main.startLifetime = 1.45f;
        main.startSpeed = new ParticleSystem.MinMaxCurve(23,29); main.startSize = .025f;
        main.startColor = new Color(.60f,.70f,.86f,.48f);
        main.maxParticles = 4000; main.simulationSpace = ParticleSystemSimulationSpace.World;
        var shape = rain.shape; shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(75,75,26);
        var emission = rain.emission; emission.rateOverTime = 1000;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = ParticleMaterial();
        renderer.renderMode = ParticleSystemRenderMode.Stretch; renderer.lengthScale = 8;
        renderer.velocityScale = .012f;
        rain.Play();
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.N))
        {
            RainOn = !RainOn;
            if (RainOn) rain.Play(); else rain.Stop();
        }
        if (Camera.main && rain) rain.transform.position = Camera.main.transform.position + Vector3.up*12;
        wet = Mathf.MoveTowards(wet, RainOn ? 1 : 0, Time.deltaTime * .22f);
        if (world) world.SetWetness(wet);
        RenderSettings.fogColor = Color.Lerp(new Color(.12f,.16f,.24f),new Color(.18f,.22f,.30f),wet);
        RenderSettings.fogDensity = Mathf.Lerp(.0015f,.0032f,wet);
        RenderSettings.ambientLight = Color.Lerp(new Color(.32f,.37f,.49f),new Color(.39f,.43f,.53f),wet);
        if (RenderSettings.sun) RenderSettings.sun.intensity = Mathf.Lerp(1f,.65f,wet);
        if (sky) sky.SetFloat("_Exposure",Mathf.Lerp(1.2f,.83f,wet));
    }

    void OnDestroy()
    {
        if (RenderSettings.skybox == sky) RenderSettings.skybox = null;
        if (sky) Destroy(sky);
        if (skyMap) Destroy(skyMap);
    }
}

