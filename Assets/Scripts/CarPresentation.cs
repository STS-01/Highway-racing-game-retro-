using UnityEngine;

public sealed class CarPresentation : MonoBehaviour
{
    public DriveController drive;
    Transform exterior, cockpit, steeringWheel;
    readonly Transform[] mounts = new Transform[4], wheels = new Transform[4], pods = new Transform[2];
    readonly Light[] lamps = new Light[2];
    readonly ParticleSystem[] smoke = new ParticleSystem[2];
    readonly Transform[] marks = new Transform[360];
    readonly float[] expires = new float[360];
    Material paint, dark, glass, metal, red, lens;
    Transform body;
    float lampAngle, skidClock;
    bool lightsOn = true;
    public bool LightsOn => lightsOn;
    int markIndex;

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
    void TirePart(Transform parent, float radius, float width, Material mat, float offset)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(offset, 0, 0);
        go.transform.localRotation = Quaternion.Euler(0, 0, 90);
        go.transform.localScale = new Vector3(radius * 2, width / 2, radius * 2);
        go.GetComponent<Renderer>().sharedMaterial = mat; Destroy(go.GetComponent<Collider>());
    }
    void Ring(Transform parent, float radius, float tube, Material mat)
    {
        var verts = new Vector3[32 * 8]; var tris = new int[32 * 8 * 6];
        for (int i = 0; i < 32; i++)
        for (int j = 0; j < 8; j++)
        {
            float a = i * Mathf.PI * 2 / 32, b = j * Mathf.PI * 2 / 8;
            verts[i * 8 + j] = new Vector3((radius + tube * Mathf.Cos(b)) * Mathf.Cos(a),
                (radius + tube * Mathf.Cos(b)) * Mathf.Sin(a), tube * Mathf.Sin(b));
            int k = (i * 8 + j) * 6, p = i * 8 + j, q = ((i + 1) % 32) * 8 + j;
            int r = i * 8 + (j + 1) % 8, s = ((i + 1) % 32) * 8 + (j + 1) % 8;
            tris[k] = p; tris[k+1] = q; tris[k+2] = r; tris[k+3] = r; tris[k+4] = q; tris[k+5] = s;
        }
        var mesh = new Mesh(); mesh.vertices = verts; mesh.triangles = tris; mesh.RecalculateNormals();
        var go = new GameObject("Steering rim"); go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }
    public void Build(Transform bodyRoot)
    {
        body = bodyRoot;
        exterior = Group("Exterior", body);
        cockpit = Group("Cockpit", body);
        paint = Mat(new Color(.88f,.85f,.75f), .72f);
        dark = Mat(new Color(.025f,.032f,.04f), .25f);
        glass = Mat(new Color(.045f,.10f,.14f), .85f);
        metal = Mat(new Color(.49f,.51f,.50f), .65f);
        red = Mat(new Color(.72f,.025f,.018f), .5f);
        lens = Mat(new Color(1,.88f,.60f), .7f);
        lens.EnableKeyword("_EMISSION"); lens.SetColor("_EmissionColor", new Color(1,.78f,.42f) * 2);
        Box(exterior,"Lower body",new Vector3(0,.48f,0),new Vector3(1.78f,.48f,3.72f),paint);
        Box(exterior,"Hood",new Vector3(0,.78f,1.28f),new Vector3(1.70f,.18f,1.02f),paint);
        Box(exterior,"Hatch",new Vector3(0,.78f,-1.48f),new Vector3(1.68f,.18f,.72f),paint);
        Box(exterior,"Roof",new Vector3(0,1.36f,-.18f),new Vector3(1.38f,.07f,1.08f),paint);
        Box(exterior,"Windshield",new Vector3(0,1.10f,.64f),new Vector3(1.34f,.055f,.73f),glass,new Vector3(42,0,0));
        Box(exterior,"Rear glass",new Vector3(0,1.08f,-1.00f),new Vector3(1.34f,.055f,.83f),glass,new Vector3(-37,0,0));
        foreach (float side in new[] { -1f, 1f })
        {
            Box(exterior,"Side glass",new Vector3(side*.715f,1.10f,-.18f),new Vector3(.035f,.43f,1.12f),glass);
            Box(exterior,"Pillar",new Vector3(side*.73f,1.09f,-.35f),new Vector3(.05f,.45f,.07f),paint);
            Box(exterior,"Rub strip",new Vector3(side*.89f,.52f,0),new Vector3(.04f,.1f,2.5f),dark);
            Box(exterior,"Mirror",new Vector3(side*.94f,.91f,.66f),new Vector3(.20f,.13f,.20f),dark);
            Box(exterior,"Tail lamp",new Vector3(side*.56f,.62f,-1.88f),new Vector3(.51f,.18f,.04f),red);
        }
        foreach (float z in new[] { -1.91f, 1.91f })
            Box(exterior,"Bumper",new Vector3(0,.32f,z),new Vector3(1.78f,.16f,.13f),dark);
        Box(exterior,"Grille",new Vector3(0,.60f,1.88f),new Vector3(.75f,.19f,.06f),dark);
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -.90f : .90f, z = i < 2 ? 1.22f : -1.22f;
            mounts[i] = Group("Wheel mount", transform); mounts[i].localPosition = new Vector3(x,.39f,z);
            wheels[i] = Group("Wheel rotation", mounts[i]);
            TirePart(wheels[i],.39f,.24f,dark,0);
            TirePart(wheels[i],.23f,.25f,metal,0);
            TirePart(wheels[i],.075f,.265f,dark,0);
        }
        for (int i = 0; i < 2; i++)
        {
            pods[i] = Group("Popup headlight", exterior);
            pods[i].localPosition = new Vector3(i == 0 ? -.55f : .55f,.81f,1.64f);
            Box(pods[i],"Housing",new Vector3(0,.025f,.02f),new Vector3(.48f,.11f,.34f),dark);
            Box(pods[i],"Lens",new Vector3(0,.085f,.05f),new Vector3(.38f,.055f,.20f),lens);
            var go = new GameObject("Headlight"); go.transform.SetParent(pods[i],false);
            go.transform.localPosition = new Vector3(0,.12f,.18f);
            go.transform.localRotation = Quaternion.Euler(48,0,0);
            lamps[i] = go.AddComponent<Light>(); lamps[i].type = LightType.Spot;
            lamps[i].color = new Color(1,.86f,.64f); lamps[i].range = 65; lamps[i].spotAngle = 52;
            lamps[i].intensity = 6.5f; lamps[i].shadows = LightShadows.Soft;
        }
        Box(cockpit,"Dashboard",new Vector3(0,.91f,.48f),new Vector3(1.30f,.16f,.38f),dark);
        Box(cockpit,"Instruments",new Vector3(-.38f,1.03f,.42f),new Vector3(.52f,.18f,.12f),metal);
        Box(cockpit,"Radio face",new Vector3(.34f,.99f,.39f),new Vector3(.30f,.12f,.08f),glass);
        steeringWheel = Group("Steering wheel", cockpit);
        steeringWheel.localPosition = new Vector3(-.34f,1.02f,.15f);
        Ring(steeringWheel,.21f,.025f,dark);
        Box(steeringWheel,"Spoke",Vector3.zero,new Vector3(.36f,.035f,.035f),metal);
        Box(steeringWheel,"Spoke",new Vector3(0,-.09f,0),new Vector3(.035f,.20f,.035f),metal);
        cockpit.gameObject.SetActive(false);
        for (int i = 0; i < 2; i++) smoke[i] = MakeSmoke(i == 0 ? -.85f : .85f);
        var markMesh = new Mesh();
        markMesh.vertices = new[] { new Vector3(-.08f,0,-.31f),new Vector3(-.08f,0,.31f),
            new Vector3(.08f,0,-.31f),new Vector3(.08f,0,.31f) };
        markMesh.triangles = new[] { 0,1,2,2,1,3 }; markMesh.RecalculateNormals();
        for (int i = 0; i < marks.Length; i++)
        {
            var go = new GameObject("Skid mark"); go.transform.SetParent(null);
            go.AddComponent<MeshFilter>().sharedMesh = markMesh; go.AddComponent<MeshRenderer>().sharedMaterial = dark;
            marks[i] = go.transform; go.SetActive(false);
        }
    }
    ParticleSystem MakeSmoke(float x)
    {
        var go = new GameObject("Rear tire smoke"); go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(x,.35f,-1.22f);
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
    public void SetCockpit(bool enabled)
    {
        if (exterior)
            foreach (var r in exterior.GetComponentsInChildren<Renderer>(true)) r.enabled = !enabled;
        if (cockpit) cockpit.gameObject.SetActive(enabled);
        foreach (var m in mounts) if (m) m.gameObject.SetActive(!enabled);
    }
    public void SetWheelHeight(int index, float height)
    {
        if (index < 0 || index >= mounts.Length || !mounts[index]) return;
        Vector3 p = mounts[index].localPosition;
        p.y = height;
        mounts[index].localPosition = p;
    }
    void Update()
    {
        if (!drive || !body) return;
        if (Input.GetKeyDown(KeyCode.H)) lightsOn = !lightsOn;
        lens.SetColor("_EmissionColor", lightsOn ? new Color(1,.78f,.42f)*2 : Color.black);
        lens.color = lightsOn ? new Color(1,.88f,.60f) : new Color(.18f,.18f,.16f);
        lampAngle = Mathf.MoveTowards(lampAngle, lightsOn ? -34 : 0, Time.deltaTime * 180);
        for (int i = 0; i < 2; i++)
        {
            pods[i].localRotation = Quaternion.Euler(lampAngle,0,0);
            lamps[i].enabled = lightsOn;
        }
        float forward = Vector3.Dot(drive.transform.forward, driveVelocity());
        for (int i = 0; i < 4; i++)
        {
            mounts[i].localRotation = Quaternion.Euler(0, i < 2 ? drive.Steering * Mathf.Lerp(47,21,Mathf.Clamp01(drive.Speed / 30)) : 0, 0);
            wheels[i].Rotate(forward / .39f * Mathf.Rad2Deg * Time.deltaTime,0,0,Space.Self);
        }
        steeringWheel.localRotation = Quaternion.Euler(0,0,-drive.Steering * 85);
        float slide = drive.IsDrifting ? Mathf.Clamp01((Mathf.Abs(drive.DriftAngle) - 8) / 20) : 0;
        foreach (var ps in smoke)
        {
            var emission = ps.emission; emission.rateOverTime = slide * 60;
        }
        skidClock -= Time.deltaTime;
        if (slide > .25f && skidClock <= 0)
        {
            skidClock = .055f;
            AddMark(-.72f); AddMark(.72f);
        }
        for (int i = 0; i < marks.Length; i++)
            if (marks[i].gameObject.activeSelf && Time.time > expires[i]) marks[i].gameObject.SetActive(false);
    }
    Vector3 driveVelocity() => drive.WorldVelocity;
    void AddMark(float side)
    {
        Vector3 p = transform.TransformPoint(new Vector3(side,.55f,-1.22f));
        if (!Physics.Raycast(p + Vector3.up * .2f, Vector3.down, out RaycastHit hit, 2)) return;
        if (drive.OwnsCollider(hit.collider) || hit.collider.transform.IsChildOf(transform)) return;
        int i = markIndex++ % marks.Length;
        var t = marks[i]; t.position = hit.point + hit.normal * .015f;
        t.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(transform.forward,hit.normal), hit.normal);
        expires[i] = Time.time + 18; t.gameObject.SetActive(true);
    }
    void OnDestroy()
    {
        foreach (var t in marks) if (t) Destroy(t.gameObject);
    }
}



