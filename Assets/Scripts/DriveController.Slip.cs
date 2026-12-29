using UnityEngine;

public sealed partial class DriveController
{
    public enum Handling { PassSport, SlipAngle, TougeArcade }
    public Handling Mode { get; private set; }
    public bool SlipMode => Mode != Handling.TougeArcade;
    public float ModeHintUntil { get; private set; }

    Rigidbody slipBody;
    PhysicsMaterial slideMaterial;
    bool slipGrounded, spaceHeld, spaceQueued;
    float gasInput, brakeInput, steerInput, power;
    const float SupportRadius = .62f;
    const float SupportHeight = .64f;

    // Keep the dynamic body independent of the old capsule and generated art.
    // Only one mover owns collisions. The camera always follows the same player.
    void SetHandling(Handling mode)
    {
        Mode = mode;
        ModeHintUntil = 0;
        controller.enabled = footprint.enabled = false;
        if (SlipMode)
        {
            if (!slipBody) BuildSlipBody();
            slipBody.gameObject.SetActive(true);
            ResetSlipBody(transform.position,transform.rotation);
        }
        else
        {
            slipBody.gameObject.SetActive(false);
            controller.enabled = footprint.enabled = true;
        }
        ResetHandling();
        handbrakeWasPressed = Input.GetKey(KeyCode.Space);
    }

    void BuildSlipBody()
    {
        var root = new GameObject("Player - slip angle physics");
        root.transform.SetPositionAndRotation(transform.position,transform.rotation);
        slipBody = root.AddComponent<Rigidbody>();
        slipBody.mass = 1000f;
        slipBody.useGravity = false; // Ground adhesion and airborne fall handled below.
        slipBody.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        slipBody.interpolation = RigidbodyInterpolation.Interpolate;
        slipBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        slipBody.angularDamping = 0;
        slideMaterial = new PhysicsMaterial("Arcade chassis")
        {
            dynamicFriction = 0, staticFriction = 0, bounciness = 0,
            frictionCombine = PhysicsMaterialCombine.Minimum,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
        // A rounded underside crosses seams. The raised bumper box catches rails
        // along the full length of the car without dragging on normal grades.
        var support = root.AddComponent<SphereCollider>();
        support.center = Vector3.up * SupportHeight;
        support.radius = SupportRadius;
        support.sharedMaterial = slideMaterial;
        var bumper = root.AddComponent<BoxCollider>();
        bumper.center = FootCenter;
        bumper.size = FootHalf * 2;
        bumper.sharedMaterial = slideMaterial;
        slipBody.centerOfMass = FootCenter;
    }

    void ResetSlipBody(Vector3 position, Quaternion rotation)
    {
        slipBody.position = position;
        slipBody.rotation = rotation;
        slipBody.linearVelocity = slipBody.angularVelocity = Vector3.zero;
        slipGrounded = spaceHeld = spaceQueued = false;
        gasInput = brakeInput = steerInput = power = 0;
    }

    void OnDestroy()
    {
        if (slipBody) Destroy(slipBody.gameObject);
        if (slideMaterial) Destroy(slideMaterial);
    }

    void ReadSlipInput(float gas, float brake, float steer, bool held)
    {
        gasInput = gas;
        brakeInput = brake;
        steerInput = steer;
        spaceHeld = held;
        // Capture even a tap shorter than one physics tick.
        spaceQueued |= Input.GetKeyDown(KeyCode.Space);
    }

    bool FindSupport(out RaycastHit support)
    {
        // One ground probe supplies the grade and height. Wheel probes remain visual.
        Vector3 origin = slipBody.position + Vector3.up * (SupportHeight + .35f);
        int count = Physics.SphereCastNonAlloc(origin,SupportRadius,Vector3.down,
            wheelHits,.55f,~0,QueryTriggerInteraction.Ignore);
        support = default;
        float closest = float.PositiveInfinity;
        for (int i=0;i<count;i++)
        {
            var hit = wheelHits[i];
            if (hit.distance <= 0 || hit.distance >= closest || hit.normal.y < .57f ||
                !IsDrivingSurface(hit.collider)) continue;
            support = hit;
            closest = hit.distance;
        }
        return closest < float.PositiveInfinity;
    }

    void FixedUpdate()
    {
        if (!SlipMode || !slipBody) return;
        float dt = Time.fixedDeltaTime;
        Vector3 current = slipBody.linearVelocity;
        bool pulling = spaceHeld || spaceQueued;
        spaceQueued = false;
        slipGrounded = FindSupport(out RaycastHit support);
        if (!slipGrounded)
        {
            // Keep momentum over crests. Never steer or apply drive in midair.
            slipBody.AddForce(Vector3.down * 24f,ForceMode.Acceleration);
            return;
        }

        Vector3 flat = new Vector3(current.x,0,current.z);
        float speed = flat.magnitude;
        Vector3 next = Vector3.zero;
        float yaw = 0;
        if (!RaceCountdownLocked)
        {
            Vector3 forward = slipBody.rotation * Vector3.forward;
            SelectSlipGear(ref speed,dt);
            Vector3 facing = reverseSelected ? -forward : forward;
            Vector3 travel = speed > .08f ? flat / speed : facing;
            float side = Vector3.Cross(travel,facing).y;
            float along = Vector3.Dot(travel,facing);
            float grade = Mathf.Clamp(Vector3.Dot(support.normal,travel)*10f,-3,3);
            StepMomentum(dt,speed,side,along,grade,pulling,slipBody.angularVelocity.y,
                out float targetSpeed,out yaw);
            next = Quaternion.AngleAxis(arcadeTravelRate * dt * Mathf.Rad2Deg,Vector3.up)
                * travel * targetSpeed;
            // Presentation only. This blend never feeds the Rigidbody.
            arcadeDrift = reverseSelected ? 0 : Mathf.InverseLerp(.12f,.65f,Mathf.Abs(side))
                * Mathf.InverseLerp(2.5f,6,speed);
            longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,
                Mathf.Clamp((targetSpeed-speed)/dt,-20,20),1-Mathf.Exp(-8*dt));
            if (reverseSelected)
            {
                rearWheelSpin = 0;
                gear = 1;
                shiftTime = 0;
                rpm = Mathf.MoveTowards(rpm,Mathf.Clamp(900+targetSpeed*360,900,5500),13000*dt);
            }
            else UpdateInstruments(dt,gasInput,targetSpeed);
        }

        // Match the supporting plane without adding downhill creep at rest.
        // Correct a small gap after a crest or grid reset without teleporting.
        next.y = -Vector3.Dot(next,support.normal)/support.normal.y
            - Mathf.Clamp((support.distance-.35f)*18f,0,3);
        slipBody.linearVelocity = next;
        slipBody.angularVelocity = Vector3.up*yaw;
    }

