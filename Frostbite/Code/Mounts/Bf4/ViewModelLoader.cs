using System;
using System.Text.RegularExpressions;
using Frostbite;
using Frostbite.Ant;
using Frostbite.Resources;
using FbPose = Frostbite.Ant.BonePose;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// A Battlefield 4 first person view model.
/// </summary>
sealed partial class ViewModelLoader( Bf4WeaponInfo info ) : ResourceLoader<Mount>
{
	public static string ModelName( Bf4WeaponInfo w ) => $"weapons/bf4/{w.Id}_1p";
	static readonly Regex AttachmentClip = new( @"^(M26|M320|BiPod|Magnifier|IdlePose_|FG_)", RegexOptions.IgnoreCase );
	static readonly HashSet<string> ZoomClips = new( StringComparer.OrdinalIgnoreCase ) { "ZoomPose", "ZoomIn", "ZoomOut", "ZoomFire", "ZoomBoltAction" };
	const string HandThrowBank = "animations/antanimations/gameplay/gadgets/c4/c4_antstate_chunk";
	const string HandThrowClip = "ThrowExpl";
	readonly Dictionary<string, int> _frameLimit = new( StringComparer.OrdinalIgnoreCase );

	protected override object Load()
	{
		var db = Host.Database;
		var rig = db is null ? null : FirstPersonRig.Get( db );
		if ( rig is null || info.Mesh1p is null ) return Model.Error;

		try
		{
			return Build( db, rig );
		}
		catch ( Exception e )
		{
			Log.Warning( $"BF4: failed to build view model for {info.Id}: {e.Message}" );
			return Model.Error;
		}
	}

	Model Build( AssetDatabase db, FirstPersonRig fp )
	{
		var rig = fp.Rig;
		var skeleton = rig.Skeleton;
		using var materialScope = FrostbiteMaterials.BuildScope();
		var builder = Model.Builder.WithName( Path );

		// Bind pose: the space the meshes were authored in.
		for ( int i = 0; i < skeleton.BoneCount; i++ )
		{
			int parent = skeleton.Parents[i];
			builder.AddBone( skeleton.BoneNames[i], FrostbiteModelLoader.ConvertPosition( skeleton.ModelPose[i].Translation ),
				FrostbiteModelLoader.ConvertRotation( skeleton.ModelPose[i] ), parent >= 0 ? skeleton.BoneNames[parent] : null );
		}

		// The 1p soldier mesh is the whole body; only the arms are kept, as BF4 animates the rest with layers a view model doesn't have.
		if ( fp.ArmsMesh is not null )
			GunMesh.Add( Host, db, builder, Path, fp.ArmsMesh, bone => bone < skeleton.BoneCount ? bone : -1, 0, null, p => NearestBone( fp, p ),
				sections: name => !name.Contains( "body", StringComparison.OrdinalIgnoreCase ) );

		// Weapon skeleton bones to 1p skeleton bones of the same name; rigid parts ride Wep_Root.
		var weaponMap = new int[fp.WeaponSkeleton.BoneCount];
		for ( int i = 0; i < weaponMap.Length; i++ )
			weaponMap[i] = rig.Index.TryGetValue( fp.WeaponSkeleton.BoneNames[i], out var b ) ? b : -1;
		int wepRoot = rig.Index.TryGetValue( "Wep_Root", out var root ) ? root : 0;
		int Weapon( int bone ) => bone < weaponMap.Length && weaponMap[bone] >= 0 ? weaponMap[bone] : wepRoot;

		GunMesh.Add( Host, db, builder, Path, info.Mesh1p, Weapon, wepRoot, null );
		foreach ( var part in info.Parts1p )
		{
			// Rigid parts are modelled around their own origin: put them at their socket on the bone, in bind space.
			int bone = rig.Index.TryGetValue( part.Bone, out var pb ) ? pb : wepRoot;
			GunMesh.Add( Host, db, builder, Path, part.Mesh, Weapon, bone, part.Skinned ? null : rig.BindModel[bone].Then( part.Offset ) );
		}

		foreach ( var reticle in info.Reticles1p )
		{
			int bone = rig.Index.TryGetValue( reticle.Part.Bone, out var rb ) ? rb : wepRoot;
			GunMesh.Add( Host, db, builder, Path, reticle.Part.Mesh, Weapon, bone, rig.BindModel[bone].Then( reticle.Part.Offset ),
				material: name => FrostbiteMaterials.Reticle( Host, name, reticle.Texture ), scale: reticle.Scale );
		}

		AddClips( db, builder, fp );
		return materialScope.Anchor( builder.Create() );
	}

