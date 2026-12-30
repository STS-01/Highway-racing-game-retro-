using UnityEngine;

public sealed partial class DriveController
{
    Rigidbody chassis;
    PhysicsMaterial slideMaterial;
    bool grounded, spaceHeld, spaceQueued;
    float gasInput, brakeInput, steerInput, power;
    const float SupportRadius = .62f;
    const float SupportHeight = .64f;

    // Only the interpolated Rigidbody owns the collision shapes.
    void BuildBody()
    {
        var root = new GameObject("Player - PASS SPORT");
        root.transform.SetPositionAndRotation(transform.position,transform.rotation);
        chassis = root.AddComponent<Rigidbody>();
        chassis.mass = 1000f;
        chassis.useGravity = false; // Ground adhesion and airborne fall handled below.
        chassis.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        chassis.interpolation = RigidbodyInterpolation.Interpolate;
        chassis.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        chassis.angularDamping = 0;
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
        chassis.centerOfMass = FootCenter;
    }

    void OnDestroy()
    {
        if (chassis) Destroy(chassis.gameObject);
        if (slideMaterial) Destroy(slideMaterial);
    }

    bool FindSupport(out RaycastHit support)
    {
        // One ground probe supplies the grade and height. Wheel probes remain visual.
        Vector3 origin = chassis.position + Vector3.up * (SupportHeight + .35f);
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
        if (!chassis) return;
        float dt = Time.fixedDeltaTime;
        Vector3 current = chassis.linearVelocity;
        bool pulling = spaceHeld || spaceQueued;
        spaceQueued = false;
        grounded = FindSupport(out RaycastHit support);
        if (!grounded)
        {
            // Keep momentum over crests. Never steer or apply drive in midair.
            chassis.AddForce(Vector3.down * 24f,ForceMode.Acceleration);
            return;
        }

        Vector3 flat = new Vector3(current.x,0,current.z);
        float speed = flat.magnitude;
        Vector3 next = Vector3.zero;
        float yaw = 0;
        if (!RaceCountdownLocked)
        {
            Vector3 forward = chassis.rotation * Vector3.forward;
            SelectGear(ref speed,dt);
            Vector3 facing = reverseSelected ? -forward : forward;
            Vector3 travel = speed > .08f ? flat / speed : facing;
            float side = Vector3.Cross(travel,facing).y;
            float along = Vector3.Dot(travel,facing);
            float grade = Mathf.Clamp(Vector3.Dot(support.normal,travel)*10f,-3,3);
            StepMomentum(dt,speed,side,along,grade,pulling,chassis.angularVelocity.y,
                out float targetSpeed,out yaw);
            next = Quaternion.AngleAxis(travelRate * dt * Mathf.Rad2Deg,Vector3.up)
                * travel * targetSpeed;
            // Sine alone goes back to zero as the car approaches 180°.
            // The tail-first half of a slide still loads the driven wheels.
            DriftIntensity = reverseSelected ? 0 : Mathf.InverseLerp(.12f,.65f,
                along < 0 ? 1 : Mathf.Abs(side))*Mathf.InverseLerp(2.5f,6,speed);
            longitudinalAcceleration = Mathf.Lerp(longitudinalAcceleration,
                Mathf.Clamp((targetSpeed-speed)/dt,-20,20),1-Mathf.Exp(-8*dt));
            if (reverseSelected)
            {
                Wheelspin = 0;
                RearTreadSpeed = -targetSpeed*along*(1-handbrake);
                gear = 1;
                shiftTime = 0;
                rpm = Mathf.MoveTowards(rpm,Mathf.Clamp(900+targetSpeed*360,900,5500),13000*dt);
            }
            else UpdateInstruments(dt,targetSpeed,along);
        }

        // Match the supporting plane without adding downhill creep at rest.
        // Correct a small gap after a crest or grid reset without teleporting.
        next.y = -Vector3.Dot(next,support.normal)/support.normal.y
            - Mathf.Clamp((support.distance-.35f)*18f,0,3);
        chassis.linearVelocity = next;
        chassis.angularVelocity = Vector3.up*yaw;
    }

