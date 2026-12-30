using UnityEngine;

public sealed partial class DriveController : MonoBehaviour
{
    public float maxSpeed = 120f / 3.6f;
    public float brakeStrength = 6.05f;
    const float StopSpeed = .75f; // m/s, settles the last few km/h without sideways creep
    const float HandbrakeDeceleration = 1.55f; // m/s² minimum net slowdown at full rear lock
    public bool BrakeLightsOn => (pedal > .05f && !reverseSelected) || reverseBraking || handbrake > .10f;
    public bool ReverseGear => reverseSelected;
    public float Handbrake => handbrake;
    public float RearTreadSpeed { get; private set; }
    public float Wheelspin { get; private set; }
    public float DriftIntensity { get; private set; }
    public bool Grounded => grounded;
    public Vector3 GroundNormal => groundNormal;
    public Transform bodyVisual;
    public float Steering => steering;
    public Vector3 WorldVelocity => velocity;
    public int Gear => gear;
    public float EngineRpm => rpm;
    public float Speed => velocity.magnitude;
    // Signed angle from the chassis heading to the direction of travel.
    public float DriftAngle => reverseSelected || velocity.sqrMagnitude < .01f ? 0 :
        Mathf.DeltaAngle(transform.eulerAngles.y, Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg);
    public bool IsDrifting { get; private set; }
    public bool RaceCountdownLocked { get; private set; }
    public bool OwnsCollider(Collider collider) => collider &&
        (collider.transform == transform || collider.transform.IsChildOf(transform) ||
         (chassis && collider.attachedRigidbody == chassis));
    const float DriftEnter = 12f, DriftExit = 8f;

    // Match the shorter body, with a small bumper clearance margin.
    static readonly Vector3 FootHalf = new Vector3(.86f,.19f,1.76f);
    static readonly Vector3 FootCenter = new Vector3(0,.59f,0);
    Vector3 velocity;
    float steering, handbrake, pedal, reverseTime, travelRate;
    bool reverseSelected, reverseBraking;
    int gear = 1;
    float rpm = 900, shiftTime;
    float longitudinalAcceleration;
    Quaternion slopeRotation = Quaternion.identity;
    Vector3 bodySpring, springVelocity;
    float heave, terrainRideOffset;
    float visualHeading, visualYawVelocity;
    bool visualHeadingInitialized;
    CarPresentation presentation;
    readonly RaycastHit[] wheelHits = new RaycastHit[32];
    readonly Vector3[] wheelGroundPoints = new Vector3[4];
    readonly bool[] wheelGroundValid = new bool[4];
    readonly float[] supportHeights = new float[4];
    Vector3 groundNormal = Vector3.up;
    static readonly float[] Ratios = { 3.60f, 2.35f, 1.72f, 1.34f, 1.08f, .88f };

    void Start()
    {
        presentation = GetComponent<CarPresentation>();
        BuildBody();
    }

    public void PrepareRaceStart(Vector3 position, Quaternion rotation)
    {
        if (presentation) presentation.ClearSmoke();
        RaceCountdownLocked = true;
        transform.SetPositionAndRotation(position,rotation);
        chassis.position = position;
        chassis.rotation = rotation;
        chassis.linearVelocity = chassis.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
        grounded = spaceHeld = spaceQueued = false;
        gasInput = brakeInput = steerInput = power = 0;
        velocity = Vector3.zero;
        steering = handbrake = pedal = reverseTime = travelRate = 0;
        reverseSelected = reverseBraking = IsDrifting = false;
        DriftIntensity = Wheelspin = RearTreadSpeed = 0;
        gear=1; rpm=900; shiftTime=0;
        longitudinalAcceleration=heave=terrainRideOffset=0;
        slopeRotation=Quaternion.identity; groundNormal=Vector3.up;
        bodySpring=springVelocity=Vector3.zero;
        visualHeadingInitialized=false; visualYawVelocity=0;
        if(bodyVisual) { bodyVisual.localPosition=Vector3.zero; bodyVisual.localRotation=Quaternion.identity; }
    }

    public void ReleaseRaceStart() => RaceCountdownLocked = false;

