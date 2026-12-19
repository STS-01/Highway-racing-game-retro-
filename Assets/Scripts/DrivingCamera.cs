using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[DefaultExecutionOrder(100)]
[RequireComponent(typeof(Camera))]
public sealed class DrivingCamera : MonoBehaviour
{
    public Transform target;
    public DriveController drive;
    public CarPresentation visual;
    [SerializeField] float chaseDistance = 4.4f;
    [SerializeField] float chasePitch = 12f;
    [SerializeField] float followTime = .14f, yawTime = .24f;
    readonly RaycastHit[] hits = new RaycastHit[32];
    Camera view;
    Volume retroVolume;
    VolumeProfile retroProfile;
    UniversalAdditionalCameraData cameraData;
    MotionBlur speedBlur;
    float blurIntensity, cameraCutCooldown;
    SpeedStreaks streaks;
    int mode;
    float orbitYaw, orbitPitch, orbitYawVelocity, orbitPitchVelocity, idleTime;
    float followYaw, yawVelocity, speedEffect, accelerationEffect, fovVelocity;
    float previousSpeed;
    static readonly Vector3 BumperMount = new Vector3(0,.60f-CarPresentation.BodyDrop,1.94f*CarPresentation.LengthScale);
    Vector3 lastMouse, followPivot, followPosition;
    bool initialized;

    void Awake()
    {
        view = GetComponent<Camera>();
        streaks = new SpeedStreaks(transform);
        BuildRetroFilter();
    }