    // Wheelspin drives the instruments and visuals. It cannot add velocity.
    void UpdateInstruments(float dt,float speed,float along)
    {
        float demand = gasInput > 0 && brakeInput == 0 ? DriftIntensity*(1-handbrake) : 0;
        Wheelspin = Mathf.MoveTowards(Wheelspin,demand,dt*9);
        float burn = Wheelspin*DeepSlide(along);
        float rolling = speed*along*(1+.35f*Wheelspin);
        RearTreadSpeed = Mathf.Lerp(rolling,Mathf.Max(17,speed*1.35f),burn)*(1-handbrake);

        float wheelRpm = speed/(2*Mathf.PI*.34f)*60;
        shiftTime = Mathf.Max(0,shiftTime-dt);
        float gearRpm = wheelRpm*Ratios[gear-1]*6.8f;
        if (shiftTime <= 0)
        {
            if (gearRpm > 6200 && gear < 6) { gear++; shiftTime=.18f; }
            else if (gearRpm < 3000 && gear > 1) { gear--; shiftTime=.18f; }
        }
        float target = wheelRpm*Ratios[gear-1]*6.8f*(1+.35f*Wheelspin);
        target = Mathf.Max(target,6100*burn);
        rpm = Mathf.MoveTowards(rpm,Mathf.Clamp(target,900,7000),dt*14000);
    }

    void SelectGear(ref float speed,float dt)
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

    // Ease in past ~55° and reach full effect at broadside.
    static float DeepSlide(float along) =>
        Mathf.SmoothStep(0,1,Mathf.InverseLerp(.57f,0,along));