    void Update()
    {
        // Keep the art and finish checks on the interpolated physics pose.
        transform.SetPositionAndRotation(chassis.transform.position,chassis.transform.rotation);
        velocity = Vector3.ProjectOnPlane(chassis.linearVelocity,Vector3.up);
        IsDrifting = grounded && !reverseSelected && !RaceCountdownLocked && Speed > 5 &&
            Mathf.Abs(DriftAngle) >= (IsDrifting ? DriftExit : DriftEnter);
        if (RaceCountdownLocked) return;

        gasInput = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0;
        brakeInput = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0;
        steerInput = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0)
                   - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
        spaceHeld = Input.GetKey(KeyCode.Space);
        spaceQueued |= Input.GetKeyDown(KeyCode.Space);
    }

    static bool IsDrivingSurface(Collider c)
    {
        if(!c) return false;
        string n=c.name;
        return n=="Asphalt" || n=="Gravel shoulder" || n=="Mountain terrain" ||
            n=="Uphill start approach" || n=="Store parking" ||
            n=="Finish approach" || n=="Finish parking surface";
    }
    public bool TryGetWheelGround(int index,out Vector3 point)
    {
        point=wheelGroundPoints[index];
        return wheelGroundValid[index];
    }
    void SampleTerrain(float dt)
    {
        Vector3 normalSum=Vector3.zero;
        int contactCount=0;
        float highestSupport=float.NegativeInfinity;
        float axle=CarPresentation.VisualAxleHalf;
        for(int i=0;i<4;i++)
        {
            float x=i%2==0 ? -.75f : .75f;
            float z=i<2 ? axle : -axle;
            Vector3 origin=transform.TransformPoint(new Vector3(x,2.1f,z));
            int count=Physics.RaycastNonAlloc(origin,Vector3.down,wheelHits,4.6f,~0,QueryTriggerInteraction.Ignore);
            float nearest=float.MaxValue; RaycastHit best=default;
            for(int j=0;j<count;j++)
            {
                var h=wheelHits[j];
                if(!IsDrivingSurface(h.collider) || h.normal.y<.24f || h.distance>=nearest) continue;
                float relativeY=h.point.y-transform.position.y;
                // A broader search catches a wheel dropped off the road,
                // but ignore remote ground beneath an airborne car.
                if(relativeY>1.42f || relativeY< -1.25f) continue;
                nearest=h.distance;best=h;
            }
            wheelGroundValid[i]=nearest<float.MaxValue;
            if(!wheelGroundValid[i]) continue;
            wheelGroundPoints[i]=best.point;
            supportHeights[i]=transform.InverseTransformPoint(best.point).y;
            highestSupport=Mathf.Max(highestSupport,supportHeights[i]);
            normalSum+=best.normal; contactCount++;
        }
        if(!grounded && highestSupport<-.60f)
        {
            contactCount=0;
            for(int i=0;i<4;i++) wheelGroundValid[i]=false;
        }
        if(contactCount==0)
        {
            // Do not snap to world-up when probes briefly lose contact over
            // a crest. Ease back only while genuinely unsupported.
            groundNormal=Vector3.Slerp(groundNormal,Vector3.up,1-Mathf.Exp(-2.5f*dt));
            slopeRotation=Quaternion.Slerp(slopeRotation,Quaternion.identity,1-Mathf.Exp(-2.5f*dt));
            terrainRideOffset=Mathf.Lerp(terrainRideOffset,0,1-Mathf.Exp(-5*dt));
            heave=0;
            return;
        }

        Vector3 localSurface=transform.InverseTransformDirection(normalSum.normalized);
        float dx=-localSurface.x/Mathf.Max(.24f,localSurface.y);
        float dz=-localSurface.z/Mathf.Max(.24f,localSurface.y);
        // Measure left/right and front/rear support height differences.
        // Pairwise averages fit the plane through all four contacts; on
        // uneven terrain they capture the transition even if the two
        // individual surface normals are both almost vertical.
        float cross=0,along=0; int crossCount=0,alongCount=0;
        if(wheelGroundValid[0] && wheelGroundValid[1])
        { cross+=(supportHeights[1]-supportHeights[0])/1.5f;crossCount++; }
        if(wheelGroundValid[2] && wheelGroundValid[3])
        { cross+=(supportHeights[3]-supportHeights[2])/1.5f;crossCount++; }
        if(wheelGroundValid[0] && wheelGroundValid[2])
        { along+=(supportHeights[0]-supportHeights[2])/(2*axle);alongCount++; }
        if(wheelGroundValid[1] && wheelGroundValid[3])
        { along+=(supportHeights[1]-supportHeights[3])/(2*axle);alongCount++; }
        if(crossCount>0) dx=cross/crossCount;
        if(alongCount>0) dz=along/alongCount;
        Vector2 gradient=Vector2.ClampMagnitude(new Vector2(dx,dz),Mathf.Tan(50f*Mathf.Deg2Rad));
        dx=gradient.x;dz=gradient.y;
        Vector3 localNormal=new Vector3(-dx,1,-dz).normalized;
        Vector3 measuredNormal=transform.TransformDirection(localNormal);
        groundNormal=Vector3.Slerp(groundNormal,measuredNormal,1-Mathf.Exp(-14*dt)).normalized;
        Quaternion slopeTarget=Quaternion.FromToRotation(Vector3.up,localNormal);
        slopeRotation=Quaternion.Slerp(slopeRotation,slopeTarget,1-Mathf.Exp(-14*dt));
        // Infer the support-plane height beneath the center of the car.
        // Center contact alone can leave the chassis floating above a
        // slope because its rounded underside touches uphill first.
        float center=0;
        for(int i=0;i<4;i++)
        {
            if(!wheelGroundValid[i]) continue;
            float x=i%2==0 ? -.75f : .75f,z=i<2 ? axle : -axle;
            center+=supportHeights[i]-dx*x-dz*z;
        }
        center/=contactCount;
        terrainRideOffset=Mathf.Lerp(terrainRideOffset,Mathf.Clamp(center+.025f,-.65f,.45f),1-Mathf.Exp(-12*dt));
        // Small remaining suspension compliance, separate from the mean
        // terrain elevation so a hill does not double-shift the chassis.
        heave=Mathf.Clamp((center-terrainRideOffset)*.09f,-.025f,.025f);
    }

    void LateUpdate()
    {
        if (!bodyVisual || Time.deltaTime <= 0) return;
        float dt = Mathf.Min(Time.deltaTime, .05f);
        SampleTerrain(dt);
        // Positive roll around local +Z leans the roof left in a right turn.
        float pitch = Mathf.Clamp(-longitudinalAcceleration * .005f, -.065f, .05f);
        float roll = 0;
        // A separate, bounded visual yaw spring eases into the slide and
        // catches back up after release. This never changes the solver's
        // chassis heading, travel arc, drift angle or steering input.
        float chassisYaw = transform.eulerAngles.y;
        float visualYawOffset = 0;
        if (!visualHeadingInitialized)
        {
            visualHeading = chassisYaw;
            visualYawVelocity = 0;
            visualHeadingInitialized = true;
        }
        else
        {
            visualHeading = Mathf.SmoothDampAngle(visualHeading,chassisYaw,ref visualYawVelocity,.105f,720,dt);
            const float maxLag = 4.5f;
            visualYawOffset = Mathf.Clamp(Mathf.DeltaAngle(chassisYaw,visualHeading),-maxLag,maxLag);
            visualHeading = chassisYaw+visualYawOffset;
            // The outward weight transfer follows the curved travel path,
            // not just the visually exaggerated chassis angle.
            float travelLoad = Mathf.Clamp(travelRate*Speed/16f,-1,1);
            float moving = Mathf.SmoothStep(0,1,Mathf.InverseLerp(1,7,Speed));
            roll = Mathf.Clamp(travelLoad*.112f+steering*Mathf.Lerp(.013f,.030f,DriftIntensity)*moving,-.14f,.14f);
            pitch = Mathf.Clamp(-longitudinalAcceleration*.0065f,-.076f,.064f);
        }
        bodySpring = Vector3.SmoothDamp(bodySpring, new Vector3(pitch, heave, roll),
            ref springVelocity, .16f, Mathf.Infinity, dt);
        Quaternion visualLean=Quaternion.Euler(0,visualYawOffset,0)
            * Quaternion.Euler(bodySpring.x*Mathf.Rad2Deg,0,bodySpring.z*Mathf.Rad2Deg);
        Vector3 pivot=new Vector3(0,.55f,0);
        bodyVisual.localRotation=slopeRotation*visualLean;
        // Terrain tilt pivots about the support plane, while inertia lean
        // still pivots about the sprung center of the chassis.
        bodyVisual.localPosition=Vector3.up*(terrainRideOffset+bodySpring.y)
            + slopeRotation*(pivot-visualLean*pivot);
        if (presentation) presentation.UpdateWheelSuspension(dt);
    }
}
