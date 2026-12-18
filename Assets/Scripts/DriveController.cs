using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public sealed class DriveController : MonoBehaviour
{
    public float maxSpeed = 130f / 3.6f;
    public float acceleration = 7.5f, brakeStrength = 5.5f;
    public float handbrakeGrip = .7f, handbrakeDeceleration = .35f;
    public float steeringResponse = 22f;
    public float driftAssist = 1f;
    public float tireGrip = 5.8f, driftGrip = 1.4f;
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
        handbrake = Mathf.MoveTowards(handbrake, drift ? 1 : 0, dt * (drift ? 9 : 2.5f));
        pedal = Mathf.MoveTowards(pedal, brake, dt * (brake > pedal ? 3 : 6));
        steering = Mathf.MoveTowards(steering, steer, steeringResponse * dt);
        Vector3 forward = transform.forward, right = transform.right;
        float longitudinal = Vector3.Dot(velocity, forward);
        float previousLongitudinal = longitudinal;
        shiftTime = Mathf.Max(0, shiftTime - dt);
        float wheelRpm = Mathf.Max(0, longitudinal) / (2 * Mathf.PI * .39f) * 60;
        float gearRpm = wheelRpm * Ratios[gear - 1] * 6.8f;
        if (shiftTime <= 0)
        {
            if (gearRpm > 6200 && gear < 6) { gear++; shiftTime = .18f; }
            else if (gearRpm < 3000 && gear > 1) { gear--; shiftTime = .18f; }
        }
        rpm = Mathf.MoveTowards(rpm, Mathf.Clamp(wheelRpm * Ratios[gear - 1] * 6.8f, 900, 7000), 16000 * dt);
        if (throttle > 0)
        {
            reverseTime = 0;
            float torque = .82f + .22f * Mathf.Sin(Mathf.Clamp01((rpm - 900) / 5600) * Mathf.PI);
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
                reverseTime += dt;
                longitudinal = Mathf.MoveTowards(longitudinal, reverseTime >= .65f ? -maxSpeed * .35f : 0,
                    (reverseTime >= .65f ? 9 : brakeStrength) * pedal * dt);
            }
        }
        else { reverseTime = 0; longitudinal = Mathf.MoveTowards(longitudinal, 0, .85f * dt); }
        longitudinal = Mathf.MoveTowards(longitudinal, 0, handbrakeDeceleration * handbrake * dt);
        // Gravity projected along the road. Keep the effect modest for arcade handling.
        if (Mathf.Abs(previousLongitudinal) > .25f || throttle > 0 || brake > 0)
            longitudinal += Mathf.Clamp(24 * Vector3.Dot(groundNormal, forward), -12, 12) * dt;
        float blend = 1 - Mathf.Exp(-8 * dt);
        longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,
            Mathf.Clamp((longitudinal - previousLongitudinal) / dt, -20, 20), blend);
        velocity += forward * (longitudinal - Vector3.Dot(velocity, forward));
        Vector3 beforeTires = velocity;
        float speedNow = velocity.magnitude;
        if (speedNow > .05f)
        {
            bool reversing = Vector3.Dot(velocity, transform.forward) < -.5f;
            float heading = transform.eulerAngles.y;
            float travel = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;
            float slip = Mathf.DeltaAngle(heading + (reversing ? 180 : 0), travel) * Mathf.Deg2Rad;
            float grip = Mathf.Lerp(tireGrip, driftGrip, handbrake);
            float signedForward = Vector3.Dot(velocity, transform.forward);
            float lowSpeedYaw = signedForward / 2.44f * Mathf.Tan(steering * .90f);
            float yawLimit = Mathf.Min(2.2f, tireGrip / Mathf.Max(speedNow, 4) * 1.35f + .25f);
            float requestedYaw = Mathf.Clamp(lowSpeedYaw, -yawLimit, yawLimit)
                * (1 + handbrake * .85f);
            float counter = Mathf.Clamp01(steering * Mathf.Sign(slip));
            requestedYaw += Mathf.Clamp(slip * 1.7f, -1.8f, 1.8f) * driftAssist
                * Mathf.Lerp(.35f, 1f, counter) * Mathf.Clamp01(speedNow / 7);
            yawRate = Mathf.MoveTowards(yawRate, Mathf.Clamp(requestedYaw,-2.6f,2.6f), dt * 7f);
            float turn = yawRate * dt;
            transform.Rotate(0, turn * Mathf.Rad2Deg, 0, Space.World);
            if (speedNow < 4)
            {
                // At parking speeds the wheels turn the direction of travel too.
                velocity = Quaternion.AngleAxis(turn * Mathf.Rad2Deg * (1-speedNow/4), Vector3.up) * velocity;
            }
            float newHeading = transform.eulerAngles.y + (reversing ? 180 : 0);
            float velocityHeading = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;
            float maxTurn = grip / Mathf.Max(speedNow, 4) * dt * Mathf.Rad2Deg;
            float corrected = Mathf.MoveTowardsAngle(velocityHeading, newHeading, maxTurn);
            velocity = Quaternion.Euler(0,corrected,0) * Vector3.forward * speedNow;
        }
        else yawRate = Mathf.MoveTowards(yawRate,0,dt*7);
        velocity.y = 0;
        float lateralNow = Vector3.Dot((velocity - beforeTires) / dt, transform.right);
        lateralAcceleration = Mathf.Lerp(lateralAcceleration, Mathf.Clamp(lateralNow, -13, 13), blend);
        velocity = Vector3.ClampMagnitude(velocity, maxSpeed);
        ResolveRailOverlap();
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




