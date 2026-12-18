extends Node3D

const CAR_SCRIPT = preload("res://scripts/player_car.gd")
const VALLEY_SCRIPT = preload("res://scripts/valley.gd")
var hud: CanvasLayer
var timer := 360.0
var race_started := false
var player: CharacterBody3D
var track_points: Array[Vector3] = []
var finish_position := Vector3.ZERO
var rain_particles: GPUParticles3D
var rain_enabled := true

func _ready() -> void:
    _build_environment()
    _build_track()
    _build_player()
    _build_weather()
    _build_hud()

func _process(delta: float) -> void:
    _update_vehicle_telemetry()
    if rain_particles and is_instance_valid(player):
        rain_particles.global_position = player.global_position + Vector3(0, 17, 0)
    if Input.is_action_just_pressed("toggle_racing_line"):
        $RacingLine.visible = not $RacingLine.visible
    if race_started:
        timer = maxf(0.0, timer - delta)
        _update_timer()
        if timer <= 0.0:
            _finish_race("TIME LIMIT")
        elif is_instance_valid(player) and player.global_position.distance_to(finish_position) < 7.0:
            _finish_race("FINISH // RUN COMPLETE")

func _update_vehicle_telemetry() -> void:
    if not is_instance_valid(player) or hud == null:
        return
    var speed_label := hud.get_node_or_null("Speed") as Label
    var drift_label := hud.get_node_or_null("Drift") as Label
    if speed_label:
        speed_label.text = "SPEED  %03d km/h   GEAR %s" % [int(player.get_speed_kmh()), player.get_gear_label()]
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
    env.ambient_light_color = Color(0.48, 0.50, 0.59)
    env.ambient_light_energy = 1.05
    env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
    env.tonemap_exposure = 1.05
    env.glow_enabled = true
    env.glow_intensity = 0.35
    env.glow_strength = 0.65
    env.ssao_enabled = true
    env.ssao_radius = 2.0
    env.ssao_intensity = 1.3
    # SSIL requires Forward+, while this project uses GL Compatibility.
    env.fog_enabled = true
    env.fog_light_color = Color(0.12, 0.14, 0.20)
    env.fog_density = 0.003
    env.fog_sky_affect = 0.45
    world.environment = env
    add_child(world)

    var sun := DirectionalLight3D.new()
    sun.rotation_degrees = Vector3(-48, -25, 0)
    sun.light_color = Color(0.55, 0.62, 0.9)
    sun.light_energy = 0.65
    sun.shadow_enabled = true
    sun.directional_shadow_max_distance = 100.0
    add_child(sun)

    var ground := MeshInstance3D.new()
    var plane := PlaneMesh.new()
    # The course descends over many kilometres. A high, flat ground plane
    # intersects the lower switchbacks and visually buries the road.
    plane.size = Vector2(32000, 32000)
    ground.mesh = plane
    ground.position.y = -120.0
    var ground_mat := StandardMaterial3D.new()
    ground_mat.albedo_color = Color(0.105, 0.125, 0.105)
    ground_mat.roughness = 0.94
    ground_mat.metallic = 0.0
    ground.material_override = ground_mat
    add_child(ground)

    # A PlaneMesh is visual only; add a broad physical safety floor.
    var ground_body := StaticBody3D.new()
    ground_body.name = "SafetyGround"
    ground_body.position = Vector3(0, -120.5, 0)
    var ground_collision := CollisionShape3D.new()
    var ground_shape := BoxShape3D.new()
    ground_shape.size = Vector3(32000, 1.0, 32000)
    ground_collision.shape = ground_shape
    ground_body.add_child(ground_collision)
    add_child(ground_body)

