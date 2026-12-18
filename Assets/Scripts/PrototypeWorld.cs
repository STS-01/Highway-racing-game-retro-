using System.Collections.Generic;
using UnityEngine;

public sealed class PrototypeWorld : MonoBehaviour
{
    readonly List<Vector3> route = new List<Vector3>();
    readonly Dictionary<Vector2Int, List<int>> buckets = new Dictionary<Vector2Int, List<int>>();
    Material asphalt, soil, white, yellow, rail, pine;
    Mesh pineMesh;
    readonly List<Matrix4x4[]> forestBatches = new List<Matrix4x4[]>();
    const float Bucket = 32;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Launch()
    {
        if (!FindFirstObjectByType<PrototypeWorld>())
            new GameObject("TOUGE prototype").AddComponent<PrototypeWorld>();
    }

    public static Material Surface(Color color, float smoothness = 0)
    {
        var template = Resources.Load<Material>("TougeLit");
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (!shader) shader = Shader.Find("Standard");
        var material = template ? new Material(template) : new Material(shader);
        material.color = color;
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Glossiness", smoothness);
        return material;
    }

    void Start()
    {
        asphalt = MakeAsphalt();
        soil = Surface(Color.white);
        soil.enableInstancing = true;
        white = Surface(new Color(.78f, .8f, .77f), .25f);
        yellow = Surface(new Color(.9f, .65f, .16f), .2f);
        rail = Surface(new Color(.37f, .41f, .44f), .65f);
        pine = Surface(new Color(.085f, .20f, .11f));
        pine.enableInstancing = true;
        MakeRoute();
        IndexRoute();
        MakeTerrain();
        MakeForest();
        MakeRoad();
        var details = gameObject.AddComponent<CourseDetails>();
        details.Build(route);
        MakeCar();
        gameObject.AddComponent<TougeWeather>();
        MakeLighting();
    }

    void MakeRoute()
    {
        float distance = 0;
        for (int row = 0; row < 9; row++)
        {
            float sign = row % 2 == 0 ? 1 : -1;
            float x = row * 64;
            float startZ = row % 2 == 0 ? 0 : 480;
            for (int j = 0; j <= 120; j++)
            {
                if (row > 0 && j == 0) continue;
                float z = startZ + sign * j * 4;
                float wave = Mathf.Sin(j * Mathf.PI / 30) * Mathf.Sin(j * Mathf.PI / 120) * 7;
                route.Add(new Vector3(x + wave, Height(distance), z));
                distance += 4;
            }
            if (row == 8) break;
            float endZ = sign > 0 ? 480 : 0;
            for (int j = 1; j <= 25; j++)
            {
                float a = Mathf.PI * j / 25;
                route.Add(new Vector3(x + 32 * (1 - Mathf.Cos(a)), Height(distance),
                    endZ + sign * 32 * Mathf.Sin(a)));
                distance += 4;
            }
        }
    }

