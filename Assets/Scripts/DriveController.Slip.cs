using UnityEngine;

public sealed partial class DriveController
{
    public bool SlipMode { get; private set; }
    public float ModeHintUntil { get; private set; }

    Rigidbody slipBody;
    PhysicsMaterial slideMaterial;
    bool slipGrounded, spaceHeld, spaceQueued;
    float gasInput, brakeInput, steerInput;
    const float SupportRadius = .62f;
    const float SupportHeight = .64f;

    // Keep the dynamic body independent of the old capsule and generated art.
    // Only one mover owns collisions. The camera always follows the same player.
    void SetSlipMode(bool active)
    {
        SlipMode = active;
        ModeHintUntil = 0;
        controller.enabled = footprint.enabled = false;
        if (active)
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
        gasInput = brakeInput = steerInput = 0;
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
        // A quick tap between physics ticks must still arm a slide.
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
            bool lockRear = spaceHeld || spaceQueued;
            if (spaceQueued) handbrakeWasPressed = false;
            spaceQueued = false;
            UpdateDriftInputs(dt,speed,gasInput,brakeInput,steerInput,lockRear,
                reverseSelected,out _,out bool catching,out bool lockedSteer);
            SelectSlipGear(ref speed,dt);
            Vector3 facing = reverseSelected ? -forward : forward;
            Vector3 travel = speed > .08f ? flat / speed : facing;
            float slip = Vector3.SignedAngle(travel,facing,Vector3.up) * Mathf.Deg2Rad;
            float grade = Mathf.Clamp(Vector3.Dot(support.normal,travel)*10f,-3,3);
            float targetSpeed = SlipSpeed(speed,grade,lockRear,dt);
            if (targetSpeed > .01f)
            {
                yaw = SlipYaw(slip,targetSpeed,catching,lockedSteer,dt);
                next = Quaternion.AngleAxis(arcadeTravelRate * dt * Mathf.Rad2Deg,Vector3.up)
                    * travel * targetSpeed;
            }
            else arcadeTravelRate = 0;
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
        if (reverseSelected)
        {
            arcadeSlideLatched = false;
            arcadeEntryWindow = arcadeDrift = arcadeDirection = arcadeGripRecovery = handbrakeSlide = 0;
        }
    }

    float SlipSpeed(float speed,float grade,bool lockRear,float dt)
    {
        bool braking = reverseSelected ? gasInput > 0 : brakeInput > 0;
        bool driving = reverseSelected ? brakeInput > 0 : gasInput > 0;
        float limit = reverseSelected ? maxSpeed*.30f : maxSpeed;
        float acceleration;
        if (braking)
            acceleration = reverseSelected ? -brakeStrength : -8.8f*pedal;
        else if (driving)
            acceleration = reverseSelected ? 6f :
                Mathf.Lerp(7.2f,3f,speed/maxSpeed) * Mathf.Lerp(1,.48f,arcadeDrift);
        else
            acceleration = -.9f - .55f*arcadeDrift;

        if (speed >= StopSpeed || (driving && !braking)) acceleration += grade;
        if (arcadeSlideLatched && !driving && !braking)
            acceleration = Mathf.Min(acceleration,-.6f);
        if (lockRear)
            acceleration = Mathf.Min(acceleration,-HandbrakeDeceleration*handbrake);
        float result = Mathf.Clamp(speed + dt*acceleration,0,limit);
        return !driving && !braking && result < StopSpeed ? 0 : result;
    }

    // Positive slip means the nose is pointing right of the travel vector.
    // The two rates below are in rad/s. PhysX advances the body and resolves
    // contacts; each new tick reads the resulting momentum and angular speed.
    float SlipYaw(float slip,float speed,bool catching,bool lockedSteer,float dt)
    {
        float slide = reverseSelected ? 0 : arcadeDrift;
        float speedBlend = Mathf.InverseLerp(4,22,speed);
        float steer = reverseSelected ? -steering : steering;
        if (lockedSteer) steer = Mathf.Lerp(steer,steerInput,.75f);
        float turnLimit = Mathf.Min(speed/Mathf.Lerp(4.2f,3.1f,slide),
            Mathf.Lerp(16,36,slide)*(1+.30f*handbrakeSlide)/Mathf.Max(1,speed));
        turnLimit = Mathf.Min(turnLimit,reverseSelected ? 1.4f : 2.95f);

        // Redirect the actual momentum gradually. With grip, the velocity
        // catches up to the nose quickly. Sliding keeps a wider separation.
        float grip = Mathf.Lerp(9f,1.5f,slide);
        float slipTurn = Mathf.Clamp(slip*grip,-turnLimit,turnLimit);
        float demand = steer*turnLimit;
        float pathRate = Mathf.Lerp(demand,slipTurn,Mathf.Lerp(.08f,.32f,slide));
        if (lockedSteer && slip*arcadeDirection < 0) pathRate = demand;
        arcadeTravelRate = Mathf.Lerp(arcadeTravelRate,pathRate,1-Mathf.Exp(-13*dt));

        float desiredSlip = 0;
        if (arcadeSlideLatched)
        {
            float angle = Mathf.Lerp(26,38,speedBlend) + 14*handbrakeSlide;
            desiredSlip = arcadeDirection*angle*slide*Mathf.Deg2Rad;
            if (arcadeGripRecovery >= .72f && Mathf.Abs(slip) < GripRecoveryAngle*Mathf.Deg2Rad)
            {
                arcadeSlideLatched = false;
                arcadeDirection = arcadeEntryWindow = arcadeGripRecovery = 0;
                desiredSlip = 0;
            }
        }
        else if (!reverseSelected && (gasInput == 0 || brakeInput > 0))
            desiredSlip = steer*Mathf.Lerp(4,6,pedal)*speedBlend*Mathf.Deg2Rad;

        // Feedback on measured slip lets the chassis ease into angle and
        // recover from a wall deflection without snapping the travel vector.
        float correctionLimit = lockedSteer ? 3.6f : catching ? 2.4f : 1.9f;
        float correction = Mathf.Clamp((desiredSlip-slip)*6f,-correctionLimit,correctionLimit);
        float desiredYaw = arcadeTravelRate + correction*Mathf.Clamp01(speed/3f);
        float actualYaw = slipBody.angularVelocity.y;
        return Mathf.Clamp(Mathf.Lerp(actualYaw,desiredYaw,1-Mathf.Exp(-19*dt)),-5.6f,5.6f);
    }
}