func _build_track() -> void:
    track_points = _generate_route()

    var valley := Node3D.new()
    valley.name = "MountainValley"
    valley.set_script(VALLEY_SCRIPT)
    add_child(valley)
    valley.build(track_points)
    _build_shoulders(valley)

    var road := MeshInstance3D.new()
    road.name = "ContinuousTougeAsphalt"
    road.mesh = _make_ribbon(track_points, 8.0, 0.12)
    road.material_override = _make_asphalt_material()
    add_child(road)

    # Use the visible road surface for collision, without raised slab ends.
    var road_body := StaticBody3D.new()
    road_body.name = "ContinuousRoadCollision"
    var road_shape := CollisionShape3D.new()
    var road_collision := road.mesh.create_trimesh_shape()
    road_collision.backface_collision = true
    road_shape.shape = road_collision
    road_body.add_child(road_shape)
    add_child(road_body)

    # Continuous edge markings use the same smoothed centerline and offset frame.
    var left_edge := _offset_track(track_points, 3.78, 0.14)
    var right_edge := _offset_track(track_points, -3.78, 0.14)
    var edge_left := MeshInstance3D.new()
    edge_left.mesh = _make_ribbon(left_edge, 0.11, 0.0)
    edge_left.material_override = _material(Color(0.76, 0.79, 0.78))
    add_child(edge_left)
    var edge_right := MeshInstance3D.new()
    edge_right.mesh = _make_ribbon(right_edge, 0.11, 0.0)
    edge_right.material_override = _material(Color(0.76, 0.79, 0.78))
    add_child(edge_right)

    # Broken yellow center line, placed on the road surface along the bends.
    for i in range(0, track_points.size() - 3, 5):
        var dash_points: Array[Vector3] = []
        dash_points.append(track_points[i] + Vector3.UP * 0.14)
        dash_points.append(track_points[i + 1] + Vector3.UP * 0.14)
        dash_points.append(track_points[i + 2] + Vector3.UP * 0.14)
        var dash := MeshInstance3D.new()
        dash.mesh = _make_ribbon(dash_points, 0.09, 0.0)
        dash.material_override = _material(Color(0.88, 0.68, 0.24))
        add_child(dash)

    _add_corner_markers()
    _build_guardrails(track_points)
    _build_racing_line()

    # Finish gantry / line at the far end of the route.
    finish_position = track_points[track_points.size() - 1]
    _add_finish_line(finish_position)
    _add_start_line(track_points[0])

func _build_shoulders(valley: Node3D) -> void:
    # Join both asphalt edges to the sampled terrain to close the visible gap.
    for sign_side in [-1.0, 1.0]:
        var vertices := PackedVector3Array()
        var normals := PackedVector3Array()
        var colors := PackedColorArray()
        var indices := PackedInt32Array()
        var offsets := [4.0, 5.3, 7.5, 10.0]
        for i in range(track_points.size()):
            var tangent := (track_points[mini(i + 1, track_points.size() - 1)] - track_points[maxi(i - 1, 0)]).normalized()
            var side := Vector3.UP.cross(tangent).normalized() * float(sign_side)
            for j in range(offsets.size()):
                var p: Vector3 = track_points[i] + side * float(offsets[j])
                var ground: float = valley._mesh_height_at(p.x, p.z)
                if j == 0:
                    p.y += 0.12
                elif j == 1:
                    p.y = maxf(p.y - 0.08, ground + 0.025)
                elif j == 2:
                    p.y = maxf(p.y - 0.15, ground + 0.025)
                else:
                    p.y = ground + 0.015
                vertices.append(p)
                normals.append(Vector3.UP)
                colors.append([Color(0.23, 0.22, 0.19), Color(0.22, 0.20, 0.16),
                    Color(0.17, 0.19, 0.12), Color(0.15, 0.22, 0.13)][j])
        for i in range(track_points.size() - 1):
            for j in range(3):
                var a := i * 4 + j
                if sign_side > 0.0:
                    indices.append_array(PackedInt32Array([a, a + 1, a + 4, a + 1, a + 5, a + 4]))
                else:
                    indices.append_array(PackedInt32Array([a, a + 4, a + 1, a + 1, a + 4, a + 5]))
        var arrays := []
        arrays.resize(Mesh.ARRAY_MAX)
        arrays[Mesh.ARRAY_VERTEX] = vertices
        arrays[Mesh.ARRAY_NORMAL] = normals
        arrays[Mesh.ARRAY_COLOR] = colors
        arrays[Mesh.ARRAY_INDEX] = indices
        var mesh := ArrayMesh.new()
        mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
        var shoulder := MeshInstance3D.new()
        shoulder.name = "GravelShoulder"
        shoulder.mesh = mesh
        shoulder.material_override = valley.surface
        add_child(shoulder)
        var body := StaticBody3D.new()
        var collision := CollisionShape3D.new()
        var shape := mesh.create_trimesh_shape()
        shape.backface_collision = true
        collision.shape = shape
        body.add_child(collision)
        shoulder.add_child(body)

