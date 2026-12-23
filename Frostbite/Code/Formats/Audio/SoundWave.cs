using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Audio;

/// <summary>
/// A SoundWaveAsset and its variations.
/// </summary>
public sealed class SoundWave
{
	public sealed class Variation
	{
		public int FirstSegment, SegmentCount, FirstLoop, LastLoop, Chunk;
		public bool Loops => LastLoop > FirstLoop || (FirstLoop > 0 && LastLoop >= FirstLoop);
	}

	public string Name { get; }
	public List<Variation> Variations { get; } = new();
	readonly List<int> _segmentOffsets = new();
	readonly List<Guid> _chunks = new();
	readonly AssetDatabase _db;
	readonly Dictionary<int, byte[]> _chunkData = new();

	SoundWave( AssetDatabase db, string name, EbxObject root )
	{
		_db = db;
		Name = name;
		foreach ( var c in root.GetArray( "Chunks" ).OfType<EbxObject>() ) _chunks.Add( c["ChunkId"] is Guid g ? g : Guid.Empty );
		foreach ( var s in root.GetArray( "Segments" ).OfType<EbxObject>() ) _segmentOffsets.Add( Convert.ToInt32( s["SamplesOffset"] ) );
		foreach ( var v in root.GetArray( "RuntimeVariations" ).OfType<EbxObject>() )
			Variations.Add( new Variation
			{
				FirstSegment = Convert.ToInt32( v["FirstSegmentIndex"] ),
				SegmentCount = Convert.ToInt32( v["SegmentCount"] ),
				FirstLoop = Convert.ToInt32( v["FirstLoopSegmentIndex"] ),
				LastLoop = Convert.ToInt32( v["LastLoopSegmentIndex"] ),
				Chunk = Convert.ToInt32( v["ChunkIndex"] ),
			} );
	}

	public static SoundWave Load( AssetDatabase db, string name )
	{
		var root = db?.GetPartition( name )?.Root;
		return root?.Type == "SoundWaveAsset" ? new SoundWave( db, name, root ) : null;
	}

	public PcmAudio Segment( int variation, int index )
	{
		if ( variation < 0 || variation >= Variations.Count ) return null;
		var v = Variations[variation];
		if ( index < 0 || index >= v.SegmentCount ) return null;
		int seg = v.FirstSegment + index;
		if ( seg >= _segmentOffsets.Count || v.Chunk >= _chunks.Count ) return null;

		if ( !_chunkData.TryGetValue( v.Chunk, out var data ) ) _chunkData[v.Chunk] = data = _db.GetChunkData( _chunks[v.Chunk] );
		return EaAudio.Decode( data, _segmentOffsets[seg] );
	}

	public PcmAudio Once( int variation )
	{
		if ( variation < 0 || variation >= Variations.Count ) return null;
		var v = Variations[variation];
		IEnumerable<int> segments = v.Loops
			? Enumerable.Range( 0, Math.Max( 1, v.FirstLoop ) ).Concat( Enumerable.Range( v.LastLoop + 1, Math.Max( 0, v.SegmentCount - v.LastLoop - 1 ) ) )
			: Enumerable.Range( 0, v.SegmentCount );
		return Concat( segments.Select( i => Segment( variation, i ) ) );
	}

	static PcmAudio Concat( IEnumerable<PcmAudio> parts )
	{
		var list = parts.Where( p => p is not null && p.Samples.Length > 0 ).ToList();
		if ( list.Count == 0 ) return null;
		if ( list.Count == 1 ) return list[0];
		int channels = list[0].Channels;
		var same = list.Where( p => p.Channels == channels && p.SampleRate == list[0].SampleRate ).ToList();
		return new PcmAudio { Samples = same.SelectMany( p => p.Samples ).ToArray(), Channels = channels, SampleRate = list[0].SampleRate };
	}
}
