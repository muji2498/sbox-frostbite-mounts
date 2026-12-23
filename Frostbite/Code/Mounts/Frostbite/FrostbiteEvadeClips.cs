using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Resources;

namespace FrostbiteMounts;

/// <summary>
/// Decodes directional evade/roll clips from a Frostbite ANT2 bank and retargets each frame onto a target s&amp;box model's
/// skeleton (such as <c>models/citizen_human/human.vmdl</c>) as model-space bone transforms ready for
/// <see cref="SceneModel.SetBoneOverride"/>.
/// </summary>
static class FrostbiteEvadeClips
{
	public sealed class RetargetedClip
	{
		public Transform[][] Frames { get; init; }
		public int[] Parents { get; init; }
		public Transform[] LocalBind { get; init; }
		public float Fps { get; init; }
		public float TimeScale { get; init; }

		/// <summary>Fraction of the clip after which the body is back on its feet; the rest only settles into a stance.</summary>
		public float Recovery { get; init; }

		public bool Usable => Parents is not null && TimeScale > 0 && Recovery > 0;
		public float Duration => Frames.Length > 1 && Fps > 0 ? (Frames.Length - 1) / Fps : 1.2f;

		public void Sample( float normalizedTime, Transform[] dest )
		{
			if ( Frames.Length == 0 ) return;
			float f = Math.Clamp( normalizedTime, 0, 1 ) * (Frames.Length - 1);
			int a = Math.Clamp( (int)f, 0, Frames.Length - 1 );
			int b = Math.Min( a + 1, Frames.Length - 1 );
			float t = f - a;
			var fa = Frames[a];
			var fb = Frames[b];
			int n = Math.Min( dest.Length, fa.Length );
			if ( t <= 1e-4f || a == b || Parents is null || Parents.Length < n )
			{
				for ( int i = 0; i < n; i++ ) dest[i] = fa[i];
				return;
			}
			// Interpolate parent-space local rotations and reconstruct model-space positions via FK so fast rolls arc cleanly between 30 fps keyframes.
			for ( int i = 0; i < n; i++ )
			{
				int p = Parents[i];
				if ( p < 0 )
				{
					dest[i] = Transform.Lerp( fa[i], fb[i], t, true );
				}
				else
				{
					var la = fa[p].ToLocal( fa[i] );
					var lb = fb[p].ToLocal( fb[i] );
					var rot = Rotation.Slerp( la.Rotation, lb.Rotation, t );
					var pos = Vector3.Lerp( la.Position, lb.Position, t );
					dest[i] = dest[p].ToWorld( new Transform( pos, rot, fa[i].Scale ) );
				}
			}
		}
	}

	public sealed class ClipSet
	{
		public RetargetedClip Front { get; init; }
		public RetargetedClip Back { get; init; }
		public RetargetedClip Left { get; init; }
		public RetargetedClip Right { get; init; }
		public bool Any => Front is { Usable: true } || Back is { Usable: true } || Left is { Usable: true } || Right is { Usable: true };
	}

	static readonly object LockObj = new();
	static readonly Dictionary<string, ClipSet> Cache = new( StringComparer.OrdinalIgnoreCase );
	static readonly HashSet<string> Loading = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Starts decoding and retargeting the roll clips on a worker thread so the first evade never hitches.</summary>
	public static void Preload( string mountIdent, string skeletonPath, string bankPath, string front, string back, string left, string right, Model targetModel )
	{
		if ( string.IsNullOrEmpty( mountIdent ) || string.IsNullOrEmpty( skeletonPath ) || string.IsNullOrEmpty( bankPath ) || targetModel is null || targetModel.IsError )
			return;

		var key = CacheKey( mountIdent, skeletonPath, bankPath, front, back, left, right, targetModel );
		lock ( LockObj )
		{
			if ( (Cache.TryGetValue( key, out var cached ) && cached is { Any: true }) || !Loading.Add( key ) ) return;
		}
		_ = GameTask.RunInThreadAsync( () =>
		{
			try { Get( mountIdent, skeletonPath, bankPath, front, back, left, right, targetModel ); }
			finally { lock ( LockObj ) Loading.Remove( key ); }
		} );
	}

	static string CacheKey( string mountIdent, string skeletonPath, string bankPath, string front, string back, string left, string right, Model targetModel ) =>
		$"{mountIdent}|{skeletonPath}|{bankPath}|{front}|{back}|{left}|{right}|{targetModel.Name}";

	/// <summary>Returns the cached clip set if already decoded, without stalling the main thread.</summary>
	public static ClipSet TryGetCached( string mountIdent, string skeletonPath, string bankPath, string front, string back, string left, string right, Model targetModel )
	{
		if ( string.IsNullOrEmpty( mountIdent ) || string.IsNullOrEmpty( skeletonPath ) || string.IsNullOrEmpty( bankPath ) || targetModel is null || targetModel.IsError )
			return null;
		var key = CacheKey( mountIdent, skeletonPath, bankPath, front, back, left, right, targetModel );
		lock ( LockObj ) return Cache.TryGetValue( key, out var cached ) && cached is { Any: true } ? cached : null;
	}

