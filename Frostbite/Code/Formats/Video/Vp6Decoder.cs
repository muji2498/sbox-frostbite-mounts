using System;

namespace Frostbite.Video;

/// <summary>
/// Decodes On2 VP6 video without alpha: frames of macroblocks predicted from the last frame or the last golden one, their
/// differences cosine transformed and entropy coded. Frames are decoded in order. Only the simple profile is read, whose
/// frames send no filters: what they predict is neither deblocked nor sharpened.
/// </summary>
public sealed partial class Vp6Decoder
{
	/// <summary>
	/// A frame's planes, row by row as coded, the colour ones half as wide and high.
	/// </summary>
	public sealed record Frame( int Width, int Height, byte[] Y, byte[] U, byte[] V )
	{
		internal byte[] Plane( int i ) => i switch { 0 => Y, 1 => U, _ => V };
	}

	// How a macroblock is predicted, in the order the format numbers them.
	enum Mode { Still, Intra, Delta, Near, Nearer, GoldenStill, GoldenDelta, Four, GoldenNear, GoldenNearer }
	const int Modes = 10;

	// What a block was predicted from.
	enum Source { None = -1, Current, Previous, Golden }

	static Source SourceOf( Mode mode ) => mode switch
	{
		Mode.Intra => Source.Current,
		Mode.GoldenStill or Mode.GoldenDelta or Mode.GoldenNear or Mode.GoldenNearer => Source.Golden,
		_ => Source.Previous,
	};

	struct Neighbour
	{
		public Source Source;
		public int Dc;
		public bool HasDc;
	}

	struct Vector
	{
		public int X, Y;
		public readonly bool IsZero => X == 0 && Y == 0;
		public readonly bool Is( Vector other ) => X == other.X && Y == other.Y;
	}

	Frame _previous, _golden, _frame, _spare;
	int _columns, _rows, _quantizer;

	const int Version = 7;

	Neighbour[] _above = Array.Empty<Neighbour>();
	readonly Neighbour[] _left = new Neighbour[4];
	readonly int[,] _lastDc = new int[3, 3];
	Mode[] _modeOf = Array.Empty<Mode>();
	Vector[] _vectorOf = Array.Empty<Vector>();
	readonly Vector[] _vectors = new Vector[6], _candidates = new Vector[2];
	int _candidateAt;
	readonly int[] _block = new int[64];

	public int Width => _columns * 16;
	public int Height => _rows * 16;

	/// <summary>
	/// Decodes the next frame. Its planes may be written over once the one after it is decoded.
	/// </summary>
	public Frame Decode( byte[] data, int at, int length )
	{
		// An empty frame repeats the last.
		if ( length < 4 && _previous is not null ) return _previous;
		int end = at + length, start = at + 1;
		bool key = (data[at] & 0x80) == 0;
		_quantizer = data[at] >> 1 & 63;
		if ( key )
		{
			int format = data[start++], version = format >> 3, profile = format >> 1 & 3;
			if ( version != Version || profile != 0 ) throw new NotSupportedException( $"VP6 version {version} profile {profile}" );
			if ( (format & 1) != 0 ) throw new NotSupportedException( "interlaced VP6" );
		}
		else if ( _previous is null ) throw new NotSupportedException( "VP6 without a key frame" );
		int coefficients = at + (data[start] << 8 | data[start + 1]);
		start += 2;
		if ( key )
		{
			// Its size in macroblocks, then the size to show it at.
			Resize( data[start + 1], data[start] );
			start += 4;
		}

		var header = new Vp6Reader( data, start, end );
		bool golden = key || header.Flag();
		if ( key ) header.Bits( 2 );
		bool huffman = header.Flag();

		if ( key ) ResetModels();
		else
		{
			ReadModes( header );
			ReadVectorModels( header );
		}
		ReadCoefficientModels( header, key );

		_frame = _spare ?? new( Width, Height, new byte[Width * Height], new byte[Width * Height / 4], new byte[Width * Height / 4] );
		if ( huffman )
		{
			MakeCodes();
			DecodeBlocks( header, null, new BitReader( data, coefficients, end ), key );
		}
		else DecodeBlocks( header, new Vp6Reader( data, coefficients, end ), null, key );

		// What nothing is predicted from any more is decoded into next.
		_spare = ReferenceEquals( _previous, _golden ) ? null : _previous;
		_previous = _frame;
		if ( golden )
		{
			_spare ??= _golden;
			_golden = _frame;
		}
		return _frame;
	}

