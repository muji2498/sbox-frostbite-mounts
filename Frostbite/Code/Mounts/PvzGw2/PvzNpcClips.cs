using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Resources;

namespace FrostbiteMounts.PvzGw2;

/// <summary>
/// Decodes Garden Warfare 2 character clips from the game's ANT animation bank onto each character's native skeleton,
/// baked into model-space transforms for <see cref="SceneModel.SetBoneOverride"/>.
/// </summary>
static class PvzNpcClips
{
	const string MasterBank = "animations/antanimations/levels/level_fe_hub/level_fe_hub_win32_antstate";

	public sealed class BakedClip
	{
		public Transform[][] Frames { get; init; }
		public int[] Parents { get; init; }
		public float Fps { get; init; }
		public float Duration => Frames.Length > 1 && Fps > 0 ? (Frames.Length - 1) / Fps : 1f;

		public void Sample( float time, bool loop, Transform[] dest )
		{
			if ( Frames.Length == 0 ) return;
			float dur = Duration;
			float tNorm = loop && dur > 0 ? ((time % dur) + dur) % dur / dur : Math.Clamp( dur > 0 ? time / dur : 0, 0, 1 );
			float f = tNorm * (Frames.Length - 1);
			int a = Math.Clamp( (int)f, 0, Frames.Length - 1 );
			int b = Math.Min( a + 1, Frames.Length - 1 );
			float frac = f - a;
			var fa = Frames[a];
			var fb = Frames[b];
			int n = Math.Min( dest.Length, fa.Length );
			if ( frac <= 1e-4f || a == b || Parents is null || Parents.Length < n )
			{
				for ( int i = 0; i < n; i++ ) dest[i] = fa[i];
				return;
			}
			for ( int i = 0; i < n; i++ )
			{
				int p = Parents[i];
				if ( p < 0 )
					dest[i] = Transform.Lerp( fa[i], fb[i], frac, true );
				else
				{
					var la = fa[p].ToLocal( fa[i] );
					var lb = fb[p].ToLocal( fb[i] );
					dest[i] = dest[p].ToWorld( new Transform( Vector3.Lerp( la.Position, lb.Position, frac ), Rotation.Slerp( la.Rotation, lb.Rotation, frac ), fa[i].Scale ) );
				}
			}
		}
	}

	public sealed class ClipSet
	{
		public BakedClip Idle { get; init; }
		public BakedClip Move { get; init; }
		public BakedClip Attack { get; init; }
		public int BoneCount { get; init; }
		public int MuzzleBone { get; init; } = -1;
	}

	static readonly object BankLock = new();
	static AntLibrary _library;
	static List<AntObject> _vbrs;
	static readonly ConcurrentDictionary<string, ClipSet> Cache = new( StringComparer.OrdinalIgnoreCase );
	static readonly ConcurrentDictionary<string, bool> Loading = new( StringComparer.OrdinalIgnoreCase );

	internal static void Release()
	{
		lock ( BankLock ) { _library = null; _vbrs = null; }
		Cache.Clear();
		Loading.Clear();
	}

	public static ClipSet Get( string key ) => key is not null && Cache.TryGetValue( key, out var set ) ? set : null;

	public static void Preload( string key, string skeletonPath, string animPrefix, string idleName, string moveName, string attackName )
	{
		if ( string.IsNullOrEmpty( key ) || string.IsNullOrEmpty( skeletonPath ) || Cache.ContainsKey( key ) || !Loading.TryAdd( key, true ) )
			return;

		_ = GameTask.RunInThreadAsync( () =>
		{
			try
			{
				var mount = Sandbox.Mounting.Directory.Get( "pvzgw2" ) as FrostbiteGameMount;
				var db = mount?.Database;
				if ( db is null ) return;

				var (lib, vbrs) = EnsureLibrary( db );
				if ( lib is null ) return;

				var skelRoot = db.GetPartition( skeletonPath )?.Root;
				if ( skelRoot is null ) return;
				var skeleton = Skeleton.FromEbx( skeletonPath, skelRoot );
				var rig = new AntRig( skeleton );

				var idle = Bake( lib, vbrs, skeleton, rig, animPrefix, idleName, IdleWords, IdleAvoid );
				var move = Bake( lib, vbrs, skeleton, rig, animPrefix, moveName, MoveWords, MoveAvoid );
				var attack = Bake( lib, vbrs, skeleton, rig, animPrefix, attackName, AttackWords, AttackAvoid );

				int muzzle = FindBone( skeleton, "Wep_Root", "Wep_Aim", "Mouth5", "Mouth1", "RightHand", "Head" );
				Cache[key] = new ClipSet { Idle = idle, Move = move, Attack = attack, BoneCount = skeleton.BoneCount, MuzzleBone = muzzle };
			}
			catch ( Exception e )
			{
				Log.Warning( $"PvzNpcClips: failed loading {key}: {e.Message}" );
			}
			finally
			{
				Loading.TryRemove( key, out _ );
			}
		} );
	}