    // Resolve the arcade drive and grip accelerations in the direction of
    // travel and perpendicular to it. Positive side means the nose points
    // right of momentum. Both projections stay continuous through a spin.
    void StepMomentum(float dt, float speed, float side, float along, float grade,
        bool pulling, float currentYaw, out float nextSpeed, out float nextYaw)
    {
        // Cross center quickly when reversing the keyboard input. The body
        // still has to shed its existing angular momentum.
        float steerRate = reverseSelected ? 8 : Mathf.Lerp(10,5.5f,Mathf.InverseLerp(10,30,speed));
        float response = steerInput*steering < 0 ? 22 : steerInput == 0 ? 12 : steerRate;
        steering = Mathf.MoveTowards(steering,steerInput,dt*response);
        pedal = Mathf.MoveTowards(pedal,brakeInput,dt*9);
        // Pull quickly, then let lateral grip rebuild progressively on release.
        float release = reverseSelected ? 2.5f : 3.6f;
        handbrake = Mathf.MoveTowards(handbrake,pulling ? 1 : 0,dt*(pulling ? 19 : release));
        bool braking = reverseSelected ? gasInput > 0 : brakeInput > 0;
        bool driving = !braking && (reverseSelected ? brakeInput > 0 : gasInput > 0);
        power = Mathf.MoveTowards(power,driving ? 1 : 0,dt*6);
        float speedFactor = Mathf.Clamp01(speed/8);
        float sideways = Mathf.Abs(side)*speedFactor;
        float slide = sideways*sideways/(.16f+sideways*sideways);
        float gas = reverseSelected ? 0 : power;
        float thrust = driving ? (reverseSelected ? 6f : Mathf.Lerp(7.2f,3f,speed/maxSpeed)*power) : 0;
        thrust *= 1-handbrake;
        // Keep W useful for holding a bend. Full lock at speed spends some
        // of the drive on cornering, with full acceleration as we unwind.
        if (!reverseSelected)
            thrust *= 1-.66f*Mathf.InverseLerp(6,14,speed)*steering*steering;

        float drag = driving ? 0 : .9f;
        float scrub = sideways*sideways*(1.3f + 3f*(1-gas));
        if (!reverseSelected)
            scrub *= 1-.35f*DeepSlide(along)*(1-gas);
        float acceleration = thrust*along - drag - scrub;
        if (!reverseSelected && driving && along < 0)
        {
            // Spinning wheels scrub a little energy while crossing the
            // slide. Straight backward with no steering, W still brakes to
            // zero before driving forward. Never award tail-first thrust.
            float straight = Mathf.Clamp01(-along)*(1-Mathf.Abs(steering));
            float opposing = Mathf.Lerp(.85f,5.4f,straight*straight);
            acceleration = along*opposing - scrub;
        }
        if (braking) acceleration = reverseSelected ? -brakeStrength : -8.8f*pedal;
        if (speed >= StopSpeed || driving) acceleration += grade;
        if (!reverseSelected && driving && along < 0)
            acceleration = Mathf.Min(acceleration,-.5f);
        if (!driving && !braking && sideways > .16f)
            acceleration = Mathf.Min(acceleration,-.6f*slide);
        if (pulling) acceleration = Mathf.Min(acceleration,-HandbrakeDeceleration*handbrake);
        nextSpeed = Mathf.Clamp(speed + dt*acceleration,0,reverseSelected ? maxSpeed*.30f : maxSpeed);
        if (!driving && !braking && nextSpeed < StopSpeed) nextSpeed = 0;
        if (nextSpeed < .01f)
        {
            nextYaw = travelRate = 0;
            return;
        }

        if (reverseSelected)
        {
            // R is a driver-selected gear. A backward slide in a forward gear
            // keeps using the forward controls and can be powered out.
            float grip = Mathf.Lerp(12f,3.4f,slide);
            float budget = Mathf.Lerp(22f,35f,slide);
            float lateral = Mathf.Clamp(speed*side*along*grip,-budget,budget) + thrust*side;
            travelRate = Mathf.Clamp(lateral/Mathf.Max(speed,1),-3.5f,3.5f);
            float authority = Mathf.Min(speed/4.2f,(15f+12f*slide)/Mathf.Max(speed,1));
            float turn = -steering*Mathf.Min(authority,1.4f)-side*speedFactor*.95f;
            nextYaw = Mathf.Lerp(currentYaw,turn,1-Mathf.Exp(-Mathf.Lerp(10,5.5f,slide)*dt));
            return;
        }
        StepPassTurn(dt,speed,side,along,slide,speedFactor,thrust,currentYaw,out nextYaw);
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
        float deep = DeepSlide(along);
        float counter = Mathf.Clamp01(-steering*side*3)*(1-handbrake);
        // The old along factor reversed the lateral force past 90° and
        // trapped momentum behind the car. Feed grip back progressively
        // with throttle or a correction while preserving signed side slip.
        float traction = Mathf.Lerp(along,.025f+.32f*power+.16f*counter,deep);
        float lateral = Mathf.Clamp(speed*side*traction*grip,-budget,budget);
        lateral = lateral*(1-.66f*handbrake) + thrust*side;
        travelRate = Mathf.Clamp(lateral/Mathf.Max(speed,1),-3.5f,3.5f);

        float torque = 18 + 3.5f*load + slide*(13+6*power);
        float authority = Mathf.Min(speed/4.2f,torque/Mathf.Max(speed,1));
        float flick = Mathf.Lerp(.72f,1.82f,bend)*handbrake*speedFactor;
        // Steering can start a recovery even exactly tail-first, where
        // side is zero. Let the driver choose which way to rotate.
        float recovery = deep*(1-handbrake)*Mathf.Clamp01(speed/4)*(.55f+power);
        float yawLimit = Mathf.Min(authority,2.35f)+recovery;
        float turn = steering*(Mathf.Min(yawLimit,2.8f)+flick);
        float resistance = side*speedFactor*(1-handbrake)*Mathf.Lerp(1.1f,.46f,power);
        // A deliberate correction sheds yaw faster. Momentum still has to
        // follow, and keeping Space down leaves room for a direction change.
        float damping = Mathf.Lerp(11,6.5f,slide) + 4*counter;
        nextYaw = currentYaw + (turn-resistance-currentYaw)*(1-Mathf.Exp(-damping*dt));
    }
}
