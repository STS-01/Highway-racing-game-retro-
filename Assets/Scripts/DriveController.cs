using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public sealed class DriveController : MonoBehaviour
{
    public float maxSpeed = 120f / 3.6f;
    public float brakeStrength = 6.05f;
    const float StopSpeed = .75f; // m/s, settles the last few km/h without sideways creep
    public bool BrakeLightsOn => (pedal > .05f && !reverseSelected) || reverseBraking || handbrake > .10f;
    public bool ReverseGear => reverseSelected;
    public float Handbrake => handbrake;
    public float RearWheelSpin => rearWheelSpin;
    public float ArcadeDrift => arcadeDrift;
    public bool ArcadeEntryReady => arcadeEntryWindow > .01f;
    public Transform bodyVisual;
    public Camera followCamera;
    public float Steering => steering;
    public Vector3 WorldVelocity => velocity;
    public int Gear => gear;
    public float EngineRpm => rpm;
    public float Speed => velocity.magnitude;
    // Signed angle from the chassis heading to the direction of travel.
    public float DriftAngle => reverseSelected || velocity.sqrMagnitude < .01f ? 0 :
        Mathf.DeltaAngle(transform.eulerAngles.y, Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg);
    public float Slip => DriftAngle;
    public bool IsDrifting { get; private set; }
    public bool OwnsCollider(Collider collider) => collider &&
        (collider.transform == transform || collider.transform.IsChildOf(transform));
    const float DriftEnter = 12f, DriftExit = 8f;

    CharacterController controller;
    BoxCollider footprint;
    readonly Collider[] overlapHits = new Collider[24];
    readonly RaycastHit[] sweepHits = new RaycastHit[24];
    // Match the shorter body, with a small bumper clearance margin.
    static readonly Vector3 FootHalf = new Vector3(.86f,.19f,1.76f);
    static readonly Vector3 FootCenter = new Vector3(0,.59f,0);
    Vector3 velocity;
    float yawRate, steering, handbrake, pedal, vertical, reverseTime;
    bool reverseSelected, reverseBraking;
    float rearWheelSpin;
    float arcadeDrift, arcadeDirection, arcadeEntryWindow, arcadeTravelRate;
    // Rear-lock rotation assist with a short, progressive grip recovery.
    float handbrakeSlide;
    int gear = 1;
    float rpm = 900, shiftTime;
    Vector3 wallNormal;
    bool hitGuardrail;
    float lateralAcceleration, longitudinalAcceleration;
    Quaternion slopeRotation = Quaternion.identity;
    Vector3 bodySpring, springVelocity;
    float heave, terrainRideOffset;
    float visualHeading, visualYawVelocity, railVisualContactTime;
    bool visualHeadingInitialized;
    CarPresentation presentation;
    readonly RaycastHit[] wheelHits = new RaycastHit[32];
    readonly Vector3[] wheelGroundPoints = new Vector3[4];
    readonly bool[] wheelGroundValid = new bool[4];
    readonly float[] supportHeights = new float[4];
    Vector3 groundNormal = Vector3.up;
    static readonly float[] Ratios = { 3.60f, 2.35f, 1.72f, 1.34f, 1.08f, .88f };

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        var shape = new GameObject("Car collision footprint");
        shape.transform.SetParent(transform,false);
        shape.transform.localPosition = FootCenter;
        footprint = shape.AddComponent<BoxCollider>();
        footprint.size = FootHalf * 2;
        footprint.isTrigger = true;
    }
    void Start() { presentation = GetComponent<CarPresentation>(); }

    void UpdateDriftState()
    {
        // Reverse driving and near-zero speeds do not count as drifting.
        bool eligible = Speed > 5 && Vector3.Dot(velocity, transform.forward) > 1;
        float angle = Mathf.Abs(DriftAngle);
        IsDrifting = eligible && angle >= (IsDrifting ? DriftExit : DriftEnter);
    }

    void Update()
    {
        railVisualContactTime = Mathf.Max(0,railVisualContactTime-Time.deltaTime);
        float throttle = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f;
        float brake = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f;
        float steer = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0)
                    - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
        bool handbrakePressed = Input.GetKey(KeyCode.Space);
        float frame = Mathf.Min(Time.deltaTime, .08f);
        if (frame <= 0) return;
        int steps = Mathf.CeilToInt(frame / .01f);
        float dt = frame / steps;
        for (int i = 0; i < steps; i++)
        {
            if (SimulateReverse(dt,throttle,brake,steer,handbrakePressed)) continue;
            SimulateArcade(dt,throttle,brake,steer,handbrakePressed);
        }
        UpdateDriftState();
    }

    // A held S selects reverse only from near-rest. Once selected, the
    // drivetrain remains in reverse while coasting until W brings it to a
    // stop. The forward solvers still handle every normal driving step.
    bool SimulateReverse(float dt, float throttle, float brake, float steer, bool handbrakePressed)
    {
        bool reverseRequest = brake > .01f && throttle < .01f;
        reverseBraking = false;
        if (!reverseSelected)
        {
            if (!reverseRequest || Speed > StopSpeed)
            {
                reverseTime = 0;
                return false;
            }
            // Stop against the grade while waiting to engage reverse; do not
            // let tiny forward velocities repeatedly reset the hold timer.
            reverseTime += dt;
            velocity = Vector3.zero;
            if (reverseTime >= .65f) reverseSelected = true;
        }
        else if (throttle > .01f && brake < .01f && Speed < .08f)
        {
            reverseSelected = false;
            reverseTime = 0;
            velocity = Vector3.zero;
            yawRate = 0;
            return false;
        }

        float previous = Mathf.Max(0,-Vector3.Dot(velocity,transform.forward));
        float speed = previous;
        steering = Mathf.MoveTowards(steering,steer,dt*8);
        pedal = Mathf.MoveTowards(pedal,brake,dt*7);
        handbrake = Mathf.MoveTowards(handbrake,handbrakePressed ? 1 : 0,dt*(handbrakePressed ? 14 : 20));
        bool noPedals = throttle < .01f && brake < .01f;
        if (reverseSelected)
        {
            float reverseLimit = maxSpeed*.30f;
            float grade = Mathf.Clamp(10f*Vector3.Dot(groundNormal,transform.forward),-3.5f,3.5f);
            if (reverseRequest)
                speed = Mathf.Clamp(speed+(6f*pedal-grade)*dt,0,reverseLimit);
            else if (!noPedals)
            {
                reverseBraking = speed > .08f;
                speed = Mathf.MoveTowards(speed,0,brakeStrength*dt);
            }
            else
            {
                speed = Mathf.MoveTowards(speed,0,.9f*dt);
                if (speed >= StopSpeed) speed = Mathf.Clamp(speed-grade*dt,0,reverseLimit);
                else speed = 0;
            }
            speed = Mathf.MoveTowards(speed,0,handbrake*1.5f*dt);
            float desiredYaw = -steering*Mathf.Min(speed/4f,1.4f);
            yawRate = speed > .01f ? Mathf.Lerp(yawRate,desiredYaw,1-Mathf.Exp(-14*dt)) : 0;
            transform.Rotate(0,yawRate*dt*Mathf.Rad2Deg,0,Space.World);
            velocity = -transform.forward*speed;
        }
        else
        {
            speed = 0;
            yawRate = 0;
            velocity = Vector3.zero;
        }
        arcadeDrift = arcadeDirection = arcadeEntryWindow = arcadeTravelRate = handbrakeSlide = 0;
        rearWheelSpin = 0;
        gear = 1; shiftTime = 0;
        rpm = Mathf.MoveTowards(rpm,Mathf.Clamp(900+speed*360,900,5500),13000*dt);
        float blend = 1-Mathf.Exp(-8*dt);
        longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,(previous-speed)/dt,blend);
        lateralAcceleration = Mathf.Lerp(lateralAcceleration,-speed*yawRate,blend);
        MoveVehicle(dt,noPedals || !reverseSelected);
        return true;
    }

    // Original arcade handling: pedal timing primes a slide; steering bends
    // world velocity and the chassis develops a separate, smoothly changing
    // heading offset. No road following, snap-to-apex or scripted route.
    void SimulateArcade(float dt, float throttle, float brake, float steer, bool handbrakePressed)
    {
        Vector3 previousVelocity = velocity;
        float speed = velocity.magnitude;
        float longitudinal = Vector3.Dot(velocity,transform.forward);
        bool reversing = longitudinal < -.01f && longitudinal < -speed*.5f;
        bool noPedals = throttle < .01f && brake < .01f;
        steering = Mathf.MoveTowards(steering,steer,dt*(Mathf.Abs(steer) < .01f ? 9 : 8));
        handbrake = Mathf.MoveTowards(handbrake,handbrakePressed ? 1 : 0,dt*(handbrakePressed ? 14 : 20));
        pedal = Mathf.MoveTowards(pedal,brake,dt*(brake > pedal ? 7 : 9));
        // Brake or lift ahead of a corner, then steer in and reapply power.
        // The input window survives a brief brake-to-throttle transition.
        arcadeEntryWindow = Mathf.Max(0,arcadeEntryWindow-dt);
        float entrySpeed = handbrakePressed ? 3.4f : 4.5f;
        if (!reversing && speed > entrySpeed && (brake > .01f || throttle < .01f || handbrakePressed))
            arcadeEntryWindow = .48f;
        float steerAmount = Mathf.Abs(steering);
        bool entry = !reversing && speed > entrySpeed && steerAmount > .24f && arcadeEntryWindow > 0;
        if (arcadeDrift < .08f)
            arcadeDirection = entry ? Mathf.Sign(steering) : 0;
        bool opposite = arcadeDirection*steering < -.12f;
        bool same = arcadeDirection*steering > .12f;
        float moving = Mathf.SmoothStep(0,1,Mathf.InverseLerp(3,7,speed));

        // Normal drift is the existing lift/brake entry. Space also unloads
        // the rear axle: increase rotation and reduce the path radius only
        // while steering into the slide. On release, return to normal grip
        // progressively, without snapping the travel direction or body yaw.
        float lockGoal = !reversing && !opposite && same && speed > 3.4f
            ? handbrake * Mathf.SmoothStep(0,1,Mathf.InverseLerp(3.4f,7,speed))
                * Mathf.InverseLerp(.12f,.7f,steerAmount) : 0;
        float lockRecovery = opposite || reversing || speed < 3 ? 5f : same ? 1.45f : 2.8f;
        handbrakeSlide = Mathf.MoveTowards(handbrakeSlide,lockGoal,
            dt*(lockGoal > handbrakeSlide ? 7.5f : lockRecovery));
        float goal = 0;
        if (!reversing && !opposite)
        {
            if (entry && same) goal = moving * Mathf.Lerp(.68f,1,steerAmount);
            else if (same && throttle > .01f && arcadeDrift > .08f)
                goal = moving * Mathf.Lerp(.55f,1,steerAmount);
        }
        float fade = opposite ? 3.6f : speed < 3 ? 5f : same ? 1.45f : 2.0f;
        arcadeDrift = Mathf.MoveTowards(arcadeDrift,goal,
            dt*(goal>arcadeDrift ? Mathf.Lerp(4.5f,7.5f,handbrakeSlide) : fade));
        if (arcadeDrift < .001f && !entry) arcadeDirection = 0;

        // Speed is independent of the chassis yaw. Only pedals, slope and
        // modest rolling scrub change its magnitude, not an artificial
        // cancellation of sideways velocity.
        float signedSpeed = reversing ? -speed : speed;
        float grade = Mathf.Clamp(10f*Vector3.Dot(groundNormal,transform.forward),-3f,3f);
        if (throttle > .01f && brake < .01f)
        {
            reverseTime = 0;
            float driveAccel = 7.2f*Mathf.Lerp(1,.42f,Mathf.InverseLerp(0,maxSpeed,speed));
            // Full power maintains momentum in a tight slide rather than
            // launching the car past the corner's available radius.
            driveAccel *= Mathf.Lerp(1,.35f,arcadeDrift*steerAmount);
            // Locked rear wheels contribute no drive; front drive can carry
            // momentum. Releasing Space restores power without a speed jump.
            driveAccel *= Mathf.Lerp(1,.60f,handbrake);
            signedSpeed = Mathf.Min(maxSpeed,signedSpeed+dt*(signedSpeed < 0 ? 8f : driveAccel));
        }
        else if (brake > .01f)
        {
            // Reverse engagement is handled by the shared near-rest state.
            // A brake input during a slide must slow the current travel.
            signedSpeed = Mathf.MoveTowards(signedSpeed,0,8.8f*pedal*dt);
        }
        else { reverseTime = 0; signedSpeed = Mathf.MoveTowards(signedSpeed,0,(.9f+.28f*arcadeDrift)*dt); }
        if ((brake < .01f && throttle > .01f) || Mathf.Abs(signedSpeed) >= StopSpeed)
            signedSpeed += grade*dt;
        // Rear lock is a rotation tool, not a second service brake.
        signedSpeed = Mathf.MoveTowards(signedSpeed,0,handbrake*1.05f*dt);
        signedSpeed = Mathf.Clamp(signedSpeed,-maxSpeed*.30f,maxSpeed);
        // Uphill braking must not accidentally select reverse.
        if (!reversing && signedSpeed < 0) signedSpeed = 0;
        bool stopped = noPedals && Mathf.Abs(signedSpeed) < StopSpeed;
        if (stopped) signedSpeed = 0;
        float newSpeed = Mathf.Abs(signedSpeed);
        if (signedSpeed < -.01f)
        {
            arcadeDrift = arcadeDirection = arcadeTravelRate = handbrakeSlide = 0;
            yawRate = -steering*Mathf.Min(newSpeed/4.0f,1.4f);
            transform.Rotate(0,yawRate*dt*Mathf.Rad2Deg,0,Space.World);
            velocity = -transform.forward*newSpeed;
        }
        else if (newSpeed > .01f)
        {
            // At speed there is a deliberate cornering budget: braking/lift
            // reduces understeer, and a prepared drift can take tight hairpins
            // at higher speed. Faster entrances will still run wide.
            float speedFactor = Mathf.InverseLerp(4,20,newSpeed);
            float radius = Mathf.Lerp(Mathf.Lerp(3.6f,12f,speedFactor),
                Mathf.Lerp(3.4f,8.5f,speedFactor),arcadeDrift);
            // A rear-lock slide cuts a noticeably tighter arc than a normal
            // drift, but the speed-dependent budget still limits fast entries.
            radius = Mathf.Lerp(radius,Mathf.Lerp(2.5f,6.3f,speedFactor),handbrakeSlide);
            float budget = Mathf.Lerp(15f,36f,arcadeDrift) *
                (throttle > .01f && brake < .01f ? 1 : 1.12f);
            budget *= Mathf.Lerp(1,1.35f,handbrakeSlide);
            float maxTurn = Mathf.Min(Mathf.Lerp(2.6f,3.2f,handbrakeSlide),
                Mathf.Min(newSpeed/radius,budget/Mathf.Max(newSpeed,1)));
            // During a countersteer, unwind the chassis before reversing the
            // travel arc. It still curves from driver input, never a road spline.
            float pathSteer = opposite
                ? Mathf.Lerp(steering,arcadeDirection*Mathf.Min(.55f,arcadeDrift),arcadeDrift) : steering;
            float turnGoal = pathSteer*maxTurn;
            arcadeTravelRate = Mathf.Lerp(arcadeTravelRate,turnGoal,1-Mathf.Exp(-14*dt));
            // Use the current travel direction (including rail collisions).
            float oldTravel = speed > .25f && !reversing
                ? Mathf.Atan2(previousVelocity.x,previousVelocity.z)*Mathf.Rad2Deg : transform.eulerAngles.y;
            float travelYaw = oldTravel+arcadeTravelRate*dt*Mathf.Rad2Deg;
            velocity = Quaternion.Euler(0,travelYaw,0)*Vector3.forward*newSpeed;
            float oldOffset = Mathf.DeltaAngle(oldTravel,transform.eulerAngles.y);
            float normalAngle = Mathf.Lerp(24f,38f,speedFactor);
            float lockAngle = Mathf.Lerp(43f,56f,speedFactor);
            float offsetGoal = arcadeDirection*arcadeDrift*Mathf.Lerp(normalAngle,lockAngle,handbrakeSlide);
            // Body follows the actual travel direction plus slide angle.
            // Same-direction throttle and steering preserve the slide after
            // releasing Space; countersteer or neutral unwinds it smoothly.
            // Build the slide quickly, then ease the final few degrees in.
            // Countersteering and drift release retain their responsive rates.
            float error = Mathf.Abs(offsetGoal-oldOffset);
            bool buildingAngle = !opposite && arcadeDirection*oldOffset >= 0
                && arcadeDirection*offsetGoal > arcadeDirection*oldOffset;
            float step = dt*(opposite ? 100f : Mathf.Lerp(65f,110f,handbrakeSlide));
            if (buildingAngle)
                step = Mathf.Min(step,error*(1-Mathf.Exp(-Mathf.Lerp(8.5f,12f,handbrakeSlide)*dt)));
            float offset = error < .06f ? offsetGoal : Mathf.MoveTowards(oldOffset,offsetGoal,step);
            float bodyYaw = travelYaw+offset;
            yawRate = Mathf.DeltaAngle(transform.eulerAngles.y,bodyYaw)*Mathf.Deg2Rad/dt;
            transform.rotation = Quaternion.Euler(0,bodyYaw,0);
        }
        else
        {
            velocity = Vector3.zero;
            yawRate = arcadeTravelRate = handbrakeSlide = 0;
        }
        rearWheelSpin = Mathf.MoveTowards(rearWheelSpin,arcadeDrift*throttle*(1-handbrake)*.35f,dt*4);
        // Gear and revs remain an arcade estimate, using speed and wheelspin.
        float wheelRpm = newSpeed/(2*Mathf.PI*.34f)*60;
        shiftTime = Mathf.Max(0,shiftTime-dt);
        float gearRpm = wheelRpm*Ratios[gear-1]*6.8f;
        if (shiftTime <= 0)
        {
            if (gearRpm > 6200 && gear < 6) { gear++; shiftTime=.18f; }
            else if (gearRpm < 3000 && gear > 1) { gear--; shiftTime=.18f; }
        }
        rpm = Mathf.MoveTowards(rpm,Mathf.Clamp(wheelRpm*Ratios[gear-1]*6.8f*(1+rearWheelSpin),900,7000),dt*14000);
        Vector3 accel = (velocity-previousVelocity)/dt;
        float blend = 1-Mathf.Exp(-8*dt);
        lateralAcceleration = Mathf.Lerp(lateralAcceleration,Mathf.Clamp(Vector3.Dot(accel,transform.right),-13,13),blend);
        longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,Mathf.Clamp((newSpeed-speed)/dt,-20,20),blend);
        MoveVehicle(dt,noPedals);
    }

    // Shared collision and grounding path for forward and reverse.
    void MoveVehicle(float dt, bool noPedals)
    {
        ResolveRailOverlap();
        // Avoid repeatedly pushing a stationary controller down the grade.
        // Airborne cars still settle onto the road before the hold engages.
        if (noPedals && velocity.sqrMagnitude < .000001f && controller.isGrounded)
        {
            vertical = 0;
            return;
        }
        vertical = controller.isGrounded ? -2 : vertical - 24 * dt;
        wallNormal = Vector3.zero;
        hitGuardrail = false;
        Vector3 movement = SweepRail(velocity * dt, dt);
        var hit = controller.Move(movement + Vector3.up * vertical * dt);
        if ((hit & CollisionFlags.Sides) != 0)
        {
            if (wallNormal.sqrMagnitude > .5f)
            {
                float impact = Mathf.Max(0, -Vector3.Dot(velocity, wallNormal));
                Vector3 tangent = velocity + wallNormal * impact;
                if (hitGuardrail)
                {
                    float loss = .12f * Mathf.Min(impact, tangent.magnitude * .2f) + .12f * 6 * dt;
                    tangent = Vector3.MoveTowards(tangent, Vector3.zero, loss);
                }
                velocity = tangent;
                velocity.y = 0;
            }
            else
            {
                Vector3 actual = controller.velocity; actual.y = 0;
                if (actual.magnitude < velocity.magnitude) velocity = actual;
            }
            yawRate *= Mathf.Exp(-8 * dt);
        }
        if (noPedals && velocity.sqrMagnitude < StopSpeed * StopSpeed) velocity = Vector3.zero;
    }

    static bool IsRail(Collider c) => c && c.name.StartsWith("GuardrailCollision");

    Vector3 RailContactNormal(Collider rail, Vector3 contact, Vector3 fallback)
    {
        var world = rail.GetComponentInParent<PrototypeWorld>();
        Vector3 normal = world ? world.RailNormal(rail,contact,transform.position) : Vector3.zero;
        if (normal.sqrMagnitude < .5f)
            normal = Vector3.ProjectOnPlane(fallback,Vector3.up).normalized;
        return normal;
    }

    void ResolveRailOverlap()
    {
        Vector3 center = transform.TransformPoint(FootCenter);
        int count = Physics.OverlapBoxNonAlloc(center, FootHalf, overlapHits, transform.rotation,
            ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider rail = overlapHits[i];
            if (!IsRail(rail)) continue;
            if (!Physics.ComputePenetration(footprint, transform.TransformPoint(FootCenter), transform.rotation,
                rail, rail.transform.position, rail.transform.rotation, out Vector3 normal, out float depth)) continue;
            if (Mathf.Abs(normal.y) > .85f) continue;
            normal = RailContactNormal(rail,transform.TransformPoint(FootCenter),normal);
            if (normal.sqrMagnitude < .5f) continue;
            railVisualContactTime = .15f;
            controller.Move(normal * (Mathf.Min(depth,.4f) + .015f));
            float into = Vector3.Dot(velocity,normal);
            if (into < 0) velocity -= normal * into;
        }
    }

    Vector3 SweepRail(Vector3 movement, float dt)
    {
        float distance = movement.magnitude;
        if (distance < .00001f) return movement;
        Vector3 direction = movement / distance;
        int count = Physics.BoxCastNonAlloc(transform.TransformPoint(FootCenter), FootHalf,
            direction, sweepHits, transform.rotation, distance + .025f, ~0, QueryTriggerInteraction.Ignore);
        float nearest = distance + .025f;
        Vector3 normal = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            var h = sweepHits[i];
            if (!IsRail(h.collider) || h.distance >= nearest) continue;
            // For a cast that starts in contact, Unity can return distance=0
            // and -direction instead of the rail's true side normal.
            bool initialContact = h.distance <= .0001f;
            Vector3 contact = initialContact ? transform.TransformPoint(FootCenter) : h.point;
            Vector3 n = RailContactNormal(h.collider,contact,initialContact ? Vector3.zero : h.normal);
            if (n.sqrMagnitude < .5f || Vector3.Dot(direction,n) >= -.0001f) continue;
            nearest = h.distance; normal = n;
        }
        if (normal == Vector3.zero) return movement;
        railVisualContactTime = .15f;
        float allowed = Mathf.Clamp(nearest - .02f,0,distance);
        Vector3 remainder = Vector3.ProjectOnPlane(direction * (distance-allowed),normal);
        float into = Vector3.Dot(velocity,normal);
        if (into < 0) velocity -= normal * into;
        // A light rail scrape should guide the car along the rail.
        if (velocity.sqrMagnitude > 9 && Vector3.Dot(transform.forward,normal) < -.05f
            && Vector3.Dot(velocity,transform.forward) > 0)
        {
            Quaternion along = Quaternion.LookRotation(velocity.normalized,Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation,along,65f*dt);
            yawRate = Mathf.MoveTowards(yawRate,0,3f*dt);
        }
        return direction * allowed + remainder;
    }

    // Only road, shoulder, terrain and the two paved stage areas may
    // support the suspension. Guardrails/buildings must not tilt the car.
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
        int grounded=0;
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
            normalSum+=best.normal; grounded++;
        }
        if(!controller.isGrounded && highestSupport<-.60f)
        {
            grounded=0;
            for(int i=0;i<4;i++) wheelGroundValid[i]=false;
        }
        if(grounded==0)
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
        // Capsule contact alone can leave the chassis floating above a
        // slope because its rounded underside touches uphill first.
        float center=0;
        for(int i=0;i<4;i++)
        {
            if(!wheelGroundValid[i]) continue;
            float x=i%2==0 ? -.75f : .75f,z=i<2 ? axle : -axle;
            center+=supportHeights[i]-dx*x-dz*z;
        }
        center/=grounded;
        terrainRideOffset=Mathf.Lerp(terrainRideOffset,Mathf.Clamp(center+.025f,-.65f,.45f),1-Mathf.Exp(-12*dt));
        // Small remaining suspension compliance, separate from the mean
        // terrain elevation so a hill does not double-shift the chassis.
        heave=Mathf.Clamp((center-terrainRideOffset)*.12f,-.035f,.035f);
    }

    void LateUpdate()
    {
        if (!bodyVisual || Time.deltaTime <= 0) return;
        float dt = Mathf.Min(Time.deltaTime, .05f);
        SampleTerrain(dt);
        // Positive roll around local +Z leans the roof left in a right turn.
        float pitch = Mathf.Clamp(-longitudinalAcceleration * .005f, -.065f, .05f);
        float roll = Mathf.Clamp(lateralAcceleration * .006f, -.075f, .075f);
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
            float maxLag = railVisualContactTime > 0 ? .8f : 4.5f;
            visualYawOffset = Mathf.Clamp(Mathf.DeltaAngle(chassisYaw,visualHeading),-maxLag,maxLag);
            visualHeading = chassisYaw+visualYawOffset;
            // The outward weight transfer follows the curved travel path,
            // not just the visually exaggerated chassis angle.
            float travelLoad = Mathf.Clamp(arcadeTravelRate*Speed/16f,-1,1);
            float moving = Mathf.SmoothStep(0,1,Mathf.InverseLerp(1,7,Speed));
            roll = Mathf.Clamp(travelLoad*.13f+steering*Mathf.Lerp(.015f,.035f,arcadeDrift)*moving,-.16f,.16f);
            pitch = Mathf.Clamp(-longitudinalAcceleration*.0075f,-.09f,.075f);
        }
        bodySpring = Vector3.SmoothDamp(bodySpring, new Vector3(pitch, heave, roll),
            ref springVelocity, .19f, Mathf.Infinity, dt);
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

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (IsDrivingSurface(hit.collider) && hit.normal.y >= Mathf.Cos(controller.slopeLimit*Mathf.Deg2Rad)) return;
        if (Mathf.Abs(hit.normal.y) > .65f) return;
        bool rail = IsRail(hit.collider);
        if (rail) railVisualContactTime = .15f;
        Vector3 normal = rail ? RailContactNormal(hit.collider,hit.point,hit.normal)
            : Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
        if (normal.sqrMagnitude < .5f) return;
        if (wallNormal == Vector3.zero || Vector3.Dot(velocity, normal) < Vector3.Dot(velocity, wallNormal))
        {
            wallNormal = normal;
            hitGuardrail = rail;
        }
    }
}
