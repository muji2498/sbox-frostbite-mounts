using System;
using Frostbite.Dxbc;
using Frostbite;
using Frostbite.Resources;

namespace FrostbiteMounts;

sealed partial class FrostbiteMaterials
{
	public const string DecalShaderPath = "shaders/frostbite/frostbite_decal.shader";
	public const string GroundDecalShaderPath = "shaders/frostbite/frostbite_ground_decal.shader";
	public const string GroundWaterShaderPath = "shaders/frostbite/frostbite_ground_water.shader";

	/// <summary>
	/// Lists the section's own pixel shader to run once the level's shaders are compiled (FrostbiteShaderPrograms), for
	/// a level mesh whose shaders its level compiled: its G-buffer pass, else (<paramref name="decal"/>)
	/// the pass that blends it over what's under it. False when there's none.
	/// </summary>
	bool ListProgram( Material material, MeshSetSection section, int sectionIndex, bool decal )
	{
		if ( IsWeapon ) return false;
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		try
		{
			if ( _sources.Shader( section, sectionIndex, decal ) is not { } shader ) return false;
			// Its parameters are read with its translation, off the main thread.
			var title = _host.Title;
			var mount = _host.Ident;
			var mesh = _meshName;
			FrostbiteShaderPrograms.Add( _host.Ident, material, decal ? DecalShaderPath : ShaderPath, () =>
			{
				var source = shader.Read();
				return ((mount, source.Key), () =>
				{
					var made = source.Translate( TextureInfo, decal, out var why );
					Log.Trace( $"{title}: program of {mesh} #{section.MaterialId}: {why}" );
					return made;
				} );
			} );
			return true;
		}
		catch ( Exception e )
		{
			Log.Trace( $"{_host.Title}: no program for {_meshName} #{section.MaterialId}: {e.Message}" );
			return false;
		}
		finally { LoadProfile.Add( "  program", t0 ); }
	}

	/// <summary>
	/// Has a section's shader compiled with its level's, for a part that's only drawn once something breaks.
	/// </summary>
	public void Foresee( MeshSetSection section, int sectionIndex, bool glass )
	{
		if ( glass && !_sources.ReadsGlass || ListProgram( null, section, sectionIndex, true ) ) return;
		if ( !glass ) ListProgram( null, section, sectionIndex, false );
	}

	// A surface its game only blends over what's under it, drawn by its own shader once that's compiled; null when it
	// isn't one.
	Material Decal( string name, MeshSetSection section, int sectionIndex )
	{
		if ( IsWeapon || _sources.Shader( section, sectionIndex, true ) is null ) return null;
		var material = New( name, DecalShaderPath );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		return ListProgram( material, section, sectionIndex, true ) ? material : null;
	}
}
