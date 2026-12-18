using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public sealed class DriveController : MonoBehaviour
{
    public float maxSpeed = 120f / 3.6f;
    public float acceleration = 5.2f, brakeStrength = 6.05f;
    public float frontTorqueShare = .45f;
    // Full lock uses sliding friction rather than normal rolling-tire grip.
    public float handbrakeDeceleration = 2.8f;
    public float steeringResponse = 6.5f;
    public float driftAssist = 1f;
    public float frontTireGrip = 4.1f, rearTireGrip = 4.6f;
    [Range(.08f,1f)] public float lockedRearGrip = .12f;
    const float StopSpeed = .75f; // m/s, settles the last few km/h without sideways creep
    public bool BrakeLightsOn => (pedal > .05f && !reverseSelected) || reverseBraking || handbrake > .10f;
    public bool ReverseGear => reverseSelected;
    public float Handbrake => handbrake;
    public float RearWheelSpin => rearWheelSpin;
    public float ActiveFrontTorqueShare { get; private set; } = .45f;
    public float PowerSlip => powerSlip;
    public bool ArcadeMode { get; private set; }
    public float ArcadeDrift => arcadeDrift;
    public bool ArcadeEntryReady => arcadeEntryWindow > .01f;
    public bool ModeSwitchBlocked => modeSwitchNotice > 0;
    public float FrontSlipDegrees { get; private set; }
    public float RearSlipDegrees { get; private set; }
    public float Understeer { get; private set; }
    public float Oversteer { get; private set; }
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
    float rearSlide, rearWheelSpin, loadTransfer, powerSlip;
    // The lever can release immediately without the tires regaining lateral grip instantly.
    float rearGripRecovery;
    float arcadeDrift, arcadeDirection, arcadeEntryWindow, arcadeTravelRate, modeSwitchNotice;
    int gear = 1;
    float rpm = 900, shiftTime;
    Vector3 wallNormal;
    bool hitGuardrail;
    float lateralAcceleration, longitudinalAcceleration;
    Quaternion slopeRotation = Quaternion.identity;
    Vector3 bodySpring, springVelocity;
    float heave;
    float visualHeading, visualYawVelocity, railVisualContactTime;
    bool visualHeadingInitialized;
    CarPresentation presentation;
    readonly RaycastHit[] wheelHits = new RaycastHit[16];
    readonly float[] wheelHeights = { .34f, .34f, .34f, .34f };
    Vector3 groundNormal = Vector3.up;
    static readonly float[] Ratios = { 3.60f, 2.35f, 1.72f, 1.34f, 1.08f, .88f };
    static readonly float[] DriveScale = { 1, .86f, .73f, .62f, .53f, .46f };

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
        IsDrifting = (eligible || (Speed > 2.5f && powerSlip > .35f)) && angle >= (IsDrifting ? DriftExit : DriftEnter);
    }

    void Update()
    {
        modeSwitchNotice = Mathf.Max(0,modeSwitchNotice-Time.deltaTime);
        railVisualContactTime = Mathf.Max(0,railVisualContactTime-Time.deltaTime);
        if (Input.GetKeyDown(KeyCode.P)) ToggleDrivingMode();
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
            if (ArcadeMode) SimulateArcade(dt,throttle,brake,steer,handbrakePressed);
            else Simulate(dt, throttle, brake, steer, handbrakePressed);
        }
        UpdateDriftState();
    }

    public void ToggleDrivingMode()
    {
        // Switching solvers mid-slide would abruptly change the car's response.
        if (Speed > 1.35f) { modeSwitchNotice = 2.5f; return; }
        ArcadeMode = !ArcadeMode;
        modeSwitchNotice = 0;
        rearSlide = rearWheelSpin = powerSlip = rearGripRecovery = loadTransfer = 0;
        arcadeDrift = arcadeDirection = arcadeEntryWindow = arcadeTravelRate = 0;
        steering = handbrake = pedal = reverseTime = yawRate = shiftTime = 0;
        reverseSelected = reverseBraking = false;
        Understeer = Oversteer = FrontSlipDegrees = RearSlipDegrees = 0;
        ActiveFrontTorqueShare = frontTorqueShare;
        IsDrifting = false;
        gear = 1;
        rpm = 900;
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
        steering = Mathf.MoveTowards(steering,steer,dt*(ArcadeMode ? 8 : steeringResponse));
        pedal = Mathf.MoveTowards(pedal,brake,dt*(ArcadeMode ? 7 : 3));
        handbrake = Mathf.MoveTowards(handbrake,handbrakePressed ? 1 : 0,dt*(handbrakePressed ? 14 : 20));
        bool noPedals = throttle < .01f && brake < .01f;
        if (reverseSelected)
        {
            float reverseLimit = maxSpeed*(ArcadeMode ? .30f : .35f);
            float grade = Mathf.Clamp((ArcadeMode ? 10f : 24f)*Vector3.Dot(groundNormal,transform.forward),-3.5f,3.5f);
            if (reverseRequest)
                speed = Mathf.Clamp(speed+((ArcadeMode ? 6f : 9f)*pedal-grade)*dt,0,reverseLimit);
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
            speed = Mathf.MoveTowards(speed,0,handbrake*(ArcadeMode ? 1.5f : handbrakeDeceleration)*dt);
            float desiredYaw = ArcadeMode ? -steering*Mathf.Min(speed/4f,1.4f)
                : Mathf.Clamp(-speed/2.2f*Mathf.Tan(steering*.70f),-1.4f,1.4f);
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
        arcadeDrift = arcadeDirection = arcadeEntryWindow = arcadeTravelRate = 0;
        rearSlide = rearWheelSpin = powerSlip = rearGripRecovery = loadTransfer = 0;
        FrontSlipDegrees = RearSlipDegrees = Understeer = Oversteer = 0;
        ActiveFrontTorqueShare = frontTorqueShare;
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
        if (!reversing && speed > 4.5f && (brake > .01f || throttle < .01f || handbrakePressed))
            arcadeEntryWindow = .48f;
        float steerAmount = Mathf.Abs(steering);
        bool entry = !reversing && speed > 4.5f && steerAmount > .24f && arcadeEntryWindow > 0;
        if (arcadeDrift < .08f)
            arcadeDirection = entry ? Mathf.Sign(steering) : 0;
        bool opposite = arcadeDirection*steering < -.12f;
        bool same = arcadeDirection*steering > .12f;
        float moving = Mathf.SmoothStep(0,1,Mathf.InverseLerp(3,7,speed));
        float goal = 0;
        if (!reversing && !opposite)
        {
            if (entry && same) goal = moving * Mathf.Lerp(.68f,1,steerAmount);
            else if (same && throttle > .01f && arcadeDrift > .08f)
                goal = moving * Mathf.Lerp(.55f,1,steerAmount);
        }
        float fade = opposite ? 3.6f : speed < 3 ? 5f : same ? 1.45f : 2.0f;
        arcadeDrift = Mathf.MoveTowards(arcadeDrift,goal,dt*(goal>arcadeDrift ? 4.5f : fade));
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
        signedSpeed = Mathf.MoveTowards(signedSpeed,0,handbrake*1.5f*dt);
        signedSpeed = Mathf.Clamp(signedSpeed,-maxSpeed*.30f,maxSpeed);
        // Uphill braking must not accidentally select reverse.
        if (!reversing && signedSpeed < 0) signedSpeed = 0;
        bool stopped = noPedals && Mathf.Abs(signedSpeed) < StopSpeed;
        if (stopped) signedSpeed = 0;
        float newSpeed = Mathf.Abs(signedSpeed);
        if (signedSpeed < -.01f)
        {
            arcadeDrift = arcadeDirection = arcadeTravelRate = 0;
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
            float budget = Mathf.Lerp(15f,36f,arcadeDrift) *
                (throttle > .01f && brake < .01f ? 1 : 1.12f);
            float maxTurn = Mathf.Min(2.6f,Mathf.Min(newSpeed/radius,budget/Mathf.Max(newSpeed,1)));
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
            float offsetGoal = arcadeDirection*arcadeDrift*Mathf.Lerp(24f,38f,speedFactor);
            // Body follows the actual travel direction plus slide angle.
            // Same-direction throttle and steering preserve the slide after
            // releasing Space; countersteer or neutral unwinds it smoothly.
            // Build the slide quickly, then ease the final few degrees in.
            // Countersteering and drift release retain their responsive rates.
            float error = Mathf.Abs(offsetGoal-oldOffset);
            bool buildingAngle = !opposite && arcadeDirection*oldOffset >= 0
                && arcadeDirection*offsetGoal > arcadeDirection*oldOffset;
            float step = dt*(opposite ? 100f : 65f);
            if (buildingAngle)
                step = Mathf.Min(step,error*(1-Mathf.Exp(-8.5f*dt)));
            float offset = error < .06f ? offsetGoal : Mathf.MoveTowards(oldOffset,offsetGoal,step);
            float bodyYaw = travelYaw+offset;
            yawRate = Mathf.DeltaAngle(transform.eulerAngles.y,bodyYaw)*Mathf.Deg2Rad/dt;
            transform.rotation = Quaternion.Euler(0,bodyYaw,0);
        }
        else
        {
            velocity = Vector3.zero;
            yawRate = arcadeTravelRate = 0;
        }
        rearWheelSpin = Mathf.MoveTowards(rearWheelSpin,arcadeDrift*throttle*(1-handbrake)*.35f,dt*4);
        powerSlip = 0;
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
        // No fictitious per-axle slip telemetry in arcade mode.
        FrontSlipDegrees = RearSlipDegrees = Understeer = Oversteer = 0;
        Vector3 accel = (velocity-previousVelocity)/dt;
        float blend = 1-Mathf.Exp(-8*dt);
        lateralAcceleration = Mathf.Lerp(lateralAcceleration,Mathf.Clamp(Vector3.Dot(accel,transform.right),-13,13),blend);
        longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,Mathf.Clamp((newSpeed-speed)/dt,-20,20),blend);
        MoveVehicle(dt,noPedals);
    }

    void Simulate(float dt, float throttle, float brake, float steer, bool handbrakePressed)
    {
        handbrake = Mathf.MoveTowards(handbrake, handbrakePressed ? 1 : 0, dt * (handbrakePressed ? 14 : 20));
        pedal = Mathf.MoveTowards(pedal, brake, dt * (brake > pedal ? 3 : 6));
        float steerRate = steeringResponse * (Mathf.Abs(steer) < .01f ? 1.25f :
            Mathf.Sign(steer) != Mathf.Sign(steering) && Mathf.Abs(steering) > .1f ? 1.45f : 1);
        steering = Mathf.MoveTowards(steering, steer, steerRate * dt);
        Vector3 forward = transform.forward, right = transform.right;
        float longitudinal = Vector3.Dot(velocity, forward);
        float previousLongitudinal = longitudinal;
        float entrySpeed = velocity.magnitude;
        float entrySlip = Mathf.Atan2(Vector3.Dot(velocity,right),Mathf.Max(.01f,longitudinal));
        bool continuingDrift = throttle > .01f && steering*entrySlip < -.025f;
        bool correctingDrift = steering*entrySlip > .025f;
        // Retain lost rear lateral traction briefly after unlocking the wheels.
        // Recover faster when the driver countersteers, brakes, or stops.
        float recoverySpeed = entrySpeed < 2.5f || brake > .01f ? 6f
            : correctingDrift ? 4.2f : continuingDrift ? 1.65f : 2.8f;
        rearGripRecovery = Mathf.MoveTowards(rearGripRecovery,handbrakePressed ? 1 : 0,
            dt*(handbrakePressed ? 14f : recoverySpeed));
        // Rear grip is controlled by measured axle slip, not by a commanded drift
        // angle or a remembered steering direction. After the lever is released,
        // throttle can keep the disturbed rear tires sliding until they recover.
        float axleSlip = Mathf.Abs(Mathf.Atan2(Vector3.Dot(velocity,right) - yawRate*1.10f,
            Mathf.Max(Mathf.Abs(longitudinal),3)));
        bool canSlide = entrySpeed > 4 && longitudinal > 1;
        float axleSlide = canSlide ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(.10f,.48f,axleSlip)) : 0;
        float slideGoal = axleSlide * Mathf.Lerp(.65f,1,throttle);
        float recoveryRate = canSlide ? Mathf.Lerp(2.6f,.85f,throttle) : 6;
        rearSlide = Mathf.MoveTowards(rearSlide,slideGoal,dt*(slideGoal > rearSlide ? 7 : recoveryRate));
        // Driven wheel overspeed returns with power when the rear axle reconnects.
        // It affects engine revs and wheel animation; it is not a speed boost.
        // Wheelspin is calculated after the current torque request is known.
        shiftTime = Mathf.Max(0, shiftTime - dt);
        float wheelRpm = Mathf.Max(0, longitudinal) / (2 * Mathf.PI * .34f) * 60;
        float gearRpm = wheelRpm * Ratios[gear - 1] * 6.8f;
        if (shiftTime <= 0)
        {
            if (gearRpm > 6200 && gear < 6) { gear++; shiftTime = .18f; }
            else if (gearRpm < 3000 && gear > 1) { gear--; shiftTime = .18f; }
        }
        float drivenRpm = wheelRpm * Ratios[gear - 1] * 6.8f;
        float engineTarget = Mathf.Clamp(drivenRpm * (1 + rearWheelSpin), 900, 7000);
        rpm = Mathf.MoveTowards(rpm, engineTarget, 13000 * dt);
        if (throttle > 0 && brake < .01f)
        {
            reverseTime = 0;
            // Strong low-RPM torque, tapering smoothly toward the top of the rev range.
            float torque = Mathf.Lerp(1.08f,.88f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(1400,6200,rpm)));
            longitudinal = longitudinal < -.1f
                ? Mathf.MoveTowards(longitudinal, 0, brakeStrength * dt)
                : longitudinal + acceleration * dt * DriveScale[gear - 1] * torque * (shiftTime > 0 ? .2f : 1);
        }
        else if (brake > 0)
        {
            // Service brakes oppose the current longitudinal movement;
            // the shared reverse state selects reverse only at near-rest.
            longitudinal = Mathf.MoveTowards(longitudinal,0,brakeStrength * pedal * dt);
        }
        else { reverseTime = 0; longitudinal = Mathf.MoveTowards(longitudinal, 0, .85f * dt); }
        float requestedDrive = (longitudinal - previousLongitudinal) / dt;
        // Short gearing and near-full steering ask for extra rear-wheel torque at
        // low speed. The actual tire budget limits thrust; excess turns into
        // wheelspin, so a donut can form naturally without scripted yaw.
        float tightTurn = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.58f,.92f,Mathf.Abs(steering)));
        float lowSpeed = 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(8.5f,13f,entrySpeed));
        float torqueBias = throttle * tightTurn * lowSpeed * (1-handbrake)
            * (brake < .01f && (longitudinal >= -.5f || powerSlip > .35f && entrySpeed < 10f) ? 1 : 0);
        ActiveFrontTorqueShare = Mathf.Lerp(Mathf.Clamp01(frontTorqueShare),.22f,torqueBias);
        float rearDemand = Mathf.Max(0,requestedDrive)*(1-ActiveFrontTorqueShare)*.5f
            * Mathf.Lerp(1,2.7f,torqueBias);
        float rearAvailable = Mathf.Max(.5f,rearTireGrip*Mathf.Pow(Mathf.Clamp(1-loadTransfer,.55f,1.55f),.86f)
            * Mathf.Lerp(1,.44f,rearSlide));
        float lateralDemand = Mathf.Min(rearAvailable,36f*axleSlip);
        float utilization = Mathf.Sqrt(rearDemand*rearDemand + lateralDemand*lateralDemand)/rearAvailable;
        float spinRequest = torqueBias * Mathf.SmoothStep(0,1,Mathf.InverseLerp(.63f,1.15f,utilization));
        powerSlip = Mathf.MoveTowards(powerSlip,spinRequest,dt*(spinRequest > powerSlip ? 4.5f : 3.5f));
        float spinGoal = brake < .01f ? Mathf.Max(powerSlip*.95f,canSlide ? rearSlide*throttle*.36f : 0)*(1-handbrake) : 0;
        rearWheelSpin = Mathf.MoveTowards(rearWheelSpin,spinGoal,dt*(spinGoal > rearWheelSpin ? 3.5f : 5));
        // Static grip at rest. Do not feed gravity or collision motion back into
        // the horizontal velocity of a parked car.
        bool noPedals = throttle < .01f && brake < .01f;
        if (noPedals && velocity.sqrMagnitude < StopSpeed * StopSpeed)
        {
            velocity = Vector3.zero;
            yawRate = 0;
            requestedDrive = 0;
        }
        float grade = 0;
        if (!noPedals || velocity.sqrMagnitude >= StopSpeed * StopSpeed)
            grade = Mathf.Clamp(24 * Vector3.Dot(groundNormal, forward), -12, 12);
        float blend = 1 - Mathf.Exp(-8 * dt);
        // Rally-style fore/aft load transfer: lifting/braking loads the
        // front axle; acceleration loads the rear. The parking brake's actual
        // drag also contributes, even with the front axle still under power.
        float accelerationDemand = requestedDrive * Mathf.Lerp(1,ActiveFrontTorqueShare,handbrake)
            - handbrakeDeceleration*handbrake;
        float transferGoal = entrySpeed > 2 ? Mathf.Clamp(-accelerationDemand*.065f,-.32f,.38f) : 0;
        loadTransfer = Mathf.Lerp(loadTransfer,transferGoal,1-Mathf.Exp(-9*dt));
        longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,
            Mathf.Clamp(accelerationDemand + grade, -20, 20), blend);
        Vector3 beforeTires = velocity;
        // Four contact patches share the engine and service brakes. The handbrake
        // releases rear drive and reduces rear grip while the front axle can pull.
        float sub = dt / 4;
        for (int i = 0; i < 4; i++)
        {
            forward = transform.forward; right = transform.right;
            float f = Vector3.Dot(velocity,forward), lateral = Vector3.Dot(velocity,right);
            float speed = velocity.magnitude;
            // Use total planar speed. During a drift the forward component may
            // be nearly zero even though the car is still travelling quickly.
            float dynamic = Mathf.SmoothStep(0,1,Mathf.InverseLerp(Mathf.Lerp(2,.8f,powerSlip),Mathf.Lerp(7,2.8f,powerSlip),speed));
            float slipAngle = speed > .1f ? Mathf.Atan2(lateral,f) : 0;
            bool forwardTravel = f > -.12f * speed;
            float slide = forwardTravel ? Mathf.SmoothStep(0,1,
                Mathf.InverseLerp(.12f,.55f,Mathf.Abs(slipAngle))) : 0;
            float steerAngle = steering * Mathf.Lerp(.82f,.33f,Mathf.InverseLerp(5,33,speed));
            float frontShare = brake > 0 ? .62f : ActiveFrontTorqueShare;
            Vector3 force = Vector3.zero, rollingSideForce = Vector3.zero;
            float moment = 0, frontSlipSum = 0, rearSlipSum = 0;
            for (int wheel = 0; wheel < 4; wheel++)
            {
                bool front = wheel < 2;
                float x = wheel % 2 == 0 ? -.75f : .75f;
                float z = front ? 1.10f : -1.10f;
                float angle = front ? steerAngle : 0;
                float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                float wheelForward = f - yawRate * x;
                float wheelSide = lateral + yawRate * z;
                float tireForward = wheelForward * cos + wheelSide * sin;
                float tireSide = wheelSide * cos - wheelForward * sin;
                float load = front ? 1 + loadTransfer : 1 - loadTransfer;
                load *= 1 - Mathf.Clamp(lateralAcceleration * Mathf.Sign(x) * .035f,-.24f,.24f);
                // Load sensitivity: grip grows less than proportionally with
                // vertical load, so weight transfer also reduces total grip.
                float grip = (front ? frontTireGrip : rearTireGrip) * Mathf.Pow(Mathf.Clamp(load,.55f,1.55f),.86f);
                // The front wheels stay rolling and can steer during the lock. Give
                // the front axle a modest arcade cornering reserve in a real slide.
                if (!front) grip *= Mathf.Lerp(1,.44f,rearSlide);
                else grip *= Mathf.Lerp(1,1.65f,Mathf.Max(rearSlide,powerSlip)*(1-handbrake));
                grip = Mathf.Max(.1f,grip);
                float driveForce = requestedDrive * (front ? frontShare : 1-frontShare) * .5f;
                // Front drive remains connected; rear drive is blended out with the lock below.
                // A tire has a finite combined braking, acceleration and cornering budget.
                float reserve = front ? Mathf.Lerp(.98f,.66f,Mathf.Clamp01(Mathf.Abs(steerAngle)/.45f)) : .98f;
                driveForce = Mathf.Clamp(driveForce,-grip*reserve,grip*reserve);
                // Excess driven rear torque consumes the lateral traction budget
                // and produces wheelspin instead of accelerating indefinitely.
                float sideLimit = Mathf.Sqrt(Mathf.Max(0,grip*grip-driveForce*driveForce));
                if (!front)
                {
                    sideLimit *= Mathf.Lerp(1,.20f,powerSlip*(1-handbrake));
                    // Release mechanical braking immediately, but blend
                    // rolling lateral bite back in as the tire re-grips.
                    sideLimit *= Mathf.Lerp(1,.30f,rearGripRecovery);
                    driveForce *= Mathf.Lerp(1,.50f,powerSlip*(1-handbrake));
                }
                float slip = Mathf.Atan2(tireSide,Mathf.Max(Mathf.Abs(tireForward),3));
                float absSlip = Mathf.Abs(slip);
                if (front) frontSlipSum += absSlip;
                else rearSlipSum += absSlip;
                // A tire builds lateral force up to a peak and then loses
                // cornering efficiency. Excess front slip pushes the nose wide;
                // excess rear slip lets the tail rotate. Neither is a mode switch.
                float pastPeak = Mathf.SmoothStep(0,1,Mathf.InverseLerp(front ? .22f : .20f,
                    front ? .72f : .80f,absSlip));
                float slidingGrip = Mathf.Lerp(1,front ? Mathf.Lerp(.58f,.92f,powerSlip) : .74f,pastPeak);
                float sideForce = sideLimit > .001f
                    ? -sideLimit * (float)System.Math.Tanh((front ? 30f : 36f) * slip / sideLimit) * slidingGrip : 0;
                float localX = driveForce*sin + sideForce*cos;
                float localZ = driveForce*cos - sideForce*sin;
                // Track rolling lateral scrub separately from actual drivetrain
                // and locked-wheel brake forces. Power should not disappear into
                // the same correction that reduces excessive sideways drag.
                rollingSideForce += (right*sideForce*cos-forward*sideForce*sin)
                    * (front ? 1 : 1-handbrake);
                if (!front)
                {
                    // Locked tires oppose their own contact-patch motion in both
                    // directions. They cannot deliver engine torque or rolling grip.
                    float contactSpeed = Mathf.Sqrt(wheelForward*wheelForward + wheelSide*wheelSide);
                    float lockGrip = Mathf.Max(lockedRearGrip*rearTireGrip,handbrakeDeceleration*.5f);
                    float lockedScale = lockGrip * Mathf.Clamp(load,.75f,1.25f) / Mathf.Max(contactSpeed,1);
                    localX = Mathf.Lerp(localX,-wheelSide*lockedScale,handbrake);
                    localZ = Mathf.Lerp(localZ,-wheelForward*lockedScale,handbrake);
                }
                force += right*localX + forward*localZ;
                moment += z*localX - x*localZ;
            }
            // Yaw comes from the four tire forces. There is no commanded drift
            // angle, forced path curvature, or Space-dependent steering direction.
            float slowYaw = f / 2.20f * Mathf.Tan(steerAngle);
            // A small spin limiter only intervenes at excessive slip. Ordinary
            // countersteering uses the front tires, not automatic alignment.
            // Keep larger rally handbrake rotations available. The previous
            // limiter intervened around 37 degrees, even with the lever pulled.
            float excess = forwardTravel ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(
                Mathf.Lerp(.77f,1.18f,handbrake),Mathf.Lerp(1.32f,1.65f,handbrake),Mathf.Abs(slipAngle))) : 1;
            bool steeringIntoSlide = throttle > .01f && steering*slipAngle < -.025f && Mathf.Abs(steering) > .08f;
            float autoRecovery = Mathf.Lerp(1,.25f,rearGripRecovery);
            // Hold off the automatic straighten-out while the driver is still
            // steering into a powered slide. Very large rotation can still recover.
            if (steeringIntoSlide)
                autoRecovery *= Mathf.Lerp(.32f,1,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.95f,1.35f,Mathf.Abs(slipAngle))));
            float spinDamping = (yawRate*1.6f + Mathf.Clamp(-slipAngle*1.4f,-2,2))
                * excess * Mathf.Clamp01(driftAssist) * Mathf.Lerp(1,.30f,handbrake) * Mathf.Lerp(1,.65f,powerSlip) * autoRecovery;
            float yawAccel = moment / 1.50f - yawRate*(.65f+1.4f*powerSlip) - spinDamping;
            // Resist runaway rotation only when the measured slide gets large,
            // or the driver countersteers. Never impose a target drift angle.
            if (forwardTravel && speed > 4)
            {
                bool countersteering = steering*slipAngle > .025f && Mathf.Abs(steering) > .08f;
                float travelRate = (f*Vector3.Dot(force,right)-lateral*Vector3.Dot(force,forward))
                    / Mathf.Max(speed*speed,9);
                float recovery = countersteering ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(.08f,.32f,Mathf.Abs(slipAngle)))
                    : Mathf.SmoothStep(0,1,Mathf.InverseLerp(.43f,.89f,Mathf.Abs(slipAngle))) * .65f;
                float desiredRate = travelRate + Mathf.Clamp(slipAngle*(countersteering ? 3.4f : 1.8f),-2f,2f);
                float authority = recovery * Mathf.Clamp01(driftAssist);
                if (countersteering)
                    authority *= Mathf.Lerp(1,.55f,handbrake) * Mathf.Lerp(1,.75f,rearGripRecovery);
                else
                    authority *= Mathf.Lerp(1,.10f,handbrake) * autoRecovery * Mathf.Lerp(1,.80f,powerSlip);
                yawAccel = Mathf.Lerp(yawAccel,(desiredRate-yawRate)*11,authority);
            }
            float yawLimit = Mathf.Lerp(2.4f,3.0f,Mathf.Max(handbrake,powerSlip));
            yawRate = Mathf.Clamp(yawRate + (dynamic*yawAccel + (1-dynamic)*(slowYaw-yawRate)*10)*sub,-yawLimit,yawLimit);
            float frontSlip = frontSlipSum*.5f, rearSlip = rearSlipSum*.5f;
            float response = 1-Mathf.Exp(-14*sub);
            FrontSlipDegrees = Mathf.Lerp(FrontSlipDegrees,frontSlip*Mathf.Rad2Deg,response);
            RearSlipDegrees = Mathf.Lerp(RearSlipDegrees,rearSlip*Mathf.Rad2Deg,response);
            bool handlingActive = forwardTravel && speed > 4 && f > 1;
            bool correcting = steering*slipAngle > .025f;
            float frontLimit = handlingActive && !correcting && Mathf.Abs(steering) > .15f
                ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(.18f,.48f,frontSlip))
                    * Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.23f,frontSlip-rearSlip)) : 0;
            float rearLimit = handlingActive
                ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(.19f,.56f,rearSlip))
                    * Mathf.Max(Mathf.SmoothStep(0,1,Mathf.InverseLerp(.02f,.21f,rearSlip-frontSlip)),
                        Mathf.SmoothStep(0,1,Mathf.InverseLerp(.20f,.48f,Mathf.Abs(slipAngle)))) : 0;
            Understeer = Mathf.Lerp(Understeer,frontLimit,response);
            Oversteer = Mathf.Lerp(Oversteer,rearLimit,response);
            float lowSpeedDrive = requestedDrive * Mathf.Lerp(1,frontShare,handbrake) * Mathf.Lerp(1,.68f,powerSlip);
            if (Mathf.Abs(f) > .1f)
                lowSpeedDrive -= Mathf.Sign(f)*Mathf.Min(handbrakeDeceleration*handbrake,Mathf.Abs(f)/sub);
            // Retain momentum lost to rolling-tire scrub during a slide;
            // never cancel the real rear-wheel brake force while Space is held.
            if (brake < .01f && speed > .3f)
            {
                Vector3 travel = velocity / speed;
                float scrub = Vector3.Dot(rollingSideForce,travel);
                // An unlocked, powered slide can keep its energy even as the
                // chassis begins to straighten. Restore only lateral scrub;
                // never remove service-brake, coasting, or true handbrake drag.
                float poweredSlide = rearSlide*throttle*(1-handbrake);
                float retention = Mathf.Max(Mathf.Max(slide*.82f,poweredSlide*.90f),handbrake*.55f);
                // A tight low-speed burnout needs some real scrub to avoid
                // continuously gaining speed and opening out into a wide arc.
                retention *= Mathf.Lerp(1,.65f,powerSlip);
                if (scrub < 0) force -= travel * scrub * retention;
            }
            velocity += (force*dynamic + forward*lowSpeedDrive*(1-dynamic) + forward*grade)*sub;
            // The dynamic tire solver fades at low speed. Supply static lateral
            // grip here so a small sideways velocity cannot persist forever.
            float lowSpeedGrip = 1-Mathf.Exp(-12*(1-dynamic)*sub);
            velocity -= right * Vector3.Dot(velocity,right) * lowSpeedGrip;
            float turn = yawRate*sub;
            velocity = Quaternion.AngleAxis(turn*(1-dynamic)*Mathf.Rad2Deg,Vector3.up)*velocity;
            transform.Rotate(0,turn*Mathf.Rad2Deg,0,Space.World);
        }
        velocity.y = 0;
        float lateralNow = Vector3.Dot((velocity - beforeTires) / dt, transform.right);
        lateralAcceleration = Mathf.Lerp(lateralAcceleration, Mathf.Clamp(lateralNow, -13, 13), blend);
        velocity = Vector3.ClampMagnitude(velocity, maxSpeed);
        if (noPedals && velocity.sqrMagnitude < StopSpeed * StopSpeed)
        {
            velocity = Vector3.zero;
            yawRate = 0;
        }
        MoveVehicle(dt,noPedals);
    }

    // Shared collision and grounding path for both driving modes.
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

    void LateUpdate()
    {
        if (!bodyVisual || Time.deltaTime <= 0) return;
        float dt = Mathf.Min(Time.deltaTime, .05f);
        int grounded = 0;
        Vector3 normalSum = Vector3.zero;
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -.75f : .75f;
            float z = i < 2 ? 1.10f : -1.10f;
            Vector3 origin = transform.TransformPoint(new Vector3(x, .95f, z));
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, wheelHits, 1.6f,
                ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            RaycastHit best = default;
            for (int j = 0; j < count; j++)
            {
                var h = wheelHits[j];
                if (!h.collider || h.collider.transform == transform || h.collider.transform.IsChildOf(transform)
                    || h.normal.y < .5f || h.distance >= nearest) continue;
                nearest = h.distance; best = h;
            }
            float targetHeight = .24f;
            if (nearest < float.MaxValue)
            {
                targetHeight = Mathf.Clamp(transform.InverseTransformPoint(best.point).y + .34f, .20f, .50f);
                normalSum += best.normal; grounded++;
            }
            wheelHeights[i] = Mathf.Lerp(wheelHeights[i], targetHeight, 1 - Mathf.Exp(-18 * dt));

        }
        if (grounded > 0) groundNormal = (normalSum / grounded).normalized;
        else groundNormal = Vector3.up;
        Vector3 localNormal = transform.InverseTransformDirection(groundNormal);
        Quaternion slopeTarget = Quaternion.FromToRotation(Vector3.up, localNormal);
        slopeRotation = Quaternion.Slerp(slopeRotation, slopeTarget, 1 - Mathf.Exp(-12 * dt));
        heave = Mathf.Clamp(((wheelHeights[0]+wheelHeights[1]+wheelHeights[2]+wheelHeights[3]) * .25f - .34f) * .35f, -.05f, .05f);
        // Positive roll around local +Z leans the roof left in a right turn.
        float pitch = Mathf.Clamp(-longitudinalAcceleration * .005f, -.065f, .05f);
        float roll = Mathf.Clamp(lateralAcceleration * .006f, -.075f, .075f);
        // A separate, bounded visual yaw spring eases into the slide and
        // catches back up after release. This never changes the solver's
        // chassis heading, travel arc, drift angle or steering input.
        float chassisYaw = transform.eulerAngles.y;
        float visualYawOffset = 0;
        if (!visualHeadingInitialized || !ArcadeMode)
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
            ref springVelocity, ArcadeMode ? .19f : .16f, Mathf.Infinity, dt);
        Quaternion bodyRotation = slopeRotation * Quaternion.Euler(0,visualYawOffset,0)
            * Quaternion.Euler(bodySpring.x * Mathf.Rad2Deg,0,bodySpring.z * Mathf.Rad2Deg);
        Vector3 pivot = new Vector3(0, .55f, 0);
        bodyVisual.localRotation = bodyRotation;
        bodyVisual.localPosition = pivot - bodyRotation * pivot + Vector3.up * bodySpring.y;
        if (presentation) presentation.UpdateWheelSuspension(dt);
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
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
