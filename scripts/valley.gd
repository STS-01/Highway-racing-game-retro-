extends Node3D
## Continuous, road-aware height field. Tiles share world-space samples.
const TILE := 64
const GRID := 16
const BUCKET := 32
const REACH := 440.0
var route: Array[Vector3] = []
var buckets: Dictionary = {}
var hills := FastNoiseLite.new()
var detail := FastNoiseLite.new()
var ridges := FastNoiseLite.new()
var surface := ShaderMaterial.new()

func build(points: Array[Vector3]) -> void:
    route = points
    hills.seed = 4812
    hills.frequency = 0.0028
    hills.fractal_octaves = 4
    detail.seed = 721
    detail.frequency = 0.018
    detail.fractal_octaves = 3
    ridges.seed = 917
    ridges.frequency = 0.0018
    ridges.fractal_type = FastNoiseLite.FRACTAL_RIDGED
    ridges.fractal_octaves = 4
    var shader := Shader.new()
    shader.code = """
shader_type spatial;
varying vec3 world_pos;
float hash21(vec2 p) {
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}
float noise2(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0)), f.x), f.y);
}
void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
void fragment() {
    float patches = noise2(world_pos.xz * 0.18);
    float fine = noise2(world_pos.xz * 1.4);
    float near_detail = 1.0 - smoothstep(20.0, 65.0, length(VERTEX));
    ALBEDO = COLOR.rgb * (0.78 + 0.38 * patches + 0.16 * (fine - 0.5) * near_detail);
    ROUGHNESS = 1.0;
}
"""
    surface.shader = shader
    _index_route()
    var tiles: Dictionary = {}
    for i in range(0, route.size(), 8):
        var p := route[i]
        var cell := Vector2i(floori(p.x / TILE), floori(p.z / TILE))
        for dx in range(-8, 9):
            for dz in range(-8, 9):
                var key := cell + Vector2i(dx, dz)
                var center := Vector2((key.x + 0.5) * TILE, (key.y + 0.5) * TILE)
                if center.distance_to(Vector2(p.x, p.z)) < REACH:
                    tiles[key] = true
    for key in tiles:
        _build_tile(key)
    _build_forest(tiles)

func _index_route() -> void:
    # Each segment is at most 12 m long. Index it into nearby buckets.
    for i in range(0, route.size() - 1, 3):
        var end := mini(i + 3, route.size() - 1)
        var p := route[i]
        var cell := Vector2i(floori(p.x / BUCKET), floori(p.z / BUCKET))
        for dx in range(-3, 4):
            for dz in range(-3, 4):
                var key := cell + Vector2i(dx, dz)
                if not buckets.has(key):
                    buckets[key] = []
                buckets[key].append(Vector2i(i, end))

func _road_info(x: float, z: float) -> Vector2:
    var key := Vector2i(floori(x / BUCKET), floori(z / BUCKET))
    if not buckets.has(key):
        return Vector2(INF, 0.0)
    var best := INF
    var weighted_y := 0.0
    var weights := 0.0
    var q := Vector2(x, z)
    for segment in buckets[key]:
        var a: Vector3 = route[segment.x]
        var b: Vector3 = route[segment.y]
        var start := Vector2(a.x, a.z)
        var line := Vector2(b.x - a.x, b.z - a.z)
        var t := clampf((q - start).dot(line) / maxf(line.length_squared(), 0.001), 0.0, 1.0)
        var d2 := q.distance_squared_to(start + line * t)
        best = minf(best, d2)
        # Smooth elevation between nearby switchbacks.
        var w := 1.0 / pow(d2 + 16.0, 3.0)
        weighted_y += lerpf(a.y, b.y, t) * w
        weights += w
    return Vector2(sqrt(best), weighted_y / maxf(weights, 1e-20))

func height_at(x: float, z: float) -> float:
    var natural := 24.0 + 75.0 * hills.get_noise_2d(x, z)
    natural += 42.0 * maxf(0.0, ridges.get_noise_2d(x, z))
    natural += 18.0 * absf(detail.get_noise_2d(x, z))
    var info := _road_info(x, z)
    if is_inf(info.x):
        return natural
    var d := info.x
    # A low shoulder rises into a wooded ridge between adjacent road sections.
    var bank := 13.0 * smoothstep(5.0, 25.0, d)
    bank += 5.0 * detail.get_noise_2d(x, z) * smoothstep(7.0, 24.0, d)
    var carved := info.y - 0.65 + bank
    return lerpf(carved, natural, smoothstep(32.0, 85.0, d))