	// How far apart two clips' first frames hold the weapon's bones.
	static float WeaponPoseDistance( AntClip clip, AntClip reference )
	{
		float distance = 0;
		foreach ( var ch in clip.Channels )
		{
			if ( ch.Kind != AntChannelKind.Position || ch.Positions is not { Length: > 0 } || !ch.Name.StartsWith( "Wep_", StringComparison.OrdinalIgnoreCase ) ) continue;
			var other = reference.Channels.FirstOrDefault( r => r.Kind == AntChannelKind.Position && r.Name == ch.Name );
			if ( other?.Positions is { Length: > 0 } ) distance += Vector3.DistanceBetween( ch.Positions[0], other.Positions[0] );
		}
		return distance;
	}

	static int NearestBone( FirstPersonRig fp, Vector3 p )
	{
		var skeleton = fp.Rig.Skeleton;
		int best = 0;
		float bestDist = float.MaxValue;
		for ( int b = 0; b < skeleton.BoneCount && b < 256; b++ )
		{
			float dist = Vector3.DistanceBetweenSquared( skeleton.ModelPose[b].Translation, p );
			if ( dist < bestDist ) { bestDist = dist; best = b; }
		}
		return best;
	}

	void AddClips( AssetDatabase db, ModelBuilder builder, FirstPersonRig fp )
	{
		// Hand grenades' own banks hold no clips: they deploy like C4 and are held and thrown with the soldier's own clips.
		var grenade = HandGrenadeClips.ThrownByHand( db, info ) ? HandGrenadeClips.Get( fp ) : null;
		var bank = grenade is not null ? AntLibrary.LoadBank( db, HandThrowBank ) : info.AntState is null ? null : AntLibrary.LoadBank( db, info.AntState );
		if ( bank is null ) return;

		var rig = fp.Rig;
		int camera = rig.Index.TryGetValue( "CameraJoint", out var c ) ? c : -1;

		// A thrown gadget's bank holds a set of clips per hold, under the same names: the gadget is held the way its throw starts,
		// and the other hold leaves its loose parts where the skeleton rests them. The throw is its fire.
		var animations = bank.Objects.Where( o => o.Type.EndsWith( "AnimationAsset", StringComparison.Ordinal ) ).ToList();
		bool throws = animations.Any( o => CleanName( o.Name ).Equals( HandThrowClip, StringComparison.OrdinalIgnoreCase ) );

		// Decoding is the slow part: only a thrown gadget's banks have more than the first clip of a name decoded.
		var decoded = new List<AntClip>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var anim in animations.OrderBy( o => o.Get( "Additive", false ) ) )
		{
			var name = CleanName( anim.Name );
			if ( AttachmentClip.IsMatch( name ) || (!seen.Add( name ) && !throws) ) continue;

			AntClip clip;
			try { clip = fp.Animations.Decode( anim ); }
			catch ( Exception e ) { Log.Trace( $"BF4: {info.Id} clip {name}: {e.Message}" ); continue; }
			if ( clip is null || clip.Channels.Count == 0 ) continue;

			clip.Name = name;
			decoded.Add( clip );
		}

		var thrown = decoded.FirstOrDefault( c => !c.Additive && c.Name.Equals( HandThrowClip, StringComparison.OrdinalIgnoreCase ) );

