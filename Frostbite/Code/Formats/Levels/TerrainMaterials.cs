using System;
using System.Linq;

namespace Frostbite.Levels;

/// <summary>
/// What a terrain's ground is made of, as far as steps and impacts on it go: a quadtree of its square, whose tiles hold a grid of
/// materials. From the terrain's streaming tree, where it's packed four bits to a sample and its rows run-length encoded.
/// </summary>
/// <remarks>Adapted from Rime's TerrainMaterialTree and TerrainRle.</remarks>
public sealed class TerrainMaterials
{
	sealed class Tile
	{
		public byte[] Samples;
		public Tile[] Children = Array.Empty<Tile>();
	}

	// Offsets in the material tree.
	const int WidthAt = 0, AreaAt = 8, RootAt = 36;

	readonly byte[] _tree;
	readonly int _width;
	readonly Tile _root;
	readonly int[] _materials;
	readonly int _background;
	readonly float _x, _z, _size;
	int _at;

	/// <summary>The materials the ground is made of, by their numbers in the game's grid of them.</summary>
	public int[] Used => _materials.Append( _background ).Distinct().ToArray();

	/// <summary>The square of the world they're laid over: its least x and z, and its side.</summary>
	public (float X, float Z, float Size) Area => (_x, _z, _size);

	// How many bytes a row of samples takes unpacked.
	int RowBytes => (_width + 1) / 2;

	TerrainMaterials( byte[] tree, int at )
	{
		_tree = tree;
		_width = Int( at + WidthAt );
		(_x, _z) = (Float( at + AreaAt ), Float( at + AreaAt + 4 ));
		_size = Float( at + AreaAt + 8 ) - _x;
		_at = at + RootAt;
		_root = ReadTile();
		_materials = new int[NextInt()];
		for ( int i = 0; i < _materials.Length; i++ ) _materials[i] = MaterialGrid.MaterialOf( (uint)NextInt() );
		_background = MaterialGrid.MaterialOf( (uint)NextInt() );
	}

	/// <summary>A terrain's materials, null where its tree has none.</summary>
	public static TerrainMaterials Read( AssetDatabase db, string terrainName )
	{
		var tree = TerrainReader.TreeData( db, terrainName );
		return TerrainTree.Find( tree, TerrainTree.MaterialTree ) is >= 0 and var at ? new TerrainMaterials( tree, at ) : null;
	}

	int Int( int at ) => BitConverter.ToInt32( _tree, at );
	float Float( int at ) => BitConverter.ToSingle( _tree, at );
	bool NextFlag() => _tree[_at++] != 0;

	int NextInt()
	{
		_at += sizeof( int );
		return Int( _at - sizeof( int ) );
	}

	Tile ReadTile()
	{
		var tile = new Tile();
		bool hasData = NextFlag(), inTree = NextFlag();
		if ( hasData && inTree )
		{
			// The rows, then how many bytes each takes.
			int bytes = NextInt();
			tile.Samples = Unpack( _tree.AsSpan( _at, bytes ) );
			_at += bytes + _width * sizeof( ushort );
		}
		if ( NextFlag() ) tile.Children = TerrainTree.Quadrants.Select( _ => ReadTile() ).ToArray();
		return tile;
	}

	// A byte that comes twice is a run, and the next says how many more of it follow. Runs end with their row.
	byte[] Unpack( ReadOnlySpan<byte> packed )
	{
		var samples = new byte[RowBytes * _width];
		int to = 0;
		for ( int from = 0; from < packed.Length && to < samples.Length; )
		{
			byte value = packed[from++];
			samples[to++] = value;
			if ( to % RowBytes == 0 || from + 1 >= packed.Length || packed[from] != value ) continue;
			int more = Math.Min( packed[from + 1], samples.Length - to );
			samples.AsSpan( to, more ).Fill( value );
			to += more;
			from += 2;
		}
		return samples;
	}

	/// <summary>The material of the ground at a place in the world, by its number in the game's grid of them.</summary>
	public int At( float x, float z )
	{
		float u = (x - _x) / _size, v = (z - _z) / _size;
		int found = _background;
		if ( !(u >= 0 && u < 1 && v >= 0 && v < 1) ) return found;
		for ( var tile = _root; tile is not null; )
		{
			if ( tile.Samples is not null )
			{
				int i = Math.Min( (int)(u * _width), _width - 1 ), j = Math.Min( (int)(v * _width), _width - 1 );
				int pair = tile.Samples[j * RowBytes + i / 2], index = (i & 1) == 0 ? pair & 15 : pair >> 4;
				if ( index < _materials.Length ) found = _materials[index];
			}
			if ( tile.Children.Length == 0 ) break;
			int right = u >= 0.5f ? 1 : 0, far = v >= 0.5f ? 1 : 0;
			tile = tile.Children[Array.IndexOf( TerrainTree.Quadrants, (right, far) )];
			(u, v) = (u * 2 - right, v * 2 - far);
		}
		return found;
	}
}
