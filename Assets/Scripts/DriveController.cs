using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public sealed class DriveController : MonoBehaviour
{
    public float maxSpeed = 130f / 3.6f;
    public float acceleration = 5.2f, brakeStrength = 5.5f;
    public float frontTorqueShare = .45f, handbrakeDeceleration = .15f;
    public float steeringResponse = 6.5f;
    public float driftAssist = 1f;
    public float frontTireGrip = 4.1f, rearTireGrip = 4.6f;
    [Range(.08f,1f)] public float lockedRearGrip = .12f;
    const float StopSpeed = .75f; // m/s, settles the last few km/h without sideways creep
    public bool BrakeLightsOn => (pedal > .05f && reverseTime < .65f) || handbrake > .10f;
    public float Handbrake => handbrake;
    public Transform bodyVisual;
    public Camera followCamera;
    public float Steering => steering;
    public Vector3 WorldVelocity => velocity;
    public int Gear => gear;
    public float EngineRpm => rpm;
    public float Speed => velocity.magnitude;
    // Signed angle from the chassis heading to the direction of travel.
    public float DriftAngle => velocity.sqrMagnitude < .01f ? 0 :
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
    static readonly Vector3 FootHalf = new Vector3(.86f,.19f,1.84f);
    static readonly Vector3 FootCenter = new Vector3(0,.59f,0);
    Vector3 velocity;
    float yawRate, steering, handbrake, pedal, vertical, reverseTime;
    float driftGrip, driftDirection;
    int gear = 1;
    float rpm = 900, shiftTime;
    Vector3 wallNormal;
    bool hitGuardrail;
    float lateralAcceleration, longitudinalAcceleration;
    Quaternion slopeRotation = Quaternion.identity;
    Vector3 bodySpring, springVelocity;
    float heave;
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
        IsDrifting = eligible && angle >= (IsDrifting ? DriftExit : DriftEnter);
    }

    void Update()
    {
        float throttle = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f;
        float brake = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f;
        float steer = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0)
                    - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
        bool drift = Input.GetKey(KeyCode.Space);
        float frame = Mathf.Min(Time.deltaTime, .08f);
        if (frame <= 0) return;
        int steps = Mathf.CeilToInt(frame / .01f);
        float dt = frame / steps;
        for (int i = 0; i < steps; i++) Simulate(dt, throttle, brake, steer, drift);
        UpdateDriftState();
    }

    void Simulate(float dt, float throttle, float brake, float steer, bool drift)
    {
        handbrake = Mathf.MoveTowards(handbrake, drift ? 1 : 0, dt * (drift ? 7 : 2.8f));
        pedal = Mathf.MoveTowards(pedal, brake, dt * (brake > pedal ? 3 : 6));
        float steerRate = steeringResponse * (Mathf.Abs(steer) < .01f ? 1.25f :
            Mathf.Sign(steer) != Mathf.Sign(steering) && Mathf.Abs(steering) > .1f ? 1.45f : 1);
        steering = Mathf.MoveTowards(steering, steer, steerRate * dt);
        Vector3 forward = transform.forward, right = transform.right;
        float longitudinal = Vector3.Dot(velocity, forward);
        float previousLongitudinal = longitudinal;
        float entrySpeed = velocity.magnitude;
        float entrySlip = entrySpeed > .1f ? Mathf.Atan2(Vector3.Dot(velocity,right),longitudinal) : 0;
        bool driftEntry = drift && entrySpeed > 4 && longitudinal > 2;
        if (driftEntry && Mathf.Abs(steering) > .12f && (driftDirection == 0 || Mathf.Abs(entrySlip) < .12f))
            driftDirection = Mathf.Sign(steering);
        bool counterSteering = driftDirection * steering < -.12f;
        // Hold a little rear slip after releasing the lever. Neutral steering
        // and countersteering still allow the driver to unwind the drift.
        float driftGoal = driftEntry && driftDirection * steer > .1f ? 1 : 0;
        float release = entrySpeed < 4 ? 5f : counterSteering ? 3.8f : Mathf.Abs(steer) < .1f ? 2.8f : 1.45f;
        driftGrip = Mathf.MoveTowards(driftGrip,driftGoal,dt*(driftGoal > driftGrip ? 9 : release));
        if (driftGrip < .001f && !driftEntry) driftDirection = 0;
        shiftTime = Mathf.Max(0, shiftTime - dt);
        float wheelRpm = Mathf.Max(0, longitudinal) / (2 * Mathf.PI * .34f) * 60;
        float gearRpm = wheelRpm * Ratios[gear - 1] * 6.8f;
        if (shiftTime <= 0)
        {
            if (gearRpm > 6200 && gear < 6) { gear++; shiftTime = .18f; }
            else if (gearRpm < 3000 && gear > 1) { gear--; shiftTime = .18f; }
        }
        rpm = Mathf.MoveTowards(rpm, Mathf.Clamp(wheelRpm * Ratios[gear - 1] * 6.8f, 900, 7000), 16000 * dt);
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
            if (longitudinal > .15f)
            {
                reverseTime = 0;
                longitudinal = Mathf.MoveTowards(longitudinal, 0, brakeStrength * pedal * dt);
            }
            else
            {
                reverseTime = throttle > 0 ? 0 : reverseTime + dt;
                longitudinal = Mathf.MoveTowards(longitudinal, reverseTime >= .65f ? -maxSpeed * .35f : 0,
                    (reverseTime >= .65f ? 9 : brakeStrength) * pedal * dt);
            }
        }
        else { reverseTime = 0; longitudinal = Mathf.MoveTowards(longitudinal, 0, .85f * dt); }
        float requestedDrive = (longitudinal - previousLongitudinal) / dt;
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
        longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,
            Mathf.Clamp(requestedDrive + grade, -20, 20), blend);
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
            float dynamic = Mathf.SmoothStep(0,1,Mathf.InverseLerp(2,7,speed));
            float slipAngle = speed > .1f ? Mathf.Atan2(lateral,f) : 0;
            bool forwardTravel = f > -.12f * speed;
            float slide = forwardTravel ? Mathf.SmoothStep(0,1,
                Mathf.InverseLerp(.12f,.55f,Mathf.Abs(slipAngle))) : 0;
            float steerAngle = steering * Mathf.Lerp(.82f,.33f,Mathf.InverseLerp(5,33,speed));
            float frontShare = brake > 0 ? .62f : Mathf.Lerp(Mathf.Clamp01(frontTorqueShare),1,handbrake);
            Vector3 force = Vector3.zero;
            float moment = 0;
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
                float load = front ? 1 - requestedDrive * .025f : 1 + requestedDrive * .025f;
                load *= 1 - Mathf.Clamp(lateralAcceleration * Mathf.Sign(x) * .018f,-.15f,.15f);
                float grip = (front ? frontTireGrip : rearTireGrip) * Mathf.Clamp(load,.75f,1.25f);
                if (!front) grip *= Mathf.Lerp(1,lockedRearGrip,Mathf.Max(handbrake,driftGrip*.68f));
                else grip *= Mathf.Lerp(1,.86f,handbrake);
                grip = Mathf.Max(.1f,grip);
                float driveForce = requestedDrive * (front ? frontShare : 1-frontShare) * .5f;
                if (!front && Mathf.Abs(f) > .3f)
                    driveForce -= Mathf.Sign(f) * handbrakeDeceleration * handbrake * .5f;
                // A tire has a finite combined braking, acceleration and cornering budget.
                float reserve = front ? Mathf.Lerp(.98f,.66f,Mathf.Clamp01(Mathf.Abs(steerAngle)/.45f)) : .98f;
                driveForce = Mathf.Clamp(driveForce,-grip*reserve,grip*reserve);
                float sideLimit = Mathf.Sqrt(Mathf.Max(0,grip*grip-driveForce*driveForce));
                float slip = Mathf.Atan2(tireSide,Mathf.Max(Mathf.Abs(tireForward),3));
                float sideForce = sideLimit > .001f
                    ? -sideLimit * (float)System.Math.Tanh((front ? 30f : 36f) * slip / sideLimit) : 0;
                float localX = driveForce*sin + sideForce*cos;
                float localZ = driveForce*cos - sideForce*sin;
                force += right*localX + forward*localZ;
                moment += z*localX - x*localZ;
            }
            // Cornering assist for the very tight touge hairpins. Add only
            // lateral acceleration, perpendicular to the direction of travel,
            // so the path curves into the turn without snapping or boosting speed.
            if (forwardTravel && speed > 4 && driftGrip > .01f && driftDirection != 0)
            {
                Vector3 travel = velocity / speed;
                Vector3 towardTurn = Vector3.Cross(Vector3.up,travel) * driftDirection;
                // Match the tighter 9.5 m switchbacks at sensible entry speeds,
                // with a bounded arcade grip budget at higher speeds.
                float targetRate = Mathf.Min(Mathf.Min(speed/9.5f,1.95f),34f/speed);
                float steerAuthority = counterSteering ? .12f : Mathf.Lerp(.12f,1,Mathf.Abs(steering));
                float gripAssist = driftGrip * steerAuthority * Mathf.Clamp01(driftAssist);
                float missing = Mathf.Max(0,targetRate*speed-Vector3.Dot(force,towardTurn));
                force += towardTurn * Mathf.Min(missing,32f) * gripAssist;
            }
            float slowYaw = f / 2.20f * Mathf.Tan(steerAngle) * (1 + .55f*handbrake);
            float recovery = Mathf.Clamp01((Mathf.Abs(slipAngle)-.12f)*2.8f);
            float assist = forwardTravel ? Mathf.Clamp(slipAngle*3.2f,-2.5f,2.5f) * recovery * driftAssist : 0;
            float yawAccel = moment / 1.50f - yawRate*.65f + assist*(1-handbrake);
            // The handbrake controls chassis rotation independently of momentum.
            // Target a useful drift angle, and damp yaw as that angle is reached.
            // Countersteering changes the target smoothly and arrests a spin.
            if (forwardTravel && speed > 3)
            {
                float slipLimit = Mathf.Lerp(.42f,.60f,Mathf.InverseLerp(6,24,speed));
                float targetSlip = -steering * slipLimit * handbrake;
                if (counterSteering) targetSlip = 0;
                else if (!drift && driftGrip > .01f && Mathf.Abs(steering) > .1f)
                    targetSlip = -driftDirection * slipLimit * Mathf.Max(handbrake,driftGrip*.70f);
                float travelYawRate = (f*Vector3.Dot(force,right)-lateral*Vector3.Dot(force,forward))
                    / Mathf.Max(speed*speed,9);
                float desiredRate = travelYawRate + Mathf.Clamp((slipAngle-targetSlip)*(counterSteering ? 6f : 4f),-2.1f,2.1f);
                float control = Mathf.Max(Mathf.Max(handbrake,driftGrip*.80f),slide*.45f) * Mathf.Clamp01(driftAssist);
                yawAccel = Mathf.Lerp(yawAccel,(desiredRate-yawRate)*9,control);
            }
            yawRate = Mathf.Clamp(yawRate + (dynamic*yawAccel + (1-dynamic)*(slowYaw-yawRate)*10)*sub,-2.4f,2.4f);
            float lowSpeedDrive = requestedDrive;
            if (Mathf.Abs(f) > .3f) lowSpeedDrive -= Mathf.Sign(f)*handbrakeDeceleration*handbrake;
            // Preserve the direction of the world velocity. Tire forces bend
            // the trajectory naturally; the chassis yaw never snaps it around.
            if (brake < .01f && speed > .3f)
            {
                Vector3 travel = velocity / speed;
                float scrub = Vector3.Dot(force,travel);
                float retain = Mathf.Max(Mathf.Max(handbrake*.85f,driftGrip*.80f),slide*.55f);
                if (scrub < 0) force -= travel * scrub * retain;
            }
            // Gentle scrub above 68 km/h during sustained drifting only.
            // Applied after momentum retention so fast entries can tighten.
            if (forwardTravel && speed > 19f && !counterSteering && driftGrip > .01f && brake < .01f)
            {
                float overspeed = Mathf.SmoothStep(0,1,Mathf.InverseLerp(19,27,speed));
                force -= velocity / speed * (3.2f * overspeed * driftGrip * Mathf.Abs(steering));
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
                Vector3 tangent = Vector3.ProjectOnPlane(velocity, wallNormal);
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
            normal = Vector3.ProjectOnPlane(normal,Vector3.up).normalized;
            if (normal.sqrMagnitude < .5f) continue;
            controller.Move(normal * (depth + .015f));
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
            Vector3 n = Vector3.ProjectOnPlane(h.normal,Vector3.up).normalized;
            if (n.sqrMagnitude < .5f || Vector3.Dot(direction,n) >= 0) continue;
            nearest = h.distance; normal = n;
        }
        if (normal == Vector3.zero) return movement;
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
            if (presentation) presentation.SetWheelHeight(i, wheelHeights[i]);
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
        bodySpring = Vector3.SmoothDamp(bodySpring, new Vector3(pitch, heave, roll),
            ref springVelocity, .16f, Mathf.Infinity, dt);
        Quaternion bodyRotation = slopeRotation * Quaternion.Euler(
            bodySpring.x * Mathf.Rad2Deg, 0, bodySpring.z * Mathf.Rad2Deg);
        Vector3 pivot = new Vector3(0, .55f, 0);
        bodyVisual.localRotation = bodyRotation;
        bodyVisual.localPosition = pivot - bodyRotation * pivot + Vector3.up * bodySpring.y;
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (Mathf.Abs(hit.normal.y) > .65f) return;
        Vector3 normal = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
        if (normal.sqrMagnitude < .5f) return;
        if (wallNormal == Vector3.zero || Vector3.Dot(velocity, normal) < Vector3.Dot(velocity, wallNormal))
        {
            wallNormal = normal;
            hitGuardrail = hit.collider.name.StartsWith("GuardrailCollision");
        }
    }
}