var hairpin_samples: Array[Vector2i] = []

func _generate_route() -> Array[Vector3]:
    # Each cluster has four alternating hairpins. Flowing bends
    # connect the hairpins and the two clusters.
    hairpin_samples.clear()
    var segments: Array[Dictionary] = []
    var straight_total := 0.0
    var turn_total := 0.0
    var radii := [[32.0, 39.0, 30.0, 35.0], [36.0, 31.0, 34.0, 41.0]]
    var traverses := [[420.0, 520.0, 390.0, 620.0, 1200.0], [550.0, 370.0, 610.0, 440.0, 1300.0]]
    const RAMP := 0.12
    for cluster in range(2):
        for row in range(5):
            var length: float = traverses[cluster][row]
            segments.append({"turn": false, "length": length, "heading": PI if row % 2 == 1 else 0.0})
            straight_total += length
            if row < 4:
                var arc_length: float = PI * float(radii[cluster][row]) / (1.0 - RAMP)
                segments.append({"turn": true, "length": arc_length, "heading": PI if row % 2 == 1 else 0.0, "sign": -1 if row % 2 == 1 else 1})
                turn_total += arc_length

    # Scale the traverses to the requested total, keeping hairpin radii intact.
    var scale := (5000.0 - turn_total) / straight_total
    var points: Array[Vector3] = [Vector3.ZERO]
    var pos := Vector3.ZERO
    var distance := 0.0
    for segment_index in range(segments.size()):
        var segment: Dictionary = segments[segment_index]
        var length: float = segment.length if segment.turn else float(segment.length) * scale
        var count := ceili(length / 4.0)
        var step := length / float(count)
        var lateral_mean := 0.0
        if not segment.turn:
            var lateral_sum := 0.0
            var weight_sum := 0.0
            for j in range(count):
                var along := (float(j) + 0.5) * step
                var weight := smoothstep(0.0, 20.0, along) * smoothstep(0.0, 20.0, length - along)
                var wave := weight * (0.48 * sin(along / (21.0 + 3.0 * sin(float(segment_index))) + float(segment_index)) + 0.12 * sin(along / 11.0 + float(segment_index) * 0.7))
                lateral_sum += sin(wave)
                weight_sum += weight
            lateral_mean = lateral_sum / maxf(weight_sum, 1.0)
        for j in range(count):
            var t := (float(j) + 0.5) / float(count)
            var heading: float = segment.heading
            if segment.turn:
                heading += float(segment.sign) * PI * _turn_fraction(t, RAMP)
                if j == count / 2:
                    hairpin_samples.append(Vector2i(points.size() - 1, int(segment.sign)))
            else:
                var along := t * length
                var envelope := smoothstep(0.0, 20.0, along) * smoothstep(0.0, 20.0, length - along)
                var wave := envelope * (0.48 * sin(along / (21.0 + 3.0 * sin(float(segment_index))) + float(segment_index)) + 0.12 * sin(along / 11.0 + float(segment_index) * 0.7))
                # Return to the same lateral axis at each hairpin entrance.
                heading += asin(clampf(sin(wave) - lateral_mean * envelope, -0.95, 0.95))
            var s := distance + step * 0.5
            # Bounded elevation keeps the road above the distant ground plane.
            var grade := 0.032 * cos(s / 950.0) + 0.035 * cos(s / 340.0) + 0.022 * cos(s / 130.0)
            var direction := Vector3(sin(heading), grade, -cos(heading)).normalized()
            pos += direction * step
            points.append(pos)
            distance += step
    return points

