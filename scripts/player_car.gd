extends CharacterBody3D
## Custom arcade vehicle controller using world momentum + local tire grip.
## Speed-sensitive steering with tire saturation and controllable slip.

@export var acceleration := 4.5
@export var reverse_acceleration := 9.0
@export var max_speed := 130.0 / 3.6
@export var brake_strength := 5.5
@export var brake_apply_rate := 3.0
var brake_pedal := 0.0
var reverse_hold := 0.0
@export var rolling_drag := 0.85
@export var max_steering_angle := 0.82
@export var high_speed_steering_angle := 0.36
@export var steering_response := 15.0
@export var handbrake_grip := 2.2
@export var handbrake_deceleration := 4.5
var handbrake_amount := 0.0
## Positive yaw rate means turning right in the car's frame.
var yaw_rate_state := 0.0
# Six forward ratios with an automatic shift schedule. Reverse uses the brake
# pedal at a stop and has its own speed limit.
const GEAR_RATIOS := [3.60, 2.35, 1.72, 1.34, 1.08, 0.88]
const FINAL_DRIVE := 6.8
const WHEEL_RADIUS := 0.39
const SHIFT_UP_RPM := 6200.0
const SHIFT_DOWN_RPM := 3000.0
var current_gear := 1
var engine_rpm := 900.0
var shift_remaining := 0.0
@export var max_lateral_acceleration := 13.5
@export_range(0.4, 1.0) var sliding_grip_ratio := 0.58
@export var gravity := 24.0

const EXTERIOR_LAYER := 2
var camera_mode := 0
var cameras: Array[Camera3D] = []
@export_range(0.0, 1.0) var guardrail_friction := 0.12
var slope_rig: Node3D
var car_visual: Node3D
var current_drift_angle := 0.0
var steering_input := 0.0
var slide_intensity := 0.0
var smoke_emitters: Array[GPUParticles3D] = []
var camera_pivot: Node3D
var camera_pitch := 0.0
var mouse_sensitivity := 0.003
var mouse_look_active := false
var wheel_nodes: Array[Node3D] = []
var wheel_mounts: Array[Node3D] = []
var wheel_rest: Array[Vector3] = []
var body_spring := Vector3.ZERO
var body_spring_velocity := Vector3.ZERO
var previous_forward_speed := 0.0
var steering_wheel: Node3D
var smoke_particles: GPUParticles3D
var headlight_lights: Array[SpotLight3D] = []
var headlight_lenses: Array[MeshInstance3D] = []
var headlight_pivots: Array[Node3D] = []
var headlights_on := true
var radio_player: AudioStreamPlayer
var radio_is_on := false
var skid_timer := 0.0

func _ready() -> void:
    floor_snap_length = 0.5
    floor_constant_speed = true
    slope_rig = Node3D.new()
    slope_rig.name = "SlopeRig"
    add_child(slope_rig)
    _build_car_visual()
    _build_cameras()
    radio_player = AudioStreamPlayer.new()
    radio_player.name = "RadioPlayer"
    radio_player.volume_db = -8.0
    add_child(radio_player)
    if ResourceLoader.exists("res://audio/radio_track.ogg"):
        radio_player.stream = load("res://audio/radio_track.ogg")

