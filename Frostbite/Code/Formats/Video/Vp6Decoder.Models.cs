using System;

namespace Frostbite.Video;

// The models frames are read with, which each frame may change and the next ones keep.
public sealed partial class Vp6Decoder
{
	readonly byte[] _modes = new byte[3 * Modes * 2], _modeModels = new byte[3 * Modes * Modes];
	readonly byte[] _order = new byte[64], _scan = new byte[64];
	readonly byte[] _dc = new byte[2 * 11], _dcContext = new byte[2 * 3 * 5], _ac = new byte[3 * 2 * 6 * 11], _runs = new byte[2 * 14];
	readonly byte[] _vectorKind = new byte[2], _vectorSign = new byte[2], _vectorSmall = new byte[2 * 7], _vectorLarge = new byte[2 * 8];

	void ResetModels()
	{
		_vectorKind[0] = 162;
		_vectorKind[1] = 164;
		Array.Fill( _vectorSign, (byte)128 );
		Vp6Tables.Modes.CopyTo( _modes, 0 );
		Vp6Tables.VectorSmall.CopyTo( _vectorSmall, 0 );
		Vp6Tables.VectorLarge.CopyTo( _vectorLarge, 0 );
		Vp6Tables.Runs.CopyTo( _runs, 0 );
		Vp6Tables.ScanOrder.CopyTo( _order, 0 );
		Scan();
	}

	// Coefficients are sent band by band.
	void Scan()
	{
		int next = 1;
		for ( int band = 0; band < 16; band++ )
			for ( int i = 1; i < 64; i++ )
				if ( _order[i] == band ) _scan[next++] = (byte)i;
	}

	void ReadModes( Vp6Reader reader )
	{
		const int OfContext = Modes * 2;
		for ( int context = 0; context < 3; context++ )
		{
			if ( reader.Bit( 174 ) != 0 )
				Array.Copy( Vp6Tables.ModePresets, (reader.Bits( 4 ) * 3 + context) * OfContext, _modes, context * OfContext, OfContext );
			if ( reader.Bit( 254 ) == 0 ) continue;
			for ( int i = 0; i < OfContext; i++ )
			{
				if ( reader.Bit( 205 ) == 0 ) continue;
				bool minus = reader.Flag();
				int delta = reader.Tree( Vp6Tables.ModeDeltaTree, Vp6Tables.ModeDeltaModel, 0 );
				if ( delta == 0 ) delta = 4 * reader.Bits( 7 );
				_modes[context * OfContext + i] += (byte)(minus ? -delta : delta);
			}
		}

		// The mode tree's models after each mode: how likely it's kept, then each branch's share of the others.
		Span<int> p = stackalloc int[Modes];
		for ( int context = 0; context < 3; context++ )
			for ( int last = 0; last < Modes; last++ )
			{
				for ( int i = 0; i < Modes; i++ ) p[i] = i == last ? 0 : 100 * _modes[context * OfContext + i * 2 + 1];
				var models = _modeModels.AsSpan( (context * Modes + last) * Modes, Modes );
				int kept = _modes[context * OfContext + last * 2], taken = _modes[context * OfContext + last * 2 + 1];
				int still = p[0] + p[2], near = p[3] + p[4], whole = p[1] + p[7], golden = p[5] + p[6], goldenNear = p[8] + p[9];
				models[0] = (byte)(255 - 255 * kept / (1 + kept + taken));
				models[1] = Share( still + near, whole + golden + goldenNear );
				models[2] = Share( still, near );
				models[3] = Share( whole, golden + goldenNear );
				models[4] = Share( p[0], p[2] );
				models[5] = Share( p[3], p[4] );
				models[6] = Share( p[1], p[7] );
				models[7] = Share( golden, goldenNear );
				models[8] = Share( p[5], p[6] );
				models[9] = Share( p[8], p[9] );
			}

		static byte Share( int one, int other ) => (byte)(1 + 255 * one / (1 + one + other));
	}

	void ReadVectorModels( Vp6Reader reader )
	{
		for ( int axis = 0; axis < 2; axis++ )
		{
			if ( reader.Bit( Vp6Tables.VectorKindChance[axis * 2] ) != 0 ) _vectorKind[axis] = reader.Model();
			if ( reader.Bit( Vp6Tables.VectorKindChance[axis * 2 + 1] ) != 0 ) _vectorSign[axis] = reader.Model();
		}
		Update( reader, _vectorSmall, Vp6Tables.VectorSmallChance );
		Update( reader, _vectorLarge, Vp6Tables.VectorLargeChance );
	}

	static void Update( Vp6Reader reader, byte[] models, byte[] chances )
	{
		for ( int i = 0; i < models.Length; i++ )
			if ( reader.Bit( chances[i] ) != 0 ) models[i] = reader.Model();
	}

	void ReadCoefficientModels( Vp6Reader reader, bool key )
	{
		// What a key frame doesn't send is as it last sent for the same branch.
		Span<byte> last = stackalloc byte[11];
		last.Fill( 128 );
		for ( int i = 0; i < _dc.Length; i++ )
		{
			if ( reader.Bit( Vp6Tables.DcChance[i] ) != 0 ) _dc[i] = last[i % 11] = reader.Model();
			else if ( key ) _dc[i] = last[i % 11];
		}

		if ( reader.Flag() )
		{
			for ( int i = 1; i < 64; i++ )
				if ( reader.Bit( Vp6Tables.ScanOrderChance[i] ) != 0 ) _order[i] = (byte)reader.Bits( 4 );
			Scan();
		}
		Update( reader, _runs, Vp6Tables.RunsChance );
		for ( int i = 0; i < _ac.Length; i++ )
		{
			if ( reader.Bit( Vp6Tables.AcChance[i] ) != 0 ) _ac[i] = last[i % 11] = reader.Model();
			else if ( key ) _ac[i] = last[i % 11];
		}

		for ( int color = 0; color < 2; color++ )
			for ( int context = 0; context < 3; context++ )
				for ( int i = 0; i < 5; i++ )
				{
					int at = (context * 5 + i) * 2;
					int model = (_dc[color * 11 + i] * Vp6Tables.DcContext[at] + 128 >> 8) + Vp6Tables.DcContext[at + 1];
					_dcContext[(color * 3 + context) * 5 + i] = (byte)Math.Clamp( model, 1, 255 );
				}
	}
}