func _turn_fraction(t: float, ramp: float) -> float:
    # Integrate a trapezoidal curvature profile for smooth turn entry and exit.
    if t < ramp:
        return t * t / (2.0 * ramp * (1.0 - ramp))
    if t > 1.0 - ramp:
        return 1.0 - pow(1.0 - t, 2.0) / (2.0 * ramp * (1.0 - ramp))
    return (t - ramp * 0.5) / (1.0 - ramp)

func _add_corner_markers() -> void:
    for sample in hairpin_samples:
        var index := sample.x
        var tangent := (track_points[index + 1] - track_points[index - 1]).normalized()
        var outside := Vector3.UP.cross(tangent).normalized() * float(sample.y)
        for k in range(-2, 3):
            var p := track_points[index] + outside * 5.55 + tangent * float(k) * 1.3 + Vector3.UP * 0.95
            var marker := MeshInstance3D.new()
            var panel := BoxMesh.new()
            panel.size = Vector3(0.65, 0.55, 0.09)
            marker.mesh = panel
            marker.position = p
            marker.material_override = _material(Color(0.90, 0.22, 0.12) if k % 2 == 0 else Color(0.90, 0.87, 0.73))
            add_child(marker)
            marker.look_at(p - tangent, Vector3.UP)

func _distance_to_route(pos: Vector3) -> float:
    var nearest := INF
    for i in range(track_points.size()):
        var p := track_points[i]
        nearest = minf(nearest, Vector2(pos.x - p.x, pos.z - p.z).length())
    return nearest

func _build_racing_line() -> void:
    # A selectable driving guide stays within the left-hand lane and shifts
    # gently toward the inside of bends using the local change in heading.
    var guide: Array[Vector3] = []
    for i in range(track_points.size()):
        var before := maxi(0, i - 6)
        var after := mini(track_points.size() - 1, i + 6)
        var incoming := (track_points[i] - track_points[before]).normalized() if i > 0 else (track_points[1] - track_points[0]).normalized()
        var outgoing := (track_points[after] - track_points[i]).normalized() if i < track_points.size() - 1 else incoming
        var side := Vector3.UP.cross((incoming + outgoing).normalized()).normalized()
        var bend := incoming.cross(outgoing).y
        var offset := 1.75 + clampf(bend * 5.0, -1.0, 1.0)
        guide.append(track_points[i] + side * offset + Vector3.UP * 0.155)
    var line := MeshInstance3D.new()
    line.name = "RacingLine"
    line.mesh = _make_ribbon(guide, 0.13, 0.0)
    var mat := StandardMaterial3D.new()
    mat.albedo_color = Color(0.12, 0.75, 0.72, 0.75)
    mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
    mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
    line.material_override = mat
    line.visible = false
    add_child(line)

func _smooth_path(anchors: Array[Vector3], subdivisions: int) -> Array[Vector3]:
    var result: Array[Vector3] = []
    for i in range(anchors.size() - 1):
        var p0: Vector3 = anchors[max(i - 1, 0)]
        var p1: Vector3 = anchors[i]
        var p2: Vector3 = anchors[i + 1]
        var p3: Vector3 = anchors[min(i + 2, anchors.size() - 1)]
        for step in range(subdivisions):
            var t := float(step) / float(subdivisions)
            var t2 := t * t
            var t3 := t2 * t
            var point := 0.5 * ((2.0 * p1) + (-p0 + p2) * t + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2 + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3)
            result.append(point)
    result.append(anchors[anchors.size() - 1])
    return result