func _physics_process(delta: float) -> void:
    var throttle := Input.get_action_strength("accelerate")
    var brake := Input.get_action_strength("brake")
    var steer := Input.get_action_strength("steer_right") - Input.get_action_strength("steer_left")

    var handbrake := Input.is_action_pressed("handbrake")
    handbrake_amount = move_toward(handbrake_amount, 1.0 if handbrake else 0.0, delta * (9.0 if handbrake else 4.0))

    var old_basis := global_transform.basis
    var speed_before := Vector2(velocity.x, velocity.z).length()
    var local_velocity := old_basis.inverse() * Vector3(velocity.x, 0.0, velocity.z)
    var longitudinal_speed := -local_velocity.z
    var drive_request := 0.0

    _update_transmission(maxf(longitudinal_speed, 0.0), delta)
    # Keyboard brakes are ramped to approximate progressive pedal pressure.
    brake_pedal = move_toward(brake_pedal, brake, brake_apply_rate * delta if brake > brake_pedal else 6.0 * delta)
    if throttle > 0.0:
        reverse_hold = 0.0
        if longitudinal_speed < -0.1:
            local_velocity.z = move_toward(local_velocity.z, 0.0, brake_strength * throttle * delta)
        else:
            var drive_scale: float = [1.0, 0.86, 0.73, 0.62, 0.53, 0.46][current_gear - 1]
            var torque := 0.82 + 0.22 * sin(clampf((engine_rpm - 900.0) / 5600.0, 0.0, 1.0) * PI)
            var shift_power := 0.20 if shift_remaining > 0.0 else 1.0
            # Apply engine force at the rear axle inside the tire integration.
            drive_request = acceleration * drive_scale * torque * shift_power * throttle
    elif brake > 0.0:
        if longitudinal_speed > 0.15:
            reverse_hold = 0.0
            local_velocity.z = move_toward(local_velocity.z, 0.0, brake_strength * brake_pedal * delta)
        else:
            # Holding brake at a stop engages reverse after a short delay.
            reverse_hold += delta
            if reverse_hold >= 0.65:
                local_velocity.z = move_toward(local_velocity.z, max_speed * 0.35, reverse_acceleration * brake_pedal * delta)
            else:
                local_velocity.z = move_toward(local_velocity.z, 0.0, brake_strength * brake_pedal * delta)
    else:
        reverse_hold = 0.0
        # Rolling resistance opposes travel, including sideways travel.
        local_velocity = local_velocity.move_toward(Vector3.ZERO, rolling_drag * delta)

    local_velocity.z = move_toward(local_velocity.z, 0.0, handbrake_deceleration * handbrake_amount * delta)
    longitudinal_speed = -local_velocity.z
    steering_input = move_toward(steering_input, steer, steering_response * delta)
    var world_momentum := old_basis * local_velocity
    var speed := absf(longitudinal_speed)
    var steering_limit := lerpf(max_steering_angle, high_speed_steering_angle, smoothstep(8.0, 33.0, speed))
    var wheel_angle := steering_input * steering_limit
    var updated_world_velocity := _integrate_tires(world_momentum, wheel_angle, brake_pedal, drive_request, delta)
    var new_local_velocity := global_transform.basis.inverse() * updated_world_velocity

    current_drift_angle = rad_to_deg(atan2(
        new_local_velocity.x,
        maxf(absf(new_local_velocity.z), 0.1)
    ))

    # Cap total horizontal speed, including drift.
    var horizontal_speed := Vector2(updated_world_velocity.x, updated_world_velocity.z).length()
    if horizontal_speed > max_speed:
        updated_world_velocity.x = updated_world_velocity.x / horizontal_speed * max_speed
        updated_world_velocity.z = updated_world_velocity.z / horizontal_speed * max_speed
    velocity.x = updated_world_velocity.x
    velocity.z = updated_world_velocity.z

    if is_on_floor():
        velocity.y = -0.5
    else:
        velocity.y -= gravity * delta
    var incoming_velocity := velocity
    move_and_slide()
    _apply_guardrail_friction(incoming_velocity, delta)
    if is_on_wall():
        yaw_rate_state *= exp(-8.0 * delta)
    _align_to_floor(delta)

    if not cameras.is_empty():
        var chase_fov := 75.0 + 7.0 * clampf(speed_before / max_speed, 0.0, 1.0)
        cameras[0].fov = lerpf(cameras[0].fov, chase_fov, 1.0 - exp(-4.0 * delta))
    _update_suspension(delta, steering_input, longitudinal_speed)
    if steering_wheel:
        steering_wheel.rotation.z = lerpf(steering_wheel.rotation.z, -steer * 0.62, 8.0 * delta)
    var actual_local := global_transform.basis.inverse() * Vector3(velocity.x, 0.0, velocity.z)
    current_drift_angle = rad_to_deg(atan2(actual_local.x, maxf(absf(actual_local.z), 0.1)))
    slide_intensity = clampf((absf(actual_local.x) - 0.8) / 3.0, 0.0, 1.0) if speed_before > 8.0 else 0.0
    for emitter in smoke_emitters:
        emitter.emitting = slide_intensity > 0.05
        emitter.amount_ratio = maxf(0.05, slide_intensity)
    _update_skid_marks(delta, slide_intensity > 0.25)

    if Input.is_action_just_pressed("camera_next"):
        _cycle_camera()

