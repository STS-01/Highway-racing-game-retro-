using UnityEngine;

public sealed class TougeWeather : MonoBehaviour
{
    ParticleSystem rain;
    public static Material ParticleMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (!shader) shader = Shader.Find("Particles/Standard Unlit");
        var mat = new Material(shader);
        mat.SetFloat("_Surface",1); mat.SetFloat("_Blend",0);
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite",0); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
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
        mat.SetTexture("_BaseMap",texture);
        return mat;
    }
    public bool RainOn { get; private set; } = true;
    void Start()
    {
        var go = new GameObject("Rain"); go.transform.SetParent(transform,false);
        go.transform.localRotation = Quaternion.Euler(90,0,0);
        rain = go.AddComponent<ParticleSystem>();
        var main = rain.main; main.loop = true; main.startLifetime = 1.45f;
        main.startSpeed = new ParticleSystem.MinMaxCurve(23,29); main.startSize = .025f;
        main.startColor = new Color(.55f,.66f,.82f,.48f);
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
        if (Camera.main) rain.transform.position = Camera.main.transform.position + Vector3.up*12;
    }
}
