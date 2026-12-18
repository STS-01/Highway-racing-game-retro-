using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[DefaultExecutionOrder(50)]
public sealed class CarPresentation : MonoBehaviour
{
    public DriveController drive;
    public const float LengthScale = .92f;
    public const float VisualAxleHalf = 1.10f * LengthScale;
    Transform exterior, cabin, body;
    readonly Transform[] mounts = new Transform[4], wheels = new Transform[4], pods = new Transform[2];
    readonly Light[] lamps = new Light[2];
    readonly Transform[] popupInternals = new Transform[2];
    readonly ParticleSystem[] smoke = new ParticleSystem[2];
    readonly Trail[] trails = new Trail[2];
    readonly RaycastHit[] groundHits = new RaycastHit[12];
    Material paint, dark, glass, metal, red, lens, brakeLens, skidMaterial;
    float lampAngle;
    const float PopupAngle = -24f, BeamPitch = -1.0f, PopupHingeZ = 1.245f;
    static readonly Vector3 LampFaceCenter = new Vector3(0,-.155f,.4575f);
    bool lightsOn = true;
    public bool LightsOn => lightsOn;

    static Material Mat(Color color, float smooth = 0) => PrototypeWorld.Surface(color, smooth);
    Transform Group(string name, Transform parent)
    {
        var t = new GameObject(name).transform; t.SetParent(parent, false); return t;
    }
    GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, Vector3 angles = default)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name; go.transform.SetParent(parent, false);
        go.transform.localPosition = pos; go.transform.localScale = size;
        go.transform.localRotation = Quaternion.Euler(angles);
        go.GetComponent<Renderer>().sharedMaterial = mat;
        Destroy(go.GetComponent<Collider>()); return go;
    }
    void MeshPart(Transform parent, string name, Vector3[] vertices, int[] triangles, Material mat)
    {
        var mesh = new Mesh { name = name };
        mesh.vertices = vertices; mesh.triangles = triangles; mesh.RecalculateNormals(); mesh.RecalculateBounds();
        var go = new GameObject(name); go.transform.SetParent(parent,false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }
    // Beveled cross sections form the body and roof, with smooth normals at the seams.
    void Hull(Transform parent, string name, Vector4[] sections, Material mat)
    {
        var v = new List<Vector3>(); var t = new List<int>();
        foreach (var s in sections)
        {
            float z=s.x, w=s.y, bottom=s.z, top=s.w;
            float bevel = Mathf.Min(.07f,(top-bottom)*.30f);
            v.AddRange(new[] {
                new Vector3(-w+bevel,bottom,z), new Vector3(w-bevel,bottom,z),
                new Vector3(w,bottom+bevel,z), new Vector3(w,top-bevel,z),
                new Vector3(w-bevel,top,z), new Vector3(-w+bevel,top,z),
                new Vector3(-w,top-bevel,z), new Vector3(-w,bottom+bevel,z)
            });
        }
        for (int i=0;i<sections.Length-1;i++)
        for (int j=0;j<8;j++)
        {
            int a=i*8+j, b=i*8+(j+1)%8;
            t.AddRange(new[] {a,b,a+8,b,b+8,a+8});
        }
        int end=(sections.Length-1)*8;
        for (int j=1;j<7;j++) t.AddRange(new[] {0,j+1,j,end,end+j,end+j+1});
        MeshPart(parent,name,v.ToArray(),t.ToArray(),mat);
    }
    void Panel(Transform parent, string name, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Material mat)
    {
        bool facing = Vector3.Dot(Vector3.Cross(b-a,c-a),outward) >= 0;
        MeshPart(parent,name,new[] {a,b,c,d},facing ? new[] {0,1,2,0,2,3} : new[] {0,2,1,0,3,2},mat);
    }
    // Follow the exact two top sections of the generated hood. A recessed
    // lamp face folds under this painted, nearly flush lid when switched off.
    static float HoodTop(float z)
    {
        return z <= 1.50f
            ? Mathf.Lerp(.79f,.75f,Mathf.InverseLerp(.72f,1.50f,z))
            : Mathf.Lerp(.75f,.69f,Mathf.InverseLerp(1.50f,1.79f,z));
    }
    static float LidHeight(float z) => HoodTop(PopupHingeZ+z)-HoodTop(PopupHingeZ);
    void LidStrip(Transform pod, float halfWidth, float from, float to, float lift, Material mat)
    {
        Panel(pod,"Hood fitted lid",
            new Vector3(-halfWidth,LidHeight(from)+lift,from),
            new Vector3(halfWidth,LidHeight(from)+lift,from),
            new Vector3(halfWidth,LidHeight(to)+lift,to),
            new Vector3(-halfWidth,LidHeight(to)+lift,to),Vector3.up,mat);
    }

    Transform BuildPopupHousing(Transform pod, Material housing, Material seam)
    {
        const float w = .205f, back = .015f, split = 1.50f-PopupHingeZ, tip = .50f;
        // Thin perimeter seam and paint inset. Both match the hood slope,
        // leaving no raised block or exposed lens when the lid is shut.
        LidStrip(pod,w,back,split,.004f,seam);
        LidStrip(pod,w,split,tip,.004f,seam);
        LidStrip(pod,w-.006f,back+.006f,split,.007f,paint);
        LidStrip(pod,w-.006f,split,tip-.006f,.007f,paint);

        var internals = Group("Recessed lamp assembly",pod);
        Vector3 bl = new Vector3(-w,LidHeight(back),back), br = new Vector3(w,LidHeight(back),back);
        Vector3 ml = new Vector3(-w,LidHeight(split),split), mr = new Vector3(w,LidHeight(split),split);
        Vector3 tl = new Vector3(-w,LidHeight(tip),tip), tr = new Vector3(w,LidHeight(tip),tip);
        Vector3 fl = new Vector3(-w,-.245f,.415f), fr = new Vector3(w,-.245f,.415f);
        Vector3 rl = new Vector3(-w,-.045f,.035f), rr = new Vector3(w,-.045f,.035f);
        Vector3 ll = Vector3.Lerp(rl,fl,.5f), lr = Vector3.Lerp(rr,fr,.5f);
        Panel(internals,"Left rear cheek",bl,ml,ll,rl,Vector3.left,housing);
        Panel(internals,"Left front cheek",ml,tl,fl,ll,Vector3.left,housing);
        Panel(internals,"Right rear cheek",br,rr,lr,mr,Vector3.right,housing);
        Panel(internals,"Right front cheek",mr,lr,fr,tr,Vector3.right,housing);
        Panel(internals,"Lamp face backing",tl,tr,fr,fl,Vector3.forward,housing);
        Panel(internals,"Housing underside",rl,fl,fr,rr,Vector3.down,housing);
        Panel(internals,"Hinge backing",bl,rl,rr,br,Vector3.back,housing);
        Quaternion faceRotation = Quaternion.Euler(-PopupAngle,0,0);
        Vector3 faceNormal = faceRotation*Vector3.forward;
        Box(internals,"Rectangular lamp surround",LampFaceCenter+faceNormal*.012f,
            new Vector3(.393f,.177f,.024f),dark,new Vector3(-PopupAngle,0,0));
        Box(internals,"Recessed rectangular lamp",LampFaceCenter+faceNormal*.026f,
            new Vector3(.340f,.131f,.018f),lens,new Vector3(-PopupAngle,0,0));
        internals.gameObject.SetActive(false);
        return internals;
    }
    void TirePart(Transform parent, float radius, float width, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.transform.SetParent(parent,false); go.transform.localRotation = Quaternion.Euler(0,0,90);
        go.transform.localScale = new Vector3(radius*2,width/2,radius*2);
        go.GetComponent<Renderer>().sharedMaterial = mat; Destroy(go.GetComponent<Collider>());
    }
    void Arch(float x, float z)
    {
        var v = new List<Vector3>(); var t = new List<int>();
        for (int j=0;j<=16;j++)
        {
            float a = Mathf.PI*j/16;
            for (int k=0;k<2;k++)
            {
                float r = k==0 ? .345f : .39f;
                // The body is shorter, but the tire opening stays circular.
                v.Add(new Vector3(x,.34f+Mathf.Sin(a)*r,z+Mathf.Cos(a)*r/LengthScale));
            }
            if (j>0)
            {
                int n=(j-1)*2;
                if (x>0) t.AddRange(new[] {n,n+1,n+2,n+1,n+3,n+2});
                else t.AddRange(new[] {n,n+2,n+1,n+1,n+2,n+3});
            }
        }
        MeshPart(exterior,"Fender lip",v.ToArray(),t.ToArray(),paint);
    }
    public void Build(Transform bodyRoot)
    {
        body=bodyRoot; exterior=Group("Exterior",body); cabin=Group("Cabin",exterior);
        // Only front-to-back body dimensions change. Wheel diameters,
        // tire width and track width are unchanged.
        exterior.localScale = new Vector3(1,1,LengthScale);
        paint=Mat(new Color(.88f,.85f,.75f),.72f); paint.SetFloat("_Metallic",.28f);
        dark=Mat(new Color(.025f,.032f,.04f),.28f);
        glass=Mat(new Color(.035f,.065f,.09f),.87f);
        metal=Mat(new Color(.49f,.51f,.50f),.75f);
        red=Mat(new Color(.32f,.012f,.008f),.55f);
        brakeLens=Mat(new Color(.65f,.018f,.008f),.7f);
        brakeLens.EnableKeyword("_EMISSION");
        lens=Mat(new Color(1,.88f,.60f),.7f);
        lens.EnableKeyword("_EMISSION");
        Hull(exterior,"Beveled hatchback body",new[] {
            new Vector4(-1.78f,.73f,.29f,.73f), new Vector4(-1.57f,.81f,.26f,.79f),
            new Vector4(-.90f,.83f,.25f,.80f), new Vector4(.72f,.83f,.25f,.79f),
            new Vector4(1.50f,.79f,.27f,.75f), new Vector4(1.79f,.72f,.30f,.69f)
        },paint);
        Hull(cabin,"Cabin and roof",new[] {
            new Vector4(-1.42f,.70f,.74f,.81f), new Vector4(-.83f,.62f,.75f,1.30f),
            new Vector4(.12f,.62f,.75f,1.33f), new Vector4(.79f,.70f,.74f,.83f)
        },paint);
        Panel(cabin,"Windshield",new Vector3(-.57f,1.33f,.15f),new Vector3(.57f,1.33f,.15f),
            new Vector3(.65f,.89f,.75f),new Vector3(-.65f,.89f,.75f),new Vector3(0,1,1),glass);
        Panel(cabin,"Hatch glass",new Vector3(-.56f,1.31f,-.84f),new Vector3(.56f,1.31f,-.84f),
            new Vector3(.65f,.87f,-1.38f),new Vector3(-.65f,.87f,-1.38f),new Vector3(0,1,-1),glass);
        foreach (float side in new[] {-1f,1f})
        {
            Panel(cabin,"Door glass",new Vector3(side*.635f,1.27f,.10f),new Vector3(side*.635f,1.25f,-.72f),
                new Vector3(side*.71f,.85f,-.72f),new Vector3(side*.71f,.85f,.69f),Vector3.right*side,glass);
            Panel(cabin,"Quarter glass",new Vector3(side*.64f,1.23f,-.86f),new Vector3(side*.69f,.88f,-1.30f),
                new Vector3(side*.72f,.85f,-.83f),new Vector3(side*.65f,1.16f,-.83f),Vector3.right*side,glass);
            Box(exterior,"Lower sill",new Vector3(side*.81f,.37f,0),new Vector3(.055f,.10f,2.70f),dark);
            Box(exterior,"Side molding",new Vector3(side*.828f,.56f,0),new Vector3(.025f,.065f,2.65f),dark);
            Box(exterior,"Door handle",new Vector3(side*.79f,.77f,-.55f),new Vector3(.04f,.035f,.20f),metal);
            Box(exterior,"Mirror",new Vector3(side*.78f,.88f,.58f),new Vector3(.14f,.10f,.17f),dark);
            Box(exterior,"Tail lamp surround",new Vector3(side*.48f,.61f,-1.80f),new Vector3(.47f,.18f,.045f),dark);
            for (int segment=0;segment<3;segment++)
                Box(exterior,"Rear light segment",new Vector3(side*(.33f+segment*.145f),.62f,-1.829f),
                    new Vector3(.125f,.115f,.025f),brakeLens);
            Box(exterior,"Rear reflector",new Vector3(side*.57f,.37f,-1.855f),new Vector3(.18f,.045f,.018f),red);
            Arch(side*.837f,1.10f); Arch(side*.837f,-1.10f);
        }
        Box(exterior,"Rear light panel",new Vector3(0,.61f,-1.795f),new Vector3(.47f,.17f,.035f),dark);
        Box(exterior,"Rear plate",new Vector3(0,.48f,-1.858f),new Vector3(.34f,.10f,.018f),metal);
        foreach (float z in new[] {-1.80f,1.80f})
            Box(exterior,"Bumper",new Vector3(0,.38f,z),new Vector3(1.48f,.15f,.10f),dark);
        Box(exterior,"Grille",new Vector3(0,.60f,1.79f),new Vector3(.63f,.13f,.045f),dark);
        for (int i=0;i<4;i++)
        {
            float x=i%2==0 ? -.75f : .75f, z=i<2 ? VisualAxleHalf : -VisualAxleHalf;
            mounts[i]=Group("Wheel mount",body); mounts[i].localPosition=new Vector3(x,.34f,z);
            wheels[i]=Group("Wheel rotation",mounts[i]);
            TirePart(wheels[i],.34f,.18f,dark);
            TirePart(wheels[i],.21f,.19f,metal);
            TirePart(wheels[i],.065f,.20f,dark);
        }
        Material lampHousing=Mat(new Color(.105f,.115f,.13f),.32f);
        Material lidSeam=Mat(new Color(.35f,.35f,.32f),.42f);
        for (int i=0;i<2;i++)
        {
            float x=i==0 ? -.45f : .45f;
            pods[i]=Group("Headlight lid hinge",exterior);
            pods[i].localPosition=new Vector3(x,HoodTop(PopupHingeZ),PopupHingeZ);
            popupInternals[i]=BuildPopupHousing(pods[i],lampHousing,lidSeam);
            var go=new GameObject("Headlight"); go.transform.SetParent(pods[i],false);
            go.transform.localPosition=LampFaceCenter + Quaternion.Euler(-PopupAngle,0,0)*Vector3.forward*.055f;
            go.transform.localRotation=Quaternion.Euler(BeamPitch,i==0 ? -5 : 5,0);
            lamps[i]=go.AddComponent<Light>(); lamps[i].type=LightType.Spot;
            lamps[i].color=new Color(1,.90f,.74f); lamps[i].range=65; lamps[i].spotAngle=64;
            lamps[i].innerSpotAngle=26; lamps[i].intensity=110; lamps[i].shadows=LightShadows.Soft;
        }
        for (int i=0;i<2;i++) { smoke[i]=MakeSmoke(i==0 ? -.75f : .75f); trails[i]=MakeTrail(); }
    }
    ParticleSystem MakeSmoke(float x)
    {
        var go = new GameObject("Rear tire smoke"); go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(x,.32f,-VisualAxleHalf);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main; main.loop = true; main.duration = 1.1f; main.startLifetime = 1.1f;
        main.startSpeed = 1.2f; main.startSize = new ParticleSystem.MinMaxCurve(.10f,.28f);
        main.startColor = new Color(.65f,.68f,.72f,.35f); main.simulationSpace = ParticleSystemSimulationSpace.World;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 25;
        go.transform.localRotation = Quaternion.Euler(-35,180,0);
        ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = TougeWeather.ParticleMaterial();
        var emission = ps.emission; emission.rateOverTime = 0;
        var size = ps.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0,.5f,1,3));
        ps.Play(); return ps;
    }

    public void SetView(int mode)
    {
        bool hideCar = mode == 1;
        if (exterior) foreach (var r in exterior.GetComponentsInChildren<Renderer>(true)) r.enabled=!hideCar;
        foreach (var m in mounts) if (m) m.gameObject.SetActive(!hideCar);
    }
    // Evaluate the same damped suspension travel in the tilted chassis'
    // local frame. A vertical world ray locates the road, then the height
    // is converted to chassis space so bank/roll isn't counted twice.
    public void UpdateWheelSuspension(float dt)
    {
        if (!body || !drive) return;
        for (int i=0;i<4;i++)
        {
            if (!mounts[i]) continue;
            Vector3 p = mounts[i].localPosition;
            Vector3 anchor = body.TransformPoint(new Vector3(p.x,.34f,p.z));
            Vector3 origin = anchor + Vector3.up*.61f;
            int count = Physics.RaycastNonAlloc(origin,Vector3.down,groundHits,1.6f,~0,QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue, target = .24f;
            for (int j=0;j<count;j++)
            {
                var hit = groundHits[j];
                if (!hit.collider || drive.OwnsCollider(hit.collider) || hit.normal.y < .5f || hit.distance >= nearest) continue;
                nearest = hit.distance;
                target = Mathf.Clamp(body.InverseTransformPoint(hit.point).y+.34f,.20f,.50f);
            }
            p.y = Mathf.Lerp(p.y,target,1-Mathf.Exp(-18*dt));
            mounts[i].localPosition = p;
        }
    }
    void Update()
    {
        if (!drive || !body) return;
        if (Input.GetKeyDown(KeyCode.H)) lightsOn=!lightsOn;
        brakeLens.SetColor("_EmissionColor",new Color(1,.018f,.005f) *
            (drive.BrakeLightsOn ? 3.5f : lightsOn ? .32f : .035f));
        lens.SetColor("_EmissionColor",lightsOn ? new Color(1,.91f,.75f)*.75f : Color.black);
        lens.color=lightsOn ? new Color(1,.88f,.60f) : new Color(.18f,.18f,.16f);
        lampAngle=Mathf.MoveTowards(lampAngle,lightsOn ? PopupAngle : 0,Time.deltaTime*120);
        for (int i=0;i<2;i++)
        {
            pods[i].localRotation=Quaternion.Euler(lampAngle,0,0);
            bool emerged = Mathf.Abs(lampAngle)>1.5f;
            if (popupInternals[i].gameObject.activeSelf != emerged) popupInternals[i].gameObject.SetActive(emerged);
            lamps[i].transform.localRotation=Quaternion.Euler(-lampAngle,0,0) * Quaternion.Euler(BeamPitch,i==0 ? -5 : 5,0);
            lamps[i].enabled=lightsOn;
        }
        float forward=Vector3.Dot(drive.WorldVelocity,transform.forward);
        for (int i=0;i<4;i++)
        {
            mounts[i].localRotation=Quaternion.Euler(0,i<2 ? drive.Steering*Mathf.Lerp(48,24,Mathf.Clamp01(drive.Speed/30)) : 0,0);
            float rollingSpeed = i < 2 ? forward : forward * (1 + drive.RearWheelSpin) * (1-drive.Handbrake);
            wheels[i].Rotate(rollingSpeed/.34f*Mathf.Rad2Deg*Time.deltaTime,0,0,Space.Self);
        }
        float slide=drive.Speed>2.5f ? Mathf.Max(drive.PowerSlip,Mathf.Max(drive.Handbrake,Mathf.InverseLerp(6,25,Mathf.Abs(drive.DriftAngle)))) : 0;
        foreach (var ps in smoke) { var e=ps.emission; e.rateOverTime=slide*45; }
    }

    struct TrackPoint
    {
        public Vector3 point, normal;
        public float time;
        public bool connected;
    }
    sealed class Trail
    {
        public readonly List<TrackPoint> points=new List<TrackPoint>();
        public Mesh mesh;
        public GameObject owner;
        public readonly List<Vector3> vertices=new List<Vector3>();
        public readonly List<Vector2> uv=new List<Vector2>();
        public readonly List<Color> colors=new List<Color>();
        public readonly List<int> triangles=new List<int>();
        public bool active;
    }
    Trail MakeTrail()
    {
        if (!skidMaterial)
        {
            var shader=Shader.Find("Sprites/Default");
            skidMaterial=shader ? new Material(shader) : Mat(new Color(.025f,.028f,.03f));
            var tex=new Texture2D(32,2,TextureFormat.RGBA32,false);
            var colors=new Color[64];
            for (int y=0;y<2;y++) for (int x=0;x<32;x++)
            {
                float edge=Mathf.Abs((x+.5f)/16-1);
                colors[y*32+x]=new Color(1,1,1,1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.45f,1,edge)));
            }
            tex.SetPixels(colors); tex.Apply(); tex.wrapMode=TextureWrapMode.Clamp;
            skidMaterial.mainTexture=tex;
        }
        var go=new GameObject("Rear wheel skid ribbon");
        var mesh=new Mesh { name="Wheel track" }; mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh=mesh; go.AddComponent<MeshRenderer>().sharedMaterial=skidMaterial;
        return new Trail { mesh=mesh, owner=go };
    }
    void LateUpdate()
    {
        if (!drive || trails[0]==null) return;
        bool sliding=drive.Speed>2.5f && (drive.PowerSlip>.25f || drive.Handbrake>.15f || Mathf.Abs(drive.DriftAngle)>7);
        // Effects follow the actual rear wheels rather than their former
        // positions on the upright parent.
        for (int i=0;i<2;i++)
        {
            if (!smoke[i] || !mounts[i+2]) continue;
            smoke[i].transform.SetPositionAndRotation(mounts[i+2].position-body.up*.02f,
                body.rotation*Quaternion.Euler(-35,180,0));
        }
        for (int i=0;i<2;i++)
        {
            Trail trail=trails[i];
            Vector3 origin=mounts[i+2].position + Vector3.up*.41f;
            int count=Physics.RaycastNonAlloc(origin,Vector3.down,groundHits,1.7f,~0,QueryTriggerInteraction.Ignore);
            float nearest=float.MaxValue; RaycastHit best=default;
            for (int j=0;j<count;j++)
            {
                var h=groundHits[j];
                if (!h.collider || drive.OwnsCollider(h.collider) || h.normal.y<.55f || h.distance>=nearest) continue;
                nearest=h.distance; best=h;
            }
            bool contact=sliding && nearest<float.MaxValue;
            if (contact)
            {
                Vector3 p=best.point+best.normal*.012f;
                var points=trail.points;
                if (!trail.active || points.Count==0)
                    points.Add(new TrackPoint {point=p,normal=best.normal,time=Time.time,connected=false});
                else
                {
                    TrackPoint prev=points[points.Count-1];
                    float distance=Vector3.Distance(prev.point,p);
                    if (distance>3) points.Add(new TrackPoint {point=p,normal=best.normal,time=Time.time,connected=false});
                    else if (distance>=.12f)
                    {
                        int steps=Mathf.CeilToInt(distance/.12f);
                        for (int k=1;k<=steps;k++)
                        {
                            float t=(float)k/steps;
                            points.Add(new TrackPoint {point=Vector3.Lerp(prev.point,p,t),
                                normal=Vector3.Slerp(prev.normal,best.normal,t),time=Time.time,connected=true});
                        }
                    }
                }
            }
            trail.active=contact;
            int remove=0;
            while (remove<trail.points.Count && (Time.time-trail.points[remove].time>16 || trail.points.Count-remove>900)) remove++;
            if (remove>0) trail.points.RemoveRange(0,remove);
            BuildTrail(trail);
        }
    }
    void BuildTrail(Trail trail)
    {
        var points=trail.points;
        if (points.Count<2) { trail.mesh.Clear(); return; }
        var vertices=trail.vertices; var uv=trail.uv; var colors=trail.colors; var triangles=trail.triangles;
        vertices.Clear(); uv.Clear(); colors.Clear(); triangles.Clear();
        for (int i=0;i<points.Count;i++)
        {
            int before=i>0 && points[i].connected ? i-1 : i;
            int after=i+1<points.Count && points[i+1].connected ? i+1 : i;
            Vector3 tangent=points[after].point-points[before].point;
            if (tangent.sqrMagnitude<.00001f) tangent=transform.forward;
            Vector3 side=Vector3.Cross(points[i].normal,tangent).normalized*.105f;
            vertices.Add(points[i].point-side); vertices.Add(points[i].point+side);
            uv.Add(new Vector2(0,.5f)); uv.Add(new Vector2(1,.5f));
            float alpha=.76f*Mathf.Clamp01((16-(Time.time-points[i].time))/3);
            Color color=new Color(.018f,.02f,.023f,alpha);
            colors.Add(color); colors.Add(color);
            if (i>0 && points[i].connected)
            {
                int a=(i-1)*2;
                triangles.Add(a); triangles.Add(a+2); triangles.Add(a+1);
                triangles.Add(a+1); triangles.Add(a+2); triangles.Add(a+3);
            }
        }
        var mesh=trail.mesh; mesh.Clear(); mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetColors(colors);
        mesh.SetTriangles(triangles,0); mesh.RecalculateBounds();
    }
    void OnDestroy()
    {
        foreach (var trail in trails) if (trail!=null && trail.mesh)
        {
            Destroy(trail.mesh);
            if (trail.owner) Destroy(trail.owner);
        }
        if (skidMaterial) { if (skidMaterial.mainTexture) Destroy(skidMaterial.mainTexture); Destroy(skidMaterial); }
    }
}
