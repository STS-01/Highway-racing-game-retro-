using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[DefaultExecutionOrder(50)]
public sealed class CarPresentation : MonoBehaviour
{
    public DriveController drive;
    public Transform smokeCamera;
    public const float LengthScale = .92f;
    public const float VisualAxleHalf = 1.10f * LengthScale;
    public const float TireRadius = .31f; // smaller tire, same width
    public const float BodyDrop = .055f;
    const float ArchCenter = TireRadius + BodyDrop - .020f, ArchRadius = .373f;
    // Hard bump stop: the tire must fit under the inner arch even at full steering.
    const float WheelDroop = .22f, WheelBump = .33f;
    const float TireWidth = .23f;
    Transform exterior, cabin, body;
    readonly Transform[] mounts = new Transform[4], wheels = new Transform[4], pods = new Transform[2];
    readonly Light[] lamps = new Light[2];
    readonly Transform[] popupInternals = new Transform[2];
    readonly ParticleSystem[] smoke = new ParticleSystem[2];
    ParticleSystem squealSmoke;
    Vector2[] squealShape;
    ParticleSystem.Particle[] squealBuffer;
    readonly System.Random smokeRandom = new System.Random(451);
    bool inkEnabled;
    float plumeVolume, nextSqueal;
    readonly Trail[] trails = new Trail[2];
    readonly TrailRenderer[] driftLightTrails = new TrailRenderer[2];
    Material driftLightMaterial;
    bool bumperView;
    float visualFrontSteer, lightTrailStrength;
    const float LightTrailStartSpeed = 70f/3.6f, LightTrailFullSpeed = 110f/3.6f;
    readonly RaycastHit[] groundHits = new RaycastHit[12];
    Material paint, dark, glass, metal, rubber, red, lens, brakeLens, skidMaterial;
    Shader litShader, enamelShader;
    readonly List<Texture2D> surfaceTextures = new List<Texture2D>();
    readonly List<Mesh> wheelMeshes = new List<Mesh>();
    Material wheelBarrel, rimLip, tireMark, coilMaterial;
    Mesh coilMesh;
    sealed class SuspensionVisual
    {
        public Transform root, spring, damper, rod, lowerSeat, upperSeat;
    }
    readonly SuspensionVisual[] suspension = new SuspensionVisual[4];
    float lampAngle;
    Transform contactShadow;
    Mesh contactMesh;
    Material contactMaterial;
    const float PopupAngle = -18f, BeamPitch = -1.0f, PopupHingeZ = 1.35f;
    static readonly Vector3 LampFaceCenter = new Vector3(0,-.105f,.379f);
    bool lightsOn = true;
    public bool LightsOn => lightsOn;

    static Material Mat(Color color,float smooth=0)
    {
        var material=PrototypeWorld.Surface(color,smooth);
        // The common static-scenery template has this pass disabled.
        // Moving car geometry must contribute its own motion vectors.
        material.SetShaderPassEnabled("MotionVectors",true);
        return material;
    }
    public void SetInk(bool enabled)
    {
        inkEnabled=enabled;
        if (!enabled && squealSmoke) squealSmoke.Clear();
        if (driftLightMaterial) driftLightMaterial.SetFloat("_Ink",enabled ? 1 : 0);
        if (!paint || !glass || !enamelShader || !enamelShader.isSupported) return;
        // All pieces share these two materials, including the hinged lids.
        // Both shaders use the URP Lit texture and property layout.
        paint.shader = glass.shader = enabled ? enamelShader : litShader;
        paint.SetShaderPassEnabled("MotionVectors",true);
        glass.SetShaderPassEnabled("MotionVectors",true);
    }