func _integrate_tires(world_velocity: Vector3, steer_angle: float, brake: float, drive_request: float, delta: float) -> Vector3:
    # Integrate front/rear lateral forces and yaw inertia in short steps.
    # The world velocity survives a change in heading, producing real sideslip.
    const FRONT_ARM := 1.10
    const REAR_ARM := 1.34
    const YAW_INERTIA_PER_MASS := 1.65
    var dt := delta / 4.0
    var grip_scale := maxf(max_lateral_acceleration / 13.5, 0.01)
    for step in range(4):
        var basis_now := global_transform.basis
        var local := basis_now.inverse() * world_velocity
        var forward := -local.z
        var speed := Vector2(local.x, local.z).length()
        # Keep sliding momentum even below the usual low-speed transition.
        var sliding := smoothstep(0.45, 2.5, absf(local.x)) * smoothstep(1.5, 4.0, speed)
        var dynamic := maxf(smoothstep(3.0, 8.0, speed), sliding) * smoothstep(-5.0, -1.0, forward)
        var safe_forward := maxf(absf(forward), 3.0)
        var front_slip := steer_angle - atan2(local.x + FRONT_ARM * yaw_rate_state, safe_forward)
        var rear_slip := -atan2(local.x - REAR_ARM * yaw_rate_state, safe_forward)
        var brake_grip := sqrt(1.0 - pow(clampf(brake_strength * brake / 13.5, 0.0, 0.9), 2.0))
        # Sliding tires retain some grip and recover it as slip decreases.
        var front_slide := lerpf(1.0, sliding_grip_ratio, smoothstep(0.06, 0.38, absf(front_slip)))
        var rear_slide := lerpf(1.0, sliding_grip_ratio, smoothstep(0.06, 0.38, absf(rear_slip)))
        var front_cap := 7.4 * grip_scale * brake_grip * front_slide
        var rear_budget := maxf(lerpf(6.1 * grip_scale * brake_grip * rear_slide, maxf(handbrake_grip, 0.1), handbrake_amount), 0.1)
        # Rear drive and cornering share the available tire grip.
        var rear_drive := minf(maxf(drive_request, 0.0), rear_budget * 0.95)
        var rear_cap := rear_budget * sqrt(1.0 - pow(rear_drive / rear_budget, 2.0))
        var rear_stiffness := lerpf(62.0, 18.0, handbrake_amount)
        var front_force := front_cap * tanh(55.0 * front_slip / front_cap)
        var rear_force := rear_cap * tanh(rear_stiffness * rear_slip / maxf(rear_cap, 0.1))
        var front_lateral := front_force * cos(steer_angle)
        var yaw_accel := (FRONT_ARM * front_lateral - REAR_ARM * rear_force) / YAW_INERTIA_PER_MASS
        var low_speed_yaw := forward / 2.44 * tan(steer_angle)
        yaw_rate_state += (dynamic * yaw_accel + (1.0 - dynamic) * (low_speed_yaw - yaw_rate_state) * 12.0) * dt
        yaw_rate_state = clampf(yaw_rate_state, -3.2, 3.2)
        var force := Vector3(front_lateral + rear_force, 0.0, front_force * sin(steer_angle))
        world_velocity += basis_now * force * (dt * dynamic)
        world_velocity += basis_now * Vector3(0.0, 0.0, -rear_drive) * dt
        var turn := yaw_rate_state * dt
        # At parking speeds use a kinematic approximation for stability.
        world_velocity = world_velocity.rotated(Vector3.UP, -turn * (1.0 - dynamic))
        rotation.y -= turn
    return world_velocity

func _update_transmission(forward_speed: float, delta: float) -> void:
    shift_remaining = maxf(0.0, shift_remaining - delta)
    var wheel_rpm := forward_speed / (TAU * WHEEL_RADIUS) * 60.0
    var rpm_in_gear: float = wheel_rpm * GEAR_RATIOS[current_gear - 1] * FINAL_DRIVE
    if shift_remaining <= 0.0:
        if rpm_in_gear > SHIFT_UP_RPM and current_gear < GEAR_RATIOS.size():
            current_gear += 1
            shift_remaining = 0.18
        elif rpm_in_gear < SHIFT_DOWN_RPM and current_gear > 1:
            current_gear -= 1
            shift_remaining = 0.18
    var target_rpm: float = clampf(wheel_rpm * GEAR_RATIOS[current_gear - 1] * FINAL_DRIVE, 900.0, 7000.0)
    engine_rpm = move_toward(engine_rpm, target_rpm, 16000.0 * delta)