	void Resize( int columns, int rows )
	{
		if ( columns == 0 || rows == 0 ) throw new NotSupportedException( "VP6 without a size" );
		if ( columns == _columns && rows == _rows ) return;
		(_columns, _rows) = (columns, rows);
		_previous = _golden = _spare = null;
		// Two blocks of luma a macroblock, then one of each colour.
		_above = new Neighbour[columns * 4];
		_modeOf = new Mode[columns * rows];
		_vectorOf = new Vector[columns * rows];
	}

	void DecodeBlocks( Vp6Reader header, Vp6Reader coefficients, BitReader codes, bool key )
	{
		Array.Clear( _lastDc );
		_lastDc[1, 0] = _lastDc[2, 0] = 128;
		Array.Fill( _above, new Neighbour { Source = Source.None } );
		var mode = Mode.Still;
		for ( int row = 0; row < _rows; row++ )
		{
			Array.Fill( _left, new Neighbour { Source = Source.None } );
			for ( int column = 0; column < _columns; column++ )
			{
				mode = key ? Mode.Intra : ReadMode( header, row, column, mode );
				_modeOf[row * _columns + column] = mode;
				var source = SourceOf( mode );
				for ( int b = 0; b < 6; b++ )
				{
					bool luma = b < 4;
					int plane = luma ? 0 : b - 3;
					ref var left = ref _left[luma ? b >> 1 : b - 2];
					ref var above = ref _above[luma ? column * 2 + (b & 1) : _columns * (b - 2) + column];
					if ( codes is null ) ReadBlock( coefficients, plane, ref left, ref above );
					else ReadBlock( codes, plane );
					PredictDc( plane, source, ref left, ref above );

					int width = luma ? Width : Width / 2, height = luma ? Height : Height / 2;
					int x = luma ? column * 16 + (b & 1) * 8 : column * 8, y = luma ? row * 16 + (b >> 1) * 8 : row * 8;
					var to = _frame.Plane( plane );
					if ( mode != Mode.Intra ) Predict( b, (source == Source.Golden ? _golden : _previous).Plane( plane ), to, width, height, x, y );
					Vp6Transform.Add( _block, to, y * width + x, width, mode == Mode.Intra );
				}
			}
		}
	}

	// A block's coefficients into _block.
	void ReadBlock( Vp6Reader reader, int plane, ref Neighbour left, ref Neighbour above )
	{
		Array.Clear( _block );
		int step = Vp6Tables.AcStep[_quantizer] << 2, color = plane == 0 ? 0 : 1;
		int context = (left.HasDc ? 1 : 0) + (above.HasDc ? 1 : 0);
		byte[] models = _dcContext, sizes = _dc;
		int model = (color * 3 + context) * 5, size = color * 11;
		// The last thing read: a run of zeros, a one or something larger.
		int kind = 1, at = 0;
		while ( true )
		{
			int run = 1;
			if ( at > 1 && kind == 0 || reader.Bit( models[model] ) != 0 )
			{
				int value = 1;
				kind = 1;
				if ( reader.Bit( models[model + 2] ) != 0 )
				{
					kind = 2;
					if ( reader.Bit( models[model + 3] ) != 0 )
					{
						int large = reader.Tree( Vp6Tables.CoefficientTree, sizes, size );
						value = Vp6Tables.LargeBias[large + 5];
						for ( int i = Vp6Tables.LargeBits[large]; i >= 0; i-- ) value += reader.Bit( Vp6Tables.LargeModels[large * 11 + i] ) << i;
					}
					else value = reader.Bit( models[model + 4] ) != 0 ? 3 + reader.Bit( sizes[size + 5] ) : 2;
				}
				if ( reader.Flag() ) value = -value;
				_block[Vp6Tables.ZigZag[_scan[at]]] = at == 0 ? value : value * step;
			}
			else
			{
				kind = 0;
				if ( at > 0 )
				{
					if ( reader.Bit( models[model + 1] ) == 0 ) break;
					int runs = at >= 6 ? 14 : 0;
					run = reader.Tree( Vp6Tables.RunTree, _runs, runs );
					if ( run == 0 )
					{
						run = 9;
						for ( int i = 0; i < 6; i++ ) run += reader.Bit( _runs[runs + 8 + i] ) << i;
					}
				}
			}
			at += run;
			if ( at >= 64 ) break;
			models = sizes = _ac;
			model = size = ((kind * 2 + color) * 6 + Vp6Tables.Groups[at]) * 11;
		}
		left.HasDc = above.HasDc = _block[0] != 0;
	}

