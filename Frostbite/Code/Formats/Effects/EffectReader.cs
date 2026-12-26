using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Effects;

// Inside the namespace so these win over s&box's global vector types.

public enum EmitterShape { Point, Box, Sphere, Camera }

public sealed class EmitterInfo
{
	public const int CurveSamples = 8;

	public string Name { get; init; }
	public Matrix Local { get; init; } = Matrix.Identity;
	public float StartDelay { get; set; }

	// Beyond this the effect isn't drawn (0: no limit).
	public float CullDistance { get; set; }

	public int MaxCount { get; set; } = 100;
	public bool Repeat { get; set; } = true;
	public float TimeScale { get; set; } = 1;
	public bool Emissive { get; set; }

	public float Lifetime { get; set; } = 1;
	public float LifetimeRandom { get; set; }
	public float SpawnRate { get; set; }

	public EmitterShape Shape { get; set; }
	public Vector3 ShapeSize { get; set; }
	public float CameraForward { get; set; }
	// A sphere's hollow middle, and its spawns moving straight out from it (only up, when its band is the upper half).
	public float ShapeInner { get; set; }
	public bool DirectionFromShape { get; set; }
	public bool UpperHalf { get; set; }

	public Vector3 DirectionMin { get; set; } = new Vector3( 0, 1, 0 );
	public Vector3 DirectionMax { get; set; } = new Vector3( 0, 1, 0 );
	public float SpeedMin { get; set; }
	public float SpeedMax { get; set; }

	public float SizeMin { get; set; } = 1;
	public float SizeMax { get; set; } = 1;
	public float[] SizeOverLife { get; set; }
	public float[] AlphaOverLife { get; set; }
	// The sprite's alpha through its levels over life: saturate((a - min) / ((max - min) * scale)). Null: as stored.
	public float[] AlphaLevelMin { get; set; }
	public float[] AlphaLevelMax { get; set; }
	public float[] AlphaLevelScale { get; set; }

	// Linear HDR colour.
	public Vector3 Color { get; set; } = Vector3.One;
	public Vector3[] ColorOverLife { get; set; }
	public float BrightnessMin { get; set; } = 1;
	public float BrightnessMax { get; set; } = 1;

	public float Gravity { get; set; }
	public float Drag { get; set; }
	public float WindMultiplier { get; set; }
	public Vector3 Force { get; set; }
	public float RotationSpeed { get; set; }

	public string Texture { get; set; }
	public int FrameMin { get; set; }
	public int FrameMax { get; set; }

	public override string ToString() =>
		$"{Name}: {Shape} {ShapeSize} rate {SpawnRate} max {MaxCount} life {Lifetime} speed {SpeedMin}-{SpeedMax} size {SizeMin}-{SizeMax} colour {Color} x{BrightnessMin}-{BrightnessMax} gravity {Gravity} drag {Drag} wind {WindMultiplier} {Texture} frames {FrameMin}-{FrameMax}";
}

public sealed class EffectLight
{
	public Matrix Local { get; init; } = Matrix.Identity;
	public Vector3 Color { get; init; }
	public float Radius { get; init; }
	public float StartDelay { get; init; }
	public float Lifetime { get; init; }
	public bool Looping { get; init; }
	public Vector4 IntensityCurve { get; init; } = new( 0, 0, 0, 1 );
	public float IntensityMin { get; init; }
	public float IntensityMax { get; init; } = 1;
	public float RandomMin { get; init; } = 1;
	public float RandomMax { get; init; } = 1;
	public float CullDistance { get; init; }

	public float At( float time )
	{
		float t = Lifetime > 0 ? (Looping ? time % Lifetime : MathF.Min( time, Lifetime )) / Lifetime : 0;
		var c = IntensityCurve;
		return Math.Clamp( ((c.x * t + c.y) * t + c.z) * t + c.w, IntensityMin, IntensityMax );
	}
}

/// <summary>
/// Reads an effect blueprint's emitters.
/// </summary>
public static class EffectReader
{
	public static List<EmitterInfo> Read( AssetDatabase db, string effect ) => Read( db, effect, null );

