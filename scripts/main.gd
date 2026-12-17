extends Node3D

const CAR_SCRIPT = preload("res://scripts/player_car.gd")
var hud: CanvasLayer
var timer := 900.0
var race_started := false
var player: CharacterBody3D

func _ready() -> void:
    _build_environment()
    _build_track()
    _build_player()
    _build_hud()

func _process(delta: float) -> void:
    _update_vehicle_telemetry()
    if race_started:
        timer = maxf(0.0, timer - delta)
        _update_timer()
        if timer <= 0.0:
            _finish_race("TIME LIMIT")

func _update_vehicle_telemetry() -> void:
    if not is_instance_valid(player) or hud == null:
        return
    var speed_label := hud.get_node_or_null("Speed") as Label
    var drift_label := hud.get_node_or_null("Drift") as Label
    if speed_label:
        speed_label.text = "SPEED  %03d km/h" % int(player.get_speed_kmh())
    if drift_label:
        drift_label.text = "SLIP  %05.1f°" % player.get_drift_angle_degrees()

func _build_environment() -> void:
    var world := WorldEnvironment.new()
    var env := Environment.new()
    env.background_mode = Environment.BG_SKY
    env.sky = Sky.new()
    var sky_mat := ProceduralSkyMaterial.new()
    sky_mat.sky_top_color = Color(0.018, 0.025, 0.055)
    sky_mat.sky_horizon_color = Color(0.12, 0.10, 0.13)
    sky_mat.ground_bottom_color = Color(0.055, 0.065, 0.07)
    sky_mat.ground_horizon_color = Color(0.08, 0.075, 0.08)
    env.sky.sky_material = sky_mat
    env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
    env.ambient_light_color = Color(0.38, 0.40, 0.52)
    env.ambient_light_energy = 0.82
    env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
    env.tonemap_exposure = 1.05
    env.glow_enabled = true
    env.glow_intensity = 0.35
    env.glow_strength = 0.65
    env.ssao_enabled = true
    env.ssao_radius = 2.0
    env.ssao_intensity = 1.3
    env.ssil_enabled = true
    env.ssil_intensity = 0.45
    env.fog_enabled = true
    env.fog_light_color = Color(0.12, 0.14, 0.20)
    env.fog_density = 0.004
    env.fog_sky_affect = 0.45
    world.environment = env
    add_child(world)

    var sun := DirectionalLight3D.new()
    sun.rotation_degrees = Vector3(-48, -25, 0)
    sun.light_color = Color(0.55, 0.62, 0.9)
    sun.light_energy = 0.32
    sun.shadow_enabled = true
    sun.directional_shadow_max_distance = 100.0
    add_child(sun)

    var ground := MeshInstance3D.new()
    var plane := PlaneMesh.new()
    plane.size = Vector2(500, 500)
    ground.mesh = plane
    ground.position.y = -0.7
    var ground_mat := StandardMaterial3D.new()
    ground_mat.albedo_color = Color(0.105, 0.125, 0.105)
    ground_mat.roughness = 0.94
    ground_mat.metallic = 0.0
    ground.material_override = ground_mat
    add_child(ground)

    # A PlaneMesh is visual only; add a broad physical safety floor.
    var ground_body := StaticBody3D.new()
    ground_body.name = "SafetyGround"
    ground_body.position = Vector3(0, -0.75, 0)
    var ground_collision := CollisionShape3D.new()
    var ground_shape := BoxShape3D.new()
    ground_shape.size = Vector3(500, 1.0, 500)
    ground_collision.shape = ground_shape
    ground_body.add_child(ground_collision)
    add_child(ground_body)