	static (AntLibrary Library, List<AntObject> Vbrs) EnsureLibrary( AssetDatabase db )
	{
		lock ( BankLock )
		{
			if ( _library is not null ) return (_library, _vbrs);
			if ( !db.Res.TryGetValue( MasterBank, out var res ) ) return default;
			var bank = new AntBank( db.GetResData( res ) );
			_library = new AntLibrary( bank );
			_vbrs = bank.Objects.Where( o => o.Type == "VbrAnimationAsset" && o.Name is not null && !o.Get( "Additive", false ) ).ToList();
			return (_library, _vbrs);
		}
	}

	static readonly string[] IdleWords = { "Idle" };
	static readonly string[] IdleAvoid = { "LowG", "Cannon", "Feet", "Pelvis", "Aim", "Rare", "Emote", "Taunt", "Ball", "Turret", "Mech", "Burrow" };
	static readonly string[] MoveWords = { "Run_Fwd", "Walk_Fwd", "Loco_Run", "Loco_Walk", "Run", "Walk" };
	static readonly string[] MoveAvoid = { "Bwd", "Left", "Right", "InPlace", "In_Place", "LowG", "Ball", "Mech", "Burrow" };
	static readonly string[] AttackWords = { "Primary_Fire", "Primary_Attack", "Melee_Attack", "Chomp_Attack", "FireBreath", "Fire", "Attack" };
	static readonly string[] AttackAvoid = { "Ball", "Mech", "Drone", "Cannon", "Missile", "Reload" };

	static BakedClip Bake( AntLibrary lib, List<AntObject> vbrs, Skeleton skeleton, AntRig rig, string prefix, string preferred, string[] words, string[] avoid )
	{
		AntObject anim = null;
		if ( !string.IsNullOrEmpty( preferred ) )
			anim = vbrs.FirstOrDefault( o => o.Name.Equals( preferred, StringComparison.OrdinalIgnoreCase ) );
		if ( anim is null && !string.IsNullOrEmpty( prefix ) )
			anim = PickBest( lib, vbrs, prefix, words, avoid );
		if ( anim is null ) return null;

		var clip = lib.Decode( anim );
		if ( clip is null || clip.FrameCount < 2 ) return null;

		int count = clip.FrameCount;
		int bones = skeleton.BoneCount;
		var frames = new Transform[count][];
		for ( int f = 0; f < count; f++ )
		{
			var local = rig.BindLocal.ToArray();
			rig.ApplyLocal( clip, f, local );
			// Keep root-motion trajectory bones at bind so locomotion is driven by the agent.
			for ( int b = 0; b < Math.Min( 3, bones ); b++ )
				if ( skeleton.BoneNames[b] is "Reference" or "AITrajectory" or "Trajectory" )
					local[b] = rig.BindLocal[b];
			var model = rig.ToModel( local );
			var pose = new Transform[bones];
			for ( int b = 0; b < bones; b++ )
			{
				var t = model[b].ToTransform();
				pose[b] = new Transform( FrostbiteModelLoader.ConvertPosition( t.Translation ), FrostbiteModelLoader.ConvertRotation( t ) );
			}
			frames[f] = pose;
		}
		return new BakedClip { Frames = frames, Parents = skeleton.Parents, Fps = clip.Fps };
	}

	static AntObject PickBest( AntLibrary lib, List<AntObject> vbrs, string prefix, string[] words, string[] avoid )
	{
		AntObject best = null;
		int bestScore = -1;
		foreach ( var c in vbrs )
		{
			if ( !c.Name.StartsWith( prefix + "_", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !words.Any( w => c.Name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;
			if ( avoid.Any( w => c.Name.Contains( w, StringComparison.OrdinalIgnoreCase ) ) ) continue;
			var clip = lib.Decode( c );
			if ( clip is null || clip.FrameCount < 8 ) continue;
			int score = clip.Channels.Count * 10 + Math.Min( clip.FrameCount, 120 );
			if ( score > bestScore ) { bestScore = score; best = c; }
		}
		return best;
	}

	static int FindBone( Skeleton skeleton, params string[] names )
	{
		foreach ( var name in names )
			for ( int i = 0; i < skeleton.BoneCount; i++ )
				if ( skeleton.BoneNames[i].Equals( name, StringComparison.OrdinalIgnoreCase ) ) return i;
		return -1;
	}
}