func get_gear_label() -> String:
    var local_velocity := global_transform.basis.inverse() * Vector3(velocity.x, 0.0, velocity.z)
    return "R" if local_velocity.z > 0.5 else str(current_gear)

func _align_to_floor(delta: float) -> void:
    if not is_on_floor():
        return
    var local_normal := (global_transform.basis.inverse() * get_floor_normal()).normalized()
    var target := Basis(Quaternion(Vector3.UP, local_normal))
    slope_rig.basis = slope_rig.basis.slerp(target, 1.0 - exp(-12.0 * delta)).orthonormalized()

func _apply_guardrail_friction(incoming: Vector3, delta: float) -> void:
    for i in range(get_slide_collision_count()):
        var hit := get_slide_collision(i)
        var collider := hit.get_collider() as Node
        if not collider or not collider.is_in_group("guardrails"):
            continue
        var normal := Vector3(hit.get_normal().x, 0.0, hit.get_normal().z).normalized()
        if normal.is_zero_approx():
            continue
        var horizontal := Vector3(incoming.x, 0.0, incoming.z)
        var tangent := horizontal.slide(normal)
        var impact := maxf(0.0, -horizontal.dot(normal))
        # Preserve along-rail momentum. Limit the scrape loss at impact so
        # a shallow touch cannot consume the car's forward speed.
        var loss := guardrail_friction * minf(impact, tangent.length() * 0.2)
        loss += guardrail_friction * 6.0 * delta
        tangent = tangent.move_toward(Vector3.ZERO, loss)
        velocity.x = tangent.x
        velocity.z = tangent.z
        break

func _update_suspension(delta: float, steer: float, forward_speed: float) -> void:
    # Each wheel samples the road independently of the sprung body.
    var space := get_world_3d().direct_space_state
    var excluded: Array[RID] = [get_rid()]
    var average_compression := 0.0
    for i in range(wheel_mounts.size()):
        var rest := wheel_rest[i]
        var ray := PhysicsRayQueryParameters3D.create(
            slope_rig.to_global(rest + Vector3.UP * 0.5),
            slope_rig.to_global(rest - Vector3.UP * 1.0)
        )
        ray.exclude = excluded
        var hit := space.intersect_ray(ray)
        var center_y := rest.y - 0.30
        if not hit.is_empty():
            var ground_local := slope_rig.to_local(hit.position)
            center_y = clampf(ground_local.y + 0.39, rest.y - 0.30, rest.y + 0.22)
        wheel_mounts[i].position.y = center_y
        average_compression += center_y - rest.y
        var wheel_limit := lerpf(max_steering_angle, high_speed_steering_angle, smoothstep(8.0, 33.0, absf(forward_speed)))
        wheel_mounts[i].rotation.y = -steer * wheel_limit if rest.z < 0.0 else 0.0
        wheel_nodes[i].rotate_x(-forward_speed * delta / 0.39)
    if not car_visual:
        return
    var acceleration_now := clampf((forward_speed - previous_forward_speed) / maxf(delta, 0.001), -20.0, 20.0)
    previous_forward_speed = forward_speed
    # Positive X pitch raises the nose of this -Z-facing car.
    var pitch := clampf(acceleration_now * 0.0025, -0.065, 0.05)
    var roll := clampf(steer * absf(forward_speed) / 35.0 * 0.065, -0.075, 0.075)
    var heave := clampf(average_compression / maxf(1.0, float(wheel_mounts.size())) * 0.35, -0.05, 0.05)
    var target := Vector3(pitch, heave, roll)
    body_spring_velocity += ((target - body_spring) * 70.0 - body_spring_velocity * 13.0) * delta
    body_spring += body_spring_velocity * delta
    car_visual.rotation = Vector3(body_spring.x, 0.0, body_spring.z)
    var pivot := Vector3(0.0, 0.55, 0.0)
    car_visual.position = pivot - car_visual.basis * pivot + Vector3.UP * body_spring.y

func get_speed_kmh() -> float:
    return Vector2(velocity.x, velocity.z).length() * 3.6

func get_drift_angle_degrees() -> float:
    return current_drift_angle

func toggle_radio() -> bool:
    radio_is_on = not radio_is_on
    if radio_player and radio_player.stream:
        if radio_is_on:
            radio_player.play()
        else:
            radio_player.stop()
    return radio_is_on