func _build_track() -> void:
    var points: Array[Vector3] = [
        Vector3(0, 0, 16), Vector3(0, 0, 5), Vector3(2, 0, -7),
        Vector3(8, 0, -18), Vector3(12, 0, -30), Vector3(7, 0, -42),
        Vector3(-3, 0, -53), Vector3(-10, 0, -65), Vector3(-8, 0, -78),
        Vector3(0, 0, -90), Vector3(9, 0, -102), Vector3(11, 0, -116)
    ]
    var road_mesh := _make_ribbon(points, 8.0, 0.12)
    var road := MeshInstance3D.new()
    road.mesh = road_mesh
    var road_mat := StandardMaterial3D.new()
    road_mat.albedo_color = Color(0.22, 0.24, 0.27)
    road_mat.roughness = 0.95
    road_mat.shading_mode = BaseMaterial3D.SHADING_MODE_PER_PIXEL
    road_mat.metallic = 0.0
    road_mat.cull_mode = BaseMaterial3D.CULL_DISABLED
    road.material_override = road_mat
    add_child(road)

    # Box colliders give this smooth prototype road reliable floor contact.
    for i in range(points.size() - 1):
        _add_road_collision_segment(points[i], points[i + 1], 8.0, 0.35)

    for i in range(points.size() - 1):
        var a := points[i]
        var b := points[i + 1]
        var direction := (b - a).normalized()
        var side := Vector3.UP.cross(direction).normalized()
        # Paint edge lines onto the road surface instead of using floating box rails.
        _add_road_paint_segment(a + side * 3.72 + Vector3.UP * 0.205, b + side * 3.72 + Vector3.UP * 0.205, 0.12, Color(0.78, 0.78, 0.72))
        _add_road_paint_segment(a - side * 3.72 + Vector3.UP * 0.205, b - side * 3.72 + Vector3.UP * 0.205, 0.12, Color(0.78, 0.78, 0.72))
        if i % 2 == 0:
            _add_road_paint_segment(a.lerp(b, 0.12) + Vector3.UP * 0.205, a.lerp(b, 0.42) + Vector3.UP * 0.205, 0.10, Color(0.82, 0.70, 0.30))

    for i in range(35):
        var z := 10.0 - float(i) * 3.6
        var x := 16.0 + sin(float(i) * 1.7) * 5.0
        _add_tree(Vector3(x, 0, z))
        _add_tree(Vector3(-17.0 + cos(float(i) * 1.3) * 5.0, 0, z - 8.0))

    # Layered low-poly mountain ridges frame the pass.
    for i in range(15):
        var z := 22.0 - float(i) * 10.5
        _add_mountain(Vector3(-48.0 - sin(i * 0.7) * 8.0, -1.0, z), 18.0 + float(i % 4) * 5.0, 28.0 + float(i % 3) * 8.0)
        _add_mountain(Vector3(49.0 + cos(i * 0.8) * 7.0, -1.0, z - 5.0), 20.0 + float(i % 5) * 4.0, 32.0 + float(i % 4) * 7.0)

    _build_guardrails(points)
    _scatter_terrain()

func _add_mountain(pos: Vector3, radius: float, height: float) -> void:
    var mountain := MeshInstance3D.new()
    var mesh := CylinderMesh.new()
    mesh.top_radius = 0.4
    mesh.bottom_radius = radius
    mesh.height = height
    mesh.radial_segments = 7
    mountain.mesh = mesh
    mountain.position = pos + Vector3.UP * height * 0.5
    mountain.rotation.y = randf() * TAU
    mountain.material_override = _material(Color(0.055, 0.075, 0.105))
    add_child(mountain)

func _build_guardrails(points: Array[Vector3]) -> void:
    for sign in [-1.0, 1.0]:
        var offsets: Array[Vector3] = []
        for i in range(points.size()):
            var tangent: Vector3
            if i == 0:
                tangent = (points[1] - points[0]).normalized()
            elif i == points.size() - 1:
                tangent = (points[i] - points[i - 1]).normalized()
            else:
                tangent = ((points[i] - points[i - 1]).normalized() + (points[i + 1] - points[i]).normalized()).normalized()
            offsets.append(points[i] + Vector3.UP.cross(tangent).normalized() * sign * 4.85)
        for i in range(offsets.size() - 1):
            _add_guardrail_segment(offsets[i], offsets[i + 1])
        for i in range(0, offsets.size(), 2):
            _add_post(offsets[i], Color(0.43, 0.46, 0.49))