    // Original procedural surface maps: lightly weathered paint, rubber
    // tread, fine metal grain and ribbed light lenses. No imported game art.
    Texture2D CarTexture(int kind)
    {
        const int n = 256;
        var tex = new Texture2D(n,n,TextureFormat.RGBA32,true);
        var data = new Color[n*n]; var rng = new System.Random(281+kind*91);
        for (int y=0;y<n;y++)
        for (int x=0;x<n;x++)
        {
            float u = x/(float)n, v = y/(float)n, grain = (float)rng.NextDouble();
            float mottled = (.5f+.5f*Mathf.Sin(2*Mathf.PI*(u*3+.22f*Mathf.Sin(v*2*Mathf.PI))))*
                (.5f+.5f*Mathf.Cos(v*4*Mathf.PI));
            float k;
            if (kind == 0)
            {
                // Broken brush strokes over ivory paint, fine flecks in the clear coat.
                float brush = Mathf.Repeat(34*v+u+.24f*Mathf.Sin(u*4*Mathf.PI),1);
                k = .91f + .04f*mottled + .045f*grain;
                if (brush<.15f && mottled<.28f) k-=.07f;
                if (grain>.985f) k=1;
            }
            else if (kind == 1)
            {
                float tread = Mathf.Abs(Mathf.Repeat(u*16+Mathf.Abs(v-.5f)*5,1)-.5f);
                float channels = Mathf.Abs(Mathf.Repeat(v*4,1)-.5f);
                float sipe = Mathf.Abs(Mathf.Repeat(u*48+Mathf.Abs(v-.5f)*15,1)-.5f);
                k = (tread<.09f || channels<.065f ? .36f : sipe<.065f ? .60f : .84f)+.12f*grain;
            }
            else if (kind == 2) k = .70f+.20f*grain+.10f*Mathf.Abs(Mathf.Sin(v*64*Mathf.PI));
            else
            {
                float prism = Mathf.Abs(Mathf.Sin(v*8*Mathf.PI)*Mathf.Sin(u*18*Mathf.PI));
                k = .63f+.29f*prism+.08f*grain;
            }
            data[y*n+x] = new Color(k,k,k,1);
        }
        tex.SetPixels(data); tex.Apply(true);
        tex.wrapMode=TextureWrapMode.Repeat; tex.anisoLevel=8;
        surfaceTextures.Add(tex); return tex;
    }
    void TextureMaterial(Material material,int kind)
    {
        var map=CarTexture(kind);
        material.SetTexture("_BaseMap",map);
        material.SetTexture("_MainTex",map);
    }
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
        mesh.vertices = vertices; mesh.triangles = triangles; mesh.RecalculateNormals();
        // Planar UVs per face, preserving the original smooth vertex normals.
        // This gives bevels, hood and side panels usable UVs instead of a
        // single texture sample over the entire procedural model.
        Vector3[] normals=mesh.normals;
        var pos=new Vector3[triangles.Length]; var normal=new Vector3[triangles.Length];
        var uv=new Vector2[triangles.Length]; var indices=new int[triangles.Length];
        for (int i=0;i<triangles.Length;i+=3)
        {
            Vector3 a=vertices[triangles[i]], b=vertices[triangles[i+1]], c=vertices[triangles[i+2]];
            Vector3 face=Vector3.Cross(b-a,c-a);
            float ax=Mathf.Abs(face.x), ay=Mathf.Abs(face.y), az=Mathf.Abs(face.z);
            for(int j=0;j<3;j++)
            {
                int k=i+j, index=triangles[k]; Vector3 p=vertices[index];
                pos[k]=p; normal[k]=normals[index]; indices[k]=k;
                uv[k]=ay>=ax && ay>=az ? new Vector2(p.x,p.z) :
                    ax>=az ? new Vector2(p.z,p.y) : new Vector2(p.x,p.y);
            }
        }
        mesh.Clear(); mesh.vertices=pos; mesh.normals=normal; mesh.uv=uv; mesh.triangles=indices;
        mesh.RecalculateBounds();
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
        const float w = .173f, back = .015f, split = 1.50f-PopupHingeZ, tip = .395f;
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
        Vector3 fl = new Vector3(-w,-.151f,.362f), fr = new Vector3(w,-.151f,.362f);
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
            new Vector3(.333f,.105f,.020f),dark,new Vector3(-PopupAngle,0,0));
        Box(internals,"Recessed rectangular lamp",LampFaceCenter+faceNormal*.026f,
            new Vector3(.290f,.079f,.016f),lens,new Vector3(-PopupAngle,0,0));
        internals.gameObject.SetActive(false);
        return internals;
    }
    // Lathe profile around the local X axle. Circumferential UVs follow
    // the tread accurately, unlike a flat cylinder's cap texture.
    void WheelLathe(Transform parent,string name,Vector2[] profile,Material mat)
    {
        const int sides=48;
        var v=new List<Vector3>(); var uv=new List<Vector2>(); var t=new List<int>();
        for(int k=0;k<profile.Length;k++)
        for(int j=0;j<=sides;j++)
        {
            float a=j*2*Mathf.PI/sides;
            v.Add(new Vector3(profile[k].x,Mathf.Cos(a)*profile[k].y,Mathf.Sin(a)*profile[k].y));
            uv.Add(new Vector2(j/(float)sides,Mathf.InverseLerp(-TireWidth*.5f,TireWidth*.5f,profile[k].x)));
            if(k==0 || j==0) continue;
            int i=(k-1)*(sides+1)+j-1;
            t.AddRange(new[]{i,i+1,i+sides+1,i+1,i+sides+2,i+sides+1});
        }
        var mesh=new Mesh{name=name};
        mesh.SetVertices(v); mesh.SetUVs(0,uv); mesh.SetTriangles(t,0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.RecalculateTangents();
        wheelMeshes.Add(mesh);
        var go=new GameObject(name);go.transform.SetParent(parent,false);
        go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;
    }
    static Vector2 P(float x,float r) => new Vector2(x,r);
    void BuildWheel(Transform wheel,float side)
    {
        float half=TireWidth*.5f;
        WheelLathe(wheel,"Rounded radial tire",new[]{
            P(-half,.191f),P(-half,.253f),P(-half+.007f,.283f),
            P(-half+.026f,TireRadius),P(half-.026f,TireRadius),P(half-.007f,.283f),
            P(half,.253f),P(half,.191f),P(-half,.191f)
        },rubber);
        // Open rim face with a dark recessed barrel, polished lip, eight
        // raised alloy spokes, separate center cap and four lug nuts.
        WheelLathe(wheel,"Recessed alloy barrel",new[]{
            P(-half+.022f,.14f),P(-half+.022f,.196f),P(half-.022f,.196f),P(half-.022f,.14f),P(-half+.022f,.14f)
        },wheelBarrel);
        WheelLathe(wheel,"Polished outer rim",new[]{
            P(-half-.003f,.174f),P(-half-.003f,.199f),P(-half+.015f,.204f),
            P(half-.015f,.204f),P(half+.003f,.199f),P(half+.003f,.174f),
            P(half-.017f,.174f),P(-half+.017f,.174f),P(-half-.003f,.174f)
        },rimLip);
        // Two thin raised molded bands on the sidewall; they rotate with
        // the tire and leave the visibly textured tread area exposed.
        foreach(float r in new[]{.228f,.272f})
        {
            float x=r>.25f ? half-.004f : half+.002f;
            WheelLathe(wheel,"Molded sidewall band",new[]{
                P(-x,r-.003f),P(-x-.001f,r+.002f),P(x+.001f,r+.002f),P(x,r-.003f),P(-x,r-.003f)
            },tireMark);
        }
        // The outboard spoke face sits below the rim edge.
        float face=side*(half-.006f);
        for(int j=0;j<8;j++)
        {
            float a=j*45f;
            Quaternion q=Quaternion.Euler(a,0,0);
            Vector3 pos=new Vector3(face,0,0)+q*Vector3.up*.113f;
            Box(wheel,"Alloy spoke",pos,new Vector3(.022f,.126f,.042f),metal,new Vector3(a,0,0));
        }
        // A dark brake disc behind the open spokes.
        WheelLathe(wheel,"Recessed brake disc",new[]{
            P(-.070f,.002f),P(-.070f,.155f),P(.070f,.155f),P(.070f,.002f),P(-.070f,.002f)
        },wheelBarrel);
        WheelLathe(wheel,"Center hub",new[]{
            P(-half,.002f),P(-half,.060f),P(half,.060f),P(half,.002f),P(-half,.002f)
        },metal);
        for(int j=0;j<4;j++)
        {
            float a=j*90f+45f;
            Vector3 pos=new Vector3(side*(half+.006f),0,0)+Quaternion.Euler(a,0,0)*Vector3.up*.039f;
            Box(wheel,"Lug nut",pos,new Vector3(.016f,.016f,.016f),rimLip,new Vector3(a,0,0));
        }
    }
    // The hatchback shell is sampled around each axle so the wheel opening
    // is part of the mesh, not a painted ring on top of a solid side wall.
    static readonly Vector4[] BodySections = {
        new Vector4(-1.78f,.73f,.29f,.73f), new Vector4(-1.57f,.81f,.26f,.79f),
        new Vector4(-.90f,.83f,.25f,.80f), new Vector4(.72f,.83f,.25f,.79f),
        new Vector4(1.50f,.79f,.27f,.75f), new Vector4(1.79f,.72f,.30f,.69f)
    };
    static Vector4 ShellAt(float z)
    {
        Vector4 section=BodySections[0];
        for(int i=1;i<BodySections.Length;i++)
        {
            Vector4 a=BodySections[i-1], b=BodySections[i];
            section=Vector4.Lerp(a,b,Mathf.InverseLerp(a.x,b.x,z));
            if(z<=b.x) break;
        }
        section.x=z;
        float d=Mathf.Abs(Mathf.Abs(z)-1.10f)*LengthScale;
        float flare=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.22f,.53f,d));
        section.y+=.055f*flare;
        return section;
    }
    void WheelCutShell()
    {
        var samples=new SortedSet<float>();
        foreach(var section in BodySections) samples.Add(section.x);
        for(int i=0;i<=128;i++) samples.Add(Mathf.Lerp(-1.78f,1.79f,i/128f));
        foreach(float axle in new[]{-1.10f,1.10f})
        {
            samples.Add(axle-ArchRadius/LengthScale);
            samples.Add(axle+ArchRadius/LengthScale);
            samples.Add(axle-(ArchRadius+.024f)/LengthScale);
            samples.Add(axle+(ArchRadius+.024f)/LengthScale);
        }
        var sections=new List<Vector4>();
        foreach(float z in samples)
        {
            Vector4 section=ShellAt(z);
            float d=Mathf.Abs(Mathf.Abs(z)-1.10f)*LengthScale;
            float opening=d<=ArchRadius
                ? ArchCenter+Mathf.Sqrt(Mathf.Max(0,ArchRadius*ArchRadius-d*d))
                : Mathf.Lerp(ArchCenter,section.z,Mathf.InverseLerp(ArchRadius,ArchRadius+.024f,d));
            section.z=Mathf.Min(section.w-.035f,Mathf.Max(section.z,opening));
            sections.Add(section);
        }
        Hull(exterior,"Wheel-cut beveled body shell",sections.ToArray(),paint);
    }
    void Arch(float side,float z)
    {
        const int segments=24;
        // Three cross-section points give the fender a painted rounded lip
        // and a dark inner return facing the tire. All remain on the body.
        for(int strip=0;strip<2;strip++)
        {
            var v=new List<Vector3>(); var t=new List<int>();
            for(int j=0;j<=segments;j++)
            {
                float a=Mathf.PI*j/segments;
                for(int k=0;k<2;k++)
                {
                    int band=strip+k;
                    float r=band==0 ? ArchRadius-.006f : band==1 ? ArchRadius+.004f : ArchRadius+.023f;
                    float along=z+Mathf.Cos(a)*r/LengthScale;
                    Vector4 shell=ShellAt(along);
                    float x=shell.y+(band==1 ? .008f : band==0 ? -.025f : -.006f);
                    float y=Mathf.Min(shell.w-.012f,ArchCenter+Mathf.Sin(a)*r);
                    v.Add(new Vector3(side*x,y,along));
                }
                if(j>0)
                {
                    int n=(j-1)*2;
                    if(side>0) t.AddRange(new[]{n,n+2,n+1,n+1,n+2,n+3});
                    else t.AddRange(new[]{n,n+1,n+2,n+1,n+3,n+2});
                }
            }
            MeshPart(exterior,strip==0 ? "Inner wheel arch return" : "Rounded painted fender",v.ToArray(),t.ToArray(),strip==0 ? dark : paint);
        }
    }
    void BuildWheelWell(float side,float z)
    {
        // Independent dark tubs close the view across the car without
        // joining the outer painted arch to the rotating tire.
        const int segments=24;
        var v=new List<Vector3>(); var t=new List<int>();
        const float innerX=.45f, outerX=.85f;
        const float linerRadius=.397f;
        for(int j=0;j<=segments;j++)
        {
            float a=Mathf.PI*j/segments;
            float y=ArchCenter+Mathf.Sin(a)*linerRadius;
            float along=z+Mathf.Cos(a)*linerRadius/LengthScale;
            v.Add(new Vector3(side*innerX,y,along));
            v.Add(new Vector3(side*outerX,y,along));
            if(j>0)
            {
                int q=(j-1)*2;
                // Both faces remain dark from inside and outside the well.
                t.AddRange(new[]{q,q+1,q+2,q+1,q+3,q+2});
            }
        }
        int count=v.Count, faceCount=t.Count;
        v.AddRange(v.ToArray());
        for(int i=0;i<faceCount;i+=3) t.AddRange(new[]{t[i+2]+count,t[i+1]+count,t[i]+count});
        MeshPart(exterior,"Curved inner wheel well",v.ToArray(),t.ToArray(),dark);
        Box(exterior,"Wheel well back panel",new Vector3(side*.43f,.39f,z),
            new Vector3(.06f,.48f,.89f),dark);
    }
    // One continuous, round-wire helix shared by all four coil-overs.
    // Its length follows the wheel travel, without adding any physics colliders.
    const float CoilNominalLength=.25f;
    Mesh BuildCoilMesh()
    {
        const int rings=96, sides=8;
        const float turns=5.5f, radius=.050f, wire=.009f;
        var vertices=new List<Vector3>(); var triangles=new List<int>();
        for(int i=0;i<=rings;i++)
        {
            float t=(float)i/rings, a=t*turns*2*Mathf.PI;
            Vector3 radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            Vector3 tangent=new Vector3(-Mathf.Sin(a)*radius*turns*2*Mathf.PI,
                CoilNominalLength,Mathf.Cos(a)*radius*turns*2*Mathf.PI).normalized;
            Vector3 cross=Vector3.Cross(tangent,radial).normalized;
            Vector3 center=radial*radius+Vector3.up*(t*CoilNominalLength);
            for(int j=0;j<sides;j++)
            {
                float b=j*2*Mathf.PI/sides;
                vertices.Add(center+wire*(radial*Mathf.Cos(b)+cross*Mathf.Sin(b)));
                if(i==0) continue;
                int p=(i-1)*sides+j,q=(i-1)*sides+(j+1)%sides;
                triangles.AddRange(new[]{p,q,p+sides,q,q+sides,p+sides});
            }
        }
        Mesh mesh=new Mesh{name="Coil-over helical spring"};
        mesh.SetVertices(vertices); mesh.SetTriangles(triangles,0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        return mesh;
    }

    Transform SuspensionCylinder(Transform parent,string name,Material material)
    {
        GameObject go=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name=name; go.transform.SetParent(parent,false);
        go.GetComponent<MeshRenderer>().sharedMaterial=material;
        var collider=go.GetComponent<Collider>(); collider.enabled=false; Destroy(collider);
        return go.transform;
    }

    void BuildSuspension(int i)
    {
        var part=new SuspensionVisual();
        part.root=Group("Coil-over suspension",body);
        part.spring=Group("Helical spring",part.root);
        part.spring.gameObject.AddComponent<MeshFilter>().sharedMesh=coilMesh;
        part.spring.gameObject.AddComponent<MeshRenderer>().sharedMaterial=coilMaterial;
        part.damper=SuspensionCylinder(part.root,"Shock absorber body",wheelBarrel);
        part.rod=SuspensionCylinder(part.root,"Polished damper rod",rimLip);
        part.lowerSeat=SuspensionCylinder(part.root,"Lower spring seat",metal);
        part.upperSeat=SuspensionCylinder(part.root,"Upper spring seat",metal);
        suspension[i]=part;
        UpdateSuspensionVisual(i);
    }

    static void SizeCylinder(Transform cylinder,float y,float diameter,float length)
    {
        cylinder.localPosition=new Vector3(0,y,0);
        cylinder.localScale=new Vector3(diameter,length*.5f,diameter);
    }

    void UpdateSuspensionVisual(int i)
    {
        var part=suspension[i];
        if(part==null || !mounts[i]) return;
        Vector3 wheel=mounts[i].localPosition;
        float side=Mathf.Sign(wheel.x);
        // Sits inboard of the rotating tire and follows the moving hub,
        // with the top bolted to the sprung chassis.
        Vector3 lower=new Vector3(side*.54f,wheel.y+.095f,wheel.z);
        Vector3 upper=new Vector3(side*.48f,.665f,wheel.z);
        Vector3 axis=upper-lower;
        float span=axis.magnitude;
        part.root.localPosition=lower;
        part.root.localRotation=Quaternion.FromToRotation(Vector3.up,axis/span);
        float coilLength=Mathf.Max(.10f,span-.050f);
        part.spring.localPosition=Vector3.up*.025f;
        part.spring.localScale=new Vector3(1,coilLength/CoilNominalLength,1);
        SizeCylinder(part.lowerSeat,.015f,.13f,.025f);
        SizeCylinder(part.upperSeat,span-.015f,.13f,.025f);
        float damperLength=Mathf.Min(.18f,span*.75f);
        SizeCylinder(part.damper,damperLength*.5f,.058f,damperLength);
        SizeCylinder(part.rod,(damperLength+span)*.5f,.027f,span-damperLength+.01f);
    }

    public void Build(Transform bodyRoot)
    {
        body=bodyRoot; exterior=Group("Exterior",body); cabin=Group("Cabin",exterior);
        // Body styling and visual tire width change independently of the
        // suspension mounts, collision footprint and driving physics.
        exterior.localScale = new Vector3(1,1,LengthScale);
        exterior.localPosition=Vector3.down*BodyDrop;
        paint=Mat(new Color(.89f,.87f,.81f),.47f); paint.SetFloat("_Metallic",.13f);
        litShader=paint.shader;
        enamelShader=Resources.Load<Shader>("TougeEnamel");
        dark=Mat(new Color(.025f,.032f,.04f),.28f);
        rubber=Mat(new Color(.085f,.09f,.095f),.18f);
        glass=Mat(new Color(.075f,.105f,.125f),.76f);
        metal=Mat(new Color(.57f,.59f,.58f),.57f);
        wheelBarrel=Mat(new Color(.055f,.060f,.065f),.28f);
        rimLip=Mat(new Color(.76f,.77f,.75f),.72f);
        rimLip.SetFloat("_Metallic",.30f);
        tireMark=Mat(new Color(.115f,.12f,.125f),.19f);
        coilMaterial=Mat(new Color(.59f,.16f,.055f),.48f);
        coilMaterial.SetFloat("_Metallic",.22f);
        coilMesh=BuildCoilMesh();
        red=Mat(new Color(.32f,.012f,.008f),.55f);
        brakeLens=Mat(new Color(.65f,.018f,.008f),.7f);
        brakeLens.EnableKeyword("_EMISSION");
        lens=Mat(new Color(1,.88f,.60f),.7f);
        lens.EnableKeyword("_EMISSION");
        TextureMaterial(paint,0); TextureMaterial(rubber,1); TextureMaterial(metal,2);
        TextureMaterial(brakeLens,3); TextureMaterial(lens,3);
        WheelCutShell();
        Box(exterior,"Black inner chassis",new Vector3(0,.36f,0),new Vector3(.88f,.25f,3.30f),dark);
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
            Box(exterior,"Lower sill",new Vector3(side*.81f,.37f,0),new Vector3(.055f,.10f,1.30f),dark);
            Box(exterior,"Side molding",new Vector3(side*.837f,.56f,0),new Vector3(.025f,.065f,1.30f),dark);
            Box(exterior,"Door handle",new Vector3(side*.79f,.77f,-.55f),new Vector3(.04f,.035f,.20f),metal);
            Box(exterior,"Mirror",new Vector3(side*.78f,.88f,.58f),new Vector3(.14f,.10f,.17f),dark);
            Box(exterior,"Tail lamp surround",new Vector3(side*.48f,.61f,-1.80f),new Vector3(.47f,.18f,.045f),dark);
            for (int segment=0;segment<3;segment++)
                Box(exterior,"Rear light segment",new Vector3(side*(.33f+segment*.145f),.62f,-1.829f),
                    new Vector3(.125f,.115f,.025f),brakeLens);
            Box(exterior,"Rear reflector",new Vector3(side*.57f,.37f,-1.855f),new Vector3(.18f,.045f,.018f),red);
            Arch(side,1.10f); Arch(side,-1.10f);
            BuildWheelWell(side,1.10f); BuildWheelWell(side,-1.10f);
        }
        Box(exterior,"Rear light panel",new Vector3(0,.61f,-1.795f),new Vector3(.47f,.17f,.035f),dark);
        Box(exterior,"Rear plate",new Vector3(0,.48f,-1.858f),new Vector3(.34f,.10f,.018f),metal);
        foreach (float z in new[] {-1.80f,1.80f})
            Box(exterior,"Bumper",new Vector3(0,.38f,z),new Vector3(1.48f,.15f,.10f),dark);
        Box(exterior,"Grille",new Vector3(0,.60f,1.79f),new Vector3(.63f,.13f,.045f),dark);
        for (int i=0;i<4;i++)
        {
            float x=i%2==0 ? -.75f : .75f, z=i<2 ? VisualAxleHalf : -VisualAxleHalf;
            mounts[i]=Group("Wheel mount",body); mounts[i].localPosition=new Vector3(x,TireRadius,z);
            wheels[i]=Group("Wheel rotation",mounts[i]);
            BuildWheel(wheels[i],x<0 ? -1 : 1);
            BuildSuspension(i);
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
            go.transform.localPosition=LampFaceCenter + Quaternion.Euler(-PopupAngle,0,0)*Vector3.forward*.048f;
            go.transform.localRotation=Quaternion.Euler(BeamPitch,i==0 ? -7.5f : 7.5f,0);
            lamps[i]=go.AddComponent<Light>(); lamps[i].type=LightType.Spot;
            lamps[i].color=new Color(1,.90f,.74f); lamps[i].range=65; lamps[i].spotAngle=80;
            lamps[i].innerSpotAngle=36; lamps[i].intensity=110; lamps[i].shadows=LightShadows.Soft;
        }
        for (int i=0;i<2;i++) { smoke[i]=MakeSmoke(i==0 ? -.75f : .75f); trails[i]=MakeTrail(); }
        squealShape=RaceBannerArt.BuildSquealPuffs();
        // At most four overlapping plumes (2.1 s lifetime, 0.7 s cooldown).
        squealBuffer=new ParticleSystem.Particle[squealShape.Length*4];
        squealSmoke=MakeSmoke(0,true);
        BuildContactShadow();
        BuildDriftLightTrails();
    }
    // Original arcade-style light persistence. The streams follow the
    // actual animated rear lamp positions, not the road or steering angle.
    void BuildDriftLightTrails()
    {
        var shader=Resources.Load<Shader>("TougeDriftLightTrail");
        if(!shader || !shader.isSupported) return;
        driftLightMaterial=new Material(shader);
        driftLightMaterial.SetFloat("_Intensity",0);
        for(int i=0;i<2;i++)
        {
            var anchor=Group("Rear lamp light stream",exterior);
            anchor.localPosition=new Vector3(i==0 ? -.475f : .475f,.62f,-1.855f);
            var trail=anchor.gameObject.AddComponent<TrailRenderer>();
            trail.sharedMaterial=driftLightMaterial;
            trail.emitting=false; trail.autodestruct=false;
            trail.time=.38f; trail.minVertexDistance=.06f;
            trail.numCornerVertices=3; trail.numCapVertices=2;
            trail.alignment=LineAlignment.View;
            trail.textureMode=LineTextureMode.Stretch;
            trail.shadowCastingMode=ShadowCastingMode.Off; trail.receiveShadows=false;
            trail.widthMultiplier=.115f;
            trail.widthCurve=new AnimationCurve(new Keyframe(0,1),new Keyframe(.35f,.86f),new Keyframe(1,0));
            var gradient=new Gradient();
            gradient.SetKeys(
                new[]{new GradientColorKey(new Color(1,.19f,.075f),0),
                      new GradientColorKey(new Color(1,.045f,.018f),.35f),
                      new GradientColorKey(new Color(.70f,.008f,.004f),1)},
                new[]{new GradientAlphaKey(.92f,0),new GradientAlphaKey(.68f,.30f),
                      new GradientAlphaKey(.24f,.72f),new GradientAlphaKey(0,1)});
            trail.colorGradient=gradient;
            driftLightTrails[i]=trail;
        }
    }
    void UpdateDriftLightTrails()
    {
        if(!driftLightMaterial) return;
        bool forward=drive && !drive.ReverseGear &&
            (drive.IsDrifting || Vector3.Dot(drive.WorldVelocity,transform.forward)>0);
        bool visible=forward && !bumperView;
        bool drift=visible && drive.IsDrifting;
        // Smoothly grow the glow rather than switching on at one speed.
        // The existing additive shader scales the entire ribbon, including
        // already emitted points, so both fading in and out are continuous.
        float speedGlow=visible ? Mathf.SmoothStep(0,1,
            Mathf.InverseLerp(LightTrailStartSpeed,LightTrailFullSpeed,drive.Speed)) : 0;
        float target=drift ? 1 : speedGlow;
        lightTrailStrength=Mathf.Lerp(lightTrailStrength,target,
            1-Mathf.Exp(-(drift ? 12f : 5f)*Time.deltaTime));
        if(!visible) lightTrailStrength=0;
        driftLightMaterial.SetFloat("_Intensity",2.5f*lightTrailStrength);
        bool emit=visible && lightTrailStrength>.008f;
        foreach(var trail in driftLightTrails)
        {
            if(!trail) continue;
            if(emit && !trail.emitting) trail.Clear();
            trail.emitting=emit;
            trail.widthMultiplier=Mathf.Lerp(.055f,.115f,lightTrailStrength);
        }
    }
    void BuildContactShadow()
    {
        var shader=Resources.Load<Shader>("TougeContactShadow");
        if(!shader || !shader.isSupported) return;
        contactMaterial=new Material(shader);
        contactShadow=Group("Soft ground contact shadow",transform);
        contactMesh=new Mesh {name="Contact shadow quad"};
        contactMesh.vertices=new[]{new Vector3(-1,0,-1),new Vector3(-1,0,1),new Vector3(1,0,1),new Vector3(1,0,-1)};
        contactMesh.uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right};
        contactMesh.triangles=new[]{0,1,2,0,2,3};
        contactMesh.RecalculateBounds();
        contactShadow.gameObject.AddComponent<MeshFilter>().sharedMesh=contactMesh;
        var renderer=contactShadow.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=contactMaterial;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        renderer.receiveShadows=false;
        contactShadow.localScale=new Vector3(1.12f,1,2.06f);
        contactShadow.gameObject.SetActive(false);
    }
    void UpdateContactShadow()
    {
        if(!contactShadow) return;
        Vector3 origin=transform.position+Vector3.up;
        int count=Physics.RaycastNonAlloc(origin,Vector3.down,groundHits,2.4f,~0,QueryTriggerInteraction.Ignore);
        float nearest=float.MaxValue; RaycastHit best=default;
        for(int i=0;i<count;i++)
        {
            var h=groundHits[i];
            if(!h.collider || drive.OwnsCollider(h.collider) || h.normal.y<.55f || h.distance>=nearest) continue;
            nearest=h.distance; best=h;
        }
        bool visible=nearest<1.85f;
        contactShadow.gameObject.SetActive(visible);
        if(!visible) return;
        Vector3 forward=Vector3.ProjectOnPlane(transform.forward,best.normal).normalized;
        contactShadow.SetPositionAndRotation(best.point+best.normal*.025f,Quaternion.LookRotation(forward,best.normal));
        contactMaterial.SetFloat("_Opacity",.38f*(1-Mathf.InverseLerp(1.25f,1.85f,nearest)));
    }
    ParticleSystem MakeSmoke(float x,bool lettering=false)
    {
        var go=new GameObject(lettering ? "Tire squeal smoke" : "Billowing rear tire smoke");
        go.transform.SetParent(transform,false);
        go.transform.localPosition=new Vector3(x,.13f,-VisualAxleHalf);
        var ps=go.AddComponent<ParticleSystem>();
        ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        var main=ps.main;
        main.loop=true; main.duration=2.4f; main.maxParticles=lettering ? squealBuffer.Length : 250;
        main.startLifetime=new ParticleSystem.MinMaxCurve(1.35f,2.10f);
        main.startSpeed=new ParticleSystem.MinMaxCurve(.55f,1.35f);
        main.startSize=new ParticleSystem.MinMaxCurve(.38f,.68f);
        main.startRotation=new ParticleSystem.MinMaxCurve(0,2*Mathf.PI);
        main.startColor=new ParticleSystem.MinMaxGradient(new Color(.53f,.55f,.58f,.42f),new Color(.78f,.79f,.80f,.53f));
        main.gravityModifier=-.025f;
        main.simulationSpace=ParticleSystemSimulationSpace.World;
        var shape=ps.shape;
        shape.shapeType=ParticleSystemShapeType.Cone;shape.angle=28;shape.radius=.11f;
        shape.enabled=!lettering;
        go.transform.localRotation=Quaternion.Euler(-22,180,0);
        var renderer=ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial=TougeWeather.ParticleMaterial();
        renderer.renderMode=ParticleSystemRenderMode.Billboard;
        renderer.alignment=ParticleSystemRenderSpace.View;
        renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        var emission=ps.emission;emission.rateOverTime=0;emission.rateOverDistance=0;
        var size=ps.sizeOverLifetime;size.enabled=true;
        size.size=new ParticleSystem.MinMaxCurve(1,new AnimationCurve(
            new Keyframe(0,.75f),new Keyframe(.20f,1.35f),new Keyframe(.60f,2.1f),new Keyframe(1,2.7f)));
        var fade=ps.colorOverLifetime;fade.enabled=true;
        var gradient=new Gradient();
        gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
            new[]{new GradientAlphaKey(lettering ? 0 : .10f,0),new GradientAlphaKey(.80f,lettering ? .075f : .13f),
                  new GradientAlphaKey(.58f,.45f),new GradientAlphaKey(0,1)});
        fade.color=gradient;
        var turbulence=ps.noise; turbulence.enabled=true;
        turbulence.strength=.24f;turbulence.frequency=.58f;turbulence.scrollSpeed=.20f;
        turbulence.damping=true;turbulence.quality=ParticleSystemNoiseQuality.Medium;
        var rotate=ps.rotationOverLifetime;rotate.enabled=true;
        rotate.z=new ParticleSystem.MinMaxCurve(-.45f,.45f);
        if(lettering)
        {
            emission.enabled=false;
            main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
            // Let the strokes form before eddies break them up. Air drag
            // sheds the car's initial momentum, leaving smoke in its wake.
            turbulence.strength=new ParticleSystem.MinMaxCurve(.24f,new AnimationCurve(
                new Keyframe(0,.08f),new Keyframe(.16f,.24f),new Keyframe(.46f,1)));
            var resistance=ps.limitVelocityOverLifetime;
            resistance.enabled=true; resistance.limit=100; resistance.drag=1.8f;
        }
        ps.Play();return ps;
    }

    public void SetView(int mode)
    {
        bool hideCar = mode == 1;
        bumperView=hideCar;
        foreach(var trail in driftLightTrails) if(trail) { trail.emitting=false; trail.Clear(); }
        if (exterior) foreach (var r in exterior.GetComponentsInChildren<Renderer>(true)) r.enabled=!hideCar;
        foreach (var m in mounts) if (m) m.gameObject.SetActive(!hideCar);
        foreach(var part in suspension) if(part!=null && part.root) part.root.gameObject.SetActive(!hideCar);
    }
    // Use the same contact samples that establish the body support plane.
    // Keeping the wheel travel in the tilted body frame avoids applying
    // the slope twice or using contradictory short raycasts at the edge.
    public void UpdateWheelSuspension(float dt)
    {
        if(!body || !drive) return;
        for(int i=0;i<4;i++)
        {
            if(!mounts[i]) continue;
            Vector3 p=mounts[i].localPosition;
            float target=WheelDroop;
            if(drive.TryGetWheelGround(i,out Vector3 point))
                target=Mathf.Clamp(body.InverseTransformPoint(point).y+TireRadius,WheelDroop,WheelBump);
            p.y=Mathf.Clamp(Mathf.Lerp(p.y,target,1-Mathf.Exp(-23*dt)),WheelDroop,WheelBump);
            mounts[i].localPosition=p;
            UpdateSuspensionVisual(i);
        }
        UpdateContactShadow();
    }
    void Update()
    {
        if (!drive || !body) return;
        if (Input.GetKeyDown(KeyCode.H)) lightsOn=!lightsOn;
        brakeLens.SetColor("_EmissionColor",new Color(1,.018f,.005f) *
            (drive.BrakeLightsOn ? 3.5f : drive.IsDrifting ? 1.25f : lightsOn ? .32f : .035f));
        lens.SetColor("_EmissionColor",lightsOn ? new Color(1,.91f,.75f)*.75f : Color.black);
        lens.color=lightsOn ? new Color(1,.88f,.60f) : new Color(.18f,.18f,.16f);
        lampAngle=Mathf.MoveTowards(lampAngle,lightsOn ? PopupAngle : 0,Time.deltaTime*120);
        for (int i=0;i<2;i++)
        {
            pods[i].localRotation=Quaternion.Euler(lampAngle,0,0);
            bool emerged = Mathf.Abs(lampAngle)>1.5f;
            if (popupInternals[i].gameObject.activeSelf != emerged) popupInternals[i].gameObject.SetActive(emerged);
            lamps[i].transform.localRotation=Quaternion.Euler(-lampAngle,0,0) * Quaternion.Euler(BeamPitch,i==0 ? -7.5f : 7.5f,0);
            lamps[i].enabled=lightsOn;
        }
        float forward=Vector3.Dot(drive.WorldVelocity,transform.forward);
        for (int i=0;i<4;i++)
        {
            float rollingSpeed = i < 2 ? forward : drive.RearTreadSpeed;
            wheels[i].Rotate(rollingSpeed/TireRadius*Mathf.Rad2Deg*Time.deltaTime,0,0,Space.Self);
        }
    }

    public void ClearSmoke()
    {
        foreach(var ps in smoke) if(ps) ps.Clear();
        if(squealSmoke) squealSmoke.Clear();
        plumeVolume=nextSqueal=0;
    }

    void UpdateTireSmoke()
    {
        float slide=drive.Grounded && drive.Speed>2.5f
            ? Mathf.Max(drive.Handbrake,Mathf.InverseLerp(6,25,Mathf.Abs(drive.DriftAngle))) : 0;
        slide=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.13f,1,slide));
        float burn=drive.Wheelspin*Mathf.InverseLerp(55,95,Mathf.Abs(drive.DriftAngle));
        float perSecond=slide*(28+22*slide+18*burn), perMetre=slide*1.7f;
        int source=-1;
        float nearest=float.PositiveInfinity;
        for(int i=0;i<2;i++)
        {
            var ps=smoke[i];
            var wheel=mounts[i+2];
            if(!ps || !wheel) continue;
            Vector3 origin=wheel.position-body.up*(TireRadius*.68f);
            ps.transform.SetPositionAndRotation(origin,body.rotation*Quaternion.Euler(-22,180,0));
            bool skidding=slide>0 && drive.TryGetWheelGround(i+2,out Vector3 ground) &&
                (wheel.position-ground).sqrMagnitude<.50f*.50f;
            var emission=ps.emission;
            emission.rateOverTime=skidding ? perSecond : 0;
            emission.rateOverDistance=skidding ? perMetre : 0;
            if(!skidding || !inkEnabled || !smokeCamera) continue;
            // Use the visible side of the car for a single readable plume.
            float distance=(smokeCamera.position-origin).sqrMagnitude;
            if(distance<nearest) { source=i; nearest=distance; }
        }
        // Integrate the same rates used by the tires. A steering input on
        // its own cannot produce lettering. Live puffs expire independently.
        if(source<0) { plumeVolume=0; return; }
        plumeVolume+=(perSecond+perMetre*drive.Speed)*Time.deltaTime;
        if(plumeVolume<1 || Time.time<nextSqueal) return;
        EmitSquealSmoke(source,slide);
        plumeVolume=0;
        nextSqueal=Time.time+.7f;
    }

    void EmitSquealSmoke(int source,float slide)
    {
        int count=squealSmoke.GetParticles(squealBuffer);
        if(count+squealShape.Length>squealBuffer.Length) return;
        // Choose a readable plane only at birth. The particles are free in
        // world space even when the car rotates or the camera orbits.
        Vector3 right=Vector3.ProjectOnPlane(smokeCamera.right,Vector3.up).normalized;
        Vector3 outward=body.right*(source==0 ? -1 : 1);
        Vector3 origin=smoke[source].transform.position+outward*.12f;
        Vector3 travel=Vector3.ProjectOnPlane(drive.WorldVelocity,drive.GroundNormal);
        Vector3 wake=travel*.84f+outward*.88f+Vector3.up*.58f;
        float opacity=Mathf.Lerp(.45f,1,slide);
        float Random01() => (float)smokeRandom.NextDouble();
        foreach(Vector2 sample in squealShape)
        {
            Vector3 offset=right*sample.x+Vector3.up*sample.y;
            float lifetime=Mathf.Lerp(1.35f,2.1f,Random01());
            Vector3 flutter=new Vector3(Random01()-.5f,Random01()-.5f,Random01()-.5f);
            squealBuffer[count++]=new ParticleSystem.Particle {
                position=origin+offset*.51f,
                velocity=wake+offset*2.45f+flutter*.073f,
                startLifetime=lifetime, remainingLifetime=lifetime,
                randomSeed=(uint)smokeRandom.Next(1,int.MaxValue),
                rotation=360*Random01(), startSize=Mathf.Lerp(.032f,.046f,Random01()),
                startColor=new Color(.87f,.90f,.93f,opacity*Mathf.Lerp(.55f,.82f,Random01()))
            };
        }
        squealSmoke.SetParticles(squealBuffer,count);
    }

    // Presentation only: the physical steering stays entirely under A/D.
    // Aim the visible front axle toward the travel vector during a slide.
    // This also swings the wheels smoothly across center during a drift transfer.
    void UpdateVisualSteering()
    {
        if (!body || !drive) return;
        float gripAngle=drive.Steering*Mathf.Lerp(48,24,Mathf.Clamp01(drive.Speed/30));
        float slideBlend=!drive.ReverseGear && drive.Speed>2.5f
            ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.55f,drive.DriftIntensity)) : 0;
        Vector3 localTravel=body.InverseTransformDirection(drive.WorldVelocity);
        // Fade through center instead of flipping the front axle from lock
        // to lock when the signed travel angle wraps through 180 degrees.
        float slip=localTravel.sqrMagnitude>.01f
            ? Mathf.Atan2(localTravel.x,Mathf.Max(.35f*drive.Speed,localTravel.z))*Mathf.Rad2Deg : 0;
        float maxCountersteer=Mathf.Lerp(43,34,Mathf.InverseLerp(5,30,drive.Speed));
        float driftAngle=Mathf.Clamp(slip*.96f,-maxCountersteer,maxCountersteer);
        float target=Mathf.Lerp(gripAngle,driftAngle,slideBlend);
        visualFrontSteer=Mathf.Lerp(visualFrontSteer,target,1-Mathf.Exp(-18*Time.deltaTime));
        for(int i=0;i<2;i++)
            if(mounts[i]) mounts[i].localRotation=Quaternion.Euler(0,visualFrontSteer,0);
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
        if (!drive) return;
        UpdateVisualSteering();
        UpdateDriftLightTrails();
        if(trails[0]==null) return;
        bool sliding=drive.Speed>2.5f && (drive.Handbrake>.15f || Mathf.Abs(drive.DriftAngle)>7);
        UpdateTireSmoke();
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
            Vector3 side=Vector3.Cross(points[i].normal,tangent).normalized*(TireWidth*.5f);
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
        foreach(var tex in surfaceTextures) if(tex) Destroy(tex);
        foreach(var mesh in wheelMeshes) if(mesh) Destroy(mesh);
        if(wheelBarrel) Destroy(wheelBarrel);
        if(rimLip) Destroy(rimLip);
        if(tireMark) Destroy(tireMark);
        if(coilMesh) Destroy(coilMesh);
        if(coilMaterial) Destroy(coilMaterial);
        if(contactMesh) Destroy(contactMesh);
        if(contactMaterial) Destroy(contactMaterial);
        if(driftLightMaterial) Destroy(driftLightMaterial);
    }
}
