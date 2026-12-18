using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public sealed class DriveController : MonoBehaviour
{
    public float maxSpeed = 130f / 3.6f;
    public float acceleration = 7.5f, brakeStrength = 5.5f;
    public float handbrakeGrip = .7f, handbrakeDeceleration = .35f;
    public float steeringResponse = 15f;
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
    public bool SphereMode => sphereBody != null;
    public bool OwnsCollider(Collider collider) => collider &&
        (collider.gameObject == sphereObject || collider.transform == transform || collider.transform.IsChildOf(transform));
    const float SphereRadius = .65f;
    Rigidbody sphereBody;
    PhysicsMaterial sphereMaterial;
    GameObject sphereObject;
    Quaternion previousHeading, physicsHeading;
    float lastFixedTime;
    float inputThrottle, inputBrake, inputSteer;
    bool inputDrift;
    float driftEnter = 15f, driftExit = 10f;

    CharacterController controller;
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
    readonly float[] wheelHeights = { .39f, .39f, .39f, .39f };
    Vector3 groundNormal = Vector3.up;
    static readonly float[] Ratios = { 3.60f, 2.35f, 1.72f, 1.34f, 1.08f, .88f };
    static readonly float[] DriveScale = { 1, .86f, .73f, .62f, .53f, .46f };

    void Awake() { controller = GetComponent<CharacterController>(); }
    void Start()
    {
        presentation = GetComponent<CarPresentation>();
        EnableSphere();
    }

    void EnableSphere()
    {
        controller.enabled = false;
        sphereObject = new GameObject("Rolling vehicle sphere");
        sphereObject.transform.position = transform.position + Vector3.up * SphereRadius;
        var shape = sphereObject.AddComponent<SphereCollider>();
        shape.radius = SphereRadius;
        if (!sphereMaterial)
        {
            sphereMaterial = new PhysicsMaterial("Vehicle sphere sliding")
            {
                dynamicFriction = 0, staticFriction = 0, bounciness = 0,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
        }
        shape.sharedMaterial = sphereMaterial;
        sphereBody = sphereObject.AddComponent<Rigidbody>();
        sphereBody.mass = 1200;
        sphereBody.interpolation = RigidbodyInterpolation.Interpolate;
        sphereBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        sphereBody.maxAngularVelocity = 100;
        sphereBody.useGravity = false;
        sphereBody.linearDamping = 0;
        sphereBody.angularDamping = 0;
        sphereBody.linearVelocity = velocity;
        previousHeading = physicsHeading = transform.rotation;
        lastFixedTime = Time.fixedTime;
        yawRate = 0;
        IsDrifting = false;
    }

    void DisableSphere()
    {
        velocity = sphereBody.linearVelocity;
        velocity.y = 0;
        transform.position = sphereBody.position - Vector3.up * SphereRadius;
        transform.rotation = physicsHeading;
        sphereObject.SetActive(false);
        Destroy(sphereObject);
        sphereObject = null;
        sphereBody = null;
        controller.enabled = true;
        yawRate = 0;
        IsDrifting = false;
    }

    void OnDestroy()
    {
        if (sphereObject) Destroy(sphereObject);
        if (sphereMaterial) Destroy(sphereMaterial);
    }

    void UpdateDriftState()
    {
        // Reverse driving and near-zero speeds do not count as drifting.
        bool eligible = Speed > 5 && Vector3.Dot(velocity, transform.forward) > 1;
        float angle = Mathf.Abs(DriftAngle);
        IsDrifting = eligible && angle >= (IsDrifting ? driftExit : driftEnter);
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F6))
        {
            if (SphereMode) DisableSphere();
            else EnableSphere();
        }
        float throttle = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f;
        float brake = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f;
        float steer = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0)
                    - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
        bool drift = Input.GetKey(KeyCode.Space);
        inputThrottle = throttle; inputBrake = brake; inputSteer = steer; inputDrift = drift;
        if (SphereMode)
        {
            float alpha = Mathf.Clamp01((Time.time - lastFixedTime) / Time.fixedDeltaTime);
            transform.SetPositionAndRotation(sphereBody.transform.position - Vector3.up * SphereRadius,
                Quaternion.Slerp(previousHeading, physicsHeading, alpha));
            return;
        }
        float frame = Mathf.Min(Time.deltaTime, .08f);
        if (frame <= 0) return;
        int steps = Mathf.CeilToInt(frame / .01f);
        float dt = frame / steps;
        for (int i = 0; i < steps; i++) Simulate(dt, throttle, brake, steer, drift);
        UpdateDriftState();
    }

    void FixedUpdate()
    {
        if (!SphereMode) return;
        previousHeading = physicsHeading;
        transform.SetPositionAndRotation(sphereBody.position - Vector3.up * SphereRadius, physicsHeading);
        velocity = sphereBody.linearVelocity;
        velocity.y = 0;
        float verticalVelocity = sphereBody.linearVelocity.y;
        // Tire forces steer the chassis independently of the rolling collider.
        float dt = Time.fixedDeltaTime / 2;
        for (int i = 0; i < 2; i++) Simulate(dt, inputThrottle, inputBrake, inputSteer, inputDrift);
        physicsHeading = transform.rotation;
        lastFixedTime = Time.fixedTime;
        sphereBody.linearVelocity = new Vector3(velocity.x, verticalVelocity, velocity.z);
        // Gravity acts through the contact normal, so downhill acceleration is
        // retained by the physics solver. Tire grip is handled by Simulate.
        sphereBody.AddForce(Vector3.down * 24f, ForceMode.Acceleration);
        // The frictionless collider rolls visually without adding contact drag.
        sphereBody.angularVelocity = Vector3.Cross(Vector3.up, velocity) / SphereRadius;
        UpdateDriftState();
    }

    void Simulate(float dt, float throttle, float brake, float steer, bool drift)
    {
        handbrake = Mathf.MoveTowards(handbrake, drift ? 1 : 0, dt * (drift ? 9 : 4));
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
        if (!SphereMode && (Mathf.Abs(previousLongitudinal) > .25f || throttle > 0 || brake > 0))
            longitudinal += Mathf.Clamp(24 * Vector3.Dot(groundNormal, forward), -12, 12) * dt;
        float blend = 1 - Mathf.Exp(-8 * dt);
        longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,
            Mathf.Clamp((longitudinal - previousLongitudinal) / dt, -20, 20), blend);
        velocity += forward * (longitudinal - Vector3.Dot(velocity, forward));
        Vector3 beforeTires = velocity;
        float angle = steering * Mathf.Lerp(.82f, .36f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(8, 33, Mathf.Abs(longitudinal))));
        float sub = dt / 4;
        for (int i = 0; i < 4; i++)
        {
            forward = transform.forward;
            right = transform.right;
            float f = Vector3.Dot(velocity, forward), lateral = Vector3.Dot(velocity, right);
            float speed = velocity.magnitude;
            float dynamic = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(3, 8, speed))
                * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-5, -1, f));
            float safe = Mathf.Max(Mathf.Abs(f), 3);
            float frontSlip = angle - Mathf.Atan2(lateral + 1.10f * yawRate, safe);
            float rearSlip = -Mathf.Atan2(lateral - 1.34f * yawRate, safe);
            float brakeGrip = Mathf.Sqrt(1 - Mathf.Pow(Mathf.Clamp(brakeStrength * pedal / 13.5f, 0, .9f), 2));
            float fc = 5.2f * brakeGrip;
            float rc = Mathf.Lerp(3.8f * brakeGrip, Mathf.Max(.1f, handbrakeGrip), handbrake);
            float ff = fc * (float)System.Math.Tanh(55 * frontSlip / fc);
            float rf = rc * (float)System.Math.Tanh(Mathf.Lerp(62, 18, handbrake) * rearSlip / rc);
            float fl = ff * Mathf.Cos(angle);
            float yawAcceleration = (1.10f * fl - 1.34f * rf) / 1.65f;
            float slowYaw = f / 2.44f * Mathf.Tan(angle);
            yawRate = Mathf.Clamp(yawRate + (dynamic * yawAcceleration + (1 - dynamic) * (slowYaw - yawRate) * 12) * sub, -3.2f, 3.2f);
            // Keep more forward momentum while the front tires steer.
            velocity += (right * (fl + rf) - forward * (ff * Mathf.Sin(angle) * .2f)) * (sub * dynamic);
            float turn = yawRate * sub;
            velocity = Quaternion.AngleAxis(turn * (1 - dynamic) * Mathf.Rad2Deg, Vector3.up) * velocity;
            transform.Rotate(0, turn * Mathf.Rad2Deg, 0, Space.World);
        }
        velocity.y = 0;
        float lateralNow = Vector3.Dot((velocity - beforeTires) / dt, transform.right);
        lateralAcceleration = Mathf.Lerp(lateralAcceleration, Mathf.Clamp(lateralNow, -13, 13), blend);
        velocity = Vector3.ClampMagnitude(velocity, maxSpeed);
        if (SphereMode) return;
        vertical = controller.isGrounded ? -2 : vertical - 24 * dt;
        wallNormal = Vector3.zero;
        hitGuardrail = false;
        var hit = controller.Move((velocity + Vector3.up * vertical) * dt);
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

    void LateUpdate()
    {
        if (!bodyVisual || Time.deltaTime <= 0) return;
        float dt = Mathf.Min(Time.deltaTime, .05f);
        int grounded = 0;
        Vector3 normalSum = Vector3.zero;
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -.90f : .90f;
            float z = i < 2 ? 1.22f : -1.22f;
            Vector3 origin = transform.TransformPoint(new Vector3(x, .95f, z));
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, wheelHits, 1.6f,
                ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            RaycastHit best = default;
            for (int j = 0; j < count; j++)
            {
                var h = wheelHits[j];
                if (!h.collider || h.collider.gameObject == sphereObject || h.collider.transform == transform || h.collider.transform.IsChildOf(transform)
                    || h.normal.y < .5f || h.distance >= nearest) continue;
                nearest = h.distance; best = h;
            }
            float targetHeight = .27f;
            if (nearest < float.MaxValue)
            {
                targetHeight = Mathf.Clamp(transform.InverseTransformPoint(best.point).y + .39f, .22f, .57f);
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
        heave = Mathf.Clamp(((wheelHeights[0]+wheelHeights[1]+wheelHeights[2]+wheelHeights[3]) * .25f - .39f) * .35f, -.05f, .05f);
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