    void SelectSlipGear(ref float speed,float dt)
    {
        bool request = brakeInput > 0 && gasInput == 0;
        if (!reverseSelected && request && speed <= StopSpeed)
        {
            speed = 0;
            reverseTime += dt;
            if (reverseTime >= .20f) reverseSelected = true;
        }
        else
        {
            reverseTime = 0;
            if (reverseSelected && gasInput > 0 && brakeInput == 0 && speed <= StopSpeed)
            {
                reverseSelected = false;
                speed = 0;
            }
        }
        reverseBraking = reverseSelected && gasInput > 0;
    }

    // Resolve the arcade drive and grip accelerations in the direction of
    // travel and perpendicular to it. Positive side means the nose points
    // right of momentum. Both projections stay continuous through a spin.
    void StepMomentum(float dt, float speed, float side, float along, float grade,
        bool pulling, float currentYaw, out float nextSpeed, out float nextYaw)
    {
        // Cross center quickly when reversing the keyboard input. The body
        // still has to shed its existing angular momentum.
        bool sport = Mode == Handling.PassSport && !reverseSelected;
        float steerRate = sport ? Mathf.Lerp(10,5.5f,Mathf.InverseLerp(10,30,speed)) : 8;
        float response = steerInput*steering < 0 ? 22 : steerInput == 0 ? 12 : steerRate;
        steering = Mathf.MoveTowards(steering,steerInput,dt*response);
        pedal = Mathf.MoveTowards(pedal,brakeInput,dt*9);
        // Pull quickly, then let lateral grip rebuild progressively on release.
        float release = sport ? 3.6f : 2.5f;
        handbrake = Mathf.MoveTowards(handbrake,pulling ? 1 : 0,dt*(pulling ? 19 : release));
        bool braking = reverseSelected ? gasInput > 0 : brakeInput > 0;
        bool driving = !braking && (reverseSelected ? brakeInput > 0 : gasInput > 0);
        power = Mathf.MoveTowards(power,driving ? 1 : 0,dt*6);
        float lockAmount = reverseSelected ? 0 : handbrake;
        float speedFactor = Mathf.Clamp01(speed/8);
        float sideways = Mathf.Abs(side)*speedFactor;
        float slide = sideways*sideways/(.16f+sideways*sideways);
        float gas = reverseSelected ? 0 : power;
        float thrust = driving ? (reverseSelected ? 6f : Mathf.Lerp(7.2f,3f,speed/maxSpeed)*power) : 0;
        thrust *= 1-handbrake;
        // Keep W useful for holding a bend. Full lock at speed spends some
        // of the drive on cornering, with full acceleration as we unwind.
        if (sport)
            thrust *= 1-.66f*Mathf.InverseLerp(6,14,speed)*steering*steering;

        // Thrust acts along the nose. It loses pulling power sideways and
        // opposes momentum when the chassis has spun past perpendicular.
        float drag = driving ? 0 : .9f;
        float scrub = sideways*sideways*(1.3f + 3f*(1-gas));
        float acceleration = thrust*along - drag - scrub;
        if (braking) acceleration = reverseSelected ? -brakeStrength : -8.8f*pedal;
        if (speed >= StopSpeed || driving) acceleration += grade;
        if (!driving && !braking && sideways > .16f)
            acceleration = Mathf.Min(acceleration,-.6f*slide);
        if (pulling) acceleration = Mathf.Min(acceleration,-HandbrakeDeceleration*handbrake);
        nextSpeed = Mathf.Clamp(speed + dt*acceleration,0,reverseSelected ? maxSpeed*.30f : maxSpeed);
        if (!driving && !braking && nextSpeed < StopSpeed) nextSpeed = 0;
        if (nextSpeed < .01f)
        {
            nextYaw = arcadeTravelRate = 0;
            return;
        }

        if (sport)
        {
            StepPassTurn(dt,speed,side,along,slide,speedFactor,thrust,currentYaw,out nextYaw);
            return;
        }

        // Grip turns the momentum vector toward the chassis axis. Its
        // acceleration budget limits how tightly the path can bend at speed.
        // During a spin the chassis can travel tail first without a 180 snap.
        float grip = Mathf.Lerp(12f,3.4f,slide)*(1-.27f*gas*slide);
        float budget = Mathf.Lerp(22f,35f,slide);
        float lateral = Mathf.Clamp(speed*side*along*grip,-budget,budget);
        lateral *= 1-.87f*lockAmount;
        lateral += thrust*side;
        arcadeTravelRate = Mathf.Clamp(lateral/Mathf.Max(speed,1),-3.5f,3.5f);

        // Steering adds angular acceleration. Damping and the current
        // sideways motion resist rotation. No angle target or yaw reset.
        float authority = Mathf.Min(speed/4.2f, (15f+slide*(12f+8f*gas))/Mathf.Max(speed,1));
        authority = Mathf.Min(authority,reverseSelected ? 1.4f : 2.2f);
        float extraTurn = Mathf.Lerp(.65f,2.4f,Mathf.InverseLerp(7,20,speed))*lockAmount;
        float turnInput = steering*(reverseSelected ? -authority :
            authority + speedFactor*(extraTurn + .14f*pedal));
        float stabilizer = side*speedFactor*(1-lockAmount)*Mathf.Lerp(.95f,.35f,gas);
        float damping = Mathf.Lerp(10f,5.5f,slide);
        nextYaw = currentYaw + (turnInput - stabilizer - currentYaw)*(1-Mathf.Exp(-damping*dt));
    }

