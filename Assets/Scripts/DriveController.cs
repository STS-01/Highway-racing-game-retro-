using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public sealed class DriveController : MonoBehaviour
{
    public float maxSpeed = 130f / 3.6f;
    public float acceleration = 4.5f, brakeStrength = 5.5f;
    public float handbrakeGrip = 2.2f, handbrakeDeceleration = 4.5f;
    public float steeringResponse = 15f;
    public Transform bodyVisual;
    public Camera followCamera;
    public float Steering => steering;
    public Vector3 WorldVelocity => velocity;
    public int Gear => gear;
    public float EngineRpm => rpm;
    public float Speed => velocity.magnitude;
    public float Slip => Mathf.Atan2(Vector3.Dot(velocity, transform.right),
        Mathf.Max(Mathf.Abs(Vector3.Dot(velocity, transform.forward)), .1f)) * Mathf.Rad2Deg;

    CharacterController controller;
    Vector3 velocity;
    float yawRate, steering, handbrake, pedal, vertical, reverseTime;
    int gear = 1;
    float rpm = 900, shiftTime;
    Vector3 wallNormal;
    bool hitGuardrail;
    static readonly float[] Ratios = { 3.60f, 2.35f, 1.72f, 1.34f, 1.08f, .88f };
    static readonly float[] DriveScale = { 1, .86f, .73f, .62f, .53f, .46f };

    void Awake() { controller = GetComponent<CharacterController>(); }

    // CharacterController is advanced on the render frame so the camera and
    // visible car sample the same pose. Small substeps retain tire stability.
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
    }

    void Simulate(float dt, float throttle, float brake, float steer, bool drift)
    {
        handbrake = Mathf.MoveTowards(handbrake, drift ? 1 : 0, dt * (drift ? 9 : 4));
        pedal = Mathf.MoveTowards(pedal, brake, dt * (brake > pedal ? 3 : 6));
        steering = Mathf.MoveTowards(steering, steer, steeringResponse * dt);
        Vector3 forward = transform.forward, right = transform.right;
        float longitudinal = Vector3.Dot(velocity, forward);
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
            longitudinal = longitudinal < -.1f
                ? Mathf.MoveTowards(longitudinal, 0, brakeStrength * dt)
                : longitudinal + acceleration * dt * DriveScale[gear - 1] * (shiftTime > 0 ? .2f : 1);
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
        velocity += forward * (longitudinal - Vector3.Dot(velocity, forward));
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
            float fc = 7.4f * brakeGrip;
            float rc = Mathf.Lerp(6.1f * brakeGrip, Mathf.Max(.1f, handbrakeGrip), handbrake);
            float ff = fc * (float)System.Math.Tanh(55 * frontSlip / fc);
            float rf = rc * (float)System.Math.Tanh(Mathf.Lerp(62, 18, handbrake) * rearSlip / rc);
            float fl = ff * Mathf.Cos(angle);
            float yawAcceleration = (1.10f * fl - 1.34f * rf) / 1.65f;
            float slowYaw = f / 2.44f * Mathf.Tan(angle);
            yawRate = Mathf.Clamp(yawRate + (dynamic * yawAcceleration + (1 - dynamic) * (slowYaw - yawRate) * 12) * sub, -3.2f, 3.2f);
            velocity += (right * (fl + rf) - forward * (ff * Mathf.Sin(angle))) * (sub * dynamic);
            float turn = yawRate * sub;
            velocity = Quaternion.AngleAxis(turn * (1 - dynamic) * Mathf.Rad2Deg, Vector3.up) * velocity;
            transform.Rotate(0, turn * Mathf.Rad2Deg, 0, Space.World);
        }
        velocity.y = 0;
        velocity = Vector3.ClampMagnitude(velocity, maxSpeed);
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
        if (bodyVisual)
        {
            bodyVisual.localRotation = Quaternion.Slerp(bodyVisual.localRotation,
                Quaternion.Euler(0, 0, -steering * Mathf.Clamp01(Speed / 15) * 4), 1 - Mathf.Exp(-8 * dt));
        }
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