func _make_asphalt_material() -> ShaderMaterial:
    var shader := Shader.new()
    shader.code = """
shader_type spatial;
render_mode unshaded, cull_disabled;
varying vec3 world_position;
float hash21(vec2 p) {
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}
void vertex() {
    world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
void fragment() {
    vec2 p = world_position.xz;
    float grain = hash21(floor(p * 7.0)) * 0.10;
    float patch = hash21(floor(p * 0.42));
    float variation = smoothstep(0.25, 0.85, patch) * 0.055;
    float crack_line = smoothstep(0.985, 1.0, hash21(floor(p * vec2(0.18, 1.7)))) * 0.10;
    // Lift the asphalt base value so it reads clearly against the dark
    // mountain terrain, especially in the night/rain lighting setup.
    float tone = 0.24 + grain + variation - crack_line;
    float puddle_noise = hash21(floor(p * 0.16));
    float puddle = smoothstep(0.58, 0.82, puddle_noise);
    // Wet patches remain reflective, but no longer darken the whole road.
    ALBEDO = vec3(tone * 0.88, tone * 0.94, tone) * mix(1.0, 0.94, puddle);
    ROUGHNESS = 1.0;
    METALLIC = 0.0;
}
"""
    var material := ShaderMaterial.new()
    material.shader = shader
    return material

func _add_start_line(pos: Vector3) -> void:
    # High-contrast checker strip across the full road width.
    var start_root := Node3D.new()
    start_root.name = "StartLine"
    start_root.position = pos + Vector3.UP * 0.145
    add_child(start_root)
    if track_points.size() > 1:
        var tangent := (track_points[1] - track_points[0]).normalized()
        start_root.look_at(start_root.position + tangent, Vector3.UP)
    for tile_index in range(16):
        var tile := MeshInstance3D.new()
        var tile_mesh := BoxMesh.new()
        tile_mesh.size = Vector3(0.5, 0.025, 0.48)
        tile.mesh = tile_mesh
        tile.position = Vector3(-3.75 + float(tile_index) * 0.5, 0.0, 0.0)
        tile.material_override = _material(Color(0.92, 0.92, 0.88) if tile_index % 2 == 0 else Color(0.055, 0.06, 0.07))
        start_root.add_child(tile)

func _add_finish_line(pos: Vector3) -> void:
    var marker := MeshInstance3D.new()
    var mesh := BoxMesh.new()
    mesh.size = Vector3(8.0, 0.035, 0.7)
    marker.mesh = mesh
    marker.position = pos + Vector3.UP * 0.23
    marker.material_override = _material(Color(0.88, 0.88, 0.82))
    add_child(marker)
    var arch := Node3D.new()
    arch.position = pos
    add_child(arch)
    if track_points.size() > 1:
        var finish_tangent := (track_points[track_points.size() - 1] - track_points[track_points.size() - 2]).normalized()
        arch.look_at(pos + finish_tangent, Vector3.UP)
    _add_roadside_post(arch, Vector3(-4.0, 0.0, 0.0), 5.0)
    _add_roadside_post(arch, Vector3(4.0, 0.0, 0.0), 5.0)
    var beam := MeshInstance3D.new()
    var beam_mesh := BoxMesh.new()
    beam_mesh.size = Vector3(8.4, 0.35, 0.35)
    beam.mesh = beam_mesh
    beam.position = Vector3(0, 5.0, 0)
    beam.material_override = _material(Color(0.68, 0.08, 0.055))
    arch.add_child(beam)

func _add_roadside_post(parent: Node3D, pos: Vector3, height: float) -> void:
    var post := MeshInstance3D.new()
    var mesh := BoxMesh.new()
    mesh.size = Vector3(0.18, height, 0.18)
    post.mesh = mesh
    post.position = pos + Vector3.UP * height * 0.5
    post.material_override = _material(Color(0.52, 0.55, 0.58))
    parent.add_child(post)