    // PASS SPORT keeps yaw and travel independent. All inputs are local to
    // the car. No route tangent, desired drift angle or drift state is used.
    void StepPassTurn(float dt,float speed,float side,float along,float slide,
        float speedFactor,float thrust,float currentYaw,out float nextYaw)
    {
        float lift = 1-power;
        float load = (.5f*lift + .5f*pedal)*(1-handbrake);
        float bend = Mathf.InverseLerp(8,16,speed);
        // Braking loads the turn. Even with the rear locked, the nose
        // can still pull the path around a narrow switchback.
        float grip = Mathf.Lerp(12.5f,3.5f,slide)*(1+.18f*load);
        float budget = 22 + 14*slide + 4*load;
        float lateral = Mathf.Clamp(speed*side*along*grip,-budget,budget);
        lateral = lateral*(1-.66f*handbrake) + thrust*side;
        arcadeTravelRate = Mathf.Clamp(lateral/Mathf.Max(speed,1),-3.5f,3.5f);

        float torque = 18 + 3.5f*load + slide*(13+6*power);
        float authority = Mathf.Min(speed/4.2f,torque/Mathf.Max(speed,1));
        float flick = Mathf.Lerp(.72f,1.82f,bend)*handbrake*speedFactor;
        float turn = steering*(Mathf.Min(authority,2.35f)+flick);
        float resistance = side*speedFactor*(1-handbrake)*Mathf.Lerp(1.1f,.46f,power);
        // A deliberate correction sheds yaw faster. Momentum still has to
        // follow, and keeping Space down leaves room for a direction change.
        float counter = Mathf.Clamp01(-steering*side*3)*(1-handbrake);
        float damping = Mathf.Lerp(11,6.5f,slide) + 4*counter;
        nextYaw = currentYaw + (turn-resistance-currentYaw)*(1-Mathf.Exp(-damping*dt));
    }
}
