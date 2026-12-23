using System;
using System.Linq;

namespace Frostbite.Ant;

/// <summary>
/// The Vbr codec's channels: constant ones from a palette, animated ones in blocks of 8 keys whose DCT coefficients each take only the bits they need.
/// </summary>
sealed class VbrChannels
{
	const int BlockKeys = 8, Lanes = 4;
	const int NoKeyTimes = 2, KeysFromStart = 4, NoConstants = 8;

	static readonly float[,] Basis = MakeBasis();

	readonly byte[] _data;
	readonly int _channels;
	readonly float[] _values; // per key, 4 lanes a channel

	public int[] KeyTimes { get; }
	public int Rotations { get; }
	public int Vectors { get; }

	public Vector4 Value( int key, int channel )
	{
		int at = (key * _channels + channel) * Lanes;
		return new Vector4( _values[at], _values[at + 1], _values[at + 2], _values[at + 3] );
	}

	// Null where the data doesn't add up to what the header says, as in some of the clips with palettes of over 256 values.
	public static VbrChannels Read( AntObject anim )
	{
		int Int( string field ) => anim.Get( field, 0 );

		var data = anim["Data"] as byte[] ?? Array.Empty<byte>();
		var palette = anim["ConstantPalette"] as float[] ?? Array.Empty<float>();
		var blockSizes = anim["FrameBlockSizes"] as ushort[] ?? Array.Empty<ushort>();
		int keys = Int( "NumKeys" );
		int animated = Int( "QuaternionCount" ) * 4 + Int( "Vector3Count" ) * 3 + Int( "FloatCount" );
		int constant = Int( "ConstQuaternionCount" ) * 4 + Int( "ConstVector3Count" ) * 3 + Int( "ConstFloatCount" );

		// The data's sections, in order: key times, constants, channel map, coefficient widths, vector curves, float curves, blocks.
		int constants = Int( "KeyTimeSize" );
		int indexBytes = palette.Length > 256 ? 2 : 1;
		int map = constants + constant * indexBytes;
		int widths = map + Int( "ConstChanMapSize" );
		int curves = widths + animated * 4;
		int blocks = curves + Int( "VectorOffsetSize" ) + Int( "FloatOffsetSize" );
		if ( keys < 1 || blockSizes.Length != (keys + BlockKeys - 1) / BlockKeys || blocks + blockSizes.Sum( s => s ) != data.Length ) return null;

		// Each constant component is an index into the palette.
		var values = new float[constant];
		for ( int i = 0; i < constant; i++ )
		{
			int index = indexBytes == 1 ? data[constants + i] : BitConverter.ToUInt16( data, constants + i * 2 );
			if ( index >= palette.Length ) return null;
			values[i] = palette[index];
		}

		int rotations = Int( "QuaternionCount" ) + Int( "ConstQuaternionCount" ), vectors = Int( "Vector3Count" ) + Int( "ConstVector3Count" );
		var isConstant = ReadMap( data, map, (Int( "Flags" ) & NoConstants) != 0 ? map : widths, rotations + vectors );
		if ( isConstant.Take( rotations ).Count( c => c ) != Int( "ConstQuaternionCount" ) || isConstant.Skip( rotations ).Count( c => c ) != Int( "ConstVector3Count" ) ) return null;

		return new VbrChannels( anim, data, values, isConstant, blockSizes, widths, curves, blocks );
	}

	VbrChannels( AntObject anim, byte[] data, float[] constants, bool[] isConstant, ushort[] blockSizes, int widths, int curves, int blocks )
	{
		_data = data;
		_channels = isConstant.Length;
		int keys = anim.Get( "NumKeys", 0 ), flags = anim.Get( "Flags", 0 );
		int rotations = anim.Get( "QuaternionCount", 0 );
		Rotations = rotations + anim.Get( "ConstQuaternionCount", 0 );
		Vectors = _channels - Rotations;
		_values = new float[keys * _channels * Lanes];
		KeyTimes = ReadKeyTimes( keys, (flags & NoKeyTimes) != 0 ? 0 : anim.Get( "KeyTimeSize", 0 ) );

		// Values are stored as fractions of a range.
		(float Min, float Range) Window( string name ) => (anim.Get( name + "Min", 0f ), anim.Get( name + "Max", 0f ) - anim.Get( name + "Min", 0f ));
		var (quat, trajectory, vector) = (Window( "Quat" ), Window( "Traj" ), Window( "Vec3" ));

		for ( int channel = 0, next = 0; channel < _channels; channel++ )
		{
			if ( !isConstant[channel] ) continue;
			var (min, range) = channel < Rotations ? quat : vector;
			for ( int lane = 0; lane < (channel < Rotations ? 4 : 3); lane++, next++ )
				for ( int key = 0; key < keys; key++ ) _values[(key * _channels + channel) * Lanes + lane] = min + range * constants[next];
		}

		var animated = Enumerable.Range( 0, _channels ).Where( c => !isConstant[c] ).ToArray();

		float dct = anim.Get( "Dct", 0f );
		var coefficients = new int[BlockKeys];
		var terms = new float[BlockKeys];
		for ( int block = 0, start = blocks; block < blockSizes.Length; start += blockSizes[block++] )
		{
			int first = block * BlockKeys, count = Math.Min( BlockKeys, keys - first );
			// A short last block still holds 8 keys: the clip's last 8, or in a clip of one block its keys and then padding.
			int row = block == 0 && (flags & KeysFromStart) != 0 ? 0 : BlockKeys - count;
			var bits = new BackwardBits( data, start, start + blockSizes[block] );
			int width = widths;
			for ( int i = 0; i < animated.Length; i++ )
			{
				bool rotation = i < rotations;
				var (min, range) = rotation ? quat : i == rotations ? trajectory : vector;
				for ( int lane = 0; lane < (rotation ? 4 : 3); lane++, width += 4 )
				{
					bits.Coefficients( data.AsSpan( width, 4 ), coefficients );

					// A block starts with its scales: the rotations', the first vector's and the rest's. The second vector's x goes by the first's.
					int scale = data[start + (rotation ? 0 : i == rotations || (i == rotations + 1 && lane == 0) ? 1 : 2)] + 1;
					for ( int k = 0; k < BlockKeys; k++ ) terms[k] = coefficients[k] * (MathF.Log( k + 2 ) * scale * 0.2f * dct + 1) * dct / 32768f;

					for ( int key = 0; key < count; key++ )
					{
						float sum = 0.5f;
						for ( int k = 0; k < BlockKeys; k++ ) sum += terms[k] * Basis[row + key, k];
						_values[((first + key) * _channels + animated[i]) * Lanes + lane] = min + range * sum;
					}
				}
			}
		}

		if ( anim.Get( "VectorOffsetSize", 0 ) > 0 ) AddCurves( curves, anim.Get( "VectorOffsetScale", 0f ) / 127f, animated.AsSpan( rotations ), keys );
	}