func _add_guardrail_segment(a: Vector3, b: Vector3) -> void:
    var direction := b - a
    var rail := MeshInstance3D.new()
    var mesh := BoxMesh.new()
    mesh.size = Vector3(0.16, 0.22, direction.length() + 0.10)
    rail.mesh = mesh
    rail.position = (a + b) * 0.5 + Vector3.UP * 0.92
    rail.look_at(b + Vector3.UP * 0.92, Vector3.UP)
    rail.material_override = _material(Color(0.52, 0.56, 0.60))
    add_child(rail)

func _scatter_terrain() -> void:
    var palette := [Color(0.10, 0.16, 0.105), Color(0.15, 0.18, 0.12), Color(0.19, 0.17, 0.12), Color(0.12, 0.14, 0.13), Color(0.22, 0.20, 0.15)]
    for i in range(100):
        var z := randf_range(-125.0, 35.0)
        var side := -1.0 if i % 2 == 0 else 1.0
        var x := side * randf_range(12.0, 46.0)
        var patch := MeshInstance3D.new()
        var patch_mesh := PlaneMesh.new()
        var extent := randf_range(6.0, 16.0)
        patch_mesh.size = Vector2(extent, extent * randf_range(0.8, 1.7))
        patch.mesh = patch_mesh
        patch.position = Vector3(x, -0.64, z)
        patch.rotation.y = randf_range(0.0, TAU)
        var mat := _material(palette[randi() % palette.size()])
        mat.roughness = randf_range(0.82, 1.0)
        patch.material_override = mat
        add_child(patch)
    for i in range(85):
        var z := randf_range(-122.0, 32.0)
        var side := -1.0 if i % 2 == 0 else 1.0
        var rock := MeshInstance3D.new()
        var rock_mesh := SphereMesh.new()
        rock_mesh.radius = randf_range(0.35, 1.15)
        rock_mesh.height = rock_mesh.radius * 1.25
        rock.mesh = rock_mesh
        rock.position = Vector3(side * randf_range(8.0, 26.0), -0.12, z)
        rock.scale = Vector3(1.5, 0.65, 1.0)
        rock.material_override = _material(Color(0.16, 0.17, 0.17))
        add_child(rock)

func _make_ribbon(points: Array[Vector3], width: float, y_offset: float) -> ArrayMesh:
    var vertices := PackedVector3Array()
    var indices := PackedInt32Array()
    for i in range(points.size()):
        var tangent: Vector3
        if i == 0:
            tangent = (points[1] - points[0]).normalized()
        elif i == points.size() - 1:
            tangent = (points[i] - points[i - 1]).normalized()
        else:
            tangent = (points[i + 1] - points[i - 1]).normalized()
        var side := Vector3.UP.cross(tangent).normalized()
        vertices.append(points[i] + side * width * 0.5 + Vector3.UP * y_offset)
        vertices.append(points[i] - side * width * 0.5 + Vector3.UP * y_offset)
    for i in range(points.size() - 1):
        var n := i * 2
        # Keep triangle winding upward so the concave road collider has floor-facing normals.
        indices.append_array(PackedInt32Array([n, n + 1, n + 2, n + 1, n + 3, n + 2]))
    var arrays := []
    arrays.resize(Mesh.ARRAY_MAX)
    arrays[Mesh.ARRAY_VERTEX] = vertices
    arrays[Mesh.ARRAY_INDEX] = indices
    var mesh := ArrayMesh.new()
    mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
    return mesh

func _add_road_collision_segment(a: Vector3, b: Vector3, width: float, height: float) -> void:
    var midpoint := (a + b) * 0.5 + Vector3.UP * 0.02
    var direction := b - a
    var body := StaticBody3D.new()
    body.name = "RoadCollisionSegment"
    body.position = midpoint
    body.rotation.y = atan2(-direction.x, -direction.z)
    var collision := CollisionShape3D.new()
    var box := BoxShape3D.new()
    box.size = Vector3(width, height, direction.length() + 0.5)
    collision.shape = box
    body.add_child(collision)
    add_child(body)

