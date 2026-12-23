using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

sealed partial class FrostbiteLevelLoader
{
	readonly Dictionary<(string Mesh, uint Variation), Vector3?> _glows = new();

	// Where the level's own variation databases are: its folder.
	string LevelFolder => levelName[..(levelName.LastIndexOf( '/' ) + 1)];

	readonly Dictionary<(string Mesh, uint Variation), bool> _redrawn = new();

	// The object variation a placed mesh is drawn as, where it gives it other shaders; 0 for one drawn as its mesh is.
	// Values the level drives go to the mesh's own material.
	uint VariationOf( string name, LevelMesh mesh )
	{
		if ( mesh.Variation == 0 || mesh.ShaderValues is { Length: > 0 } || Host.Database is not { } db ) return 0;
		if ( !_redrawn.TryGetValue( (name, mesh.Variation), out bool redrawn ) )
			_redrawn[(name, mesh.Variation)] = redrawn = db.Formats.Materials.Redraws( db, LevelFolder, name, mesh.Variation );
		return redrawn ? mesh.Variation : 0;
	}

	// The glow an object variation gives a mesh's glowing material; null when it leaves the material's.
	Vector3? GlowOf( string mesh, uint variation )
	{
		if ( variation == 0 || Host.Database?.Formats.Materials.ReadsShaderGraphs != true ) return null;
		if ( _glows.TryGetValue( (mesh, variation), out var known ) ) return known;
		var db = Host.Database;
		return _glows[(mesh, variation)] = db.Formats.Materials.VariationGlow( db, LevelFolder, mesh, variation );
	}

	// A sequence-driven shader value's share of the glow: what each of its first three components adds, over the glow
	// with every driven value at 0. Glows follow their colour parameters linearly.
	void SetDrivenGlow( FrostbiteShaderValues component, string mesh, uint variation )
	{
		if ( Host.Database?.Formats.Materials.ReadsShaderGraphs != true ) return;
		var db = Host.Database;
		if ( db.Formats.Materials.DrivenGlow( db, LevelFolder, mesh, variation, component.Values.Select( v => v.Name ) ) is not { } driven ) return;
		foreach ( var v in component.Values )
		{
			if ( !driven.Deltas.TryGetValue( v.Name, out var delta ) ) continue;
			v.GlowX = new Vector3( delta.X.x, delta.X.y, delta.X.z );
			v.GlowY = new Vector3( delta.Y.x, delta.Y.y, delta.Y.z );
			v.GlowZ = new Vector3( delta.Z.x, delta.Z.y, delta.Z.z );
		}
		component.GlowBase = new Vector3( driven.Base.x, driven.Base.y, driven.Base.z );
		component.Glows = true;
	}
}