	public static List<EmitterInfo> Read( AssetDatabase db, string effect, List<EffectLight> lights )
	{
		var result = new List<EmitterInfo>();
		var part = db.GetPartition( effect );
		if ( part?.Root is null ) return result;
		var entity = Deref( part.Root["Object"] );
		if ( entity is null ) return result;
		float cull = Quality( entity["CullDistance"] );
		Collect( db, entity, Matrix.Identity, cull, result, lights, 0 );
		return result;
	}

	static void Collect( AssetDatabase db, EbxObject entity, Matrix parent, float cull, List<EmitterInfo> result, List<EffectLight> lights, int depth )
	{
		if ( depth > 4 ) return;
		foreach ( var c in entity.GetArray( "Components" ).Select( Deref ) )
		{
			if ( c is null ) continue;
			var local = (c.GetObject( "Transform" ) is { } t ? ToMatrix( t ) : Matrix.Identity) * parent;
			if ( c.Type == "EmitterEntityData" )
			{
				if ( c["Enable"] is EbxObject enable && enable.Get( "Ultra", true ) == false ) continue;
				if ( c["Emitter"] is not EbxPointer { External: { } x } || db.ResolveFileGuid( x.FileGuid, "" ) is not { } name ) continue;
				try
				{
					if ( ReadEmitter( db, name, local ) is { } info )
					{
						info.StartDelay = c.Get( "StartDelay", 0f );
						float own = Quality( c["CullDistance"] );
						info.CullDistance = own > 0 ? own : cull;
						result.Add( info );
					}
				}
				catch { }
			}
			else if ( c.Type == "LightEffectEntityData" )
			{
				if ( lights is null || c["Enable"] is EbxObject enable && enable.Get( "Ultra", true ) == false ) continue;
				if ( Deref( c["Light"] ) is not { Type: "PointLightEntityData" } light ) continue;
				var at = (light.GetObject( "Transform" ) is { } lt ? ToMatrix( lt ) : Matrix.Identity) * local;
				var curve = c.GetObject( "IntensityCurve" );
				float own = Quality( c["CullDistance"] );
				lights.Add( new EffectLight
				{
					Local = at,
					Color = Vec3( light.GetObject( "Color" ), Vector3.One ) * light.Get( "Intensity", 1f ),
					Radius = light.Get( "Radius", 1f ),
					StartDelay = c.Get( "StartDelay", 0f ),
					Lifetime = c.Get( "Lifetime", 0f ),
					Looping = c.Get( "Looping", true ),
					IntensityCurve = curve is null ? new Vector4( 0, 0, 0, 1 ) : new Vector4( curve.Get( "x", 0f ), curve.Get( "y", 0f ), curve.Get( "z", 0f ), curve.Get( "w", 1f ) ),
					IntensityMin = c.Get( "IntensityMin", 0f ),
					IntensityMax = c.Get( "IntensityMax", 1f ),
					RandomMin = c.Get( "RandomIntensityMin", 1f ),
					RandomMax = c.Get( "RandomIntensityMax", 1f ),
					CullDistance = own > 0 ? own : cull,
				} );
			}
			else Collect( db, c, local, cull, result, lights, depth + 1 );
		}
	}

