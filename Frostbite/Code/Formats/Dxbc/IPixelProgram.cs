namespace Frostbite.Dxbc;

/// <summary>
/// What a material's own shader does for a pixel, as HLSL for frostbite_program.hlsl.
/// </summary>
public interface IPixelProgram
{
	/// <summary>The textures it reads.</summary>
	string[] Textures { get; }

	/// <summary>
	/// <c>void name( float i[24], inout float o[15] )</c>. With <paramref name="killOnly"/>, only whether the pixel is dropped (null when it
	/// never is).
	/// </summary>
	string Function( string name, bool killOnly );
}
