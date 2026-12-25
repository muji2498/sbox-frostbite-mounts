using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A level's light as it changes: its weather as its logic plays it, and its interiors' as the camera goes into them.
/// </summary>
public sealed class FrostbiteWeather : Component
{
	[Property] public string Mount { get; set; }

	/// <summary>The level: "{mount}:{level}".</summary>
	[Property] public string Key { get; set; }

	// Looks aren't serialised, so a copy of the level scene finds them by its key.
	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (LevelEnvironment Own, IReadOnlyList<LevelInterior> Interiors)> Known = new();

	internal static void Register( string key, LevelReader level ) => Known[key] = (level.Environment, level.Interiors.ToList());

	// A look laid over the level's, as far as Weight says.
	sealed class Layer
	{
		public bool Indoors;
		public IReadOnlySet<string> Has;
		public Func<float> Weight;
		public FrostbiteLevelLoader.Look Look;
		public Material Sky;
		public ColorGrading Grade;
		public float[] Display;
	}

	// How far, in meters, the camera is from a shape, 0 inside it.
	sealed record Area( Func<Vector3, float> Distance, float Fade );

	FrostbiteLogic _logic;
	DirectionalLight _sun;
	SkyBox2D _sky;
	Fog _fog;
	Tonemapping _tonemap;
	ColorGrading _grade;
	Material _clearSky;
	float[] _clearDisplay, _display;
	Texture _displayLookup;
	FrostbiteLevelLoader.Look _clear;
	readonly List<Layer> _layers = new();
	float[] _last;
	bool _started;
	Vector3 _camera;

	/// <summary>
	/// The sun's light and the ambient light outside, wherever the camera is: an interior puts them out only for who's in it.
	/// Null before any is laid over the level's.
	/// </summary>
	public (Color Sun, Color Ambient)? Outside { get; private set; }

	// On the first frame, when the level's logic has started.
	void Start()
	{
		_started = true;
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FrostbiteGameMount mount || Key is null || !Known.TryGetValue( Key, out var level ) ) return;
		_logic = Components.Get<FrostbiteLogic>();
		_sun = Components.GetAll<DirectionalLight>( FindMode.EverythingInDescendants ).FirstOrDefault();
		_sky = Components.GetAll<SkyBox2D>( FindMode.EverythingInDescendants ).FirstOrDefault();
		_fog = Components.GetAll<Fog>( FindMode.EverythingInDescendants ).FirstOrDefault();
		_tonemap = Components.GetAll<Tonemapping>( FindMode.EverythingInDescendants ).FirstOrDefault();
		_grade = Components.GetAll<ColorGrading>( FindMode.EverythingInDescendants ).FirstOrDefault();
		_clearSky = _sky?.SkyMaterial;
		_clear = new FrostbiteLevelLoader.Look( _sun?.LightColor ?? Color.White, _sun?.SkyColor ?? Color.Black,
			_fog?.DistanceRange ?? Vector2.Zero, _fog?.FalloffExponent ?? 1, _fog?.Color ?? Color.White, _fog?.MaximumOpacity ?? 1,
			_tonemap?.ExposureCompensation ?? 0, _tonemap?.MinimumExposure ?? 0, _tonemap?.MaximumExposure ?? 0 );

