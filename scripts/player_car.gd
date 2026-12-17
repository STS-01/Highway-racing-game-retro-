extends CharacterBody3D
## Custom arcade vehicle controller using world momentum + local tire grip.
## Handbrake lowers lateral grip so the body can rotate while momentum carries on.

@export var acceleration := 20.0
@export var reverse_acceleration := 9.0
@export var max_speed := 42.0
@export var brake_strength := 28.0
@export var rolling_drag := 1.8
@export var steering_rate := 1.35
@export var normal_lateral_grip := 15.0
@export var handbrake_lateral_grip := 2.6
@export var gravity := 24.0

var camera_mode := 0
var cameras: Array[Camera3D] = []
var car_visual: Node3D
var current_drift_angle := 0.0

func _ready() -> void:
    _build_car_visual()
    _build_cameras()

func _physics_process(delta: float) -> void:
    var throttle := Input.get_action_strength("accelerate")
    var brake := Input.get_action_strength("brake")
    var steer := Input.get_action_strength("steer_right") - Input.get_action_strength("steer_left")
    var handbrake := Input.is_action_pressed("handbrake")

    var old_basis := global_transform.basis
    var local_velocity := old_basis.inverse() * Vector3(velocity.x, 0.0, velocity.z)
    var longitudinal_speed := -local_velocity.z

    if throttle > 0.0:
        local_velocity.z -= acceleration * throttle * delta
    elif brake > 0.0:
        if longitudinal_speed > 1.0:
            local_velocity.z += brake_strength * brake * delta
        else:
            local_velocity.z = move_toward(local_velocity.z, max_speed * 0.35, reverse_acceleration * brake * delta)
    else:
        local_velocity.z = move_toward(local_velocity.z, 0.0, rolling_drag * delta)

    longitudinal_speed = -local_velocity.z
    var speed_ratio := clampf(absf(longitudinal_speed) / max_speed, 0.0, 1.0)

    # Preserve world momentum while the chassis rotates, generating a natural slip angle.
    var world_momentum := old_basis * local_velocity
    var direction_sign := signf(longitudinal_speed)
    var steering_factor := clampf(absf(longitudinal_speed) / 18.0, 0.0, 1.0)
    var yaw_rate := -steer * steering_rate * steering_factor * direction_sign
    if handbrake and speed_ratio > 0.12:
        yaw_rate *= 1.32
    rotation.y += yaw_rate * delta

    var new_local_velocity := global_transform.basis.inverse() * world_momentum

    # Tire grip pulls lateral velocity toward zero. Handbrake lowers that grip,
    # letting the car rotate around its existing momentum; countersteer controls recovery.
    var lateral_grip := handbrake_lateral_grip if handbrake else normal_lateral_grip
    new_local_velocity.x = move_toward(new_local_velocity.x, 0.0, lateral_grip * delta)

    current_drift_angle = rad_to_deg(atan2(
        new_local_velocity.x,
        maxf(absf(new_local_velocity.z), 0.1)
    ))

    var updated_world_velocity := global_transform.basis * new_local_velocity
    velocity.x = updated_world_velocity.x
    velocity.z = updated_world_velocity.z

    if is_on_floor():
        velocity.y = -0.5
    else:
        velocity.y -= gravity * delta
    move_and_slide()

    if car_visual:
        var visual_slip := clampf(current_drift_angle / 45.0, -1.0, 1.0)
        car_visual.rotation.z = lerpf(car_visual.rotation.z, -visual_slip * 0.10, 5.0 * delta)
        car_visual.rotation.x = lerpf(car_visual.rotation.x, 0.0, 4.0 * delta)

    if Input.is_action_just_pressed("camera_next"):
        _cycle_camera()

func get_speed_kmh() -> float:
    return Vector2(velocity.x, velocity.z).length() * 3.6

func get_drift_angle_degrees() -> float:
    return current_drift_angle

