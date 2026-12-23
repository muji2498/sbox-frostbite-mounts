using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Resources;

namespace Frostbite.Ant;


public struct BonePose
{
	public Rotation Rotation;
	public Vector3 Position;

	public BonePose( Rotation r, Vector3 p ) { Rotation = r; Position = p; }

	public static BonePose From( BoneTransform t )
	{
		if ( t.Right.LengthSquared < 1e-6f || t.Up.LengthSquared < 1e-6f || t.Forward.LengthSquared < 1e-6f )
			return new BonePose( Rotation.Identity, t.Translation );
		var q = FrostbiteMath.FromBasis( t.Right, t.Up, t.Forward );
		return new BonePose( q.LengthSquared() > 1e-8f ? q.Normal : Rotation.Identity, t.Translation );
	}

	// Back to a Frostbite LinearTransform (rows right, up, forward).
	public BoneTransform ToTransform() => new()
	{
		Right = Rotation * new Vector3( 1, 0, 0 ),
		Up = Rotation * new Vector3( 0, 1, 0 ),
		Forward = Rotation * new Vector3( 0, 0, 1 ),
		Translation = Position,
	};

	public BonePose Then( BonePose local ) => new( (Rotation * local.Rotation).Normal, Position + Rotation * local.Position );

	public BonePose Inverse()
	{
		var inv = Rotation.Inverse;
		return new BonePose( inv, inv * -Position );
	}

	public Vector3 Apply( Vector3 p ) => Position + Rotation * p;
}

/// <summary>
/// Poses a skeleton with decoded ANT clips.
/// </summary>
public sealed class AntRig
{
	public Skeleton Skeleton { get; }
	public BonePose[] BindModel { get; }
	public BonePose[] BindLocal { get; }
	public Dictionary<string, int> Index { get; }

	public AntRig( Skeleton skeleton )
	{
		Skeleton = skeleton;
		int n = skeleton.BoneCount;
		BindModel = skeleton.ModelPose.Select( BonePose.From ).ToArray();
		BindLocal = new BonePose[n];
		for ( int i = 0; i < n; i++ )
		{
			int p = skeleton.Parents[i];
			BindLocal[i] = p >= 0 ? BindModel[p].Inverse().Then( BindModel[i] ) : BindModel[i];
		}
		Index = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < n; i++ ) Index.TryAdd( skeleton.BoneNames[i], i );
	}

	public BonePose[] Sample( AntClip clip, float frame, BonePose[] baseLocal = null )
	{
		var local = (baseLocal ?? BindLocal).ToArray();
		if ( clip is not null ) ApplyLocal( clip, frame, local );
		return ToModel( local );
	}

	public void ApplyLocal( AntClip clip, float frame, BonePose[] local )
	{
		var times = clip.KeyTimes;
		int k0 = 0, k1 = 0;
		float t = 0;
		if ( times.Length > 1 )
		{
			k1 = Array.FindIndex( times, x => x >= frame );
			if ( k1 < 0 ) k0 = k1 = times.Length - 1;
			else if ( k1 == 0 ) k0 = 0;
			else
			{
				k0 = k1 - 1;
				float span = times[k1] - times[k0];
				t = span > 0 ? (frame - times[k0]) / span : 0;
			}
		}

		// Additive clips hold offsets: rotations multiply in, positions add.
		foreach ( var ch in clip.Channels )
		{
			if ( !Index.TryGetValue( ch.Name, out var b ) ) continue;
			if ( ch.Kind == AntChannelKind.Rotation && ch.Rotations is { Length: > 0 } r )
			{
				var q = Rotation.Slerp( r[Math.Min( k0, r.Length - 1 )], r[Math.Min( k1, r.Length - 1 )], t, false );
				local[b].Rotation = clip.Additive ? (local[b].Rotation * q).Normal : q;
			}
			else if ( ch.Kind == AntChannelKind.Position && ch.Positions is { Length: > 0 } p )
			{
				var v = Vector3.Lerp( p[Math.Min( k0, p.Length - 1 )], p[Math.Min( k1, p.Length - 1 )], t, false );
				local[b].Position = clip.Additive ? local[b].Position + v : v;
			}
		}

		if ( clip.Overlay is { } overlay && frame < clip.OverlayFrames ) ApplyLocal( overlay, frame, local );
	}

	public BonePose[] ToModel( BonePose[] local )
	{
		var model = new BonePose[local.Length];
		for ( int i = 0; i < local.Length; i++ )
		{
			int p = Skeleton.Parents[i];
			model[i] = p >= 0 ? model[p].Then( local[i] ) : local[i];
		}
		return model;
	}

	// Bends a limb so its end bone takes the target's model space pose: upper turns at its joint, lower bends in the limb's own plane.
	public void Reach( BonePose[] local, int upper, int lower, int end, BonePose target )
	{
		var model = ToModel( local );
		Vector3 a = model[upper].Position, b = model[lower].Position, c = model[end].Position, t = target.Position;
		float ab = (b - a).Length, bc = (c - b).Length;
		if ( ab < 1e-5f || bc < 1e-5f ) return;
		float at = Math.Clamp( (t - a).Length, MathF.Abs( ab - bc ) + 1e-4f, ab + bc - 1e-4f );

		static float Angle( Vector3 x, Vector3 y ) => MathF.Acos( Math.Clamp( Vector3.Dot( x.Normal, y.Normal ), -1, 1 ) );
		float shoulderNow = Angle( c - a, b - a ), elbowNow = Angle( a - b, c - b ), toTarget = Angle( c - a, t - a );
		float shoulder = MathF.Acos( Math.Clamp( (bc * bc - ab * ab - at * at) / (-2 * ab * at), -1, 1 ) );
		float elbow = MathF.Acos( Math.Clamp( (at * at - ab * ab - bc * bc) / (-2 * ab * bc), -1, 1 ) );

		var bend = Vector3.Cross( c - a, b - a );
		if ( bend.LengthSquared < 1e-10f ) return;
		bend = bend.Normal;
		var swing = Vector3.Cross( c - a, t - a );

		var upperTurn = Rotation.FromAxis( model[upper].Rotation.Inverse * bend, Degrees( shoulder - shoulderNow ) );
		if ( swing.LengthSquared > 1e-10f ) upperTurn *= Rotation.FromAxis( model[upper].Rotation.Inverse * swing.Normal, Degrees( toTarget ) );
		local[upper].Rotation = (local[upper].Rotation * upperTurn).Normal;
		local[lower].Rotation = (local[lower].Rotation * Rotation.FromAxis( model[lower].Rotation.Inverse * bend, Degrees( elbow - elbowNow ) )).Normal;

		int parent = Skeleton.Parents[end];
		if ( parent >= 0 ) local[end].Rotation = (ToModel( local )[parent].Rotation.Inverse * target.Rotation).Normal;
	}

	static float Degrees( float radians ) => radians * (180f / MathF.PI);

	public BonePose[] LocalAt( AntClip clip, float frame = 0 )
	{
		var local = BindLocal.ToArray();
		if ( clip is not null ) ApplyLocal( clip, frame, local );
		return local;
	}
}
