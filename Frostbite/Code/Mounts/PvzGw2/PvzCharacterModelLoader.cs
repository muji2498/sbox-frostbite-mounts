using System;
using Frostbite.Resources;

namespace FrostbiteMounts.PvzGw2;

/// <summary>
/// A complete Garden Warfare 2 character as a single skinned model: body, head, arms and default gear merged onto
/// its native skeleton with its decoded idle, walk, run and jump ANT animations embedded as sequences.
/// </summary>
sealed class PvzCharacterModelLoader( PvzCharacterPrefab.Spec spec, string[] meshes ) : ResourceLoader<Mount>
{
	public static string PathOf( PvzCharacterPrefab.Spec spec ) => $"characters/assembled/{spec.Id}";

	protected override object Load() => LiveResources.Get( Path, Read );

	Model Read()
	{
		var db = Host.Database;
		if ( db is null ) return Model.Error;

		var skelRoot = db.GetPartition( spec.Skeleton )?.Root;
		if ( skelRoot is null ) return Model.Error;
		var skeleton = Skeleton.FromEbx( spec.Skeleton, skelRoot );
		var clips = PvzNpcClips.FindMotionClips( db, skeleton, spec.AnimPrefix, spec.IdleClip, spec.MoveClip );
		return FrostbiteModelLoader.BuildAssembled( Host, Path, meshes, skeleton, clips );
	}
}
