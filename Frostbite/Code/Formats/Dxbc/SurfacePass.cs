using System;
using System.Collections.Generic;
using System.Linq;

namespace Frostbite.Dxbc;

/// <summary>A texture's mean and deviation by channel, and whether its colour is sRGB.</summary>
public sealed record SurfaceTexture( float[] Mean, float[] Deviation, bool Srgb );

/// <summary>
/// One of a surface's compiled pixel shaders and what it's bound to.
/// </summary>
public sealed class SurfacePass
{
	public byte[] Code;
	// What it reads of its surface, as the vertex shader that fills it says; null where the game doesn't say which that is.
	public SurfaceInputs Inputs;
	// Its textures by register.
	public Dictionary<int, string> Textures = new();
	// Whether it shows its level's movie: the picture is then its own, placed by its material's parameters.
	public bool ShowsMovie => Textures.Values.Any( Video.MoviePlanes.Has );
	// Its constants by the name its code knows them by.
	public Dictionary<string, Vector4> Vectors = new( StringComparer.OrdinalIgnoreCase );
	// Its constants by where they lie in its buffers, for code compiled without their names.
	public List<(int Slot, string Name, int Offset, int Size, float[] Default)> Variables = new();

	// Whether what it reads beyond its named textures (its level's terrain, say) is taken to be empty.
	public bool Alone;
	// Whether its inputs say all there is to know of the surface it's fed: any they don't is the engine's own.
	public bool Told;
	// Whether it takes some of its look from the ground it stands on, which the engine keeps in textures of its own.
	public bool ReadsGround => OnGround is not null;
	// Reads it on ground of a linear colour, where it does.
	public Func<Vector3, GBufferReader> OnGround;
	// Whether it drops every pixel, so that nothing drawn with it is ever seen.
	public bool Unseen;
	// The pass that adds the surface's glow over its lit colour, where its game draws that on its own.
	public SurfacePass Glow;
	// Reads what the shader gives back out of its targets; null, with why, when it's another kind of pass.
	public GBufferReader Targets;

	/// <summary>The same pass, what it gives read another way.</summary>
	public SurfacePass ReadBy( GBufferReader targets ) => new()
	{
		Code = Code,
		Inputs = Inputs,
		Textures = new( Textures ),
		Vectors = Vectors,
		Variables = Variables,
		Alone = Alone,
		Told = Told,
		OnGround = OnGround,
		Unseen = Unseen,
		Glow = Glow,
		Targets = targets,
	};

	/// <summary>The shader, its constants named; null when it isn't one.</summary>
	public Sm4Shader Read()
	{
		var shader = Sm4Shader.Read( Code, 0 );
		shader?.Variables.AddRange( Variables );
		return shader;
	}
}

public delegate GBufferTargets GBufferReader( Sm4Expressions expressions, out string why );