    float Height(float distance) => 18 * Mathf.Sin(distance / 850) + 5 * Mathf.Sin(distance / 280);
    Vector3 Side(int i)
    {
        Vector3 tangent = route[Mathf.Min(i + 1, route.Count - 1)] - route[Mathf.Max(i - 1, 0)];
        tangent.y = 0;
        return Vector3.Cross(Vector3.up, tangent.normalized);
    }
    void IndexRoute()
    {
        for (int i = 0; i < route.Count; i += 2)
        {
            Vector3 p = route[i];
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / Bucket), Mathf.FloorToInt(p.z / Bucket));
            for (int x = -2; x <= 2; x++)
            for (int z = -2; z <= 2; z++)
            {
                var key = cell + new Vector2Int(x, z);
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>();
                list.Add(i);
            }
        }
    }
    Vector2 RoadInfo(float x, float z)
    {
        var key = new Vector2Int(Mathf.FloorToInt(x / Bucket), Mathf.FloorToInt(z / Bucket));
        if (!buckets.TryGetValue(key, out var list)) return new Vector2(1000, 0);
        float best = float.MaxValue, y = 0;
        Vector2 q = new Vector2(x, z);
        foreach (int i in list)
        {
            Vector3 a = route[i], b = route[Mathf.Min(i + 2, route.Count - 1)];
            Vector2 av = new Vector2(a.x, a.z), d = new Vector2(b.x - a.x, b.z - a.z);
            float t = Mathf.Clamp01(Vector2.Dot(q - av, d) / Mathf.Max(d.sqrMagnitude, .001f));
            float sq = (q - av - d * t).sqrMagnitude;
            if (sq < best) { best = sq; y = Mathf.Lerp(a.y, b.y, t); }
        }
        return new Vector2(Mathf.Sqrt(best), y);
    }
    float Ground(float x, float z)
    {
        float natural = -20 + 65 * Mathf.PerlinNoise(x * .003f + 31, z * .003f + 17)
            + 12 * Mathf.PerlinNoise(x * .018f + 4, z * .018f + 8);
        Vector2 info = RoadInfo(x, z);
        float bank = 7 * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(7, 22, info.x));
        return Mathf.Lerp(info.y - .45f + bank, natural, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(25, 60, info.x)));
    }
    GameObject MeshObject(string name, Mesh mesh, Material material, bool collision = false)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        if (collision) go.AddComponent<MeshCollider>().sharedMesh = mesh;
        return go;
    }
    void MakeTerrain()
    {
        const int size = 64, n = 16;
        // Per-tile material colors keep the terrain compatible with the stock Lit shader.
        var greens = new Material[5];
        for (int k = 0; k < greens.Length; k++)
        {
            greens[k] = Surface(Color.Lerp(new Color(.15f,.21f,.11f), new Color(.19f,.24f,.14f), k / 4f));
            greens[k].SetTexture("_BaseMap", GroundTexture());
        }
        for (int tx = -3; tx <= 11; tx++)
        for (int tz = -3; tz <= 10; tz++)
        {
            float ox = tx * size, oz = tz * size;
            if (RoadInfo(ox + 32, oz + 32).x > 140) continue;
            var verts = new Vector3[(n + 1) * (n + 1)];
            var uv = new Vector2[verts.Length];
            var tris = new List<int>();
            for (int z = 0; z <= n; z++)
            for (int x = 0; x <= n; x++)
            {
                int a = z * (n + 1) + x;
                float wx = ox + x * 4, wz = oz + z * 4;
                verts[a] = new Vector3(wx, Ground(wx, wz), wz);
                uv[a] = new Vector2(wx, wz) / 8;
                if (x < n && z < n) tris.AddRange(new[] { a, a + n + 1, a + 1, a + 1, a + n + 1, a + n + 2 });
            }
            var mesh = new Mesh { vertices = verts, uv = uv, triangles = tris.ToArray() };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            int shade = Mathf.Clamp((int)(Mathf.PerlinNoise(tx * .7f + 12, tz * .7f + 9) * 5), 0, 4);
            MeshObject("Mountain terrain", mesh, greens[shade], true);
        }
    }
    Texture2D groundTexture;
    Texture2D GroundTexture()
    {
        if (groundTexture) return groundTexture;
        const int n = 128;
        groundTexture = new Texture2D(n, n, TextureFormat.RGBA32, true);
        var pixels = new Color[n * n];
        var rng = new System.Random(29);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float u = x / (float)n * Mathf.PI * 2, v = y / (float)n * Mathf.PI * 2;
            float noise = .79f + .07f * Mathf.Sin(3*u + Mathf.Sin(2*v)) * Mathf.Cos(4*v)
                + .12f * (float)rng.NextDouble();
            pixels[y*n+x] = new Color(noise, noise, noise);
        }
        groundTexture.SetPixels(pixels); groundTexture.Apply(true);
        groundTexture.wrapMode = TextureWrapMode.Repeat; groundTexture.anisoLevel = 4;
        return groundTexture;
    }
    void MakeForest()
    {
        // Procedural pine canopy, shared by all instances.
        var vertices = new List<Vector3>(); var triangles = new List<int>();
        for (int tier = 0; tier < 3; tier++)
        {
            int start = vertices.Count;
            float y = 1.5f + tier * 1.5f, radius = 1.65f - tier * .32f;
            for (int j = 0; j < 7; j++)
            {
                float a = j * Mathf.PI * 2 / 7;
                vertices.Add(new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius));
            }
            vertices.Add(new Vector3(0, y + 3.1f, 0));
            for (int j = 0; j < 7; j++)
                triangles.AddRange(new[] { start + j, start + 7, start + (j + 1) % 7 });
        }
        var mesh = new Mesh { name = "Pine canopy" };
        var canopyTriangles = triangles.ToArray(); triangles.Clear();
        int trunkStart = vertices.Count;
        for (int ring = 0; ring < 2; ring++)
        for (int j = 0; j < 6; j++)
        {
            float a = j * Mathf.PI * 2 / 6;
            vertices.Add(new Vector3(Mathf.Cos(a) * .19f, ring * 3.2f, Mathf.Sin(a) * .19f));
        }
        for (int j = 0; j < 6; j++)
        {
            int a = trunkStart + j, b = trunkStart + (j + 1) % 6;
            triangles.AddRange(new[] { a, a + 6, b, b, a + 6, b + 6 });
        }
        mesh.SetVertices(vertices); mesh.subMeshCount = 2;
        mesh.SetTriangles(canopyTriangles, 0); mesh.SetTriangles(triangles, 1);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        trunk = Surface(new Color(.22f, .13f, .075f)); trunk.enableInstancing = true;
        pineMesh = mesh;
        var random = new System.Random(941);
        var batch = new List<Matrix4x4>(1023);
        for (int i = 0; i < 18000; i++)
        {
            float x = (float)random.NextDouble() * 850 - 100;
            float z = (float)random.NextDouble() * 760 - 140;
            var info = RoadInfo(x, z);
            if (info.x < 12 || info.x > 120) continue;
            float scale = .65f + (float)random.NextDouble() * .9f;
            batch.Add(Matrix4x4.TRS(new Vector3(x, Ground(x,z) - .5f, z),
                Quaternion.Euler(0, (float)random.NextDouble() * 360, 0), Vector3.one * scale));
            if (batch.Count == 1023) { forestBatches.Add(batch.ToArray()); batch.Clear(); }
        }
        if (batch.Count > 0) forestBatches.Add(batch.ToArray());
    }
    Material trunk;
    void Update()
    {
        if (!pineMesh) return;
        foreach (var batch in forestBatches)
        {
            Graphics.DrawMeshInstanced(pineMesh, 0, pine, batch);
            Graphics.DrawMeshInstanced(pineMesh, 1, trunk, batch);
        }
    }
    void MakeRoad()
    {
        Ribbon("Asphalt", -4, 4, .08f, asphalt, true, false);
        Ribbon("Left edge", -3.84f, -3.72f, .105f, white, false, false);
        Ribbon("Right edge", 3.72f, 3.84f, .105f, white, false, false);
        Ribbon("Center dashes", -.055f, .055f, .11f, yellow, false, true);
        BuildGuardrail(-1);
        BuildGuardrail(1);
    }

    // Sweep both faces along the same samples as the road. Collision uses
    // vertical faces only, so a grazing car cannot catch the top of a box.
    void BuildGuardrail(float sideSign)
    {
        var visualVerts = new List<Vector3>(); var visualTris = new List<int>();
        var wallVerts = new List<Vector3>(); var wallTris = new List<int>();
        for (int i = 0; i < route.Count - 1; i++)
        {
            Vector3 s0 = Side(i), s1 = Side(i + 1);
            Vector3 p0 = route[i] + s0 * (sideSign * 4.55f) + Vector3.up * .65f;
            Vector3 p1 = route[i+1] + s1 * (sideSign * 4.55f) + Vector3.up * .65f;
            Vector3 l0 = p0 - s0 * .11f, r0 = p0 + s0 * .11f;
            Vector3 l1 = p1 - s1 * .11f, r1 = p1 + s1 * .11f;
            Vector3 up = Vector3.up * .17f, wallUp = Vector3.up * .25f;
            AddFace(visualVerts, visualTris, l0+up, l1+up, r1+up, r0+up, Vector3.up);
            AddFace(visualVerts, visualTris, l0-up, r0-up, r1-up, l1-up, Vector3.down);
            AddFace(visualVerts, visualTris, l0-up, l1-up, l1+up, l0+up, -(s0+s1));
            AddFace(visualVerts, visualTris, r0-up, r0+up, r1+up, r1-up, s0+s1);
            AddFace(wallVerts, wallTris, l0-wallUp, l1-wallUp, l1+wallUp, l0+wallUp, -(s0+s1));
            AddFace(wallVerts, wallTris, r0-wallUp, r0+wallUp, r1+wallUp, r1-wallUp, s0+s1);
        }
        var visual = new Mesh { name = "Continuous guardrail", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        visual.SetVertices(visualVerts); visual.SetTriangles(visualTris, 0); visual.RecalculateNormals(); visual.RecalculateBounds();
        MeshObject("Guardrail visual", visual, rail);
        var wall = new Mesh { name = "Guardrail barrier", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        wall.SetVertices(wallVerts); wall.SetTriangles(wallTris, 0); wall.RecalculateBounds();
        var barrier = new GameObject("GuardrailCollision");
        barrier.transform.SetParent(transform, false);
        barrier.AddComponent<MeshCollider>().sharedMesh = wall;
    }

    static void AddFace(List<Vector3> vertices, List<int> triangles,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        int n = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        if (Vector3.Dot(Vector3.Cross(b-a, c-a), normal) >= 0)
            triangles.AddRange(new[] { n, n+1, n+2, n, n+2, n+3 });
        else
            triangles.AddRange(new[] { n, n+2, n+1, n, n+3, n+2 });
    }
    void Ribbon(string name, float left, float right, float height, Material mat, bool collision, bool dashed)
    {
        var vertices = new List<Vector3>(); var uv = new List<Vector2>(); var tris = new List<int>();
        float length = 0;
        for (int i = 0; i < route.Count; i++)
        {
            if (i > 0) length += Vector3.Distance(route[i], route[i - 1]);
            Vector3 side = Side(i), p = route[i] + Vector3.up * height;
            vertices.Add(p + side * left); vertices.Add(p + side * right);
            uv.Add(new Vector2(left / 4, length / 4)); uv.Add(new Vector2(right / 4, length / 4));
            if (i > 0 && (!dashed || (i / 2) % 3 == 0))
            {
                int a = (i - 1) * 2;
                tris.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
        }
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices); mesh.SetUVs(0, uv); mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        MeshObject(name, mesh, mat, collision);
    }

    Material MakeAsphalt()
    {
        const int n = 256;
        var color = new Texture2D(n, n, TextureFormat.RGBA32, true);
        var normal = new Texture2D(n, n, TextureFormat.RGBA32, true, true);
        var pixels = new Color[n * n]; var normals = new Color[n * n];
        var h = new float[n * n];
        var rng = new System.Random(731);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float grain = (float)rng.NextDouble();
            float wave = Mathf.Sin(x * Mathf.PI * 8 / n + Mathf.Sin(y * Mathf.PI * 4 / n))
                * Mathf.Cos(y * Mathf.PI * 6 / n);
            h[y * n + x] = grain * .7f + wave * .3f;
            float v = .17f + grain * .075f + wave * .018f;
            pixels[y * n + x] = new Color(v * .88f, v * .94f, v);
        }
        // Fine cracks, wrapped across the texture edges.
        for (int crack = 0; crack < 9; crack++)
        {
            int x = rng.Next(n), y = rng.Next(n), direction = rng.Next(4);
            int count = rng.Next(20, 65);
            for (int step = 0; step < count; step++)
            {
                x = (x + (direction == 0 ? 1 : direction == 1 ? -1 : rng.Next(-1, 2)) + n) % n;
                y = (y + (direction == 2 ? 1 : direction == 3 ? -1 : rng.Next(-1, 2)) + n) % n;
                int index = y * n + x;
                pixels[index] = new Color(.065f, .07f, .075f);
                h[index] -= .65f;
                if (rng.NextDouble() < .12) direction = rng.Next(4);
            }
        }
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = h[y * n + ((x + 1) % n)] - h[y * n + ((x + n - 1) % n)];
            float dy = h[((y + 1) % n) * n + x] - h[((y + n - 1) % n) * n + x];
            Vector3 v = new Vector3(-dx * .35f, -dy * .35f, 1).normalized;
            normals[y * n + x] = new Color(v.x * .5f + .5f, v.y * .5f + .5f, v.z * .5f + .5f, v.x * .5f + .5f);
        }
        color.SetPixels(pixels); color.Apply(true);
        normal.SetPixels(normals); normal.Apply(true);
        color.wrapMode = normal.wrapMode = TextureWrapMode.Repeat;
        color.anisoLevel = normal.anisoLevel = 8;
        var mat = Surface(Color.white, .58f);
        mat.SetTexture("_BaseMap", color); mat.SetTexture("_MainTex", color);
        mat.SetTexture("_BumpMap", normal); mat.SetFloat("_BumpScale", .7f);
        mat.EnableKeyword("_NORMALMAP");
        return mat;
    }

    GameObject Part(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos; go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        var col = go.GetComponent<Collider>();
        if (col) Destroy(col);
        return go;
    }
    void MakeCar()
    {
        var car = new GameObject("Player");
        car.transform.position = route[0] + Vector3.right * 1.8f + Vector3.up * .25f;
        Vector3 heading = route[1] - route[0]; heading.y = 0;
        car.transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
        var cc = car.AddComponent<CharacterController>();
        cc.height = 1.35f; cc.radius = .65f; cc.center = Vector3.up * .68f;
        cc.stepOffset = .2f; cc.slopeLimit = 55;
        var drive = car.AddComponent<DriveController>();
        var body = new GameObject("Body").transform;
        body.SetParent(car.transform, false); drive.bodyVisual = body;
        var visual = car.AddComponent<CarPresentation>();
        visual.drive = drive; visual.Build(body);
        var camGo = new GameObject("Driving camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>(); cam.fieldOfView = 75; camGo.AddComponent<AudioListener>();
        var follow = camGo.AddComponent<DrivingCamera>(); follow.target = car.transform; follow.drive = drive; follow.visual = visual;
        drive.followCamera = cam;
        var hud = car.AddComponent<DriveHud>(); hud.drive = drive; hud.finish = route[route.Count - 1];
    }
    void MakeLighting()
    {
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(.18f,.22f,.30f); RenderSettings.fogDensity = .0025f;
        RenderSettings.ambientLight = new Color(.43f,.46f,.56f);
        var sun = new GameObject("Moonlight"); var l = sun.AddComponent<Light>();
        l.type = LightType.Directional; l.color = new Color(.65f,.73f,1); l.intensity = .8f;
        l.shadows = LightShadows.Soft; sun.transform.rotation = Quaternion.Euler(48,-35,0);
        var cam = Camera.main;
        if (cam) cam.backgroundColor = new Color(.035f,.045f,.08f);
        RenderSettings.skybox = null;
        foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.035f,.045f,.08f);
        }
    }
}

