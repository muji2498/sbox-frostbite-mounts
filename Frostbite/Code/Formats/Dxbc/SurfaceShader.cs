using System;
using System.Collections.Generic;

namespace Frostbite.Dxbc;

/// <summary>
/// A mesh section's compiled shader, its passes and parameters read when they're first needed.
/// </summary>
public sealed record SurfaceShader( Func<SurfaceShader.Source> Read )
{
	/// <summary>
	/// The passes that draw the surface, best first, and what they're drawn with. Sections of one
	/// <paramref name="Key"/> translate alike.
	/// </summary>
	public sealed record Source( string Key, IReadOnlyList<SurfacePass> Passes, Dictionary<string, Vector4> Vectors, Dictionary<string, string> Textures )
	{
		/// <summary>The first of the passes that translates; null, with why, when none does.</summary>
		public GBufferProgram Translate( Func<string, SurfaceTexture> textures, bool blended, out string why )
		{
			why = "no pass";
			var reasons = new List<string>();
			foreach ( var pass in Passes )
			{
				var made = GBufferProgram.Translate( pass, textures, Vectors, name => Textures?.GetValueOrDefault( name ), out why );
				if ( made is not null && made.Blended == blended ) return made;
				if ( why is not null && !reasons.Contains( why ) ) reasons.Add( why );
			}
			if ( reasons.Count > 0 ) why = string.Join( "; ", reasons );
			return null;
		}
	}
}