    // A restrained analog-camera grade. The scene is processed by URP
    // before the HUD, leaving the warning icons clean and readable.
    void BuildRetroFilter()
    {
        cameraData=view.GetUniversalAdditionalCameraData();
        retroVolume=gameObject.AddComponent<Volume>();
        retroVolume.isGlobal=true; retroVolume.priority=100;
        retroProfile=ScriptableObject.CreateInstance<VolumeProfile>();
        retroVolume.sharedProfile=retroProfile;
        var grade=retroProfile.Add<ColorAdjustments>(true);
        grade.postExposure.Override(.28f);
        grade.contrast.Override(-12f);
        grade.saturation.Override(-18f);
        grade.colorFilter.Override(new Color(1f,.986f,.96f));
        // Film-like shoulder and raised black point, with gentle halation.
        var tone=retroProfile.Add<Tonemapping>(true);
        tone.mode.Override(TonemappingMode.Neutral);
        var transfer=retroProfile.Add<LiftGammaGain>(true);
        transfer.lift.Override(new Vector4(.99f,1f,1.01f,.022f));
        transfer.gamma.Override(new Vector4(.99f,1f,1.01f,.025f));
        transfer.gain.Override(new Vector4(1f,.99f,.98f,0));
        var bloom=retroProfile.Add<Bloom>(true);
        bloom.threshold.Override(1.10f);
        bloom.intensity.Override(.15f);
        bloom.scatter.Override(.65f);
        bloom.tint.Override(new Color(1f,.91f,.79f));
        var grain=retroProfile.Add<FilmGrain>(true);
        grain.type.Override(FilmGrainLookup.Medium1);
        grain.intensity.Override(.43f);
        grain.response.Override(.62f);
        var vignette=retroProfile.Add<Vignette>(true);
        vignette.intensity.Override(.16f);
        vignette.smoothness.Override(.48f);
        var fringe=retroProfile.Add<ChromaticAberration>(true);
        fringe.intensity.Override(.045f);
        speedBlur=retroProfile.Add<MotionBlur>(true);
        speedBlur.mode.Override(MotionBlurMode.CameraAndObjects);
        speedBlur.quality.Override(MotionBlurQuality.Medium);
        speedBlur.intensity.Override(0);
        speedBlur.clamp.Override(.035f);
        cameraData.requiresDepthTexture=true; // soft smoke intersections and motion vectors
        cameraData.renderPostProcessing=true;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.C))
        {
            mode = (mode + 1) % 2;
            orbitYaw = orbitPitch = orbitYawVelocity = orbitPitchVelocity = 0;
            idleTime = 0;
            initialized = false;
            cameraCutCooldown=.22f; blurIntensity=0;
            if(speedBlur) speedBlur.intensity.Override(0);
            if (visual) visual.SetView(mode);
        }
        float dt = Time.deltaTime;
        bool orbiting = mode == 0 && Input.GetMouseButton(1);
        if (orbiting)
        {
            if (!Input.GetMouseButtonDown(1))
            {
                Vector3 delta = Input.mousePosition - lastMouse;
                orbitYaw = Mathf.DeltaAngle(0,orbitYaw + delta.x*.25f);
                orbitPitch = Mathf.Clamp(orbitPitch - delta.y*.25f,-20,42);
            }
            orbitYawVelocity = orbitPitchVelocity = 0;
            idleTime = 0;
        }
        else
        {
            idleTime += dt;
            if (Input.GetKeyDown(KeyCode.Escape)) idleTime = 1;
            if (idleTime > .65f)
            {
                orbitYaw = Mathf.SmoothDampAngle(orbitYaw,0,ref orbitYawVelocity,.42f,360,dt);
                orbitPitch = Mathf.SmoothDamp(orbitPitch,0,ref orbitPitchVelocity,.42f,dt);
                if (Mathf.Abs(orbitYaw)<.02f && Mathf.Abs(orbitYawVelocity)<.1f) orbitYaw=0;
                if (Mathf.Abs(orbitPitch)<.02f && Mathf.Abs(orbitPitchVelocity)<.1f) orbitPitch=0;
            }
        }
        lastMouse = Input.mousePosition;
    }

    void LateUpdate()
    {
        if (!target || !view || Time.deltaTime <= 0) return;
        float dt = Mathf.Min(Time.deltaTime,.06f);
        float speed = drive ? drive.Speed : 0;
        float chassisYaw = target.eulerAngles.y;
        if (!initialized)
        {
            followYaw = chassisYaw;
            followPivot = target.position + Vector3.up*.95f;
            followPosition = followPivot + Quaternion.Euler(chasePitch,followYaw,0)*Vector3.back*chaseDistance;
            yawVelocity = 0;
            previousSpeed = speed;
            initialized = true;
        }
        float accel = Mathf.Clamp((speed-previousSpeed)/dt,-12,12);
        previousSpeed = speed;
        speedEffect = Mathf.Lerp(speedEffect,Mathf.SmoothStep(0,1,Mathf.InverseLerp(3,35,speed)),1-Mathf.Exp(-4*dt));
        accelerationEffect = Mathf.Lerp(accelerationEffect,Mathf.Clamp01(accel/5),1-Mathf.Exp(-3*dt));

        float desiredYaw = chassisYaw;
        Vector3 velocity = drive ? drive.WorldVelocity : Vector3.zero;
        if (velocity.sqrMagnitude > 16 && Vector3.Dot(velocity,target.forward)>0)
        {
            float travelYaw = Mathf.Atan2(velocity.x,velocity.z)*Mathf.Rad2Deg;
            float slip = Mathf.Clamp(Mathf.DeltaAngle(chassisYaw,travelYaw),-40,40);
            desiredYaw += slip * .30f;
        }
        followYaw = Mathf.SmoothDampAngle(followYaw,desiredYaw,ref yawVelocity,yawTime,240,dt);
        Vector3 heading = Quaternion.Euler(0,followYaw,0)*Vector3.forward;

        if (mode == 0)
        {
            Vector3 pivot = target.position + Vector3.up*.95f;
            // Velocity feed-forward keeps the car framed at speed. The remaining
            // correction smooths collisions, slope changes and heading movement.
            Vector3 prediction = velocity; prediction.y = 0;
            if ((pivot-followPivot).sqrMagnitude > 36) followPivot=pivot;
            else followPivot = Vector3.Lerp(followPivot+prediction*dt,pivot,1-Mathf.Exp(-dt/Mathf.Max(.03f,followTime)));
            float distance = chaseDistance + speedEffect*.75f + accelerationEffect*.20f;
            Quaternion orbit = Quaternion.Euler(Mathf.Clamp(chasePitch+orbitPitch,-8,60),followYaw+orbitYaw,0);
            Vector3 desired = followPivot + orbit*Vector3.back*distance;
            if ((desired-followPosition).sqrMagnitude > 100) followPosition=desired;
            else followPosition = Vector3.Lerp(followPosition+prediction*dt,desired,1-Mathf.Exp(-dt/Mathf.Max(.04f,followTime)));
            Vector3 ray = followPosition-followPivot;
            float length = ray.magnitude;
            if (length > .01f)
            {
                Vector3 direction = ray/length;
                int count = Physics.SphereCastNonAlloc(followPivot,.18f,direction,hits,length,~0,QueryTriggerInteraction.Ignore);
                float clear = length;
                for (int i=0;i<count;i++)
                {
                    var col = hits[i].collider;
                    if (!col || (drive && drive.OwnsCollider(col)) || col.transform==target || col.transform.IsChildOf(target)) continue;
                    clear = Mathf.Min(clear,Mathf.Max(.32f,hits[i].distance-.10f));
                }
                followPosition = followPivot + direction*clear;
            }
            transform.position = followPosition;
            float forwardFocus = 1.45f*(1-Mathf.Clamp01(Mathf.Abs(orbitYaw)/65));
            Vector3 focus = followPivot + heading*forwardFocus;
            transform.rotation = Quaternion.LookRotation(focus-transform.position,Vector3.up);
        }
        else
        {
            // A rigid local mount on the rendered chassis: exact position
            // and orientation, including body lean, pitch and drift yaw.
            Transform bumperFrame = drive && drive.bodyVisual ? drive.bodyVisual : target;
            transform.SetPositionAndRotation(bumperFrame.TransformPoint(BumperMount),bumperFrame.rotation);
            followPivot=target.position+Vector3.up*.95f;
        }

        float baseFov = mode == 1 ? 72 : 70;
        float desiredFov = mode == 1 ? baseFov : baseFov + speedEffect*10 + accelerationEffect*2.5f;
        view.fieldOfView = Mathf.SmoothDamp(view.fieldOfView,desiredFov,ref fovVelocity,.28f,30,dt);
        float wind = Mathf.SmoothStep(0,1,Mathf.InverseLerp(12,34,speed));
        if(drive && drive.ReverseGear) wind=0;
        streaks.Render(view,wind*(mode==1 ? .68f : 1),dt);
        // Ramp in at speed instead of blurring every low-speed turn. The
        // bumper view uses a gentler setting and camera cuts disable it.
        cameraCutCooldown=Mathf.Max(0,cameraCutCooldown-dt);
        float blurGoal=Mathf.SmoothStep(0,1,Mathf.InverseLerp(12.5f,32,speed))
            *(mode==1 ? .20f : .40f);
        if(Input.GetMouseButton(1) || (drive && drive.ReverseGear)) blurGoal=0;
        if(cameraCutCooldown>0) blurIntensity=0;
        else blurIntensity=Mathf.Lerp(blurIntensity,blurGoal,1-Mathf.Exp(-5*dt));
        if(speedBlur) speedBlur.intensity.Override(blurIntensity<.005f ? 0 : blurIntensity);
    }

    void OnDestroy()
    {
        if (streaks != null) streaks.Dispose();
        if(retroProfile)
        {
            foreach(var component in retroProfile.components) if(component) Destroy(component);
            Destroy(retroProfile);
        }
    }

    // Tapered speed spikes live on the peripheral camera plane, leaving
    // the car and vanishing point clear.
    sealed class SpeedStreaks
    {
        const int Count = 34;
        readonly GameObject go;
        readonly Mesh mesh;
        readonly Material material;
        readonly Vector3[] vertices = new Vector3[Count*4];
        readonly Color[] colors = new Color[Count*4];
        readonly float[] angles = new float[Count], phases = new float[Count], sizes = new float[Count];
        float clock;
        public SpeedStreaks(Transform parent)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (!shader) return;
            material = new Material(shader);
            material.mainTexture = Texture2D.whiteTexture;
            material.renderQueue = 3100;
            go = new GameObject("Tapered speed spikes");
            go.transform.SetParent(parent,false);
            mesh = new Mesh { name = "Speed spikes" }; mesh.MarkDynamic();
            var triangles = new int[Count*6];
            var random = new System.Random(721);
            for (int i=0;i<Count;i++)
            {
                angles[i]=(float)random.NextDouble()*Mathf.PI*2;
                phases[i]=(float)random.NextDouble();
                sizes[i]=.65f+(float)random.NextDouble()*.7f;
                int a=i*4, k=i*6;
                triangles[k]=a; triangles[k+1]=a+1; triangles[k+2]=a+2;
                triangles[k+3]=a; triangles[k+4]=a+2; triangles[k+5]=a+3;
            }
            mesh.vertices=vertices; mesh.triangles=triangles;
            var filter=go.AddComponent<MeshFilter>(); filter.sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>(); renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off; renderer.receiveShadows=false;
            go.SetActive(false);
        }

        static Vector3 Point(Vector2 uv, float halfWidth, float halfHeight)
            => new Vector3((uv.x*2-1)*halfWidth,(uv.y*2-1)*halfHeight,.55f);

        public void Render(Camera cam, float strength, float dt)
        {
            if (!go) return;
            bool visible = strength > .01f;
            if (go.activeSelf != visible) go.SetActive(visible);
            if (!visible) return;
            clock += dt*(.42f+strength*1.20f);
            float hh = Mathf.Tan(cam.fieldOfView*Mathf.Deg2Rad*.5f)*.55f;
            float hw = hh*cam.aspect;
            float aspect = Mathf.Max(.1f,cam.aspect);
            Vector2 center = new Vector2(.5f,.55f);
            for (int i=0;i<Count;i++)
            {
                float phase = Mathf.Repeat(phases[i]+clock*sizes[i],1);
                float ca=Mathf.Cos(angles[i]), sa=Mathf.Sin(angles[i]);
                float edge = Mathf.Min(.5f*aspect/Mathf.Max(.001f,Mathf.Abs(ca)),
                    .45f/Mathf.Max(.001f,Mathf.Abs(sa)));
                float radius=edge*Mathf.Lerp(.75f,1.23f,phase);
                Vector2 direction=new Vector2(ca/aspect,sa);
                Vector2 outer=center+direction*radius;
                float length=Mathf.Min(edge*(.16f+.29f*strength)*sizes[i],radius-edge*.55f);
                Vector2 tip=outer-direction*length;
                Vector2 side=new Vector2(-sa/aspect,ca)*(.0038f+.0060f*strength)*sizes[i];
                int a=i*4;
                // Long sharp inner point, flared outer base and a bright
                // spine. The shape reads as a spike rather than a dash.
                vertices[a]=Point(tip,hw,hh);vertices[a+1]=Point(outer+side,hw,hh);
                vertices[a+2]=Point(outer,hw,hh);vertices[a+3]=Point(outer-side,hw,hh);
                float alpha=.49f*strength*Mathf.Sin(phase*Mathf.PI);
                Color peak=new Color(.94f,.97f,1,alpha);
                Color edgeColor=new Color(.94f,.97f,1,alpha*.28f);
                colors[a]=new Color(.94f,.97f,1,alpha*.06f);
                colors[a+1]=edgeColor;colors[a+2]=peak;colors[a+3]=edgeColor;
            }
            mesh.vertices=vertices; mesh.colors=colors;
            mesh.bounds=new Bounds(new Vector3(0,0,.55f),new Vector3(hw*3,hh*3,.1f));
        }

        public void Dispose()
        {
            if (go) Object.Destroy(go);
            if (mesh) Object.Destroy(mesh);
            if (material) Object.Destroy(material);
        }
    }
}
