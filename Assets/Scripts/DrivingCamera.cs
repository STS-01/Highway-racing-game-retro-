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
    public PrototypeWorld world;
    [SerializeField] float chaseDistance = 4.4f;
    [SerializeField] float chasePitch = 12f;
    [SerializeField] float followTime = .14f, yawTime = .24f;
    readonly RaycastHit[] hits = new RaycastHit[32];
    Camera view;
    Volume retroVolume;
    VolumeProfile retroProfile;
    UniversalAdditionalCameraData cameraData;
    MotionBlur speedBlur;
    const string RetroFilterPref = "TOUGE.RetroFilter";
    const string InkPref = "TOUGE.Ink";
    public bool InkEnabled { get; private set; }
    float strokePhase;
    bool retroFilterEnabled = true;
    float blurIntensity, radialBlur, cameraCutCooldown, shakeStrength, shakeClock;
    public float SpeedZoomBlur => radialBlur;
    int mode;
    float orbitYaw, orbitPitch, orbitYawVelocity, orbitPitchVelocity, idleTime;
    float followYaw, yawVelocity, speedEffect, accelerationEffect, fovVelocity;
    float previousSpeed;
    static readonly Vector3 BumperMount = new Vector3(0,.60f-CarPresentation.BodyDrop,1.94f*CarPresentation.LengthScale);
    // Above and ahead of the windshield; the hood fills the bottom of the picture.
    static readonly Vector3 HoodMount = new Vector3(0,1.13f,.59f);
    const float HoodPitch=1.5f;
    Vector3 lastMouse, followPivot, followPosition;
    bool initialized;

    void Awake()
    {
        view = GetComponent<Camera>();
        InkEnabled=PlayerPrefs.GetInt(InkPref,1)!=0;
        BuildRetroFilter();
    }

    void Start() => ApplyInk();

    void ApplyInk()
    {
        if (visual) visual.SetInk(InkEnabled);
        // Keep the analog filter independently switchable. Heavy grain and
        // low contrast would obscure the finer printed shadow pattern.
        if (retroProfile.TryGet(out FilmGrain grain))
            grain.intensity.Override(InkEnabled ? .23f : .43f);
        if (retroProfile.TryGet(out ColorAdjustments grade))
        {
            grade.contrast.Override(InkEnabled ? -3f : -12f);
            grade.saturation.Override(InkEnabled ? -7f : -18f);
        }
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
        speedBlur.clamp.Override(.065f);
        cameraData.requiresDepthTexture=true; // soft smoke intersections and motion vectors
        cameraData.renderPostProcessing=true;
        SetRetroFilter(PlayerPrefs.GetInt(RetroFilterPref,1)!=0);
    }

    void SetRetroFilter(bool enabled)
    {
        retroFilterEnabled=enabled;
        if (!retroProfile) return;
        // Only toggle the analog grade. Speed-dependent motion blur and
        // the separate acceleration zoom-blur renderer remain independent.
        foreach(var component in retroProfile.components)
            if(component && component!=speedBlur) component.active=enabled;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.V))
        {
            InkEnabled=!InkEnabled;
            ApplyInk();
            PlayerPrefs.SetInt(InkPref,InkEnabled ? 1 : 0);
            PlayerPrefs.Save();
        }
        if (Input.GetKeyDown(KeyCode.F))
        {
            SetRetroFilter(!retroFilterEnabled);
            PlayerPrefs.SetInt(RetroFilterPref,retroFilterEnabled ? 1 : 0);
            PlayerPrefs.Save();
        }
        if (Input.GetKeyDown(KeyCode.C))
        {
            mode = (mode + 1) % 3;
            orbitYaw = orbitPitch = orbitYawVelocity = orbitPitchVelocity = 0;
            idleTime = 0;
            initialized = false;
            cameraCutCooldown=.22f; blurIntensity=radialBlur=shakeStrength=0;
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
        // One player camera feeds the same distance clock to the painted
        // panels and asphalt. Both sets of marks stay on their surfaces.
        float strength=0;
        if (InkEnabled && drive && !drive.ReverseGear && !drive.RaceCountdownLocked)
        {
            strength=Mathf.SmoothStep(0,1,Mathf.InverseLerp(8,27,speed));
            strength=Mathf.Max(strength,.54f*drive.DriftIntensity);
            strokePhase=Mathf.Repeat(strokePhase+speed*dt*.095f,1);
        }
        Shader.SetGlobalVector("_TougeInkMotion",new Vector4(strength,strokePhase,0,0));
        if (strength>.001f && world) world.DrawRoadInk(view,target.position);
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
        if (velocity.sqrMagnitude > 16 && drive && !drive.ReverseGear)
        {
            float travelYaw = Mathf.Atan2(velocity.x,velocity.z)*Mathf.Rad2Deg;
            float slip = Mathf.DeltaAngle(chassisYaw,travelYaw);
            float blend = 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(100,175,Mathf.Abs(slip)));
            desiredYaw += Mathf.Clamp(slip,-40,40)*.30f*blend;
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
            // Both close views are mounted to the rendered chassis, so
            // the hood and pop-up lights stay fixed in the camera frame.
            Transform carFrame = drive && drive.bodyVisual ? drive.bodyVisual : target;
            bool hood = mode==2;
            Vector3 mount=hood ? HoodMount : BumperMount;
            Quaternion rotation=carFrame.rotation*(hood ? Quaternion.Euler(HoodPitch,0,0) : Quaternion.identity);
            transform.SetPositionAndRotation(carFrame.TransformPoint(mount),rotation);
            followPivot=target.position+Vector3.up*.95f;
        }

        float baseFov = mode==1 ? 72 : mode==2 ? 68 : 70;
        float desiredFov = mode==1 ? baseFov : mode==2
            ? baseFov+speedEffect*5+accelerationEffect*1.5f
            : baseFov+speedEffect*10+accelerationEffect*2.5f;
        view.fieldOfView = Mathf.SmoothDamp(view.fieldOfView,desiredFov,ref fovVelocity,.28f,30,dt);
        // True motion-vector blur plus a subtle peripheral zoom blur.
        // The latter reacts directly to acceleration even when the chase
        // camera is moving at almost the same velocity as the vehicle.
        cameraCutCooldown=Mathf.Max(0,cameraCutCooldown-dt);
        float atSpeed=Mathf.SmoothStep(0,1,Mathf.InverseLerp(7,30,speed));
        float pulling=accelerationEffect*Mathf.SmoothStep(0,1,Mathf.InverseLerp(2,10,speed));
        float blurGoal=Mathf.Clamp01(.86f*atSpeed+.40f*pulling)*(mode==1 ? .52f : mode==2 ? .60f : .82f);
        float radialGoal=Mathf.Min(.092f,.058f*atSpeed+.048f*pulling)*(mode==1 ? .78f : mode==2 ? .85f : 1);
        if(Input.GetMouseButton(1) || (drive && drive.ReverseGear)) blurGoal=radialGoal=0;
        if(cameraCutCooldown>0) blurIntensity=radialBlur=0;
        else
        {
            blurIntensity=Mathf.Lerp(blurIntensity,blurGoal,1-Mathf.Exp(-7*dt));
            radialBlur=Mathf.Lerp(radialBlur,radialGoal,1-Mathf.Exp(-7*dt));
        }
        if(speedBlur)
        {
            speedBlur.intensity.Override(blurIntensity<.005f ? 0 : blurIntensity);
            speedBlur.clamp.Override(mode==1 ? .045f : mode==2 ? .05f : .065f);
        }

        // Coherent, low-amplitude vibration after the regular camera pose.
        // Never feed it into the chase spring or move through a collider.
        bool suppressShake=cameraCutCooldown>0 || Input.GetMouseButton(1) ||
            (drive && (drive.ReverseGear || drive.RaceCountdownLocked));
        float shakeGoal=suppressShake ? 0 : Mathf.Clamp01(.78f*atSpeed+.35f*pulling);
        shakeStrength=Mathf.Lerp(shakeStrength,shakeGoal,1-Mathf.Exp(-6*dt));
        if(cameraCutCooldown>0) shakeStrength=0;
        shakeClock+=dt*Mathf.Lerp(4,9,atSpeed);
        float amplitude=shakeStrength*(mode==0 ? .28f : .16f);
        float shakePitch=(Mathf.PerlinNoise(shakeClock,11.3f)*2-1)*amplitude;
        float shakeYaw=(Mathf.PerlinNoise(shakeClock*.86f,34.7f)*2-1)*amplitude*.60f;
        float shakeRoll=(Mathf.PerlinNoise(shakeClock*1.14f,67.4f)*2-1)*amplitude*.40f;
        transform.rotation=transform.rotation*Quaternion.Euler(shakePitch,shakeYaw,shakeRoll);
    }

    void OnDestroy()
    {
        Shader.SetGlobalVector("_TougeInkMotion",Vector4.zero);
        if(retroProfile)
        {
            foreach(var component in retroProfile.components) if(component) Destroy(component);
            Destroy(retroProfile);
        }
    }

}