	// The frames with a key, as run lengths of frames with one and frames without in turn. With no runs every frame has one.
	int[] ReadKeyTimes( int keys, int size )
	{
		if ( size == 0 ) return Enumerable.Range( 0, keys ).ToArray();
		var times = new int[keys];
		for ( int at = 0, key = 0, frame = 0; at < size; at++ )
			for ( int run = _data[at]; run > 0; run--, frame++ )
				if ( at % 2 == 0 && key < keys ) times[key++] = frame;
		return times;
	}

	// Which channels are constant, from run lengths of animated and constant ones in turn. The floats, after the vectors, are left out.
	static bool[] ReadMap( byte[] data, int start, int end, int channels )
	{
		var constant = new bool[channels];
		for ( int at = start, channel = 0; at < end; at++ )
			for ( int run = data[at]; run > 0 && channel < channels; run--, channel++ ) constant[channel] = (at - start) % 2 == 1;
		return constant;
	}

	// Curves added to the animated vectors' components. Each says how many components on from the last curve's it is, then its points:
	// a signed value, and before every one but the first how many blocks it comes after the last.
	void AddCurves( int at, float scale, ReadOnlySpan<int> vectors, int keys )
	{
		int component = 0;
		for ( int curves = _data[at++]; curves > 0; curves-- )
		{
			component += _data[at++];
			int points = _data[at++];
			int slot = vectors[component / Lanes] * Lanes + component % Lanes;
			float value = (sbyte)_data[at++] * scale;
			int key = 0;
			for ( int point = 1; point < points; point++ )
			{
				int length = _data[at++] * BlockKeys;
				float next = (sbyte)_data[at++] * scale;
				for ( int k = 0; k < length && key < keys; k++, key++ ) _values[key * _channels * Lanes + slot] += value + (next - value) * k / length;
				value = next;
			}
			for ( ; key < keys; key++ ) _values[key * _channels * Lanes + slot] += value;
		}
	}

	static float[,] MakeBasis()
	{
		var basis = new float[BlockKeys, BlockKeys];
		for ( int key = 0; key < BlockKeys; key++ )
			for ( int k = 0; k < BlockKeys; k++ )
				basis[key, k] = k == 0 ? 0.125f : 0.25f * MathF.Cos( (2 * key + 1) * k * MathF.PI / 16f );
		return basis;
	}

	// A block's bits, from its last byte to its first, each byte's lowest bit first.
	struct BackwardBits( byte[] data, int start, int end )
	{
		int _byte = end - 1, _bit = 0;

		int Next()
		{
			if ( _byte < start ) return 0;
			int bit = (data[_byte] >> _bit) & 1;
			if ( ++_bit == 8 ) (_byte, _bit) = (_byte - 1, 0);
			return bit;
		}

		// One component's coefficients: a bit for each that has a width, set if it isn't zero; those ones' signs, set for positive; then their sizes.
		public void Coefficients( ReadOnlySpan<byte> widths, int[] values )
		{
			for ( int k = 0; k < BlockKeys; k++ ) values[k] = Width( widths, k ) > 0 ? Next() : 0;
			for ( int k = 0; k < BlockKeys; k++ ) if ( values[k] != 0 ) values[k] = Next() * 2 - 1;
			for ( int k = 0; k < BlockKeys; k++ )
			{
				if ( values[k] == 0 ) continue;
				int size = 0;
				for ( int bit = 0; bit < Width( widths, k ); bit++ ) size |= Next() << bit;
				values[k] *= size;
			}
		}

		// 4 bits each, the low half of a byte first.
		static int Width( ReadOnlySpan<byte> widths, int k ) => (widths[k / 2] >> (k % 2 * 4)) & 0xF;
	}
}