func _add_road_paint_segment(a: Vector3, b: Vector3, width: float, color: Color) -> void:
    var length := a.distance_to(b)
    var stripe := MeshInstance3D.new()
    var mesh := BoxMesh.new()
    mesh.size = Vector3(width, 0.025, length)
    stripe.mesh = mesh
    stripe.position = (a + b) * 0.5
    stripe.look_at(b, Vector3.UP)
    stripe.material_override = _material(color)
    add_child(stripe)

func _add_box(a: Vector3, b: Vector3, thickness: float, color: Color) -> void:
    var length := a.distance_to(b)
    var mesh := BoxMesh.new()
    mesh.size = Vector3(thickness, thickness, length)
    var node := MeshInstance3D.new()
    node.mesh = mesh
    node.position = (a + b) * 0.5
    node.look_at(b, Vector3.UP)
    node.material_override = _material(color)
    add_child(node)

func _add_post(pos: Vector3, color: Color) -> void:
    var body := StaticBody3D.new()
    body.position = pos + Vector3.UP * 0.45
    var mesh := MeshInstance3D.new()
    var box := BoxMesh.new()
    box.size = Vector3(0.12, 0.9, 0.12)
    mesh.mesh = box
    mesh.material_override = _material(color)
    body.add_child(mesh)
    add_child(body)

func _add_tree(pos: Vector3) -> void:
    var trunk := MeshInstance3D.new()
    var cylinder := CylinderMesh.new()
    cylinder.top_radius = 0.10
    cylinder.bottom_radius = 0.24
    cylinder.height = 2.5
    cylinder.radial_segments = 6
    trunk.mesh = cylinder
    trunk.position = pos + Vector3.UP * 1.25
    trunk.material_override = _material(Color(0.18, 0.105, 0.065))
    add_child(trunk)

    # Three overlapping foliage tiers add depth and a recognizable Japanese
    # cedar/pine silhouette; vary scale and hue so the forest isn't cloned.
    var greens := [Color(0.035, 0.12, 0.075), Color(0.055, 0.16, 0.095), Color(0.075, 0.18, 0.11), Color(0.045, 0.105, 0.09)]
    var tree_scale := randf_range(0.78, 1.28)
    for tier in range(3):
        var crown := MeshInstance3D.new()
        var cone := CylinderMesh.new()
        cone.top_radius = 0.0
        cone.bottom_radius = (1.25 - float(tier) * 0.24) * tree_scale
        cone.height = (2.25 - float(tier) * 0.22) * tree_scale
        cone.radial_segments = 7
        crown.mesh = cone
        crown.position = pos + Vector3.UP * (2.35 + float(tier) * 0.92) * tree_scale
        crown.material_override = _material(greens[randi() % greens.size()])
        add_child(crown)

    # Small irregular shrub clusters around the trunk break up empty ground.
    for shrub_index in range(3):
        var shrub := MeshInstance3D.new()
        var shrub_mesh := SphereMesh.new()
        shrub_mesh.radius = randf_range(0.28, 0.52)
        shrub_mesh.height = shrub_mesh.radius * 1.2
        shrub.mesh = shrub_mesh
        shrub.position = pos + Vector3(randf_range(-1.0, 1.0), 0.28, randf_range(-0.8, 0.8))
        shrub.scale = Vector3(1.3, 0.7, 1.0)
        shrub.material_override = _material(greens[randi() % greens.size()])
        add_child(shrub)

func _material(color: Color) -> StandardMaterial3D:
    var mat := StandardMaterial3D.new()
    mat.albedo_color = color
    mat.roughness = 1.0
    return mat

func _build_player() -> void:
    player = CharacterBody3D.new()
    player.set_script(CAR_SCRIPT)
    player.position = Vector3(0, 1.0, 11)
    add_child(player)