	// Frostbite humanoid bone name -> s&box citizen/human bone name.
	static readonly Dictionary<string, string> BoneNames = BuildBoneMap();

	static Dictionary<string, string> BuildBoneMap()
	{
		var names = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
		{
			["Hips"] = "pelvis", ["Spine"] = "spine_0", ["Spine1"] = "spine_1", ["Spine2"] = "spine_2", ["Neck"] = "neck_0", ["Head"] = "head",
		};
		foreach ( var (side, s) in new[] { ("Left", "L"), ("Right", "R") } )
		{
			names[$"{side}Shoulder"] = $"clavicle_{s}";
			names[$"{side}Arm"] = $"arm_upper_{s}";
			names[$"{side}ForeArm"] = $"arm_lower_{s}";
			names[$"{side}Hand"] = $"hand_{s}";
			names[$"{side}UpLeg"] = $"leg_upper_{s}";
			names[$"{side}Leg"] = $"leg_lower_{s}";
			names[$"{side}Foot"] = $"ankle_{s}";
			names[$"{side}ToeBase"] = $"ball_{s}";
			for ( int k = 1; k <= 3; k++ ) names[$"{side}HandThumb{k}"] = $"finger_thumb_{k - 1}_{s}";
			foreach ( var finger in new[] { "Index", "Middle", "Ring", "Pinky" } )
			{
				var lower = finger.ToLowerInvariant();
				names[$"{side}Hand{finger}0"] = $"finger_{lower}_meta_{s}";
				for ( int k = 1; k <= 3; k++ ) names[$"{side}Hand{finger}{k}"] = $"finger_{lower}_{k - 1}_{s}";
			}
		}
		return names;
	}

	public static ClipSet Get( string mountIdent, string skeletonPath, string bankPath, string front, string back, string left, string right, Model targetModel )
	{
		if ( string.IsNullOrEmpty( mountIdent ) || string.IsNullOrEmpty( skeletonPath ) || string.IsNullOrEmpty( bankPath ) || targetModel is null || targetModel.IsError )
			return null;

		var key = CacheKey( mountIdent, skeletonPath, bankPath, front, back, left, right, targetModel );
		lock ( LockObj )
		{
			if ( Cache.TryGetValue( key, out var cached ) && cached is { Any: true } ) return cached;
			ClipSet built = null;
			try { built = Build( mountIdent, skeletonPath, bankPath, front, back, left, right, targetModel ); }
			catch ( Exception e ) { Log.Warning( $"FrostbiteEvadeClips: couldn't load evade clips: {e.Message}" ); }
			if ( built is { Any: true } ) Cache[key] = built;
			return built;
		}
	}

	static ClipSet Build( string mountIdent, string skeletonPath, string bankPath, string front, string back, string left, string right, Model targetModel )
	{
		if ( Sandbox.Mounting.Directory.Get( mountIdent ) is not FrostbiteGameMount { Database: { } db } )
		{
			Log.Warning( $"FrostbiteEvadeClips: mount '{mountIdent}' not ready" );
			return null;
		}
		if ( db.GetPartition( skeletonPath )?.Root is not { } skelRoot )
		{
			Log.Warning( $"FrostbiteEvadeClips: skeleton '{skeletonPath}' not found" );
			return null;
		}
		var skeleton = Skeleton.FromEbx( skeletonPath, skelRoot );
		if ( skeleton is null || !db.Res.TryGetValue( bankPath, out var bankRes ) )
		{
			Log.Warning( $"FrostbiteEvadeClips: bank '{bankPath}' or skeleton invalid" );
			return null;
		}

		var bank = new AntBank( db.GetResData( bankRes ) );
		var library = new Ant2Library( new[] { bank } );
		var rig = new AntRig( skeleton );

		// Precompute target skeleton bind pose in model space and parent indices.
		var targetBones = targetModel.Bones.AllBones;
		int tCount = targetBones.Count;
		var tBind = new Transform[tCount];
		var tParent = new int[tCount];
		var tIndexByName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < tCount; i++ )
		{
			tBind[i] = targetBones[i].LocalTransform;
			tIndexByName[targetBones[i].Name] = i;
		}
		for ( int i = 0; i < tCount; i++ )
		{
			var parent = targetBones[i].Parent;
			tParent[i] = parent is not null && tIndexByName.TryGetValue( parent.Name, out var pi ) ? pi : -1;
		}