func has_radio_track() -> bool:
    return radio_player != null and radio_player.stream != null

func toggle_headlights() -> bool:
    headlights_on = not headlights_on
    for light in headlight_lights:
        light.visible = headlights_on
    var tween := create_tween().set_parallel(true)
    for pivot in headlight_pivots:
        tween.tween_property(pivot, "rotation:x", deg_to_rad(-34.0) if headlights_on else 0.0, 0.24).set_trans(Tween.TRANS_BACK).set_ease(Tween.EASE_OUT)
    for lens in headlight_lenses:
        var mat := lens.material_override as StandardMaterial3D
        if mat:
            mat.emission_energy_multiplier = 1.8 if headlights_on else 0.0
            mat.albedo_color = Color(1.0, 0.91, 0.70) if headlights_on else Color(0.18, 0.18, 0.16)
    return headlights_on

func _build_car_visual() -> void:
    # Collision is slightly smaller than the visible body to avoid snagging.
    var collision := CollisionShape3D.new()
    # Chamfer the chassis corners so grazing contacts slide past edges.
    var shape := ConvexPolygonShape3D.new()
    var hull := PackedVector3Array()
    for z in [-1.925, -1.65, 1.65, 1.925]:
        var end_cap := absf(z) > 1.8
        var w := 0.64 if end_cap else 0.89
        var bottom := 0.13 if end_cap else 0.0
        var top := 0.73 if end_cap else 0.88
        for p in [Vector2(-w + 0.10, bottom), Vector2(w - 0.10, bottom),
                  Vector2(w, bottom + 0.10), Vector2(w, top - 0.10),
                  Vector2(w - 0.10, top), Vector2(-w + 0.10, top),
                  Vector2(-w, top - 0.10), Vector2(-w, bottom + 0.10)]:
            hull.append(Vector3(p.x, p.y, z))
    shape.points = hull
    collision.shape = shape
    add_child(collision)

    car_visual = Node3D.new()
    car_visual.name = "AE86_Hatchback_Visual"
    slope_rig.add_child(car_visual)

    var ivory := _mat(Color(0.88, 0.86, 0.77))
    var black := _mat(Color(0.025, 0.035, 0.045))
    var glass := _mat(Color(0.045, 0.10, 0.14))
    var trim := _mat(Color(0.12, 0.12, 0.12))
    var red := _mat(Color(0.72, 0.025, 0.018))

    # Main lower body and separate hood / rear hatch give the car a classic
    # 1980s compact liftback silhouette rather than one large box.
    _add_part(Vector3(1.78, 0.48, 3.72), Vector3(0, 0.48, 0), ivory)
    _add_part(Vector3(1.70, 0.18, 1.02), Vector3(0, 0.78, -1.28), ivory)
    _add_part(Vector3(1.68, 0.18, 0.72), Vector3(0, 0.78, 1.48), ivory)
    _add_part(Vector3(1.82, 0.20, 0.16), Vector3(0, 0.34, -1.91), trim)
    _add_part(Vector3(1.82, 0.20, 0.16), Vector3(0, 0.34, 1.91), trim)

    # Raised cabin with sloped front and rear glass.
    # Exclude the solid cabin and tinted windshield from the driver's view.
    var cabin := _add_part(Vector3(1.48, 0.48, 1.48), Vector3(0, 1.02, 0.05), ivory)
    var windshield := _add_part(Vector3(1.34, 0.37, 0.055), Vector3(0, 1.12, -0.77), glass, Vector3(deg_to_rad(-25), 0, 0))
    cabin.layers = EXTERIOR_LAYER
    windshield.layers = EXTERIOR_LAYER
    _add_part(Vector3(1.30, 0.38, 0.055), Vector3(0, 1.12, 0.92), glass, Vector3(deg_to_rad(25), 0, 0))
    _add_part(Vector3(0.055, 0.38, 1.42), Vector3(-0.72, 1.12, 0.05), black)
    _add_part(Vector3(0.055, 0.38, 1.42), Vector3(0.72, 1.12, 0.05), black)
    _add_part(Vector3(1.34, 0.055, 1.40), Vector3(0, 1.34, 0.05), black)

    # Side windows and pillars. These dark panels make the greenhouse readable.
    for side in [-1.0, 1.0]:
        _add_part(Vector3(0.035, 0.36, 0.56), Vector3(side * 0.755, 1.12, -0.39), glass)
        _add_part(Vector3(0.035, 0.36, 0.55), Vector3(side * 0.755, 1.12, 0.49), glass)
        _add_part(Vector3(0.07, 0.52, 0.07), Vector3(side * 0.78, 1.00, -0.72), trim)
        _add_part(Vector3(0.07, 0.52, 0.07), Vector3(side * 0.78, 1.00, 0.77), trim)
        _add_part(Vector3(0.22, 0.12, 0.28), Vector3(side * 0.91, 0.83, -0.72), trim)

    # Front and rear bumper details, grille, plate and classic black rub strips.
    _add_part(Vector3(1.76, 0.13, 0.13), Vector3(0, 0.31, -1.94), trim)
    _add_part(Vector3(1.76, 0.13, 0.13), Vector3(0, 0.31, 1.94), trim)
    _add_part(Vector3(0.72, 0.18, 0.045), Vector3(0, 0.61, -1.91), black)
    _add_part(Vector3(0.42, 0.09, 0.035), Vector3(0, 0.53, -1.94), _mat(Color(0.62, 0.65, 0.62)))
    _add_part(Vector3(0.52, 0.16, 0.04), Vector3(0, 0.52, 1.96), _mat(Color(0.80, 0.80, 0.70)))
    _add_part(Vector3(1.52, 0.08, 0.12), Vector3(0, 0.91, 1.82), black)
    for side in [-1.0, 1.0]:
        _add_part(Vector3(0.055, 0.10, 2.35), Vector3(side * 0.895, 0.52, 0.0), trim)
        _add_part(Vector3(0.055, 0.045, 2.15), Vector3(side * 0.902, 0.67, 0.02), _mat(Color(0.72, 0.70, 0.60)))
        _add_part(Vector3(0.20, 0.12, 0.16), Vector3(side * 0.91, 0.92, -0.82), black)

    # Hinged pop-up headlamp doors. The pods physically rotate out of the hood
    # when switched on, rather than merely brightening fixed lamps.
    for side in [-1.0, 1.0]:
        var pivot := Node3D.new()
        pivot.position = Vector3(side * 0.55, 0.81, -1.64)
        car_visual.add_child(pivot)
        headlight_pivots.append(pivot)
        var pod := MeshInstance3D.new()
        var pod_mesh := BoxMesh.new()
        pod_mesh.size = Vector3(0.48, 0.11, 0.34)
        pod.mesh = pod_mesh
        pod.position = Vector3(0, 0.025, -0.045)
        pod.material_override = black
        pivot.add_child(pod)

        var lens := MeshInstance3D.new()
        var lens_mesh := BoxMesh.new()
        lens_mesh.size = Vector3(0.38, 0.055, 0.20)
        lens.mesh = lens_mesh
        lens.position = Vector3(0, 0.085, -0.065)
        var lens_mat := StandardMaterial3D.new()
        lens_mat.albedo_color = Color(1.0, 0.91, 0.70)
        lens_mat.emission_enabled = true
        lens_mat.emission = Color(1.0, 0.78, 0.42)
        lens_mat.emission_energy_multiplier = 1.8
        lens.material_override = lens_mat
        pivot.add_child(lens)
        headlight_lenses.append(lens)

        var headlight := SpotLight3D.new()
        headlight.position = Vector3(0, 0.12, -0.18)
        headlight.rotation.x = deg_to_rad(-8.0)
        headlight.light_color = Color(1.0, 0.86, 0.64)
        headlight.light_energy = 4.8
        headlight.spot_range = 58.0
        headlight.spot_angle = 40.0
        headlight.spot_attenuation = 1.2
        headlight.shadow_enabled = true
        pivot.add_child(headlight)
        headlight_lights.append(headlight)
        pivot.rotation.x = deg_to_rad(-34.0)

    # Wheel mounts follow the road; the body springs move independently.
    for side in [-1.0, 1.0]:
        for z in [-1.22, 1.22]:
            var mount := Node3D.new()
            var rest := Vector3(side * 0.91, 0.39, z)
            mount.position = rest
            slope_rig.add_child(mount)
            wheel_mounts.append(mount)
            wheel_rest.append(rest)
            var wheel_root := Node3D.new()
            mount.add_child(wheel_root)
            wheel_nodes.append(wheel_root)
            _add_cylinder(wheel_root, 0.39, 0.24, 12, black, Vector3.ZERO)
            _add_cylinder(wheel_root, 0.23, 0.255, 8, _mat(Color(0.58, 0.58, 0.54)), Vector3(side * 0.13, 0, 0))
            _add_cylinder(wheel_root, 0.075, 0.27, 8, trim, Vector3(side * 0.15, 0, 0))

    # Simple cockpit with dashboard, instrument cluster, wheel and radio face.
    _add_part(Vector3(1.30, 0.16, 0.38), Vector3(0, 0.91, -0.48), black)
    _add_part(Vector3(0.52, 0.18, 0.12), Vector3(-0.38, 1.03, -0.60), trim)
    _add_part(Vector3(0.34, 0.12, 0.08), Vector3(0.40, 0.99, -0.62), _mat(Color(0.18, 0.18, 0.17)))
    steering_wheel = Node3D.new()
    steering_wheel.position = Vector3(-0.34, 1.02, -0.18)
    car_visual.add_child(steering_wheel)
    var ring := MeshInstance3D.new()
    var ring_mesh := TorusMesh.new()
    ring_mesh.inner_radius = 0.19
    ring_mesh.outer_radius = 0.235
    ring.mesh = ring_mesh
    ring.rotation.x = deg_to_rad(90)
    ring.material_override = black
    steering_wheel.add_child(ring)
    _add_part(Vector3(0.035, 0.035, 0.34), Vector3(0, 0, 0), trim)
    _add_part(Vector3(0.30, 0.09, 0.035), Vector3(0.28, 0.96, -0.70), _mat(Color(0.12, 0.28, 0.25)))

    # Pop-up headlight lenses and switchable forward spotlights.
    for side in [-0.52, 0.52]:
        var lens := MeshInstance3D.new()
        var lens_mesh := BoxMesh.new()
        lens_mesh.size = Vector3(0.40, 0.055, 0.16)
        lens.mesh = lens_mesh
        lens.position = Vector3(side, 0.86, -1.70)
        var lens_mat := StandardMaterial3D.new()
        lens_mat.albedo_color = Color(1.0, 0.91, 0.70)
        lens_mat.emission_enabled = true
        lens_mat.emission = Color(1.0, 0.78, 0.42)
        lens_mat.emission_energy_multiplier = 1.8
        lens.material_override = lens_mat
        car_visual.add_child(lens)
        headlight_lenses.append(lens)

        var headlight := SpotLight3D.new()
        headlight.position = Vector3(side, 0.72, -1.82)
        headlight.rotation.x = deg_to_rad(-5)
        headlight.light_color = Color(1.0, 0.86, 0.64)
        headlight.light_energy = 4.2
        headlight.spot_range = 52.0
        headlight.spot_angle = 38.0
        headlight.spot_attenuation = 1.25
        headlight.shadow_enabled = true
        car_visual.add_child(headlight)
        headlight_lights.append(headlight)

    smoke_particles = GPUParticles3D.new()
    smoke_particles.name = "RearTireSmoke"
    smoke_particles.position = Vector3(0, 0.38, 1.25)
    smoke_particles.amount = 48
    smoke_particles.lifetime = 1.25
    smoke_particles.emitting = false
    smoke_particles.draw_pass_1 = SphereMesh.new()
    var smoke_process := ParticleProcessMaterial.new()
    smoke_process.direction = Vector3(0, 0.6, 1)
    smoke_process.spread = 28.0
    smoke_process.initial_velocity_min = 0.8
    smoke_process.initial_velocity_max = 2.2
    smoke_process.gravity = Vector3(0, 0.4, 0)
    smoke_process.scale_min = 0.35
    smoke_process.scale_max = 1.0
    smoke_particles.process_material = smoke_process
    slope_rig.add_child(smoke_particles)
    _configure_smoke()

