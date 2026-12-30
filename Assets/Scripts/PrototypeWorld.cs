using System.Collections.Generic;
using UnityEngine;

public sealed class PrototypeWorld : MonoBehaviour
{
    // Lateral offsets in metres from the unchanged route centerline.
    public const float RoadHalfWidth = 5.5f;
    public const float RailCenter = RoadHalfWidth + .75f;
    const float EdgeOuter = RoadHalfWidth - .16f, EdgeInner = EdgeOuter - .12f;
    readonly List<Vector3> route = new List<Vector3>();
    readonly List<float> routeDistance = new List<float>();
    readonly List<TurnSection> turns = new List<TurnSection>();
    struct TurnSection { public float start,end,angle; }
    public struct TurnCue { public int id; public float distance, angle; }
    readonly Dictionary<Vector2Int, List<int>> buckets = new Dictionary<Vector2Int, List<int>>();
    Material asphalt, soil, white, yellow, rail, pine;
    Material roadInk;
    readonly List<Mesh> inkSections = new List<Mesh>();
    Mesh pineMesh, firMesh, grassMesh;
    Material[] grassShades;
    sealed class ForestBatch
    {
        public Matrix4x4[] matrices;
        public int shade, variant;
        public Vector2 center;
    }
    readonly List<ForestBatch> forestBatches = new List<ForestBatch>();
    readonly List<ForestBatch> grassBatches = new List<ForestBatch>();
    readonly List<Matrix4x4[]> rockBatches = new List<Matrix4x4[]>();
    Material[] pineShades;
    Material rock;
    Mesh rockMesh;
    Transform playerCar;
    Mesh streetMesh;
    Material streetMetal, streetHousing, streetGlow;
    readonly List<Matrix4x4> streetBars = new List<Matrix4x4>(), streetCases = new List<Matrix4x4>(), streetFaces = new List<Matrix4x4>();
    readonly List<Vector3> streetPositions = new List<Vector3>(), streetDirections = new List<Vector3>();
    const int StreetPoolSize=24;
    const float StreetLiveRange=135f;
    readonly Light[] streetPool = new Light[StreetPoolSize];
    readonly int[] nearestStreet = new int[StreetPoolSize];
    readonly float[] streetDistances = new float[StreetPoolSize];
    readonly List<int> streetRouteIndices=new List<int>();
    Material streetPoolMaterial;
    float nextStreetUpdate;
    Vector3 startForward, startSide, finishForward, finishSide;
    float finishGrade;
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
        Shader inkShader=Resources.Load<Shader>("TougeRoadInk");
        if (inkShader && inkShader.isSupported) roadInk=new Material(inkShader);
        soil = Surface(Color.white);
        soil.enableInstancing = true;
        white = Surface(new Color(.78f, .8f, .77f), .25f);
        yellow = Surface(new Color(.9f, .65f, .16f), .2f);
        rail = Surface(new Color(.37f, .41f, .44f), .65f);
        pine = Surface(new Color(.105f, .225f, .115f));
        pine.enableInstancing = true;
        pineShades = new[] { pine, Surface(new Color(.16f,.26f,.13f)), Surface(new Color(.075f,.17f,.14f)) };
        foreach (var shade in pineShades) shade.enableInstancing = true;
        MakeRoute();
        IndexRoute();
        BuildTurnCues();
        MakeTerrain();
        MakeForest();
        MakeGrass();
        MakeRoad();
        MakeStageAreas();
        var details = gameObject.AddComponent<CourseDetails>();
        details.Build(route);
        MakeCar();
        MakeStreetlights();
        gameObject.AddComponent<TougeWeather>();
        MakeLighting();
    }

    void MakeRoute()
    {
        // Compact switchbacks keep the road moving across the mountain.
        float[,] radii = { {15,18,13,16}, {16,14,17,15} };
        float[,] traverses = { {420,520,390,620,1200}, {550,370,610,440,1300} };
        const float shortRadius = 9.5f, connector = 18f, ramp = .12f;
        float straightTotal = 0, turnTotal = 0;
        for (int cluster = 0; cluster < 2; cluster++)
        for (int row = 0; row < 5; row++)
        {
            straightTotal += traverses[cluster,row];
            if (row < 4) turnTotal += Mathf.PI*radii[cluster,row]/(1-ramp);
            if (row == 1 || row == 3 || row == 4)
                turnTotal += 2*Mathf.PI*shortRadius/(1-ramp) + connector;
        }
        float scale = (5000-turnTotal)/straightTotal;
        float distance = 0;
        Vector3 pos = Vector3.zero;
        route.Add(pos);
        int segment = 0;
        for (int cluster = 0; cluster < 2; cluster++)
        for (int row = 0; row < 5; row++)
        {
            float heading = row%2 == 0 ? 0 : Mathf.PI;
            float sign = row%2 == 0 ? 1 : -1;
            float length = traverses[cluster,row]*scale;
            if (row == 1 || row == 3 || row == 4)
            {
                AppendStraight(length*.45f,heading,segment++,ref pos,ref distance);
                AppendTurn(shortRadius,heading,sign,ref pos,ref distance);
                float reverseHeading = heading + sign*Mathf.PI;
                int count = Mathf.CeilToInt(connector/2);
                for (int j = 0; j < count; j++)
                    AppendRoute(ref pos,ref distance,reverseHeading,connector/count);
                AppendTurn(shortRadius,reverseHeading,-sign,ref pos,ref distance);
                AppendStraight(length*.55f,heading,segment++,ref pos,ref distance);
            }
            else AppendStraight(length,heading,segment++,ref pos,ref distance);
            if (row < 4) AppendTurn(radii[cluster,row],heading,sign,ref pos,ref distance);
        }
        startForward = FlatDirection(route[1]-route[0]);
        startSide = Vector3.Cross(Vector3.up,startForward);
        int last = route.Count-1;
        Vector3 endStep = route[last]-route[last-1];
        finishForward = FlatDirection(endStep);
        finishSide = Vector3.Cross(Vector3.up,finishForward);
        finishGrade = endStep.y / Mathf.Max(.01f,Vector3.ProjectOnPlane(endStep,Vector3.up).magnitude);
        routeBounds = new Bounds(route[0],Vector3.zero);
        foreach (Vector3 p in route) routeBounds.Encapsulate(p);
    }

    void AppendStraight(float length, float heading, int segment, ref Vector3 pos, ref float distance)
    {
        int count = Mathf.CeilToInt(length/4);
        float step = length/count, sum = 0, weights = 0;
        for (int j = 0; j < count; j++)
        {
            float along = (j+.5f)*step;
            float envelope = SmoothRange(0,20,along)*SmoothRange(0,20,length-along);
            sum += Mathf.Sin(RouteWave(along,segment,envelope)); weights += envelope;
        }
        float mean = sum/Mathf.Max(weights,1);
        for (int j = 0; j < count; j++)
        {
            float along = (j+.5f)*step;
            float envelope = SmoothRange(0,20,along)*SmoothRange(0,20,length-along);
            float wave = RouteWave(along,segment,envelope);
            float angle = heading + Mathf.Asin(Mathf.Clamp(Mathf.Sin(wave)-mean*envelope,-.95f,.95f));
            AppendRoute(ref pos,ref distance,angle,step);
        }
    }

    void AppendTurn(float radius, float heading, float sign, ref Vector3 pos, ref float distance)
    {
        const float ramp = .12f;
        float length = Mathf.PI*radius/(1-ramp);
        int count = Mathf.CeilToInt(length/1.5f);
        float step = length/count;
        for (int j = 0; j < count; j++)
        {
            float t = (j+.5f)/count;
            float fraction = t < ramp ? t*t/(2*ramp*(1-ramp))
                : t > 1-ramp ? 1-(1-t)*(1-t)/(2*ramp*(1-ramp)) : (t-ramp*.5f)/(1-ramp);
            AppendRoute(ref pos,ref distance,heading+sign*Mathf.PI*fraction,step);
        }
    }

    Bounds routeBounds;
    static float SmoothRange(float a, float b, float x) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));
    static float RouteWave(float along, int segment, float envelope) => envelope *
        (.22f*Mathf.Sin(along/(21+3*Mathf.Sin(segment))+segment) + .07f*Mathf.Sin(along/11+segment*.7f));
    void AppendRoute(ref Vector3 pos, ref float distance, float angle, float step)
    {
        float s = distance + step*.5f;
        float naturalGrade = .032f*Mathf.Cos(s/950) + .035f*Mathf.Cos(s/340) + .022f*Mathf.Cos(s/130);
        float grade = Mathf.Lerp(.095f,naturalGrade,SmoothRange(100,220,s));
        pos += new Vector3(Mathf.Sin(angle),grade,Mathf.Cos(angle)).normalized * step;
        route.Add(pos); distance += step;
    }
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
            for (int x = -3; x <= 3; x++)
            for (int z = -3; z <= 3; z++)
            {
                var key = cell + new Vector2Int(x, z);
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>();
                list.Add(i);
            }
        }
    }
    // Curvature cues are derived from the actual centerline and decoded
    // once; they do not influence the player's steering or physics.
    void BuildTurnCues()
    {
        routeDistance.Add(0);
        for(int i=1;i<route.Count;i++)
            routeDistance.Add(routeDistance[i-1]+Vector3.Distance(route[i-1],route[i]));
        int sign=0; float start=0,end=0,total=0;
        for(int i=1;i<route.Count-1;i++)
        {
            Vector3 a=route[i]-route[i-1], b=route[i+1]-route[i]; a.y=b.y=0;
            float angle=Vector3.SignedAngle(a,b,Vector3.up);
            float span=Mathf.Max(.1f,(a.magnitude+b.magnitude)*.5f);
            int next=Mathf.Abs(angle)/span>=.55f ? (angle>0 ? 1 : -1) : 0;
            float at=routeDistance[i];
            if(sign!=0 && ((next!=0 && next!=sign) || at-end>8))
            {
                if(Mathf.Abs(total)>=17) turns.Add(new TurnSection{start=start,end=end,angle=total});
                sign=0; total=0;
            }
            if(next==0) continue;
            if(sign==0) { sign=next; start=routeDistance[i-1]; }
            end=routeDistance[i+1]; total+=angle;
        }
        if(sign!=0 && Mathf.Abs(total)>=17) turns.Add(new TurnSection{start=start,end=end,angle=total});
    }

    public bool UpcomingTurn(Vector3 position,Vector3 heading,ref int hint,out TurnCue cue)
    {
        cue=default;
        if(route.Count<2 || turns.Count==0) return false;
        float best=float.MaxValue, progress=0;
        int bestSegment=0;
        // Prefer the previous nearby section so switchbacks next to one
        // another don't cause the warning to jump ahead to the wrong road.
        for(int pass=0;pass<2;pass++)
        {
            if(pass==0 && (hint<0 || hint>=route.Count-1)) continue;
            int from=pass==0 ? Mathf.Max(0,hint-20) : 0;
            int to=pass==0 ? Mathf.Min(route.Count-2,hint+20) : route.Count-2;
            for(int i=from;i<=to;i++)
            {
                Vector3 a=route[i], v=route[i+1]-a, d=position-a;
                v.y=d.y=0;
                float t=Mathf.Clamp01(Vector3.Dot(d,v)/Mathf.Max(.001f,v.sqrMagnitude));
                float sq=(d-v*t).sqrMagnitude;
                float dy=position.y-Mathf.Lerp(route[i].y,route[i+1].y,t);
                sq+=dy*dy*.5f;
                if(sq>=best) continue;
                best=sq; bestSegment=i;
                progress=Mathf.Lerp(routeDistance[i],routeDistance[i+1],t);
            }
            if(best<49) break;
        }
        hint=bestSegment;
        if(best>225) return false;
        Vector3 tangent=route[bestSegment+1]-route[bestSegment]; tangent.y=0;
        heading.y=0;
        if(Vector3.Dot(heading.normalized,tangent.normalized)<-.35f) return false;
        if(bestSegment==0 && progress<.01f)
            progress=Mathf.Min(0,Vector3.Dot(position-route[0],tangent.normalized));
        for(int i=0;i<turns.Count;i++)
        {
            var turn=turns[i];
            if(progress>turn.end) continue;
            float distance=turn.start-progress;
            if(distance>160) return false;
            cue=new TurnCue{id=i,distance=Mathf.Max(0,distance),angle=turn.angle};
            return true;
        }
        return false;
    }

    Vector2 RoadInfo(float x, float z)
    {
        var key = new Vector2Int(Mathf.FloorToInt(x / Bucket), Mathf.FloorToInt(z / Bucket));
        if (!buckets.TryGetValue(key, out var list)) return new Vector2(1000, 0);
        float best = float.MaxValue, y = 0, weights = 0;
        Vector2 q = new Vector2(x, z);
        foreach (int i in list)
        {
            Vector3 a = route[i], b = route[Mathf.Min(i + 2, route.Count - 1)];
            Vector2 av = new Vector2(a.x, a.z), d = new Vector2(b.x - a.x, b.z - a.z);
            float t = Mathf.Clamp01(Vector2.Dot(q - av, d) / Mathf.Max(d.sqrMagnitude, .001f));
            float sq = (q - av - d * t).sqrMagnitude;
            best = Mathf.Min(best, sq);
            float inv = 1 / (sq + 16);
            float weight = inv * inv * inv;
            y += Mathf.Lerp(a.y, b.y, t) * weight;
            weights += weight;
        }
        return new Vector2(Mathf.Sqrt(best), y / Mathf.Max(weights, 1e-20f));
    }
    bool NearRoute(float x, float z, float reach)
    {
        float limit = reach * reach;
        for (int i = 0; i < route.Count; i += 8)
        {
            float dx = route[i].x-x, dz = route[i].z-z;
            if (dx*dx + dz*dz < limit) return true;
        }
        return false;
    }
    static float Noise(float x, float z, int octaves)
    {
        float sum = 0, amp = 1, total = 0;
        for (int i = 0; i < octaves; i++)
        {
            sum += (Mathf.PerlinNoise(x+37.21f,z+19.73f)*2-1) * amp;
            total += amp; amp *= .5f; x *= 2.03f; z *= 2.03f;
        }
        return sum / total;
    }
    static Vector3 FlatDirection(Vector3 direction)
    {
        direction.y = 0;
        return direction.normalized;
    }

    static float RectDistance(float x, float z, float x0, float x1, float z0, float z1)
    {
        float dx = Mathf.Max(0,Mathf.Max(x0-x,x-x1)), dz = Mathf.Max(0,Mathf.Max(z0-z,z-z1));
        return Mathf.Sqrt(dx*dx+dz*dz);
    }

    static float StartElevation(float z)
    {
        if (z >= 0) return .095f*z;
        float d = Mathf.Min(-z,38);
        return -.095f*(d-d*d/76);
    }

    float FinishElevation(float z)
    {
        if (z <= 0) return finishGrade*z;
        float d = Mathf.Min(z,8);
        return finishGrade*(d-d*d/16);
    }

    bool InStageArea(float x, float z)
    {
        Vector3 p = new Vector3(x,0,z);
        Vector3 a = p - new Vector3(route[0].x,0,route[0].z);
        if (a.sqrMagnitude < 120*120 &&
            RectDistance(Vector3.Dot(a,startSide),Vector3.Dot(a,startForward),-6,38,-68,0) < 8) return true;
        Vector3 end = route[route.Count-1];
        Vector3 b = p - new Vector3(end.x,0,end.z);
        return b.sqrMagnitude < 100*100 &&
            RectDistance(Vector3.Dot(b,finishSide),Vector3.Dot(b,finishForward),-21,21,0,45) < 8;
    }

    float Ground(float x, float z)
    {
        float hills = Noise(x*.0028f,z*.0028f,4);
        float detail = Noise(x*.018f+41,z*.018f+7,3);
        float ridge = 1 - Mathf.Abs(Noise(x*.0018f+83,z*.0018f+29,4));
        float natural = 24 + 75*hills + 42*Mathf.Max(0,ridge*ridge-.45f) + 18*Mathf.Abs(detail);
        Vector2 info = RoadInfo(x, z);
        float ground = natural;
        if (info.x <= 130)
        {
            float bank = 13*SmoothRange(RoadHalfWidth+1,25,info.x)
                + 5*detail*SmoothRange(RoadHalfWidth+3,24,info.x);
            ground = Mathf.Lerp(info.y-.65f+bank,natural,SmoothRange(32,85,info.x));
        }
        // Grade the staging pads into the surrounding mountain terrain.
        Vector3 at = new Vector3(x,0,z);
        Vector3 startDelta = at - new Vector3(route[0].x,0,route[0].z);
        if (startDelta.sqrMagnitude < 110*110)
        {
            float u = Vector3.Dot(startDelta,startSide), v = Vector3.Dot(startDelta,startForward);
            float blend = 1-SmoothRange(0,14,RectDistance(u,v,-13,45,-75,7));
            ground = Mathf.Lerp(ground,route[0].y+StartElevation(v)-.22f,blend);
        }
        Vector3 end = route[route.Count-1];
        Vector3 endDelta = at - new Vector3(end.x,0,end.z);
        if (endDelta.sqrMagnitude < 90*90)
        {
            float u = Vector3.Dot(endDelta,finishSide), v = Vector3.Dot(endDelta,finishForward);
            float blend = 1-SmoothRange(0,14,RectDistance(u,v,-28,28,-7,51));
            ground = Mathf.Lerp(ground,end.y+FinishElevation(v)-.22f,blend);
        }
        return ground;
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
        var green = Surface(Color.white,.10f); ApplyGroundTexture(green,0);
        var moss = Surface(Color.white,.12f); ApplyGroundTexture(moss,1);
        var stone = Surface(Color.white,.17f); ApplyGroundTexture(stone,2);
        const float reach = 440;
        int minX = Mathf.FloorToInt((routeBounds.min.x-reach)/size);
        int maxX = Mathf.CeilToInt((routeBounds.max.x+reach)/size);
        int minZ = Mathf.FloorToInt((routeBounds.min.z-reach)/size);
        int maxZ = Mathf.CeilToInt((routeBounds.max.z+reach)/size);
        for (int tx = minX; tx <= maxX; tx++)
        for (int tz = minZ; tz <= maxZ; tz++)
        {
            float ox = tx * size, oz = tz * size;
            if (!NearRoute(ox+32,oz+32,reach)) continue;
            var verts = new Vector3[(n + 1) * (n + 1)];
            var uv = new Vector2[verts.Length];
            var tris = new List<int>();
            for (int z = 0; z <= n; z++)
            for (int x = 0; x <= n; x++)
            {
                int a = z * (n + 1) + x;
                float wx = ox + x * 4, wz = oz + z * 4;
                verts[a] = new Vector3(wx, Ground(wx, wz), wz);
                uv[a] = new Vector2(wx, wz) / 4;
                if (x < n && z < n) tris.AddRange(new[] { a, a + n + 1, a + 1, a + 1, a + n + 1, a + n + 2 });
            }
            var normals = new Vector3[verts.Length];
            for (int z = 0; z <= n; z++)
            for (int x = 0; x <= n; x++)
            {
                int a = z*(n+1)+x;
                float wx = ox+x*4, wz = oz+z*4;
                float left = x > 0 ? verts[a-1].y : Ground(wx-4,wz);
                float right = x < n ? verts[a+1].y : Ground(wx+4,wz);
                float back = z > 0 ? verts[a-n-1].y : Ground(wx,wz-4);
                float front = z < n ? verts[a+n+1].y : Ground(wx,wz+4);
                normals[a] = new Vector3(left-right,8,back-front).normalized;
            }
            var mesh = new Mesh { vertices = verts, uv = uv, triangles = tris.ToArray(), normals = normals };
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            float steepness = 0;
            foreach (var normal in normals) steepness += 1 - normal.y;
            steepness /= normals.Length;
            Material surface = steepness > .14f ? stone : steepness > .055f ? moss : green;
            // RoadInfo uses a limited spatial lookup; its missing tiles are
            // not proof that the visible grass is non-driveable. Keep all
            // mountain tiles intersecting the near-road driving band solid.
            MeshObject("Mountain terrain", mesh, surface, NearRoute(ox+32,oz+32,150));
        }
    }
    float MeshGroundHeight(float x, float z)
    {
        float x0 = Mathf.Floor(x/4)*4, z0 = Mathf.Floor(z/4)*4;
        float fx = (x-x0)/4, fz = (z-z0)/4;
        float a = Ground(x0,z0), b = Ground(x0+4,z0), c = Ground(x0,z0+4), d = Ground(x0+4,z0+4);
        return fx+fz <= 1 ? a+(b-a)*fx+(c-a)*fz : d+(c-d)*(1-fx)+(b-d)*(1-fz);
    }
    readonly Texture2D[] groundTextures=new Texture2D[4], groundNormals=new Texture2D[4];
    // Tileable multi-scale dirt, grass, rock and gravel textures. Both color
    // and micro relief use the same signal; no extra terrain polygons.
    static float TileHash(int x,int y,int size,int seed)
    {
        unchecked
        {
            uint h=(uint)((x%size+size)%size*73856093 ^ (y%size+size)%size*19349663 ^ seed*83492791);
            h ^= h>>13; h *= 1274126177u; h ^= h>>16;
            return (h&0xffff)/65535f;
        }
    }
    static float TileNoise(float u,float v,int cells,int seed)
    {
        float x=u*cells,y=v*cells; int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y);
        float fx=x-ix,fy=y-iy; fx=fx*fx*(3-2*fx); fy=fy*fy*(3-2*fy);
        return Mathf.Lerp(Mathf.Lerp(TileHash(ix,iy,cells,seed),TileHash(ix+1,iy,cells,seed),fx),
            Mathf.Lerp(TileHash(ix,iy+1,cells,seed),TileHash(ix+1,iy+1,cells,seed),fx),fy);
    }
    void ApplyGroundTexture(Material mat,int kind)
    {
        if(!groundTextures[kind])
        {
            const int n=256;
            var color=new Texture2D(n,n,TextureFormat.RGBA32,true);
            var normal=new Texture2D(n,n,TextureFormat.RGBA32,true,true);
            var pixels=new Color[n*n]; var normals=new Color[n*n]; var relief=new float[n*n];
            Color[] lo={new Color(.09f,.13f,.065f),new Color(.105f,.145f,.075f),
                new Color(.15f,.14f,.12f),new Color(.13f,.11f,.085f)};
            Color[] hi={new Color(.34f,.40f,.19f),new Color(.35f,.41f,.24f),
                new Color(.43f,.41f,.37f),new Color(.37f,.32f,.24f)};
            int seed=73+kind*17;
            for(int y=0;y<n;y++)
            for(int x=0;x<n;x++)
            {
                float u=x/(float)n,v=y/(float)n;
                float broad=TileNoise(u,v,4,seed), mid=TileNoise(u,v,16,seed+1),
                    fine=TileNoise(u,v,64,seed+2), grit=TileHash(x,y,n,seed+3);
                float pattern=Mathf.Clamp01(.30f*broad+.34f*mid+.22f*fine+.14f*grit);
                // Broad, painted clumps of ground cover and small rough
                // facets of stone. Keep the grain below the silhouette scale.
                float brush=TileNoise(u+v,v*3,8,seed+4);
                float patch=kind<2 ? SmoothRange(.39f,.55f,brush*.52f+broad*.48f)
                    : SmoothRange(.46f,.63f,.36f*brush+.64f*fine);
                pattern=.72f*pattern+.28f*patch;
                Color pigment=Color.Lerp(lo[kind],hi[kind],pattern);
                if(kind<2)
                    pigment=Color.Lerp(pigment,new Color(.075f,.18f,.18f),.38f*(1-patch));
                pixels[y*n+x]=pigment;
                relief[y*n+x]=.24f*mid+.36f*fine+.20f*grit+.20f*patch;
            }
            for(int y=0;y<n;y++)
            for(int x=0;x<n;x++)
            {
                float dx=relief[y*n+(x+1)%n]-relief[y*n+(x+n-1)%n];
                float dy=relief[((y+1)%n)*n+x]-relief[((y+n-1)%n)*n+x];
                Vector3 q=new Vector3(-dx*.95f,-dy*.95f,1).normalized;
                normals[y*n+x]=EncodeNormal(q);
            }
            color.SetPixels(pixels);color.Apply(true,true);
            normal.SetPixels(normals);normal.Apply(true,true);
            color.wrapMode=normal.wrapMode=TextureWrapMode.Repeat;
            color.anisoLevel=normal.anisoLevel=8;
            groundTextures[kind]=color; groundNormals[kind]=normal;
        }
        mat.SetTexture("_BaseMap",groundTextures[kind]);mat.SetTexture("_MainTex",groundTextures[kind]);
        mat.SetTexture("_BumpMap",groundNormals[kind]);mat.SetFloat("_BumpScale",.8f);
        mat.EnableKeyword("_NORMALMAP");
    }
    // Two low-poly conifer silhouettes: layered spreading pine and slender
    // fir, each with irregular drooping tips, undersides and a tapered trunk.
    Mesh Conifer(bool fir)
    {
        var vertices=new List<Vector3>(); var triangles=new List<int>();
        const int sides=11;
        int tiers=fir ? 6 : 5;
        float step=fir ? 1.18f : 1.35f;
        for(int tier=0;tier<tiers;tier++)
        {
            int start=vertices.Count;
            float y=(fir ? .85f : 1.35f)+tier*step;
            float radius=Mathf.Lerp(fir ? 1.43f : 2.02f,.43f,tier/(float)(tiers-1));
            for(int j=0;j<sides;j++)
            {
                float a=(j+tier*.43f)*Mathf.PI*2/sides;
                float irregular=.79f+.21f*Mathf.Sin(j*2.39f+tier*.91f);
                vertices.Add(new Vector3(Mathf.Cos(a)*radius*irregular,y+Mathf.Sin(j*2.7f+tier)*.20f,Mathf.Sin(a)*radius*irregular));
            }
            for(int j=0;j<sides;j++)
            {
                float a=(j+tier*.43f+.14f)*Mathf.PI*2/sides;
                vertices.Add(new Vector3(Mathf.Cos(a)*radius*.56f,y+.85f,Mathf.Sin(a)*radius*.56f));
            }
            vertices.Add(new Vector3(.08f,y+step+1.0f,0));
            vertices.Add(new Vector3(0,y+.12f,0));
            for(int j=0;j<sides;j++)
            {
                int next=(j+1)%sides;
                triangles.AddRange(new[]{start+j,start+sides+j,start+next,start+next,start+sides+j,start+sides+next,
                    start+sides+j,start+2*sides,start+sides+next,
                    start+j,start+next,start+2*sides+1});
            }
        }
        var mesh=new Mesh {name=fir ? "Layered fir" : "Spreading pine"};
        var canopyTriangles=triangles.ToArray(); triangles.Clear();
        int trunkStart=vertices.Count;
        for(int ring=0;ring<2;ring++)
        for(int j=0;j<8;j++)
        {
            float a=j*Mathf.PI*2/8, radius=ring==0 ? .22f : .095f;
            vertices.Add(new Vector3(Mathf.Cos(a)*radius,ring*(1.35f+(tiers-1)*step),Mathf.Sin(a)*radius));
        }
        for(int j=0;j<8;j++)
        {
            int a=trunkStart+j,b=trunkStart+(j+1)%8;
            triangles.AddRange(new[]{a,a+8,b,b,a+8,b+8});
        }
        mesh.SetVertices(vertices); mesh.subMeshCount=2;
        mesh.SetTriangles(canopyTriangles,0); mesh.SetTriangles(triangles,1);
        mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
    }
    static float RandomRange(System.Random random,float a,float b)
        => Mathf.Lerp(a,b,(float)random.NextDouble());

    void AddTree(Dictionary<Vector3Int,List<Matrix4x4>> groups,System.Random random,float x,float z,float scale)
    {
        int variant=random.Next(2), shade=random.Next(3);
        var key=new Vector3Int(Mathf.FloorToInt(x/96),Mathf.FloorToInt(z/96),shade+variant*3);
        if(!groups.TryGetValue(key,out var batch)) groups[key]=batch=new List<Matrix4x4>();
        float width=scale*RandomRange(random,.76f,1.19f);
        batch.Add(Matrix4x4.TRS(new Vector3(x,MeshGroundHeight(x,z)-.15f,z),
            Quaternion.Euler(RandomRange(random,-3,3),RandomRange(random,0,360),RandomRange(random,-3,3)),
            new Vector3(width,scale,width)));
    }
    void MakeForest()
    {
        pineMesh=Conifer(false); firMesh=Conifer(true);
        trunk=Surface(new Color(.24f,.15f,.085f)); trunk.enableInstancing=true;
        var random=new System.Random(941);
        var groups=new Dictionary<Vector3Int,List<Matrix4x4>>();
        for(int i=0;i<52000;i++)
        {
            float x=RandomRange(random,routeBounds.min.x-220,routeBounds.max.x+220);
            float z=RandomRange(random,routeBounds.min.z-220,routeBounds.max.z+220);
            var info=RoadInfo(x,z);
            if(info.x<18 || InStageArea(x,z) || !NearRoute(x,z,210)) continue;
            float grove=Mathf.PerlinNoise(x*.018f+12,z*.018f+5);
            if(random.NextDouble()>Mathf.Lerp(.18f,1,Mathf.SmoothStep(0,1,grove))) continue;
            AddTree(groups,random,x,z,RandomRange(random,.65f,1.70f));
        }
        // Deliberately populate both sides of the route, not just random
        // mountain slopes. Keep guardrails, lamps and stage areas clear.
        var occupied=new HashSet<Vector2Int>();
        float next=8;
        for(int i=1;i<route.Count-1;i++)
        {
            if(routeDistance[i]<next) continue;
            next=routeDistance[i]+RandomRange(random,4.0f,6.4f);
            Vector3 side=Side(i);
            for(int sign=-1;sign<=1;sign+=2)
            for(int row=0;row<2;row++)
            {
                if(row==1 && random.NextDouble()<.23) continue;
                Vector3 p=route[i]+side*sign*RandomRange(random,row==0 ? 8.7f : 14f,row==0 ? 12.2f : 20f);
                float d=RoadInfo(p.x,p.z).x;
                if(d<8.1f || d>22 || InStageArea(p.x,p.z)) continue;
                var cell=new Vector2Int(Mathf.FloorToInt(p.x/3.6f),Mathf.FloorToInt(p.z/3.6f));
                if(!occupied.Add(cell)) continue;
                AddTree(groups,random,p.x,p.z,row==0 ? RandomRange(random,.70f,1.12f) : RandomRange(random,.85f,1.52f));
            }
        }
        foreach(var entry in groups)
        for(int offset=0;offset<entry.Value.Count;offset+=1023)
            forestBatches.Add(new ForestBatch {
                shade=entry.Key.z%3,variant=entry.Key.z/3,
                center=new Vector2((entry.Key.x+.5f)*96,(entry.Key.y+.5f)*96),
                matrices=entry.Value.GetRange(offset,Mathf.Min(1023,entry.Value.Count-offset)).ToArray()
            });
        MakeRocks(random);
    }

    void MakeGrass()
    {
        // A small original five-blade tuft, two-sided, drawn with instancing.
        // No colliders or individually updated GameObjects.
        var vertices=new List<Vector3>(); var triangles=new List<int>();
        var normals=new List<Vector3>();
        for(int j=0;j<5;j++)
        {
            float a=j*2.39996f;
            Vector3 dir=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            Vector3 across=new Vector3(-dir.z,0,dir.x);
            float h=.24f+(j%3)*.10f;
            Vector3 root=dir*.07f;
            int n=vertices.Count;
            vertices.Add(root-across*.038f); vertices.Add(root+across*.038f);
            vertices.Add(root+dir*.045f+Vector3.up*h*.53f-across*.024f);
            vertices.Add(root+dir*.045f+Vector3.up*h*.53f+across*.024f);
            vertices.Add(root+dir*.14f+Vector3.up*h);
            for(int k=0;k<5;k++) normals.Add((Vector3.up+dir*.35f).normalized);
            triangles.AddRange(new[]{n,n+2,n+1,n+1,n+2,n+3,n+2,n+4,n+3,
                n+1,n+2,n,n+3,n+2,n+1,n+3,n+4,n+2});
        }
        grassMesh=new Mesh {name="Roadside grass tuft"};
        grassMesh.SetVertices(vertices); grassMesh.SetTriangles(triangles,0);
        grassMesh.SetNormals(normals); grassMesh.RecalculateBounds();
        grassShades=new[]{Surface(new Color(.24f,.32f,.12f)),Surface(new Color(.16f,.25f,.10f)),
            Surface(new Color(.32f,.34f,.15f))};
        foreach(var mat in grassShades) mat.enableInstancing=true;
        var random=new System.Random(5109);
        var groups=new Dictionary<Vector3Int,List<Matrix4x4>>();
        float next=2;
        for(int i=1;i<route.Count-1;i++)
        {
            if(routeDistance[i]<next) continue;
            next=routeDistance[i]+2.7f;
            Vector3 side=Side(i), along=Vector3.Cross(side,Vector3.up);
            for(int sign=-1;sign<=1;sign+=2)
            for(int j=0;j<5;j++)
            {
                float offset=j<3 ? RandomRange(random,RailCenter+.8f,9.2f) : RandomRange(random,9.2f,16.5f);
                Vector3 p=route[i]+side*sign*offset+along*RandomRange(random,-1.5f,1.5f);
                float distance=RoadInfo(p.x,p.z).x;
                if(distance<RailCenter+.6f || distance>19 || InStageArea(p.x,p.z)) continue;
                int shade=random.Next(3);
                var key=new Vector3Int(Mathf.FloorToInt(p.x/32),Mathf.FloorToInt(p.z/32),shade);
                if(!groups.TryGetValue(key,out var batch)) groups[key]=batch=new List<Matrix4x4>();
                float width=RandomRange(random,.6f,1.45f);
                batch.Add(Matrix4x4.TRS(new Vector3(p.x,MeshGroundHeight(p.x,p.z)-.025f,p.z),
                    Quaternion.Euler(0,RandomRange(random,0,360),0),
                    new Vector3(width,RandomRange(random,.65f,1.45f),width)));
            }
        }
        foreach(var entry in groups)
        for(int offset=0;offset<entry.Value.Count;offset+=1023)
            grassBatches.Add(new ForestBatch{
                shade=entry.Key.z,center=new Vector2((entry.Key.x+.5f)*32,(entry.Key.y+.5f)*32),
                matrices=entry.Value.GetRange(offset,Mathf.Min(1023,entry.Value.Count-offset)).ToArray()
            });
    }
    Material trunk;
    void MakeRocks(System.Random random)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        const int sides = 7;
        for (int ring = 0; ring < 3; ring++)
        for (int j = 0; j < sides; j++)
        {
            float a = (j+ring*.22f)*Mathf.PI*2/sides;
            float r = (ring == 1 ? 1 : ring == 0 ? .84f : .45f)
                * (.8f+(float)random.NextDouble()*.35f);
            vertices.Add(new Vector3(Mathf.Cos(a)*r,ring*.48f,Mathf.Sin(a)*r));
        }
        for (int ring = 0; ring < 2; ring++)
        for (int j = 0; j < sides; j++)
        {
            int a = ring*sides+j, b = ring*sides+(j+1)%sides;
            triangles.AddRange(new[] {a,a+sides,b,b,a+sides,b+sides});
        }
        for (int j = 1; j < sides-1; j++)
            triangles.AddRange(new[] {2*sides,2*sides+j+1,2*sides+j});
        rockMesh = new Mesh { name = "Mountain outcrop" };
        rockMesh.SetVertices(vertices); rockMesh.SetTriangles(triangles,0);
        rockMesh.RecalculateNormals(); rockMesh.RecalculateBounds();
        rock = Surface(new Color(.25f,.24f,.22f),.18f); rock.enableInstancing = true;
        var groups = new Dictionary<Vector2Int,List<Matrix4x4>>();
        for (int i = 0; i < 6000; i++)
        {
            float x = Mathf.Lerp(routeBounds.min.x-180,routeBounds.max.x+180,(float)random.NextDouble());
            float z = Mathf.Lerp(routeBounds.min.z-180,routeBounds.max.z+180,(float)random.NextDouble());
            if (!NearRoute(x,z,170) || InStageArea(x,z) || RoadInfo(x,z).x < 17) continue;
            var key = new Vector2Int(Mathf.FloorToInt(x/128),Mathf.FloorToInt(z/128));
            if (!groups.TryGetValue(key,out var group)) groups[key] = group = new List<Matrix4x4>();
            float size = .4f + (float)random.NextDouble()*2.3f;
            group.Add(Matrix4x4.TRS(new Vector3(x,MeshGroundHeight(x,z)-size*.32f,z),
                Quaternion.Euler(0,(float)random.NextDouble()*360,0),
                new Vector3(size,size*(.5f+(float)random.NextDouble()),size)));
        }
        foreach (var group in groups.Values)
            for (int start = 0; start < group.Count; start += 1023)
                rockBatches.Add(group.GetRange(start,Mathf.Min(1023,group.Count-start)).ToArray());
    }
    static Matrix4x4 StreetBox(Vector3 pos, Quaternion rot, Vector3 size)
        => Matrix4x4.TRS(pos,rot,size);

    void MakeStreetlights()
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.SetActive(false);
        streetMesh = cube.GetComponent<MeshFilter>().sharedMesh;
        Destroy(cube);
        streetMetal = Surface(new Color(.23f,.26f,.29f),.55f);
        streetHousing = Surface(new Color(.085f,.10f,.12f),.45f);
        streetGlow = Surface(new Color(.95f,.75f,.44f),.45f);
        streetGlow.EnableKeyword("_EMISSION");
        streetGlow.SetColor("_EmissionColor",new Color(1,.68f,.32f)*2.5f);
        streetMetal.enableInstancing = streetHousing.enableInstancing = streetGlow.enableInstancing = true;
        float distance = 0, next = 12;
        int sideSign = 1;
        for (int i=1; i<route.Count-1; i++)
        {
            distance += Vector3.Distance(route[i-1],route[i]);
            if (distance < next) continue;
            next += 22; // denser alternating street lighting
            Vector3 side = Side(i)*sideSign;
            sideSign = -sideSign;
            Vector3 foot = route[i] + side*(RailOffset(i)+1.4f);
            foot.y = Mathf.Max(route[i].y-.08f,MeshGroundHeight(foot.x,foot.z));
            Vector3 inward = -side;
            Vector3 top = foot + Vector3.up*5.8f;
            Quaternion facing = Quaternion.LookRotation(inward,Vector3.up);
            streetBars.Add(StreetBox(foot+Vector3.up*2.9f,Quaternion.identity,new Vector3(.15f,5.8f,.15f)));
            streetBars.Add(StreetBox(foot+Vector3.up*.13f,Quaternion.identity,new Vector3(.42f,.26f,.42f)));
            Vector3 arm = inward*1.7f + Vector3.up*.12f;
            streetBars.Add(StreetBox(top+arm*.5f,Quaternion.FromToRotation(Vector3.up,arm.normalized),
                new Vector3(.12f,arm.magnitude,.12f)));
            Vector3 fixture = top + arm;
            streetCases.Add(StreetBox(fixture,facing,new Vector3(.43f,.18f,.95f)));
            streetFaces.Add(StreetBox(fixture-Vector3.up*.10f,facing,new Vector3(.34f,.035f,.78f)));
            streetPositions.Add(fixture-Vector3.up*.15f);
            streetDirections.Add((Vector3.down+inward*.45f).normalized);
            streetRouteIndices.Add(i);
        }
        BuildRoadLightPools();
        for (int i=0;i<streetPool.Length;i++)
        {
            var go = new GameObject("Nearby street light");
            go.transform.SetParent(transform,false);
            var light = go.AddComponent<Light>(); light.type=LightType.Spot;
            light.color=new Color(1,.74f,.44f); light.range=26; light.spotAngle=110;
            light.innerSpotAngle=68; light.intensity=34; light.shadows=LightShadows.None;
            light.enabled=false; streetPool[i]=light;
        }
    }

    // A permanent low-cost light footprint on the actual road mesh.
    // Unlike the pooled lights, this covers every streetlamp on the route,
    // including distant stretches and bends. No extra lamp colliders.
    void BuildRoadLightPools()
    {
        var shader=Resources.Load<Shader>("TougeRoadLight");
        if(!shader || !shader.isSupported || streetRouteIndices.Count==0) return;
        streetPoolMaterial=new Material(shader);
        const int across=13;
        var vertices=new List<Vector3>();
        var colors=new List<Color>(); var triangles=new List<int>();
        var targets=new Vector3[streetPositions.Count];
        for(int j=0;j<targets.Length;j++)
        {
            float h=Mathf.Max(0,streetPositions[j].y-route[streetRouteIndices[j]].y);
            targets[j]=streetPositions[j]+streetDirections[j]*(h/Mathf.Max(.1f,-streetDirections[j].y));
        }
        int first=0;
        for(int i=0;i<route.Count;i++)
        {
            float d=routeDistance[i];
            while(first<streetRouteIndices.Count && routeDistance[streetRouteIndices[first]]<d-15) first++;
            Vector3 side=Side(i);
            for(int j=0;j<across;j++)
            {
                Vector3 p=route[i]+side*Mathf.Lerp(-RoadHalfWidth,RoadHalfWidth,j/(float)(across-1))+Vector3.up*.118f;
                float brightness=0;
                for(int k=first;k<streetRouteIndices.Count;k++)
                {
                    if(routeDistance[streetRouteIndices[k]]>d+15) break;
                    Vector3 delta=p-targets[k]; delta.y=0;
                    float r=delta.magnitude;
                    brightness+=Mathf.Exp(-r*r/42f)*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(8,13,r)));
                }
                vertices.Add(p); colors.Add(new Color(1,1,1,Mathf.Clamp01(brightness)));
                if(i>0 && j>0)
                {
                    int n=(i-1)*across+j-1;
                    triangles.AddRange(new[]{n,n+across,n+1,n+1,n+across,n+across+1});
                }
            }
        }
        var mesh=new Mesh{name="Permanent streetlight footprints",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();
        var go=MeshObject("Continuous distant streetlight pools",mesh,streetPoolMaterial);
        var renderer=go.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows=false;
    }
    void UpdateStreetlights()
    {
        if (!playerCar || Time.time < nextStreetUpdate) return;
        nextStreetUpdate = Time.time + .10f;
        for (int i=0;i<nearestStreet.Length;i++)
        { nearestStreet[i]=-1; streetDistances[i]=StreetLiveRange*StreetLiveRange; }
        for (int s=0;s<streetPositions.Count;s++)
        {
            float d=(streetPositions[s]-playerCar.position).sqrMagnitude;
            for (int j=0;j<nearestStreet.Length;j++)
            {
                if (d>=streetDistances[j]) continue;
                for (int k=nearestStreet.Length-1;k>j;k--)
                { streetDistances[k]=streetDistances[k-1]; nearestStreet[k]=nearestStreet[k-1]; }
                streetDistances[j]=d; nearestStreet[j]=s; break;
            }
        }
        for (int i=0;i<streetPool.Length;i++)
        {
            int index=nearestStreet[i];
            var light=streetPool[i]; light.enabled=index>=0;
            if (index<0) continue;
            light.transform.position=streetPositions[index];
            light.transform.rotation=Quaternion.LookRotation(streetDirections[index],Vector3.forward);
            // Real lights are local fill only. The permanent footprints
            // stay equally bright when a spotlight leaves the selection.
            light.intensity=34*(1-Mathf.SmoothStep(0,1,
                Mathf.InverseLerp(45,StreetLiveRange,Mathf.Sqrt(streetDistances[i]))));
        }
    }

    void Update()
    {
        if (!pineMesh) return;
        Vector2 here=playerCar ? new Vector2(playerCar.position.x,playerCar.position.z) : Vector2.zero;
        foreach (var batch in forestBatches)
        {
            if(playerCar && (batch.center-here).sqrMagnitude>580*580) continue;
            Mesh tree=batch.variant==0 ? pineMesh : firMesh;
            Graphics.DrawMeshInstanced(tree,0,pineShades[batch.shade],batch.matrices);
            Graphics.DrawMeshInstanced(tree,1,trunk,batch.matrices);
        }
        if(playerCar && grassMesh)
        {
            foreach(var batch in grassBatches)
            {
                // Cull distant small details while the forest silhouette stays visible.
                if((batch.center-here).sqrMagnitude>105*105) continue;
                Graphics.DrawMeshInstanced(grassMesh,0,grassShades[batch.shade],batch.matrices,
                    batch.matrices.Length,null,UnityEngine.Rendering.ShadowCastingMode.Off);
            }
        }
        if (rockMesh)
            foreach (var batch in rockBatches) Graphics.DrawMeshInstanced(rockMesh,0,rock,batch);
        if (streetMesh && streetBars.Count>0)
        {
            Graphics.DrawMeshInstanced(streetMesh,0,streetMetal,streetBars);
            Graphics.DrawMeshInstanced(streetMesh,0,streetHousing,streetCases);
            Graphics.DrawMeshInstanced(streetMesh,0,streetGlow,streetFaces);
            UpdateStreetlights();
        }
    }
    Transform StageRoot(string name, Vector3 origin, Vector3 forward)
    {
        var root = new GameObject(name).transform;
        root.SetParent(transform,false);
        root.SetPositionAndRotation(origin,Quaternion.LookRotation(forward,Vector3.up));
        return root;
    }

    void StagePavement(Transform root, string name, float x0, float x1, float z0, float z1,
        System.Func<float,float> height, Material material, bool solid, float roadOffset=0)
    {
        var vertices = new List<Vector3>(); var uv = new List<Vector2>(); var triangles = new List<int>();
        int steps = Mathf.Max(1,Mathf.CeilToInt((z1-z0)/2));
        for (int i=0;i<=steps;i++)
        {
            float z = Mathf.Lerp(z0,z1,(float)i/steps), y = height(z);
            vertices.Add(new Vector3(x0,y,z)); vertices.Add(new Vector3(x1,y,z));
            uv.Add(material==asphalt ? RoadUV(x0,z+roadOffset) : new Vector2(x0,z)/4);
            uv.Add(material==asphalt ? RoadUV(x1,z+roadOffset) : new Vector2(x1,z)/4);
            if (i>0)
            {
                int a=(i-1)*2;
                triangles.AddRange(new[] {a,a+2,a+1,a+1,a+2,a+3});
            }
        }
        var mesh = new Mesh { name=name };
        mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(triangles,0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        if (material==asphalt) mesh.RecalculateTangents();
        var go = new GameObject(name); go.transform.SetParent(root,false);
        go.AddComponent<MeshFilter>().sharedMesh=mesh; go.AddComponent<MeshRenderer>().sharedMaterial=material;
        if (solid) go.AddComponent<MeshCollider>().sharedMesh=mesh;
    }

    void StageBox(Transform root, string name, Vector3 p, Vector3 size, Material material, bool solid=false)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name=name; go.transform.SetParent(root,false); go.transform.localPosition=p; go.transform.localScale=size;
        go.GetComponent<MeshRenderer>().sharedMaterial=material;
        if (!solid)
        {
            var col=go.GetComponent<Collider>(); col.enabled=false; Destroy(col);
        }
    }

    void LotLamp(Transform root, Vector3 foot, Material metal, Material glow)
    {
        StageBox(root,"Lot light base",foot+Vector3.up*.15f,new Vector3(.48f,.30f,.48f),metal);
        StageBox(root,"Lot light pole",foot+Vector3.up*3.1f,new Vector3(.16f,6.2f,.16f),metal);
        StageBox(root,"Lot light head",foot+Vector3.up*6.2f,new Vector3(.85f,.18f,.48f),metal);
        StageBox(root,"Lot light lens",foot+Vector3.up*6.1f,new Vector3(.72f,.035f,.38f),glow);
        var go=new GameObject("Parking light"); go.transform.SetParent(root,false);
        go.transform.localPosition=foot+Vector3.up*6.05f;
        go.transform.localRotation=Quaternion.Euler(90,0,0);
        var light=go.AddComponent<Light>(); light.type=LightType.Spot;
        light.color=new Color(1,.78f,.51f); light.range=22; light.spotAngle=105;
        light.innerSpotAngle=65; light.intensity=70; light.shadows=LightShadows.None;
    }

    void MakeStageAreas()
    {
        var start=StageRoot("Start service area",route[0],startForward);
        var finish=StageRoot("Finish parking",route[route.Count-1],finishForward);
        StagePavement(start,"Uphill start approach",-RoadHalfWidth,RoadHalfWidth,-38,0,z=>StartElevation(z)+.08f,asphalt,true);
        StagePavement(start,"Store parking",-RoadHalfWidth,36,-64,-38,z=>StartElevation(z)+.08f,asphalt,true);
        float end=routeDistance[routeDistance.Count-1];
        StagePavement(finish,"Finish approach",-RoadHalfWidth,RoadHalfWidth,0,10,z=>FinishElevation(z)+.08f,asphalt,true,end);
        StagePavement(finish,"Finish parking surface",-19,19,10,44,z=>FinishElevation(z)+.08f,asphalt,true,end);
        // Thin non-colliding stripes at the actual gate planes.
        StagePavement(start,"Start line",-RoadHalfWidth,RoadHalfWidth,-.38f,0,z=>StartElevation(z)+.115f,white,false);
        StagePavement(finish,"Finish line",-RoadHalfWidth,RoadHalfWidth,0,.38f,z=>FinishElevation(z)+.115f,white,false);
        foreach (float side in new[] {-1f,1f})
            StagePavement(start,"Approach edge",side<0 ? -EdgeOuter : EdgeInner,side<0 ? -EdgeInner : EdgeOuter,
                -38,0,z=>StartElevation(z)+.107f,white,false);
        for (int i=0;i<6;i++)
        {
            float x=5+i*2.7f;
            StageBox(start,"Parking stripe",new Vector3(x,StartElevation(-58)+.10f,-58),new Vector3(.10f,.025f,5.6f),white);
            StageBox(start,"Parking stripe",new Vector3(x,StartElevation(-45)+.10f,-45),new Vector3(.10f,.025f,5.6f),white);
        }
        for (int i=0;i<=11;i++)
        {
            float z=13+i*2.65f, y=FinishElevation(z)+.10f;
            foreach (float side in new[] {-1f,1f})
                StageBox(finish,"Parking stripe",new Vector3(side*14,y,z),new Vector3(8,.025f,.10f),white);
        }
        var trim=Surface(new Color(.12f,.30f,.29f),.35f);
        var wall=Surface(new Color(.58f,.53f,.43f));
        var metal=Surface(new Color(.20f,.23f,.25f),.5f);
        var glow=Surface(new Color(.95f,.76f,.48f),.4f);
        glow.EnableKeyword("_EMISSION"); glow.SetColor("_EmissionColor",new Color(1,.73f,.39f)*2);
        var window=Surface(new Color(.13f,.23f,.24f),.8f);
        window.EnableKeyword("_EMISSION"); window.SetColor("_EmissionColor",new Color(.22f,.18f,.11f));
        float floor=StartElevation(-54)+.08f;
        StageBox(start,"Convenience store",new Vector3(27,floor+2.1f,-55),new Vector3(13,4.2f,10),wall,true);
        StageBox(start,"Store roof",new Vector3(27,floor+4.3f,-55),new Vector3(14,.30f,11),metal);
        StageBox(start,"Store fascia",new Vector3(27,floor+3.55f,-49.91f),new Vector3(13,.85f,.22f),trim);
        StageBox(start,"Store canopy",new Vector3(27,floor+3.12f,-49.15f),new Vector3(13, .18f,1.8f),trim);
        for (int i=0;i<4;i++)
            StageBox(start,"Store window",new Vector3(22+i*2.65f,floor+1.65f,-49.96f),
                new Vector3(2.30f,2.30f,.08f),window);
        StageBox(start,"Store entrance",new Vector3(27.3f,floor+1.25f,-49.88f),new Vector3(1.35f,2.5f,.12f),metal);
        StageBox(start,"Door glass",new Vector3(27.3f,floor+1.6f,-49.80f),new Vector3(1.12f,1.65f,.08f),window);
        StageBox(start,"Canopy light",new Vector3(27,floor+3.01f,-49.15f),new Vector3(9,.035f,.22f),glow);
        var sign=new GameObject("TOUGE MART sign"); sign.transform.SetParent(start,false);
        sign.transform.localPosition=new Vector3(27,floor+3.58f,-49.76f);
        sign.transform.localRotation=Quaternion.Euler(0,180,0);
        var letters=sign.AddComponent<TextMesh>(); letters.text="TOUGE MART"; letters.fontSize=48;
        letters.characterSize=.23f; letters.anchor=TextAnchor.MiddleCenter; letters.alignment=TextAlignment.Center;
        letters.color=Color.white;
        sign.AddComponent<WorldSignText>();
        LotLamp(start,new Vector3(-2,StartElevation(-61)+.08f,-61),metal,glow);
        LotLamp(start,new Vector3(34,StartElevation(-40)+.08f,-40),metal,glow);
        LotLamp(finish,new Vector3(-18,FinishElevation(40)+.08f,40),metal,glow);
        LotLamp(finish,new Vector3(18,FinishElevation(40)+.08f,40),metal,glow);
    }

    void MakeRoad()
    {
        Ribbon("Asphalt", -RoadHalfWidth, RoadHalfWidth, .08f, asphalt, true, false);
        Ribbon("Left edge", -EdgeOuter, -EdgeInner, .105f, white, false, false);
        Ribbon("Right edge", EdgeInner, EdgeOuter, .105f, white, false, false);
        Ribbon("Center dashes", -.055f, .055f, .11f, yellow, false, true);
        BuildShoulder(-1);
        BuildShoulder(1);
        BuildGuardrail(-1);
        BuildGuardrail(1);
    }

    void BuildShoulder(float sign)
    {
        var verts = new List<Vector3>(); var tris = new List<int>();
        // The closest parallel stretches are about 16 m apart. Blend into
        // the hillside before meeting the opposite shoulder behind the rails.
        float[] offsets = { RoadHalfWidth, RailCenter+.35f, 7.2f, 7.85f };
        for (int i = 0; i < route.Count; i++)
        {
            for (int j = 0; j < offsets.Length; j++)
            {
                Vector3 p = route[i] + Side(i) * (sign*offsets[j]);
                float ground = MeshGroundHeight(p.x,p.z);
                if (j == 0) p.y += .08f;
                else if (j == 3) p.y = ground + .015f;
                else p.y = Mathf.Max(p.y - (j == 1 ? .08f : .15f), ground + .025f);
                verts.Add(p);
            }
            if (i == 0) continue;
            for (int j = 0; j < 3; j++)
            {
                int a = (i-1)*4+j;
                // Wind upward on both sides of the road.
                if (sign > 0) tris.AddRange(new[] { a,a+4,a+1, a+1,a+4,a+5 });
                else tris.AddRange(new[] { a,a+1,a+4, a+1,a+5,a+4 });
            }
        }
        var uv = new List<Vector2>(verts.Count);
        foreach (var p in verts) uv.Add(new Vector2(p.x,p.z)/4);
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(verts); mesh.SetTriangles(tris,0); mesh.SetUVs(0,uv);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        var gravel = Surface(Color.white,.17f);
        ApplyGroundTexture(gravel,3);
        MeshObject("Gravel shoulder",mesh,gravel,true);
    }

    // Sweep both faces along the same samples as the road. Collision uses
    // vertical faces only, so a grazing car cannot catch the top of a box.
    readonly Dictionary<Collider, Vector3[]> railPaths = new Dictionary<Collider, Vector3[]>();

    // Track the actual barrier centerline rather than trusting an edge/vertex
    // collision normal from the physics engine. In particular, an initial
    // box-cast overlap can report the opposite of the travel direction.
    // Flare the ends away from the entrance/exit lanes and gantry supports.
    public float RailOffset(int i)
    {
        float endDistance=Mathf.Min(routeDistance[i],routeDistance[routeDistance.Count-1]-routeDistance[i]);
        // Leave space between the flared rail ends and the gantry pillars.
        return RailCenter+1.35f*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,16,endDistance)));
    }

    public Vector3 RailNormal(Collider barrier, Vector3 contact, Vector3 carCenter)
    {
        if (!railPaths.TryGetValue(barrier, out var path)) return Vector3.zero;
        Vector3 q = transform.InverseTransformPoint(contact);
        Vector3 center = transform.InverseTransformPoint(carCenter);
        float best = float.MaxValue;
        Vector3 closest = Vector3.zero, normal = Vector3.zero;
        int closestSegment = 0;
        for (int i = 0; i < path.Length-1; i++)
        {
            Vector3 a = path[i], step = path[i+1]-a;
            step.y = 0;
            float lengthSq = step.sqrMagnitude;
            if (lengthSq < .00001f) continue;
            Vector3 delta = q-a; delta.y = 0;
            Vector3 p = a + step*Mathf.Clamp01(Vector3.Dot(delta,step)/lengthSq);
            Vector3 offset = q-p; offset.y = 0;
            float sq = offset.sqrMagnitude;
            if (sq >= best) continue;
            best = sq;
            closest = p;
            closestSegment = i;
            normal = Vector3.Cross(Vector3.up,step).normalized;
        }
        // At an exposed end the car can be beyond the rail, not to either
        // side of it. Use the cap's outward direction in that case.
        Vector3 fromClosest = center-closest; fromClosest.y=0;
        Vector3 first = FlatDirection(path[1]-path[0]);
        Vector3 last = FlatDirection(path[path.Length-1]-path[path.Length-2]);
        if (closestSegment == 0 && Vector3.Dot(q-path[0],first) <= .12f &&
            Vector3.Dot(center-path[0],first) < 0)
            normal = -first;
        else if (closestSegment == path.Length-2 && Vector3.Dot(q-path[path.Length-1],last) >= -.12f &&
            Vector3.Dot(center-path[path.Length-1],last) > 0)
            normal = last;
        else if (Vector3.Dot(fromClosest,normal) < 0) normal = -normal;
        return transform.TransformDirection(normal);
    }

    void BuildGuardrail(float sideSign)
    {
        var visualVerts = new List<Vector3>(); var visualTris = new List<int>();
        var wallVerts = new List<Vector3>(); var wallTris = new List<int>();
        var path = new Vector3[route.Count];
        // Share vertices at every joint, so the mesh collider is a continuous
        // strip instead of a collection of independent coplanar quads.
        for (int i = 0; i < route.Count; i++)
        {
            Vector3 side = Side(i);
            Vector3 p = route[i] + side*(sideSign*RailOffset(i)) + Vector3.up*.65f;
            path[i] = p;
            Vector3 l = p-side*.11f, r = p+side*.11f;
            Vector3 up = Vector3.up*.25f;
            wallVerts.Add(l-up); wallVerts.Add(l+up);
            wallVerts.Add(r-up); wallVerts.Add(r+up);
            if (i == 0) continue;
            int a = (i-1)*4, b = i*4;
            // Match the outward-facing orientation of the original faces.
            wallTris.AddRange(new[] { a,b,b+1, a,b+1,a+1,
                                      a+2,a+3,b+3, a+2,b+3,b+2 });
        }
        for (int i = 0; i < route.Count - 1; i++)
        {
            Vector3 s0 = Side(i), s1 = Side(i + 1);
            Vector3 p0 = route[i] + s0 * (sideSign * RailOffset(i)) + Vector3.up * .65f;
            Vector3 p1 = route[i+1] + s1 * (sideSign * RailOffset(i+1)) + Vector3.up * .65f;
            Vector3 l0 = p0 - s0 * .11f, r0 = p0 + s0 * .11f;
            Vector3 l1 = p1 - s1 * .11f, r1 = p1 + s1 * .11f;
            Vector3 up = Vector3.up * .17f;
            AddFace(visualVerts, visualTris, l0+up, l1+up, r1+up, r0+up, Vector3.up);
            AddFace(visualVerts, visualTris, l0-up, r0-up, r1-up, l1-up, Vector3.down);
            AddFace(visualVerts, visualTris, l0-up, l1-up, l1+up, l0+up, -(s0+s1));
            AddFace(visualVerts, visualTris, r0-up, r0+up, r1+up, r1-up, s0+s1);
        }
        // Close both exposed ends with outward-facing caps. The collision
        // strip stays vertical, avoiding a horizontal edge that catches cars.
        foreach (int i in new[] {0,route.Count-1})
        {
            Vector3 side=Side(i), p=path[i];
            Vector3 outward=i==0 ? -FlatDirection(path[1]-path[0]) :
                FlatDirection(path[i]-path[i-1]);
            Vector3 l=p-side*.11f,r=p+side*.11f;
            Vector3 up=Vector3.up*.25f;
            AddFace(wallVerts,wallTris,l-up,l+up,r+up,r-up,outward);
            up=Vector3.up*.17f;
            AddFace(visualVerts,visualTris,l-up,l+up,r+up,r-up,outward);
        }
        var visual = new Mesh { name = "Continuous guardrail", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        visual.SetVertices(visualVerts); visual.SetTriangles(visualTris, 0); visual.RecalculateNormals(); visual.RecalculateBounds();
        MeshObject("Guardrail visual", visual, rail);
        var wall = new Mesh { name = "Guardrail barrier", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        wall.SetVertices(wallVerts); wall.SetTriangles(wallTris, 0); wall.RecalculateBounds();
        var barrier = new GameObject("GuardrailCollision");
        barrier.transform.SetParent(transform, false);
        var collider = barrier.AddComponent<MeshCollider>();
        collider.sharedMesh = wall;
        railPaths.Add(collider,path);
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
            uv.Add(mat==asphalt ? RoadUV(left,length) : new Vector2(left,length)/4);
            uv.Add(mat==asphalt ? RoadUV(right,length) : new Vector2(right,length)/4);
            if (i > 0 && (!dashed || (i / 2) % 3 == 0))
            {
                int a = (i - 1) * 2;
                tris.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
        }
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices); mesh.SetUVs(0, uv); mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        if(name=="Asphalt" && collision)
        {
            // Preserve a single continuous driving collider, but render
            // bounded sections so URP's per-object lights select nearby
            // lamps instead of treating the whole 5 km as one object.
            var physical=MeshObject(name,mesh,mat,true);
            physical.GetComponent<MeshRenderer>().enabled=false;
            const int sectionSamples=18;
            for(int first=0;first<route.Count-1;first+=sectionSamples)
            {
                int last=Mathf.Min(first+sectionSamples,route.Count-1);
                int count=(last-first+1)*2;
                var segment=new Mesh{name="Asphalt visual section"};
                segment.SetVertices(vertices.GetRange(first*2,count));
                segment.SetUVs(0,uv.GetRange(first*2,count));
                var indices=new List<int>((last-first)*6);
                for(int j=0;j<last-first;j++)
                {
                    int v=j*2; indices.AddRange(new[]{v,v+2,v+1,v+1,v+2,v+3});
                }
                segment.SetTriangles(indices,0);
                // Share the original ribbon's normals across chunk seams.
                var normals=mesh.normals;
                var sectionNormals=new Vector3[count];
                System.Array.Copy(normals,first*2,sectionNormals,0,count);
                segment.normals=sectionNormals;
                segment.RecalculateTangents(); segment.RecalculateBounds();
                MeshObject("Asphalt visual",segment,mat,false);
                inkSections.Add(segment);
            }
        }
        else MeshObject(name, mesh, mat, collision);
    }

    // Reuse the ribbon UVs and cull distant sections before submitting.
    // No decals in the air, extra colliders or edits to the light pools.
    public void DrawRoadInk(Camera view,Vector3 player)
    {
        if (!roadInk) return;
        var draw=new RenderParams(roadInk)
        {
            camera=view, receiveShadows=false,
            shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off
        };
        foreach (var section in inkSections)
        {
            if (section.bounds.SqrDistance(player)>36*36) continue;
            draw.worldBounds=section.bounds;
            Graphics.RenderMesh(draw,section,0,Matrix4x4.identity);
        }
    }

    void OnDestroy()
    {
        if (roadInk) Destroy(roadInk);
    }

    static Vector2 RoadUV(float lateral,float along) =>
        new Vector2(.5f+lateral/(RoadHalfWidth*2),along/14f);

    // URP decodes X from red times alpha on RG/AG targets. These are
    // uncompressed RGB normals, so leave alpha at one.
    static Color EncodeNormal(Vector3 v) =>
        new Color(v.x*.5f+.5f,v.y*.5f+.5f,v.z*.5f+.5f,1);

    Material MakeAsphalt()
    {
        const int n = 1024;
        var color = new Texture2D(n, n, TextureFormat.RGBA32, true);
        var normal = new Texture2D(n, n, TextureFormat.RGBA32, true, true);
        var pixels = new Color32[n * n];
        var h = new float[n * n];
        var rng = new System.Random(731);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float u=x/(float)n, v=y/(float)n;
            float grain=TileHash(x,y,n,521), chip=TileNoise(u,v,256,38);
            float patch=TileNoise(u,v,7,121), rough=TileNoise(u,v,42,98);
            float aggregate=SmoothRange(.63f,.87f,chip*.7f+grain*.3f);
            // The map spans both lanes. Four faint wheel paths follow
            // the ribbon continuously through turns and section boundaries.
            float offset=Mathf.Abs(u-.5f)*RoadHalfWidth*2;
            float track=Mathf.Abs(Mathf.Abs(offset-RoadHalfWidth*.5f)-.76f);
            float wear=1-SmoothRange(.10f,.49f,track+.14f*(patch-.5f));
            float grit=SmoothRange(RoadHalfWidth-.72f,RoadHalfWidth,offset);
            float value=.141f+.052f*grain+.034f*rough+.036f*patch+.087f*aggregate;
            value+=grit*(.051f*chip+.027f)-wear*(.012f+.024f*rough);
            pixels[y*n+x]=new Color(value*.88f+.018f*grit,value*.945f,value);
            h[y*n+x]=(.38f*grain+.4f*chip+.22f*aggregate)*(1-.35f*wear+.3f*grit);
        }
        // Tar seams and hairline fractures wrap at the tile edges.
        for (int crack = 0; crack < 32; crack++)
        {
            int x = rng.Next(n), y = rng.Next(n), direction = rng.Next(4);
            bool repair=crack%5==0;
            int count = repair ? rng.Next(95,215) : rng.Next(22,90);
            for (int step = 0; step < count; step++)
            {
                x = (x + (direction == 0 ? 1 : direction == 1 ? -1 : rng.Next(-1, 2)) + n) % n;
                y = (y + (direction == 2 ? 1 : direction == 3 ? -1 : rng.Next(-1, 2)) + n) % n;
                int index = y * n + x;
                pixels[index] = new Color(.075f, .08f, .095f);
                h[index] = repair ? .69f : -.25f;
                if (repair)
                {
                    int k=y*n+(x+1)%n, l=((y+1)%n)*n+x;
                    pixels[k]=pixels[l]=new Color(.11f,.115f,.134f);
                    h[k]=h[l]=.64f;
                }
                if (rng.NextDouble() < .043) direction = rng.Next(4);
            }
        }
        color.SetPixels32(pixels); color.Apply(true,true);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = h[y * n + ((x + 1) % n)] - h[y * n + ((x + n - 1) % n)];
            float dy = h[((y + 1) % n) * n + x] - h[((y + n - 1) % n) * n + x];
            Vector3 v = new Vector3(-dx * .35f, -dy * .35f, 1).normalized;
            pixels[y*n+x] = EncodeNormal(v);
        }
        normal.SetPixels32(pixels); normal.Apply(true,true);
        color.wrapMode = normal.wrapMode = TextureWrapMode.Repeat;
        color.filterMode = normal.filterMode = FilterMode.Trilinear;
        color.anisoLevel = normal.anisoLevel = 8;
        var mat = Surface(Color.white, .34f);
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
        playerCar = car.transform;
        car.transform.position = route[0] + startSide*1.8f - startForward*9
            + Vector3.up*(StartElevation(-9)+.25f);
        car.transform.rotation = Quaternion.LookRotation(startForward,Vector3.up);
        var drive = car.AddComponent<DriveController>();
        var body = new GameObject("Body").transform;
        body.SetParent(car.transform, false); drive.bodyVisual = body;
        var visual = car.AddComponent<CarPresentation>();
        visual.drive = drive; visual.Build(body);
        // The generated driving camera replaces the scene template camera.
        foreach (var existing in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            existing.enabled = false;
        foreach (var listener in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
            listener.enabled = false;
        var camGo = new GameObject("Driving camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>(); cam.fieldOfView = 75; camGo.AddComponent<AudioListener>();
        var follow = camGo.AddComponent<DrivingCamera>(); follow.target = car.transform; follow.drive = drive; follow.visual = visual;
        follow.world = this;
        var hud = car.AddComponent<DriveHud>(); hud.drive = drive; hud.world = this;
        hud.view = follow;
        hud.finish = route[route.Count - 1]; hud.finishForward=finishForward;
    }
    void MakeLighting()
    {
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(.30f,.32f,.43f); RenderSettings.fogDensity = .0025f;
        // Soft hemispherical fill gives the stylized terrain and body panels
        // distinct light-facing and shadow-facing surfaces without a sun.
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.37f,.39f,.48f);
        RenderSettings.ambientEquatorColor = new Color(.27f,.29f,.32f);
        RenderSettings.ambientGroundColor = new Color(.12f,.13f,.15f);
        RenderSettings.ambientIntensity = 1;
        RenderSettings.reflectionIntensity = .18f;
        RenderSettings.sun = null;
        foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (light.type == LightType.Directional) light.enabled = false;
        var cam = Camera.main;
        if (cam) { cam.clearFlags = CameraClearFlags.Skybox; cam.backgroundColor = new Color(.035f,.045f,.08f); }
    }
}
