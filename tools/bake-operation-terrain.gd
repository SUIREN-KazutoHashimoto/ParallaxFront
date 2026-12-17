# Rebuild the static coastal map from the original Godot 4.8 operation terrain.
# godot --headless --script tools/bake-operation-terrain.gd -- "$PWD/src/Parallax.Core/Operations/Terrain.height.bin"
# The file is a Z-major array of 257 x 257 little-endian float32 heights, including the seabed.
extends SceneTree

func _initialize() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 1 or not args[0].is_absolute_path():
		push_error("Expected an absolute path to Terrain.height.bin")
		quit(2)
		return
	var noise := FastNoiseLite.new()
	noise.seed = 153
	noise.frequency = 0.0021
	noise.fractal_octaves = 4
	noise.fractal_gain = 0.43
	noise.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	var samples := PackedFloat32Array()
	for z in range(0, 4097, 16):
		for x in range(0, 4097, 16):
			var hills := noise.get_noise_2d(x, z)
			var rim := smoothstep(0.0, 760.0, maxi(1660 - z, absi(x - 2048) - 1344))
			var plain := 13.0 + 10.0 * hills + 2.5 * sin(z * 0.014 + 0.002 * x)
			var distance := Vector2(x - 2048, z - 2048).length()
			plain = lerpf(14.0, plain, smoothstep(51.0, 220.0, distance))
			var ridge := 17.0 + 48.0 * (1.0 - absf(noise.get_noise_2d(x * 0.82, z * 0.82)))
			var inland := plain + ridge * rim
			var beach := clampf((2560 - z) * (0.072 + 0.032 * hills), -38.0, 9.0)
			samples.append(lerpf(beach, inland, smoothstep(56.0, 222.0, 2560 - z)))
	var file := FileAccess.open(args[0], FileAccess.WRITE)
	if not file or not file.store_buffer(samples.to_byte_array()):
		push_error("Could not write the terrain file")
		quit(1)
		return
	file.close()
	quit(0)