func _add_cylinder(parent: Node3D, radius: float, height: float, sides: int, material: Material, pos: Vector3) -> void:
    var node := MeshInstance3D.new()
    var mesh := CylinderMesh.new()
    mesh.top_radius = radius
    mesh.bottom_radius = radius
    mesh.height = height
    mesh.radial_segments = sides
    node.mesh = mesh
    node.rotation.z = PI / 2.0
    node.position = pos
    node.material_override = material
    parent.add_child(node)

func _configure_smoke() -> void:
    var sphere := SphereMesh.new()
    sphere.radius = 0.12
    sphere.height = 0.24
    var material := StandardMaterial3D.new()
    material.albedo_color = Color(0.66, 0.69, 0.72, 0.38)
    material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
    sphere.material = material
    smoke_particles.draw_pass_1 = sphere
    smoke_particles.local_coords = false
    smoke_particles.position = Vector3(-0.85, 0.3, 1.22)
    smoke_particles.amount = 64
    smoke_particles.lifetime = 1.1
    smoke_particles.visibility_aabb = AABB(Vector3(-12, -5, -12), Vector3(24, 12, 24))
    smoke_emitters.append(smoke_particles)
    var other := smoke_particles.duplicate() as GPUParticles3D
    other.position.x = 0.85
    slope_rig.add_child(other)
    smoke_emitters.append(other)

