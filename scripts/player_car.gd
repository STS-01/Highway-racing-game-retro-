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
    body_mesh.size = Vector3(1.85, 0.55, 3.75)
    body.mesh = body_mesh
    body.position.y = 0.55
    body.material_override = _mat(Color(0.82, 0.82, 0.76))
    car_visual.add_child(body)

    var cabin := MeshInstance3D.new()
    var cabin_mesh := BoxMesh.new()
    cabin_mesh.size = Vector3(1.45, 0.58, 1.75)
    cabin.mesh = cabin_mesh
    cabin.position = Vector3(0, 1.05, 0.15)
    cabin.material_override = _mat(Color(0.12, 0.17, 0.2))
    car_visual.add_child(cabin)

    for x in [-0.95, 0.95]:
        for z in [-1.25, 1.25]:
            var wheel := MeshInstance3D.new()
            var wheel_mesh := CylinderMesh.new()
            wheel_mesh.top_radius = 0.38
            wheel_mesh.bottom_radius = 0.38
            wheel_mesh.height = 0.22
            wheel.mesh = wheel_mesh
            wheel.rotation.z = PI / 2.0
            wheel.position = Vector3(x, 0.38, z)
            wheel.material_override = _mat(Color(0.025, 0.025, 0.03))
            car_visual.add_child(wheel)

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
