using System;

namespace Frostbite.Video;

/// <summary>
/// VP6's boolean arithmetic coder: each bit is read with a model, the chance of a 0 in 256ths.
/// </summary>
sealed class Vp6Reader
{
	readonly byte[] _data;
	readonly int _end;
	int _at, _range = 255, _bits;
	uint _value;

	public Vp6Reader( byte[] data, int at, int end )
	{
		(_data, _at, _end) = (data, at, end);
		Fill();
	}

	// Past the end it reads zeros.
	void Fill()
	{
		while ( _bits <= 24 )
		{
			_value |= (uint)(_at < _end ? _data[_at] : 0) << (24 - _bits);
			_at++;
			_bits += 8;
		}
	}

	public int Bit( int model )
	{
		int split = 1 + ((_range - 1) * model >> 8);
		uint at = (uint)split << 24;
		int bit = 0;
		if ( _value >= at )
		{
			_value -= at;
			_range -= split;
			bit = 1;
		}
		else _range = split;
		if ( _range < 128 )
		{
			int shift = System.Numerics.BitOperations.LeadingZeroCount( (uint)_range ) - 24;
			_range <<= shift;
			_value <<= shift;
			_bits -= shift;
			if ( _bits < 8 ) Fill();
		}
		return bit;
	}

	public bool Flag() => Bit( 128 ) != 0;

	public int Bits( int count )
	{
		int value = 0;
		while ( count-- > 0 ) value = value << 1 | Bit( 128 );
		return value;
	}

	/// <summary>A model's new value, never zero.</summary>
	public byte Model() => (byte)Math.Max( 1, Bits( 7 ) << 1 );

	/// <summary>A value coded by one of Vp6Tables' trees, its models starting at <paramref name="first"/>.</summary>
	public int Tree( sbyte[] tree, byte[] models, int first )
	{
		int at = 0;
		while ( tree[at] > 0 ) at += Bit( models[first + tree[at + 1]] ) != 0 ? tree[at] * 2 : 2;
		return -tree[at];
	}
}