func _update_skid_marks(delta: float, active: bool) -> void:
    skid_timer -= delta
    if not active or skid_timer > 0.0:
        return
    skid_timer = 0.055
    var scene := get_tree().current_scene
    if scene == null:
        return
    for side in [-1.0, 1.0]:
        var mark := MeshInstance3D.new()
        var mesh := BoxMesh.new()
        mesh.size = Vector3(0.16, 0.012, 0.62)
        mark.mesh = mesh
        mark.global_position = to_global(Vector3(side * 0.72, 0.035, 1.05))
        mark.global_rotation.y = rotation.y
        var mark_material := StandardMaterial3D.new()
        mark_material.albedo_color = Color(0.035, 0.035, 0.04)
        mark.material_override = mark_material
        scene.add_child(mark)
        get_tree().create_timer(18.0).timeout.connect(mark.queue_free)

func _add_part(size: Vector3, pos: Vector3, material: Material, rot: Vector3 = Vector3.ZERO) -> MeshInstance3D:
    var part := MeshInstance3D.new()
    var mesh := BoxMesh.new()
    mesh.size = size
    part.mesh = mesh
    part.position = pos
    part.rotation = rot
    part.material_override = material
    car_visual.add_child(part)
    return part

func _build_cameras() -> void:
    camera_pivot = Node3D.new()
    camera_pivot.name = "CameraOrbitPivot"
    slope_rig.add_child(camera_pivot)

    var chase := Camera3D.new()
    chase.name = "Chase"
    chase.position = Vector3(0, 2.05, 5.3)
    chase.rotation.x = deg_to_rad(-11.0)
    camera_pivot.add_child(chase)
    cameras.append(chase)

    cameras.append(_make_camera("Hood", Vector3(0, 1.35, -1.05), Vector3(0, 1.1, -14)))
    cameras.append(_make_camera("Bumper", Vector3(0, 0.62, -1.92), Vector3(0, 0.6, -14)))
    _activate_camera()