func _build_tile(key: Vector2i) -> void:
    var origin := Vector2(key.x * TILE, key.y * TILE)
    var step := float(TILE) / GRID
    var stride := GRID + 1
    var extended := PackedFloat32Array()
    var ext_stride := stride + 2
    extended.resize(ext_stride * ext_stride)
    for j in range(ext_stride):
        for i in range(ext_stride):
            extended[j * ext_stride + i] = height_at(origin.x + (i - 1) * step, origin.y + (j - 1) * step)
    var vertices := PackedVector3Array()
    var normals := PackedVector3Array()
    var colors := PackedColorArray()
    var indices := PackedInt32Array()
    for j in range(stride):
        for i in range(stride):
            var e := (j + 1) * ext_stride + i + 1
            var x := origin.x + i * step
            var z := origin.y + j * step
            var y := extended[e]
            var normal := Vector3(extended[e - 1] - extended[e + 1], 2.0 * step, extended[e - ext_stride] - extended[e + ext_stride]).normalized()
            vertices.append(Vector3(i * step, y, j * step))
            normals.append(normal)
            var variation := detail.get_noise_2d(x, z) * 0.035
            var grass := Color(0.15 + variation, 0.22 + variation, 0.13 + variation)
            var rock := Color(0.24 + variation, 0.235 + variation, 0.22 + variation)
            colors.append(grass.lerp(rock, 1.0 - smoothstep(0.45, 0.85, normal.y)))
    for j in range(GRID):
        for i in range(GRID):
            var a := j * stride + i
            indices.append_array(PackedInt32Array([a, a + 1, a + stride, a + 1, a + stride + 1, a + stride]))
    var arrays := []
    arrays.resize(Mesh.ARRAY_MAX)
    arrays[Mesh.ARRAY_VERTEX] = vertices
    arrays[Mesh.ARRAY_NORMAL] = normals
    arrays[Mesh.ARRAY_COLOR] = colors
    arrays[Mesh.ARRAY_INDEX] = indices
    var mesh := ArrayMesh.new()
    mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
    var tile := MeshInstance3D.new()
    tile.position = Vector3(origin.x, 0.0, origin.y)
    tile.mesh = mesh
    tile.material_override = surface
    add_child(tile)
    var center := origin + Vector2.ONE * TILE * 0.5
    if _road_info(center.x, center.y).x < 90.0:
        var body := StaticBody3D.new()
        var collision := CollisionShape3D.new()
        var shape := mesh.create_trimesh_shape()
        shape.backface_collision = true
        collision.shape = shape
        body.add_child(collision)
        tile.add_child(body)

func _build_forest(tiles: Dictionary) -> void:
    var rng := RandomNumberGenerator.new()
    rng.seed = 12394
    var transforms: Array[Transform3D] = []
    for key in tiles:
        var origin := Vector2(key.x * TILE, key.y * TILE)
        var nearby := _road_info(origin.x + TILE * 0.5, origin.y + TILE * 0.5).x < 140.0
        for n in range(36 if nearby else 9):
            var x := origin.x + rng.randf_range(0.0, TILE)
            var z := origin.y + rng.randf_range(0.0, TILE)
            var info := _road_info(x, z)
            if info.x < 9.0:
                continue
            var y := _mesh_height_at(x, z)
            var scale := rng.randf_range(0.75, 1.65)
            var basis := Basis(Vector3.UP, rng.randf_range(0.0, TAU)).scaled(Vector3(scale, scale, scale))
            transforms.append(Transform3D(basis, Vector3(x, y - 0.35, z)))
    _forest_layer(transforms, false)
    _forest_layer(transforms, true)
    _forest_layer(transforms, true, true)

func _mesh_height_at(x: float, z: float) -> float:
    # Match the rendered triangle so trunks meet the ground on steep slopes.
    var step := float(TILE) / GRID
    var x0 := floorf(x / step) * step
    var z0 := floorf(z / step) * step
    var fx := (x - x0) / step
    var fz := (z - z0) / step
    var a := height_at(x0, z0)
    var b := height_at(x0 + step, z0)
    var c := height_at(x0, z0 + step)
    var d := height_at(x0 + step, z0 + step)
    if fx + fz <= 1.0:
        return a + (b - a) * fx + (c - a) * fz
    return d + (c - d) * (1.0 - fx) + (b - d) * (1.0 - fz)

func _forest_layer(transforms: Array[Transform3D], foliage: bool, upper := false) -> void:
    var mesh: CylinderMesh
    var mat := StandardMaterial3D.new()
    if foliage:
        mesh = CylinderMesh.new()
        mesh.top_radius = 0.05
        mesh.bottom_radius = 1.15 if upper else 1.65
        mesh.height = 3.4 if upper else 5.8
        mesh.radial_segments = 7
        mat.albedo_color = Color(0.075, 0.17, 0.085) if upper else Color(0.055, 0.135, 0.075)
    else:
        mesh = CylinderMesh.new()
        mesh.top_radius = 0.12
        mesh.bottom_radius = 0.23
        mesh.height = 2.5
        mesh.radial_segments = 5
        mat.albedo_color = Color(0.16, 0.09, 0.045)
    mesh.material = mat
    # Separate batches allow frustum culling across the valley.
    var groups: Dictionary = {}
    for transform in transforms:
        var p := transform.origin
        var key := Vector2i(floori(p.x / 128.0), floori(p.z / 128.0))
        if not groups.has(key):
            groups[key] = []
        groups[key].append(transform)
    for key in groups:
        var batch := MultiMesh.new()
        batch.transform_format = MultiMesh.TRANSFORM_3D
        batch.mesh = mesh
        batch.instance_count = groups[key].size()
        for i in range(batch.instance_count):
            var transform: Transform3D = groups[key][i]
            transform.origin += transform.basis * Vector3.UP * (6.5 if upper else (4.2 if foliage else 1.25))
            batch.set_instance_transform(i, transform)
        var instance := MultiMeshInstance3D.new()
        instance.multimesh = batch
        add_child(instance)