func _add_japanese_road_sign(pos: Vector3, tangent: Vector3, index: int) -> void:
    var sign_root := Node3D.new()
    sign_root.position = pos
    add_child(sign_root)
    # look_at() requires the node to be inside the SceneTree.
    sign_root.look_at(pos + tangent, Vector3.UP)
    var pole := MeshInstance3D.new()
    var pole_mesh := CylinderMesh.new()
    pole_mesh.top_radius = 0.045
    pole_mesh.bottom_radius = 0.065
    pole_mesh.height = 2.4
    pole.mesh = pole_mesh
    pole.position = Vector3(0, 1.2, 0)
    pole.material_override = _material(Color(0.42, 0.45, 0.48))
    sign_root.add_child(pole)
    var board := MeshInstance3D.new()
    var board_mesh := BoxMesh.new()
    board_mesh.size = Vector3(1.25, 0.78, 0.10)
    board.mesh = board_mesh
    board.position = Vector3(0, 2.45, 0)
    board.material_override = _material(Color(0.72, 0.12, 0.075) if index % 2 == 0 else Color(0.12, 0.32, 0.22))
    sign_root.add_child(board)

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

func _offset_track(points: Array[Vector3], lateral_offset: float, vertical_offset: float = 0.0) -> Array[Vector3]:
    var result: Array[Vector3] = []
    for i in range(points.size()):
        var tangent: Vector3
        if i == 0:
            tangent = (points[1] - points[0]).normalized()
        elif i == points.size() - 1:
            tangent = (points[i] - points[i - 1]).normalized()
        else:
            tangent = (points[i + 1] - points[i - 1]).normalized()
        var side := Vector3.UP.cross(tangent).normalized()
        result.append(points[i] + side * lateral_offset + Vector3.UP * vertical_offset)
    return result

func _build_guardrails(points: Array[Vector3]) -> void:
    # Continuous swept rail surfaces follow the exact same curve as the road.
    # Their collision boxes overlap so a fast-moving car cannot slip through joints.
    for side_sign in [-1.0, 1.0]:
        var rail_path := _offset_track(points, side_sign * 4.65, 0.65)
        var rail_visual := MeshInstance3D.new()
        rail_visual.name = "ContinuousGuardrailVisual"
        rail_visual.mesh = _make_guardrail_beam_mesh(rail_path, 0.34, 0.22)
        rail_visual.material_override = _material(Color(0.55, 0.60, 0.65))
        add_child(rail_visual)

        # A continuous surface avoids the end faces of overlapping boxes.
        var body := StaticBody3D.new()
        body.name = "GuardrailCollision"
        body.add_to_group("guardrails")
        var collision := CollisionShape3D.new()
        var shape := _make_rail_collision(rail_path).create_trimesh_shape()
        shape.backface_collision = true
        collision.shape = shape
        body.add_child(collision)
        add_child(body)

        for i in range(0, rail_path.size(), 5):
            _add_post(rail_path[i] - Vector3.UP * 0.65, Color(0.43, 0.46, 0.49), 0.65)

func _make_rail_collision(path: Array[Vector3]) -> ArrayMesh:
    # Only the vertical barrier face blocks the car. Exclude beam tops and
    # bottoms so a grazing wheel cannot catch a horizontal triangle edge.
    var vertices := PackedVector3Array()
    var indices := PackedInt32Array()
    for p in path:
        vertices.append(p - Vector3.UP * 0.24)
        vertices.append(p + Vector3.UP * 0.24)
    for i in range(path.size() - 1):
        var n := i * 2
        indices.append_array(PackedInt32Array([n, n + 1, n + 2, n + 1, n + 3, n + 2]))
    var arrays := []
    arrays.resize(Mesh.ARRAY_MAX)
    arrays[Mesh.ARRAY_VERTEX] = vertices
    arrays[Mesh.ARRAY_INDEX] = indices
    var mesh := ArrayMesh.new()
    mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
    return mesh