func _make_camera(camera_name: String, pos: Vector3, target: Vector3) -> Camera3D:
    var camera := Camera3D.new()
    camera.name = camera_name
    slope_rig.add_child(camera)
    camera.position = pos
    camera.look_at(to_global(target), Vector3.UP)
    camera.current = false
    return camera

func _unhandled_input(event: InputEvent) -> void:
    if camera_mode != 0:
        return
    if event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_RIGHT:
        mouse_look_active = event.pressed
        Input.mouse_mode = Input.MOUSE_MODE_CAPTURED if mouse_look_active else Input.MOUSE_MODE_VISIBLE
    elif event is InputEventMouseMotion and mouse_look_active:
        camera_pivot.rotation.y -= event.relative.x * mouse_sensitivity
        camera_pitch = clampf(camera_pitch - event.relative.y * mouse_sensitivity, deg_to_rad(-25), deg_to_rad(48))
        camera_pivot.rotation.x = camera_pitch
    elif event is InputEventKey and event.pressed and event.keycode == KEY_ESCAPE and mouse_look_active:
        mouse_look_active = false
        Input.mouse_mode = Input.MOUSE_MODE_VISIBLE

func _cycle_camera() -> void:
    camera_mode = (camera_mode + 1) % cameras.size()
    mouse_look_active = false
    Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
    camera_pivot.rotation = Vector3.ZERO
    camera_pitch = 0.0
    _activate_camera()

func _activate_camera() -> void:
    for i in range(cameras.size()):
        cameras[i].current = i == camera_mode

func _mat(color: Color) -> StandardMaterial3D:
    var mat := StandardMaterial3D.new()
    mat.albedo_color = color
    mat.roughness = 0.72
    return mat