	static EmitterInfo ReadEmitter( AssetDatabase db, string name, Matrix local )
	{
		var document = db.GetPartition( name )?.Root;
		if ( document is null ) return null;
		var template = Deref( document["TemplateDataUltra"] ) ?? Deref( document["TemplateDataHigh"] ) ?? Deref( document["TemplateData"] );
		if ( template is null ) return null;
		if ( template["Mesh"] is EbxPointer { External: not null } ) return null; // mesh particles: not drawn

		var info = new EmitterInfo
		{
			Name = name,
			Local = local,
			MaxCount = Math.Max( 1, Convert.ToInt32( template["MaxCount"] ?? 100 ) ),
			TimeScale = template.Get( "TimeScale", 1f ) is > 0 and var ts ? ts : 1,
			Emissive = template.Get( "Emissive", false ),
			Repeat = template.Get( "RepeatParticleSpawning", true ) || db.Conventions.EndlessEmitters && template.Get( "Lifetime", 0f ) == 0,
		};
		float far = template.Get( "CullFadeFarDistance", 0f ) + template.Get( "CullFadeFarRange", 0f );
		if ( far > 0 ) info.CullDistance = far;

		bool directionRead = false;
		for ( var p = Deref( template["RootProcessor"] ); p is not null; p = Deref( p["NextProcessor"] ) )
		{
			var pre = Deref( p["Pre"] );
			switch ( p.Type )
			{
				case "UpdateAgeData":
					info.Lifetime = Math.Max( 0.05f, p.Get( "Lifetime", 1f ) );
					info.LifetimeRandom = Math.Clamp( p.Get( "RandomLifetimeScale", 0f ), 0, 1 );
					break;
				case "SpawnRateData":
					info.SpawnRate = p.Get( "SpawnRate", 0f ) * Average( pre );
					break;
				case "SpawnPositionData":
					ReadShape( info, pre, db.Conventions.SuperSphereSpawn );
					break;
				case "SpawnDirectionData" when pre?.Type == "RandomXYZEvaluatorData":
					directionRead = true;
					info.DirectionMin = new Vector3( pre.Get( "MinX", 0f ), pre.Get( "MinY", 0f ), pre.Get( "MinZ", 0f ) );
					info.DirectionMax = new Vector3( pre.Get( "MaxX", 0f ), pre.Get( "MaxY", 0f ), pre.Get( "MaxZ", 0f ) );
					break;
				case "SpawnSpeedData":
					{
						var (lo, hi) = Range( pre );
						float speed = p.Get( "Speed", 0f );
						(info.SpeedMin, info.SpeedMax) = (speed * lo, speed * hi);
						break;
					}
				case "SpawnSizeData":
					{
						var (lo, hi) = Range( pre );
						float size = p.Get( "Size", 1f );
						(info.SizeMin, info.SizeMax) = (size * lo, size * hi);
						break;
					}
				case "UpdateSizeData" when pre is not null:
					info.SizeOverLife = Curve( pre );
					break;
				case "UpdateTransparencyData" when pre is not null:
					info.AlphaOverLife = Curve( pre );
					break;
				case "UpdateAlphaLevelMinData" when pre is not null && db.Conventions.ParticleAlphaLevels:
					info.AlphaLevelMin = Curve( pre );
					break;
				case "UpdateAlphaLevelMaxData" when pre is not null && db.Conventions.ParticleAlphaLevels:
					info.AlphaLevelMax = Curve( pre );
					break;
				case "UpdateAlphaLevelScaleData" when pre is not null && db.Conventions.ParticleAlphaLevels:
					info.AlphaLevelScale = Curve( pre );
					break;
				case "UpdateColorData":
					ReadColor( info, p, pre );
					break;
				case "SpawnColorRandomData":
					{
						float a = Vec3( p.GetObject( "Color0" ), Vector3.One ).x, b = Vec3( p.GetObject( "Color1" ), Vector3.One ).x;
						(info.BrightnessMin, info.BrightnessMax) = (MathF.Min( a, b ), MathF.Max( a, b ));
						break;
					}
				case "GravityData":
					info.Gravity = p.Get( "Gravity", 0f );
					break;
				case "AirResistanceData":
					info.Drag = p.Get( "DragFactor", 0f ) * Average( pre );
					break;
				case "WorldWindData":
					info.WindMultiplier = p.Get( "WindMultiplier", 0f );
					break;
				case "LocalForceData":
					info.Force = Vec3( p.GetObject( "LocalForce" ), Vector3.Zero );
					break;
				case "SpawnRotationSpeedData":
					{
						var (lo, hi) = Range( pre );
						info.RotationSpeed = p.Get( "RotationSpeed", 0f ) * MathF.Max( MathF.Abs( lo ), MathF.Abs( hi ) );
						break;
					}
				case "UpdateTextureCoordsData" when p["BaseTexture"] is EbxPointer { External: { } texture }:
					info.Texture = db.ResolveFileGuid( texture.FileGuid, "" );
					break;
				case "SpawnAnimationFrameData":
					{
						var (lo, hi) = Range( pre );
						// AnimationFrame may be stored as an integer rather than a float.
						float frame = db.Conventions.RandomSpawnFrames && p["AnimationFrame"] is { } f and not Array ? Convert.ToSingle( f ) : p.Get( "AnimationFrame", 0f );
						(info.FrameMin, info.FrameMax) = ((int)MathF.Max( 0, frame * lo ), (int)MathF.Max( 0, frame * hi ));
						break;
					}
			}
		}
		if ( directionRead ) info.DirectionFromShape = false;
		return info.SpawnRate > 0 && info.Texture is not null ? info : null;
	}