func _make_guardrail_beam_mesh(path: Array[Vector3], rail_height: float, rail_thickness: float) -> ArrayMesh:
    # Four vertices per sample create a continuous rectangular beam rather
    # than a row of visually disconnected cubes.
    var vertices := PackedVector3Array()
    var indices := PackedInt32Array()
    for i in range(path.size()):
        var tangent: Vector3
        if i == 0:
            tangent = (path[1] - path[0]).normalized()
        elif i == path.size() - 1:
            tangent = (path[i] - path[i - 1]).normalized()
        else:
            tangent = (path[i + 1] - path[i - 1]).normalized()
        var side := Vector3.UP.cross(tangent).normalized() * rail_thickness * 0.5
        var up := Vector3.UP * rail_height * 0.5
        vertices.append(path[i] + up + side)
        vertices.append(path[i] + up - side)
        vertices.append(path[i] - up + side)
        vertices.append(path[i] - up - side)
    for i in range(path.size() - 1):
        var n := i * 4
        var m := n + 4
        # top, bottom, road-facing side and outer side
        indices.append_array(PackedInt32Array([n, m, n + 1, n + 1, m, m + 1]))
        indices.append_array(PackedInt32Array([n + 2, n + 3, m + 2, n + 3, m + 3, m + 2]))
        indices.append_array(PackedInt32Array([n, n + 2, m, n + 2, m + 2, m]))
        indices.append_array(PackedInt32Array([n + 1, m + 1, n + 3, n + 3, m + 1, m + 3]))
    var arrays := []
    arrays.resize(Mesh.ARRAY_MAX)
    arrays[Mesh.ARRAY_VERTEX] = vertices
    arrays[Mesh.ARRAY_INDEX] = indices
    var mesh := ArrayMesh.new()
    mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
    return mesh

func _scatter_terrain() -> void:
    # Keep all scenery beside the road and relative to the local track height.
    # The old large, flat PlaneMesh patches sat at a fixed Y and buried lower
    # switchbacks as the route descended. Replace them with small terrain rocks.
    var rock_palette := [
        Color(0.10, 0.13, 0.12),
        Color(0.15, 0.16, 0.15),
        Color(0.20, 0.18, 0.14),
        Color(0.12, 0.15, 0.18)
    ]
    for i in range(180):
        var index := randi_range(0, track_points.size() - 1)
        var center: Vector3 = track_points[index]
        var tangent := (track_points[min(index + 1, track_points.size() - 1)] - track_points[max(index - 1, 0)]).normalized()
        var side := Vector3.UP.cross(tangent).normalized()
        var sign := -1.0 if i % 2 == 0 else 1.0
        var distance := randf_range(8.0, 10.5)
        var rock_pos := center + side * sign * distance
        var rock := MeshInstance3D.new()
        var rock_mesh := SphereMesh.new()
        rock_mesh.radius = randf_range(0.7, 2.8)
        rock_mesh.height = rock_mesh.radius * randf_range(0.65, 1.25)
        rock.mesh = rock_mesh
        # Keep the rocks visibly above the local roadside surface instead of burying them.
        rock.position = Vector3(rock_pos.x, center.y + rock_mesh.radius * 0.18, rock_pos.z)
        rock.scale = Vector3(randf_range(1.4, 3.2), 0.65, randf_range(1.0, 2.0))
        rock.position += side * sign * maxf(0.0, 6.0 + rock_mesh.radius * maxf(rock.scale.x, rock.scale.z) - distance)
        rock.rotation.y = randf_range(0.0, TAU)
        rock.material_override = _material(rock_palette[randi() % rock_palette.size()])
        if _distance_to_route(rock.position) > 7.5:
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
        # Godot uses clockwise front faces. Paint and terrain must face up.
        indices.append_array(PackedInt32Array([n, n + 2, n + 1, n + 1, n + 2, n + 3]))
    var normals := PackedVector3Array()
    normals.resize(vertices.size())
    normals.fill(Vector3.UP)
    var arrays := []
    arrays.resize(Mesh.ARRAY_MAX)
    arrays[Mesh.ARRAY_NORMAL] = normals
    arrays[Mesh.ARRAY_VERTEX] = vertices
    arrays[Mesh.ARRAY_INDEX] = indices
    var mesh := ArrayMesh.new()
    mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
    return mesh