		foreach ( var interior in level.Interiors )
		{
			var areas = interior.Areas.SelectMany( a => a.Shapes.Select( s => new Area( DistanceTo( s ), a.Fade ) ) ).ToList();
			Add( mount, level.Own, interior.Environment, interior.Look, () => areas.Max( a => WeightAt( a, _camera ) ), true );
		}
		foreach ( var fade in _logic?.Fades ?? Array.Empty<LevelFade>() )
			Add( mount, level.Own, fade.Environment, fade.Look, () => _logic.IsValid() ? _logic.WeightOf( fade ) : 0 );
	}

	void Add( FrostbiteGameMount mount, LevelEnvironment own, string environment, LevelEnvironment look, Func<float> weight, bool indoors = false )
	{
		var name = environment?[(environment.LastIndexOf( '/' ) + 1)..].ToLowerInvariant() ?? "weather";
		var layer = new Layer
		{
			Indoors = indoors,
			Has = look.Overlaid,
			Weight = weight,
			Look = FrostbiteLevelLoader.LookOf( look, FrostbiteSkyLight.Of( mount, look ) ),
			Sky = look.Overlaid.Contains( "SkyComponentData" ) ? FrostbiteSkyLoader.Build( mount, look, $"{Key}/{name}_sky" ) : null,
		};
		// A room's least exposure goes by the light the game worked out for it beforehand. Probes can let more into it, which
		// that would burn out, so metering may go as low as it does outside.
		if ( indoors ) layer.Look = layer.Look with { MinExposure = MathF.Min( layer.Look.MinExposure, _clear.MinExposure ) };
		if ( look.Overlaid.Contains( "ColorCorrectionComponentData" ) )
		{
			if ( _tonemap?.CurveMaterial is not null ) AddDisplay( mount, own, look, layer );
			else if ( _grade is not null && FrostbiteColorGradeLoader.Build( mount, look, $"{Key}/{name}_colorgrade" ) is { } lut )
			{
				layer.Grade = _grade.GameObject.Components.Create<ColorGrading>();
				layer.Grade.Flags |= ComponentFlags.NotSaved;
				layer.Grade.GradingMethod = ColorGrading.GradingType.LUT;
				layer.Grade.LookupTexture = lut;
				layer.Grade.BlendFactor = 0;
			}
		}
		_layers.Add( layer );
	}

	// The engine mixes its grades as it bakes them, so the level's lookup is one of its own here, written as they mix.
	void AddDisplay( FrostbiteGameMount mount, LevelEnvironment own, LevelEnvironment look, Layer layer )
	{
		if ( !look.MapsLightToDisplay || look.GradesAs( own ) ) return;
		layer.Display = DisplayGrade.Bake( mount.Database, look );
		if ( _displayLookup is not null ) return;
		_clearDisplay = DisplayGrade.Bake( mount.Database, own );
		_display = new float[_clearDisplay.Length];
		var material = FrostbiteDisplayGradeLoader.Build( _clearDisplay, $"{Key}/displaygrade" );
		_displayLookup = material.GetTexture( FrostbiteDisplayGradeLoader.Lookup );
		_tonemap.CurveMaterial = material;
	}

	static float WeightAt( Area area, Vector3 at )
	{
		float distance = area.Distance( at );
		return distance <= 0 ? 1 : area.Fade <= 0 ? 0 : MathF.Max( 1 - distance / area.Fade, 0 );
	}

	static Func<Vector3, float> DistanceTo( LevelShape shape )
	{
		if ( shape.Points is { } points )
		{
			var outline = points.Select( p => FrostbiteModelLoader.ConvertPosition( p ) ).ToArray();
			float floor = outline.Min( p => p.z ), top = outline.Max( p => p.z ) + shape.Height * FrostbiteModelLoader.Scale;
			return at =>
			{
				float up = MathF.Max( MathF.Max( floor - at.z, at.z - top ), 0 );
				float out2 = float.MaxValue;
				bool inside = false;
				for ( int i = 0, j = outline.Length - 1; i < outline.Length; j = i++ )
				{
					Vector2 a = outline[j], b = outline[i], p = at;
					if ( a.y > p.y != b.y > p.y && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x ) inside = !inside;
					var along = b - a;
					float t = Math.Clamp( Vector2.Dot( p - a, along ) / MathF.Max( along.LengthSquared, 1e-6f ), 0, 1 );
					out2 = MathF.Min( out2, (a + along * t - p).LengthSquared );
				}
				return MathF.Sqrt( (inside ? 0 : out2) + up * up ) / FrostbiteModelLoader.Scale;
			};
		}
		var place = FrostbiteLevelLoader.ToTransform( shape.World );
		if ( shape.Radius > 0 )
		{
			float radius = shape.Radius * MathF.Max( place.Scale.x, MathF.Max( place.Scale.y, place.Scale.z ) ) * FrostbiteModelLoader.Scale;
			return at => ((at - place.Position).Length - radius) / FrostbiteModelLoader.Scale;
		}
		// Local X/Y/Z are Frostbite's forward/right/up.
		var half = new Vector3( shape.Extents.z * place.Scale.x, shape.Extents.x * place.Scale.y, shape.Extents.y * place.Scale.z ) * FrostbiteModelLoader.Scale;
		var turn = place.Rotation.Inverse;
		return at =>
		{
			var local = turn * (at - place.Position);
			var past = new Vector3( MathF.Max( MathF.Abs( local.x ) - half.x, 0 ), MathF.Max( MathF.Abs( local.y ) - half.y, 0 ), MathF.Max( MathF.Abs( local.z ) - half.z, 0 ) );
			return past.Length / FrostbiteModelLoader.Scale;
		};
	}

	protected override void OnDestroy()
	{
		foreach ( var layer in _layers ) if ( layer.Grade.IsValid() ) layer.Grade.Destroy();
		_layers.Clear();
		_displayLookup?.Dispose();
		_displayLookup = null;
	}

	protected override void OnUpdate()
	{
		if ( !_started ) Start();
		if ( _layers.Count == 0 ) return;
		if ( Scene.Camera.IsValid() ) _camera = WorldTransform.PointToLocal( Scene.Camera.WorldPosition );
		var weights = new float[_layers.Count];
		for ( int i = 0; i < weights.Length; i++ ) weights[i] = Math.Clamp( _layers[i].Weight(), 0f, 1f );
		if ( _last is not null && weights.AsSpan().SequenceEqual( _last ) ) return;
		Apply( weights );
		_last = weights;
	}

	void Apply( float[] weights )
	{
		var look = _clear;
		var (sun, ambient) = (look.Sun, look.Ambient);
		var sky = _clearSky;
		float graded = 0;
		for ( int i = 0; i < _layers.Count; i++ )
		{
			var layer = _layers[i];
			var (target, has) = (layer.Look, layer.Has);
			float w = weights[i];
			if ( !layer.Indoors )
			{
				if ( has.Contains( "OutdoorLightComponentData" ) ) sun = Color.Lerp( sun, target.Sun, w );
				if ( has.Contains( "OutdoorLightComponentData" ) || has.Contains( "EnlightenComponentData" ) ) ambient = Color.Lerp( ambient, target.Ambient, w );
			}
			var to = look with
			{
				Sun = has.Contains( "OutdoorLightComponentData" ) ? target.Sun : look.Sun,
				Ambient = has.Contains( "OutdoorLightComponentData" ) || has.Contains( "EnlightenComponentData" ) ? target.Ambient : look.Ambient,
				FogRange = has.Contains( "FogComponentData" ) ? target.FogRange : look.FogRange,
				FogFalloff = has.Contains( "FogComponentData" ) ? target.FogFalloff : look.FogFalloff,
				FogColor = has.Contains( "FogComponentData" ) ? target.FogColor : look.FogColor,
				FogOpacity = has.Contains( "FogComponentData" ) ? target.FogOpacity : look.FogOpacity,
				Exposure = has.Contains( "TonemapComponentData" ) ? target.Exposure : look.Exposure,
				MinExposure = has.Contains( "TonemapComponentData" ) ? target.MinExposure : look.MinExposure,
				MaxExposure = has.Contains( "TonemapComponentData" ) ? target.MaxExposure : look.MaxExposure,
			};
			look = FrostbiteLevelLoader.Look.Lerp( look, to, w );
			if ( layer.Sky is not null && w >= 0.5f ) sky = layer.Sky;
			if ( layer.Grade.IsValid() ) { layer.Grade.BlendFactor = w; graded = MathF.Max( graded, w ); }
		}

		Outside = (sun, ambient);
		if ( _sun.IsValid() ) { _sun.LightColor = look.Sun; _sun.SkyColor = look.Ambient; }
		if ( _fog.IsValid() )
		{
			_fog.DistanceRange = look.FogRange;
			_fog.FalloffExponent = look.FogFalloff;
			_fog.MaxDistance = look.FogRange.y;
			_fog.Color = look.FogColor;
			_fog.MaximumOpacity = look.FogOpacity;
		}
		if ( _tonemap.IsValid() )
		{
			_tonemap.ExposureCompensation = look.Exposure;
			_tonemap.MinimumExposure = look.MinExposure;
			_tonemap.MaximumExposure = look.MaxExposure;
		}
		if ( _grade.IsValid() ) _grade.BlendFactor = 1 - graded;
		if ( _sky.IsValid() && sky is not null && _sky.SkyMaterial != sky ) _sky.SkyMaterial = sky;
		MixDisplay( weights );
	}

	void MixDisplay( float[] weights )
	{
		if ( _displayLookup is not { IsValid: true } ) return;
		bool changed = false;
		for ( int i = 0; i < weights.Length; i++ ) changed |= _layers[i].Display is not null && weights[i] != (_last?[i] ?? 0);
		if ( !changed ) return;
		_clearDisplay.CopyTo( _display, 0 );
		for ( int i = 0; i < weights.Length; i++ )
		{
			if ( _layers[i].Display is not { } over || weights[i] <= 0 ) continue;
			for ( int k = 0; k < _display.Length; k++ ) _display[k] += (over[k] - _display[k]) * weights[i];
		}
		_displayLookup.Update( FrostbiteDisplayGradeLoader.Strip( _display ) );
	}
}