	static void ReadColor( EmitterInfo info, EbxObject p, EbxObject pre )
	{
		var color = Vec3( p.GetObject( "Color" ), Vector3.One );
		if ( pre is null ) { info.Color = color; return; }
		var samples = new Vector3[EmitterInfo.CurveSamples];
		for ( int i = 0; i < samples.Length; i++ )
		{
			float t = i / (float)(samples.Length - 1);
			if ( pre.Type == "PolynomialColorInterpData" )
			{
				var c = pre.GetObject( "Coefficients" );
				float x = c?.Get( "x", 0f ) ?? 0, y = c?.Get( "y", 0f ) ?? 0, z = c?.Get( "z", 0f ) ?? 0, w = c?.Get( "w", 1f ) ?? 1;
				float k = Math.Clamp( ((x * t + y) * t + z) * t + w, 0, 1 );
				samples[i] = Vector3.Lerp( Vec3( pre.GetObject( "Color1" ), Vector3.Zero ), Vec3( pre.GetObject( "Color0" ), Vector3.One ), k, false );
			}
			else samples[i] = color * Evaluate( pre, t );
		}
		info.ColorOverLife = samples;
		info.Color = samples.MaxBy( v => MathF.Max( v.x, MathF.Max( v.y, v.z ) ) );
	}

	static void ReadShape( EmitterInfo info, EbxObject pre, bool superSphere )
	{
		switch ( pre?.Type )
		{
			case "BoxEvaluatorData":
				info.Shape = EmitterShape.Box;
				info.ShapeSize = Vec3( pre.GetObject( "Dimensions" ), Vector3.One );
				break;
			case "SphereEvaluatorData":
				info.Shape = EmitterShape.Sphere;
				info.ShapeSize = pre.Get( "Radius", 1f ) * Vec3( pre.GetObject( "Scale" ), Vector3.One );
				break;
			// A shell between two radii, within a band of zenith angles (from up) and azimuths; spawns leave along its normal.
			case "SuperSphereEvaluatorData" when superSphere:
				{
					var scale = Vec3( pre.GetObject( "Scale" ), Vector3.One );
					float s = MathF.Max( scale.x, MathF.Max( scale.y, scale.z ) );
					info.Shape = EmitterShape.Sphere;
					info.ShapeSize = pre.Get( "OuterRadius", 1f ) * scale;
					info.ShapeInner = pre.Get( "InnerRadius", 0f ) * s;
					info.DirectionFromShape = true;
					info.UpperHalf = MathF.Max( pre.Get( "StartZenithAngle", 180f ), pre.Get( "EndZenithAngle", 180f ) ) <= 90;
					break;
				}
			case "CameraProximityEvaluatorData":
				info.Shape = EmitterShape.Camera;
				info.ShapeSize = Vec3( pre.GetObject( "Size" ), Vector3.One );
				info.CameraForward = pre.Get( "ForwardOffset", 0f );
				break;
		}
	}