		// Clips only animate what they need: the rest holds the idle pose.
		// Full clips first: an additive clip only fills in a name the gun has no full clip for.
		var clips = new List<AntClip>();
		foreach ( var named in decoded.GroupBy( c => c.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			var full = named.Where( c => !c.Additive ).ToList();
			var candidates = full.Count > 0 ? full : named.ToList();
			clips.Add( thrown is null ? candidates[0] : candidates.MinBy( c => WeaponPoseDistance( c, thrown ) ) );
		}
		if ( grenade is not null )
		{
			clips.RemoveAll( c => c.Name.Equals( "IdlePose", StringComparison.OrdinalIgnoreCase ) );
			clips.Add( Renamed( grenade.Idle, "IdlePose" ) );
		}
		var idle = clips.FirstOrDefault( c => c.Name.Equals( "IdlePose", StringComparison.OrdinalIgnoreCase ) );

		var baseLocal = rig.LocalAt( idle );
		int bones = rig.Skeleton.BoneCount;
		AddGameFire( bank, fp, clips, baseLocal );
		if ( thrown is not null )
		{
			clips.RemoveAll( c => c.Name.Equals( "Fire", StringComparison.OrdinalIgnoreCase ) );
			thrown.Name = "Fire";
		}
		AddGameSprint( bank, fp, clips );
		AddGameZoom( fp, clips, baseLocal );
		if ( grenade is null && thrown is null ) AddGamePeekHints( fp, clips, idle );

		var parked = ParkedWhenEmpty( rig, clips, baseLocal );
		var emits = clips.Select( c => (name: c.Name, clip: c, park: (FbPose[])null, then: (AntClip)null) ).ToList();
		if ( parked is not null )
			foreach ( var clip in clips.Where( c => EmptyVariants.Contains( c.Name ) ).ToList() )
				emits.Add( ($"Empty{clip.Name}", clip, parked, null) );

		// A hand grenade's fire pulls the pin and throws in one go.
		if ( grenade is not null )
		{
			emits.RemoveAll( e => e.name.Equals( "Fire", StringComparison.OrdinalIgnoreCase ) );
			emits.Add( ("Fire", grenade.PinPull, null, grenade.Throw) );
		}

		foreach ( var (name, first, park, then) in emits )
		{
			bool still = first.FrameCount <= 1;
			var anim = builder.AddAnimation( name, first.Fps )
				.WithLooping( still || name.EndsWith( "Pose", StringComparison.OrdinalIgnoreCase ) );

			foreach ( var clip in then is null ? new[] { first } : new[] { first, then } )
			{
				int frames = Math.Max( _frameLimit.TryGetValue( clip.Name, out var limit ) ? Math.Min( limit, clip.FrameCount ) : clip.FrameCount, 2 );
				for ( int f = 0; f < frames; f++ )
				{
					var local = baseLocal.ToArray();
					rig.ApplyLocal( clip, still ? 0 : f, local );
					if ( clip.Overlay is not null ) KeepHandsOnGun( rig, clip, still ? 0 : f, baseLocal, local );
					if ( park is not null )
						for ( int b = 0; b < park.Length; b++ )
							if ( park[b].Rotation != default ) local[b] = park[b];
					var model = rig.ToModel( local );

					// Re-root on the eye: the camera sits at the origin looking down +X.
					if ( camera >= 0 )
					{
						var inv = model[camera].Inverse();
						for ( int b = 0; b < bones; b++ ) model[b] = inv.Then( model[b] );
					}

					anim.AddFrame( LocalTransforms( rig, model ) );
				}
			}
		}
	}

	static readonly (string Upper, string Lower, string Hand, string Grip)[] Arms =
	{
		("RightArm", "RightForeArm", "RightHand", "IK_Joint_RightHand"),
		("LeftArm", "LeftForeArm", "LeftHand", "IK_Joint_LeftHand"),
	};

	// An additive layer moves the arms and the gun apart; BF4 holds each hand on the gun's grip joint wherever the clip under the layer does.
	static void KeepHandsOnGun( AntRig rig, AntClip clip, float frame, FbPose[] baseLocal, FbPose[] local )
	{
		var under = baseLocal.ToArray();
		rig.ApplyLocal( Renamed( clip, clip.Name, overlay: false ), frame, under );
		var held = rig.ToModel( under );
		var model = rig.ToModel( local );
		foreach ( var (upperName, lowerName, handName, gripName) in Arms )
		{
			if ( !rig.Index.TryGetValue( upperName, out int upper ) || !rig.Index.TryGetValue( lowerName, out int lower ) ||
				!rig.Index.TryGetValue( handName, out int hand ) || !rig.Index.TryGetValue( gripName, out int grip ) ) continue;
			var onGrip = held[grip].Inverse().Then( held[hand] );
			if ( onGrip.Position.Length > 0.005f ) continue;
			rig.Reach( local, upper, lower, hand, model[grip].Then( onGrip ) );
		}
	}

	static AntClip Renamed( AntClip clip, string name, bool overlay = true )
	{
		var copy = new AntClip { Name = name, Fps = clip.Fps, Additive = clip.Additive, KeyTimes = clip.KeyTimes, Overlay = overlay ? clip.Overlay : null, OverlayFrames = overlay ? clip.OverlayFrames : 0 };
		copy.Channels.AddRange( clip.Channels );
		return copy;
	}

	// s&box takes animation frames parent-relative, in its own axes.
	static List<Transform> LocalTransforms( AntRig rig, FbPose[] model )
	{
		int n = model.Length;
		var world = new Transform[n];
		var result = new List<Transform>( n );
		for ( int b = 0; b < n; b++ )
		{
			var t = model[b].ToTransform();
			world[b] = new Transform( FrostbiteModelLoader.ConvertPosition( t.Translation ), FrostbiteModelLoader.ConvertRotation( t ) );
			int p = rig.Skeleton.Parents[b];
			result.Add( p >= 0 ? world[p].ToLocal( world[b] ) : world[b] );
		}
		return result;
	}

	internal static string CleanName( string name )
	{
		name = Regex.Replace( name ?? "", @"\s*Anim(\[\d+\])?$", "" );
		return name.Equals( "UnDeploy", StringComparison.OrdinalIgnoreCase ) ? "Undeploy" : name;
	}
}