	// The DC coefficient is sent as its difference from those beside and above that were predicted from the same frame.
	void PredictDc( int plane, Source source, ref Neighbour left, ref Neighbour above )
	{
		bool beside = left.Source == source, over = above.Source == source;
		int dc = beside && over ? (left.Dc + above.Dc) / 2 : beside ? left.Dc : over ? above.Dc : _lastDc[plane, (int)source];
		dc += _block[0];
		_lastDc[plane, (int)source] = left.Dc = above.Dc = dc;
		left.Source = above.Source = source;
		_block[0] = dc * (Vp6Tables.DcStep[_quantizer] << 2);
	}

	// A macroblock's mode, and its blocks' vectors into _vectors.
	Mode ReadMode( Vp6Reader reader, int row, int column, Mode last )
	{
		int context = FindCandidates( row, column, Source.Previous ), at = row * _columns + column;
		int models = (context * Modes + (int)last) * Modes;
		var mode = reader.Bit( _modeModels[models] ) != 0 ? last : (Mode)reader.Tree( Vp6Tables.ModeTree, _modeModels, models );
		if ( mode == Mode.Four )
		{
			Span<int> kinds = stackalloc int[4];
			for ( int b = 0; b < 4; b++ ) kinds[b] = reader.Bits( 2 );
			int x = 0, y = 0;
			for ( int b = 0; b < 4; b++ )
			{
				_vectors[b] = kinds[b] switch { 0 => default, 1 => ReadVector( reader ), 2 => _candidates[0], _ => _candidates[1] };
				x += _vectors[b].X;
				y += _vectors[b].Y;
			}
			_vectorOf[at] = _vectors[3];
			_vectors[4] = _vectors[5] = new Vector { X = Quarter( x ), Y = Quarter( y ) };
			return mode;
		}
		if ( mode is Mode.GoldenDelta or Mode.GoldenNear or Mode.GoldenNearer ) FindCandidates( row, column, Source.Golden );
		var vector = mode switch
		{
			Mode.Delta or Mode.GoldenDelta => ReadVector( reader ),
			Mode.Near or Mode.GoldenNear => _candidates[0],
			Mode.Nearer or Mode.GoldenNearer => _candidates[1],
			_ => default,
		};
		_vectorOf[at] = vector;
		Array.Fill( _vectors, vector );
		return mode;

		// Rounded to the nearest, halves away from zero.
		static int Quarter( int sum ) => sum > 0 ? sum + 2 >> 2 : sum + 1 >> 2;
	}

	// The two nearest different vectors of macroblocks predicted from the same frame. Gives the mode models' context.
	int FindCandidates( int row, int column, Source source )
	{
		int found = 0;
		_candidates[0] = _candidates[1] = default;
		for ( int i = 0; i < Vp6Tables.Near.Length / 2; i++ )
		{
			int x = column + Vp6Tables.Near[i * 2], y = row + Vp6Tables.Near[i * 2 + 1];
			if ( x < 0 || x >= _columns || y < 0 || y >= _rows ) continue;
			int at = y * _columns + x;
			var vector = _vectorOf[at];
			if ( SourceOf( _modeOf[at] ) != source || vector.IsZero || vector.Is( _candidates[0] ) ) continue;
			_candidates[found++] = vector;
			if ( found == 2 ) return 0;
			_candidateAt = i;
		}
		return found + 1;
	}

	// A vector sent as its difference from the nearest one, if that's a direct neighbour's.
	Vector ReadVector( Vp6Reader reader )
	{
		var vector = _candidateAt < 2 ? _candidates[0] : default;
		vector.X += ReadStep( reader, 0 );
		vector.Y += ReadStep( reader, 1 );
		return vector;
	}

	int ReadStep( Vp6Reader reader, int axis )
	{
		int step = 0;
		if ( reader.Bit( _vectorKind[axis] ) != 0 )
		{
			int models = axis * 8;
			for ( int i = 0; i < 3; i++ ) step |= reader.Bit( _vectorLarge[models + i] ) << i;
			for ( int i = 7; i > 3; i-- ) step |= reader.Bit( _vectorLarge[models + i] ) << i;
			// Without a higher bit the fourth is set: a smaller step is sent the short way.
			step |= (step & 0xF0) != 0 ? reader.Bit( _vectorLarge[models + 3] ) << 3 : 8;
		}
		else step = reader.Tree( Vp6Tables.VectorTree, _vectorSmall, axis * 7 );
		return step != 0 && reader.Bit( _vectorSign[axis] ) != 0 ? -step : step;
	}
}