		// Map target bone index -> Frostbite bone index.
		var fbForTarget = new int[tCount];
		Array.Fill( fbForTarget, -1 );
		for ( int f = 0; f < skeleton.BoneCount; f++ )
		{
			if ( BoneNames.TryGetValue( skeleton.BoneNames[f], out var tName ) && tIndexByName.TryGetValue( tName, out var ti ) )
				fbForTarget[ti] = f;
		}

		int fbHips = rig.Index.GetValueOrDefault( "Hips", -1 );
		int tPelvis = tIndexByName.GetValueOrDefault( "pelvis", -1 );
		if ( fbHips < 0 || tPelvis < 0 ) return null;

		// Precompute Frostbite bind pose in s&box model space.
		var fbBindPos = new Vector3[skeleton.BoneCount];
		var fbBindRot = new Rotation[skeleton.BoneCount];
		for ( int f = 0; f < skeleton.BoneCount; f++ )
		{
			var bt = rig.BindModel[f].ToTransform();
			fbBindPos[f] = FrostbiteModelLoader.ConvertPosition( bt.Translation );
			fbBindRot[f] = FrostbiteModelLoader.ConvertRotation( bt );
		}

		// Bind-pose local transforms in parent space for every target bone.
		var tLocalBind = new Transform[tCount];
		for ( int i = 0; i < tCount; i++ )
			tLocalBind[i] = tParent[i] >= 0 ? tBind[tParent[i]].ToLocal( tBind[i] ) : tBind[i];

		RetargetedClip DecodeOne( string clipName )
		{
			if ( string.IsNullOrEmpty( clipName ) ) return null;
			var controller = library.Named( clipName, "ClipControllerAsset" );
			if ( controller is null ) return null;
			var clip = library.Decode( controller );
			if ( clip is null || clip.FrameCount < 2 ) return null;

			// Compute first and last frame hips horizontal positions so we remove root travel (the MoveMode drives world motion).
			int count = clip.FrameCount;
			var fbModelFrames = new BonePose[count][];
			for ( int k = 0; k < count; k++ )
			{
				var local = rig.BindLocal.ToArray();
				rig.ApplyLocal( clip, k, local );
				fbModelFrames[k] = rig.ToModel( local );
			}

			var frames = new Transform[count][];
			var hipsHeight = new float[count];
			for ( int k = 0; k < count; k++ )
			{
				var fbModel = fbModelFrames[k];
				var hipsNow = FrostbiteModelLoader.ConvertPosition( fbModel[fbHips].ToTransform().Translation );
				hipsHeight[k] = hipsNow.z;
				// Keep vertical hips motion (dropping onto the shoulder and standing back up) while keeping the body centred on the capsule.
				var hipsOffset = new Vector3( 0, 0, hipsNow.z - fbBindPos[fbHips].z );

				var pose = new Transform[tCount];
				for ( int i = 0; i < tCount; i++ )
				{
					int p = tParent[i];
					int fb = fbForTarget[i];
					if ( fb >= 0 )
					{
						var fbAnimRot = FrostbiteModelLoader.ConvertRotation( fbModel[fb].ToTransform() );
						var delta = fbAnimRot * fbBindRot[fb].Inverse;
						var rot = delta * tBind[i].Rotation;
						Vector3 pos;
						if ( i == tPelvis )
							pos = tBind[i].Position + hipsOffset;
						else if ( p >= 0 )
							pos = pose[p].PointToWorld( tLocalBind[i].Position );
						else
							pos = tBind[i].Position;
						pose[i] = new Transform( pos, rot, tBind[i].Scale );
					}
					else if ( p >= 0 )
					{
						pose[i] = pose[p].ToWorld( tLocalBind[i] );
					}
					else
					{
						pose[i] = tBind[i];
					}
				}
				frames[k] = pose;
			}

			// The clip ends standing, so the roll is over once the hips stay near their closing height. Some of it is always left to fade out over.
			int lastLow = Array.FindLastIndex( hipsHeight, h => h < hipsHeight[^1] * 0.85f );
			float recovery = Math.Clamp( (lastLow + 1f) / (count - 1), 0.1f, 0.85f );

			float fps = clip.Fps > 0 ? clip.Fps : 30f;
			float timeScale = controller.Get( "TimeScale", 1f );
			// ANT ClipControllerAsset TimeScale scales the clip's playback duration; clamp to sane roll bounds.
			float effectiveFps = timeScale > 0.1f && timeScale <= 2f ? fps / timeScale : fps;
			float duration = Math.Clamp( (count - 1) / effectiveFps, 0.9f, 1.6f );
			return new RetargetedClip { Frames = frames, Parents = tParent, LocalBind = tLocalBind, Fps = (count - 1) / duration, TimeScale = timeScale > 0 ? timeScale : 1f, Recovery = recovery };
		}

		return new ClipSet
		{
			Front = DecodeOne( front ),
			Back = DecodeOne( back ),
			Left = DecodeOne( left ),
			Right = DecodeOne( right ),
		};
	}
}