func _build_car_visual() -> void:
    var collision := CollisionShape3D.new()
    var shape := BoxShape3D.new()
    shape.size = Vector3(1.8, 0.9, 3.8)
    collision.shape = shape
    collision.position.y = 0.45
    add_child(collision)

    car_visual = Node3D.new()
    add_child(car_visual)

    var body := MeshInstance3D.new()
    var body_mesh := BoxMesh.new()
    body_mesh.size = Vector3(1.72, 0.48, 3.65)
    body.mesh = body_mesh
    body.position.y = 0.50
    body.material_override = _mat(Color(0.88, 0.86, 0.78))
    car_visual.add_child(body)

    var hood := MeshInstance3D.new()
    var hood_mesh := BoxMesh.new()
    hood_mesh.size = Vector3(1.62, 0.16, 1.08)
    hood.mesh = hood_mesh
    hood.position = Vector3(0, 0.76, -1.18)
    hood.material_override = _mat(Color(0.92, 0.90, 0.82))
    car_visual.add_child(hood)

    var rear_deck := MeshInstance3D.new()
    var deck_mesh := BoxMesh.new()
    deck_mesh.size = Vector3(1.62, 0.16, 0.62)
    rear_deck.mesh = deck_mesh
    rear_deck.position = Vector3(0, 0.76, 1.48)
    rear_deck.material_override = _mat(Color(0.82, 0.80, 0.72))
    car_visual.add_child(rear_deck)

    var cabin := MeshInstance3D.new()
    var cabin_mesh := BoxMesh.new()
    cabin_mesh.size = Vector3(1.38, 0.58, 1.68)
    cabin.mesh = cabin_mesh
    cabin.position = Vector3(0, 0.98, 0.12)
    cabin.material_override = _mat(Color(0.035, 0.075, 0.11))
    car_visual.add_child(cabin)

    var windshield := MeshInstance3D.new()
    var glass_mesh := BoxMesh.new()
    glass_mesh.size = Vector3(1.32, 0.40, 0.055)
    windshield.mesh = glass_mesh
    windshield.position = Vector3(0, 1.08, -0.76)
    windshield.rotation.x = deg_to_rad(-18)
    windshield.material_override = _mat(Color(0.12, 0.20, 0.25))
    car_visual.add_child(windshield)

    var rear_glass := MeshInstance3D.new()
    rear_glass.mesh = glass_mesh
    rear_glass.position = Vector3(0, 1.08, 1.02)
    rear_glass.rotation.x = deg_to_rad(18)
    rear_glass.material_override = _mat(Color(0.10, 0.16, 0.21))
    car_visual.add_child(rear_glass)

    for x in [-1.02, 1.02]:
        for z in [-1.18, 1.18]:
            var wheel := MeshInstance3D.new()
            var wheel_mesh := CylinderMesh.new()
            wheel_mesh.top_radius = 0.40
            wheel_mesh.bottom_radius = 0.40
            wheel_mesh.height = 0.22
            wheel.mesh = wheel_mesh
            wheel.rotation.z = PI / 2.0
            wheel.position = Vector3(x, 0.38, z)
            wheel.material_override = _mat(Color(0.012, 0.012, 0.016))
            car_visual.add_child(wheel)

            var hub := MeshInstance3D.new()
            var hub_mesh := CylinderMesh.new()
            hub_mesh.top_radius = 0.16
            hub_mesh.bottom_radius = 0.16
            hub_mesh.height = 0.235
            hub.mesh = hub_mesh
            hub.rotation.z = PI / 2.0
            hub.position = Vector3(x * 1.025, 0.38, z)
            hub.material_override = _mat(Color(0.62, 0.62, 0.58))
            car_visual.add_child(hub)

    # Rear bumper, tail lamps and plate make the back of the coupe readable
    # from the chase camera rather than looking like a plain rectangular block.
    var rear_bumper := MeshInstance3D.new()
    var bumper_mesh := BoxMesh.new()
    bumper_mesh.size = Vector3(1.78, 0.18, 0.16)
    rear_bumper.mesh = bumper_mesh
    rear_bumper.position = Vector3(0, 0.34, 1.88)
    rear_bumper.material_override = _mat(Color(0.18, 0.18, 0.19))
    car_visual.add_child(rear_bumper)

    for x in [-0.58, 0.58]:
        var tail_lamp := MeshInstance3D.new()
        var tail_mesh := BoxMesh.new()
        tail_mesh.size = Vector3(0.48, 0.20, 0.07)
        tail_lamp.mesh = tail_mesh
        tail_lamp.position = Vector3(x, 0.59, 1.87)
        tail_lamp.material_override = _mat(Color(0.72, 0.035, 0.025))
        car_visual.add_child(tail_lamp)

    var plate := MeshInstance3D.new()
    var plate_mesh := BoxMesh.new()
    plate_mesh.size = Vector3(0.48, 0.16, 0.035)
    plate.mesh = plate_mesh
    plate.position = Vector3(0, 0.52, 1.91)
    plate.material_override = _mat(Color(0.82, 0.82, 0.72))
    car_visual.add_child(plate)

    for x in [-0.58, 0.58]:
        var lamp := MeshInstance3D.new()
        var lamp_mesh := BoxMesh.new()
        lamp_mesh.size = Vector3(0.38, 0.18, 0.06)
        lamp.mesh = lamp_mesh
        lamp.position = Vector3(x, 0.62, -1.91)
        lamp.material_override = _mat(Color(1.0, 0.88, 0.62))
        car_visual.add_child(lamp)

func _build_cameras() -> void:
    var rig := Node3D.new()
    rig.name = "CameraRig"
    add_child(rig)

    cameras.append(_make_camera(rig, "Chase", Vector3(0, 3.1, 7.5), Vector3(0, 0.7, 0)))
    cameras.append(_make_camera(rig, "Hood", Vector3(0, 1.2, -1.25), Vector3(0, 1.0, -12)))
    cameras.append(_make_camera(rig, "Bumper", Vector3(0, 0.55, -1.9), Vector3(0, 0.55, -12)))
    cameras.append(_make_camera(rig, "Cockpit", Vector3(0, 1.25, 0.15), Vector3(0, 1.15, -12)))
    _activate_camera()

func _make_camera(rig: Node3D, camera_name: String, pos: Vector3, target: Vector3) -> Camera3D:
    var camera := Camera3D.new()
    camera.name = camera_name
    camera.position = pos
    rig.add_child(camera)
    camera.look_at(rig.to_global(target), Vector3.UP)
    camera.current = false
    return camera

func _cycle_camera() -> void:
    camera_mode = (camera_mode + 1) % cameras.size()
    _activate_camera()

func _activate_camera() -> void:
    for i in range(cameras.size()):
        cameras[i].current = i == camera_mode

func _mat(color: Color) -> StandardMaterial3D:
    var mat := StandardMaterial3D.new()
    mat.albedo_color = color
    mat.roughness = 0.72
    return mat