	static (float Min, float Max) Range( EbxObject pre )
	{
		if ( pre?.Type == "RandomEvaluatorData" ) return (pre.Get( "Min", 1f ), pre.Get( "Max", 1f ));
		float a = Average( pre );
		return (a, a);
	}

	static float Average( EbxObject pre )
	{
		if ( pre is null ) return 1;
		if ( pre.Type == "RandomEvaluatorData" ) return (pre.Get( "Min", 1f ) + pre.Get( "Max", 1f )) / 2;
		var curve = Curve( pre );
		return curve.Average();
	}

	static float[] Curve( EbxObject pre )
	{
		var samples = new float[EmitterInfo.CurveSamples];
		for ( int i = 0; i < samples.Length; i++ ) samples[i] = Evaluate( pre, i / (float)(samples.Length - 1) );
		return samples;
	}

	static float Evaluate( EbxObject pre, float t )
	{
		switch ( pre.Type )
		{
			case "PolynomialData":
				{
					var c = pre.GetObject( "Coefficients" );
					float x = c?.Get( "x", 0f ) ?? 0, y = c?.Get( "y", 0f ) ?? 0, z = c?.Get( "z", 0f ) ?? 0, w = c?.Get( "w", 1f ) ?? 1;
					float v = Math.Clamp( ((x * t + y) * t + z) * t + w, pre.Get( "MinClamp", 0f ), pre.Get( "MaxClamp", 1f ) );
					float scale = pre.Get( "ScaleValue", 1f );
					return scale != 0 ? v * scale : v;
				}
			case "SplineData":
				return Spline( pre.GetObject( "SplineCurve" ), t );
			case "RandomEvaluatorData":
				return (pre.Get( "Min", 1f ) + pre.Get( "Max", 1f )) / 2;
			case "DefaultEvaluatorData":
				return pre.GetObject( "Values" )?.Get( "x", 1f ) ?? 1;
			case "ConstantEvaluatorData":
				return pre.Get( "Value", 1f );
			default:
				return 1;
		}
	}

	// A spline as straight runs between its knots; knots end where x stops rising.
	static float Spline( EbxObject curve, float t )
	{
		if ( curve is null ) return 1;
		var xs = new List<float>();
		var ys = new List<float>();
		for ( int row = 0; row < 3; row++ )
		{
			var x = curve.GetObject( $"XValues{row}" );
			var y = curve.GetObject( $"YValues{row}" );
			foreach ( var axis in new[] { "x", "y", "z", "w" } )
			{
				float xv = x?.Get( axis, 0f ) ?? 0;
				if ( xs.Count > 0 && xv <= xs[^1] ) goto done;
				xs.Add( xv );
				ys.Add( y?.Get( axis, 0f ) ?? 0 );
			}
		}
	done:
		if ( xs.Count == 0 ) return 1;
		if ( t <= xs[0] ) return ys[0];
		for ( int i = 1; i < xs.Count; i++ )
			if ( t <= xs[i] ) return ys[i - 1] + (ys[i] - ys[i - 1]) * (t - xs[i - 1]) / (xs[i] - xs[i - 1]);
		return ys[^1];
	}

	static float Quality( object v ) => v is EbxObject q ? q.Get( "Ultra", 0f ) : v is float f ? f : 0;

	static Vector3 Vec3( EbxObject v, Vector3 fallback ) =>
		v is null ? fallback : new Vector3( v.Get( "x", 0f ), v.Get( "y", 0f ), v.Get( "z", 0f ) );

	static Matrix ToMatrix( EbxObject t )
	{
		Vector3 V( string f ) => Vec3( t.GetObject( f ), Vector3.Zero );
		var (r, u, f, p) = (V( "right" ), V( "up" ), V( "forward" ), V( "trans" ));
		return new Matrix( r.x, r.y, r.z, 0, u.x, u.y, u.z, 0, f.x, f.y, f.z, 0, p.x, p.y, p.z, 1 );
	}

	static EbxObject Deref( object v ) => v switch { EbxPointer { Internal: { } i } => i, EbxObject o => o, _ => null };
}