func _add_post(pos: Vector3, color: Color, height: float = 0.96) -> void:
    var body := StaticBody3D.new()
    body.name = "GuardrailPost"
    body.position = pos + Vector3.UP * height * 0.5
    var mesh := MeshInstance3D.new()
    var box := BoxMesh.new()
    box.size = Vector3(0.14, height, 0.14)
    mesh.mesh = box
    mesh.material_override = _material(color)
    body.add_child(mesh)
    # Posts are visual only. The continuous beam handles vehicle contact.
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

    # Spawn directly over the road centreline, not ten metres beyond its end.
    # A tiny lift lets the suspension settle onto the road on the first physics tick.
    var spawn_index := mini(2, maxi(track_points.size() - 2, 0))
    var start_point := track_points[spawn_index] if not track_points.is_empty() else Vector3.ZERO
    player.position = start_point + Vector3.UP * 0.13
    if track_points.size() > 1:
        var start_tangent := (track_points[spawn_index + 1] - track_points[spawn_index]).normalized()
        player.rotation.y = atan2(-start_tangent.x, -start_tangent.z)
    add_child(player)

func _build_weather() -> void:
    rain_particles = GPUParticles3D.new()
    rain_particles.name = "TougeRain"
    rain_particles.amount = 1400
    rain_particles.lifetime = 1.45
    rain_particles.emitting = rain_enabled
    rain_particles.local_coords = true
    rain_particles.draw_pass_1 = BoxMesh.new()
    var streak := BoxMesh.new()
    streak.size = Vector3(0.012, 0.012, 0.34)
    rain_particles.draw_pass_1 = streak
    var streak_mat := StandardMaterial3D.new()
    streak_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
    streak_mat.albedo_color = Color(0.55, 0.66, 0.82, 0.48)
    streak_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
    streak.material = streak_mat
    var process := ParticleProcessMaterial.new()
    process.emission_shape = ParticleProcessMaterial.EMISSION_SHAPE_BOX
    process.emission_box_extents = Vector3(48.0, 16.0, 48.0)
    process.direction = Vector3(0.0, -1.0, 0.0)
    process.spread = 5.0
    process.initial_velocity_min = 23.0
    process.initial_velocity_max = 29.0
    process.gravity = Vector3(0.0, -1.5, 0.0)
    rain_particles.process_material = process
    add_child(rain_particles)

func _toggle_rain() -> void:
    rain_enabled = not rain_enabled
    if rain_particles:
        rain_particles.emitting = rain_enabled
    var status := hud.get_node_or_null("WeatherStatus") as Label
    if status:
        status.text = "WEATHER: RAIN (N)" if rain_enabled else "WEATHER: CLEAR (N)"

func _build_hud() -> void:
    hud = CanvasLayer.new()
    add_child(hud)
    var label := Label.new()
    label.name = "Timer"
    label.position = Vector2(24, 20)
    label.add_theme_font_size_override("font_size", 26)
    label.add_theme_color_override("font_color", Color(0.95, 0.88, 0.68))
    label.text = "06:00"
    hud.add_child(label)

    var help := Label.new()
    help.position = Vector2(24, 58)
    help.add_theme_font_size_override("font_size", 15)
    help.add_theme_color_override("font_color", Color(0.8, 0.82, 0.85))
    help.text = "WASD / ARROWS DRIVE   SPACE HANDBRAKE   C CAMERA   H LIGHTS   L LINE"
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

    var weather_status := Label.new()
    weather_status.name = "WeatherStatus"
    weather_status.position = Vector2(24, 274)
    weather_status.text = "WEATHER: RAIN (N)"
    weather_status.add_theme_color_override("font_color", Color(0.62, 0.72, 0.86))
    hud.add_child(weather_status)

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
        elif event.keycode == KEY_N:
            _toggle_rain()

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