func _build_hud() -> void:
    hud = CanvasLayer.new()
    add_child(hud)
    var label := Label.new()
    label.name = "Timer"
    label.position = Vector2(24, 20)
    label.add_theme_font_size_override("font_size", 26)
    label.add_theme_color_override("font_color", Color(0.95, 0.88, 0.68))
    label.text = "15:00"
    hud.add_child(label)

    var help := Label.new()
    help.position = Vector2(24, 58)
    help.add_theme_font_size_override("font_size", 15)
    help.add_theme_color_override("font_color", Color(0.8, 0.82, 0.85))
    help.text = "WASD / ARROWS DRIVE   SPACE HANDBRAKE   C CAMERA   H HEADLIGHTS"
    hud.add_child(help)

    var speed_label := Label.new()
    speed_label.name = "Speed"
    speed_label.position = Vector2(24, 150)
    speed_label.add_theme_font_size_override("font_size", 22)
    speed_label.add_theme_color_override("font_color", Color(0.95, 0.88, 0.68))
    hud.add_child(speed_label)

    var drift_label := Label.new()
    drift_label.name = "Drift"
    drift_label.position = Vector2(24, 180)
    drift_label.add_theme_font_size_override("font_size", 18)
    drift_label.add_theme_color_override("font_color", Color(0.9, 0.42, 0.24))
    hud.add_child(drift_label)

    var title := Label.new()
    title.anchor_left = 1.0
    title.anchor_right = 1.0
    title.offset_left = -330
    title.offset_top = 20
    title.offset_right = -24
    title.add_theme_font_size_override("font_size", 18)
    title.add_theme_color_override("font_color", Color(0.9, 0.25, 0.18))
    title.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
    title.text = "TOUGE // TEST RUN"
    hud.add_child(title)

    var start := Button.new()
    start.text = "START TEST RUN"
    start.position = Vector2(24, 100)
    start.pressed.connect(func():
        race_started = true
        start.hide()
    )
    hud.add_child(start)

    var light_status := Label.new()
    light_status.name = "HeadlightStatus"
    light_status.position = Vector2(24, 248)
    light_status.text = "HEADLIGHTS: ON (H)"
    light_status.add_theme_color_override("font_color", Color(0.9, 0.86, 0.68))
    hud.add_child(light_status)

    var radio_button := Button.new()
    radio_button.name = "RadioButton"
    radio_button.text = "RADIO: OFF (R)"
    radio_button.position = Vector2(24, 218)
    radio_button.pressed.connect(_toggle_radio)
    hud.add_child(radio_button)

func _toggle_radio() -> void:
    if not is_instance_valid(player):
        return
    var enabled: bool = player.toggle_radio()
    var button := hud.get_node_or_null("RadioButton") as Button
    if button:
        if player.has_radio_track():
            button.text = "RADIO: ON" if enabled else "RADIO: OFF"
        else:
            button.text = "RADIO: NO TRACK (add audio/radio_track.ogg)"
            if enabled:
                player.toggle_radio()

func _unhandled_input(event: InputEvent) -> void:
    if event is InputEventKey and event.pressed and not event.echo:
        if event.keycode == KEY_R:
            _toggle_radio()
        elif event.keycode == KEY_H and is_instance_valid(player):
            var enabled: bool = player.toggle_headlights()
            var status := hud.get_node_or_null("HeadlightStatus") as Label
            if status:
                status.text = "HEADLIGHTS: ON (H)" if enabled else "HEADLIGHTS: OFF (H)"

func _update_timer() -> void:
    var label := hud.get_node_or_null("Timer") as Label
    if label:
        var total := int(ceil(timer))
        label.text = "%02d:%02d" % [total / 60, total % 60]

func _finish_race(reason: String) -> void:
    race_started = false
    var panel := Label.new()
    panel.anchor_left = 0.5
    panel.anchor_top = 0.5
    panel.anchor_right = 0.5
    panel.anchor_bottom = 0.5
    panel.offset_left = -180
    panel.offset_top = -35
    panel.offset_right = 180
    panel.offset_bottom = 35
    panel.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
    panel.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
    panel.add_theme_font_size_override("font_size", 30)
    panel.text = reason
    hud.add_child(panel)
