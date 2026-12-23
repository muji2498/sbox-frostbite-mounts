using System;

namespace FrostbiteMounts;

/// <summary>
/// Shared pieces of the Frostbite weapon prefabs.
/// </summary>
static class FrostbiteWeapons
{
	public record struct Motion( float Punch, float ReloadDuration, bool IncrementalReload, float DeployDuration,
		FrostbiteWeaponModel.CycleAction Cycle, float CycleDuration, bool Sidearm );

	public static FrostbiteWeaponModel AddWeaponModel( GameObject go, Model model, Vector3 muzzle, Vector3? eject, Vector3 offset, bool viewModel, Motion motion, bool brass )
	{
		var holder = new GameObject( go, true, "model" );
		holder.LocalPosition = offset;

		var renderer = holder.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		if ( viewModel )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			// A gun floating on the camera mustn't throw a shadow into the world.
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		var muzzleGo = new GameObject( holder, true, "muzzle" );
		muzzleGo.LocalPosition = muzzle;

		GameObject ejectGo = null;
		if ( eject is { } e )
		{
			ejectGo = new GameObject( holder, true, "eject" );
			ejectGo.LocalPosition = e;
			ejectGo.LocalRotation = Rotation.FromYaw( -90 ); // brass flies out to the right
		}

		var weaponModel = go.AddComponent<FrostbiteWeaponModel>();
		weaponModel.Renderer = renderer;
		weaponModel.MuzzleGameObject = muzzleGo;
		weaponModel.ShellEjectGameObject = ejectGo;
		if ( !brass ) weaponModel.EjectBrass = null;

		weaponModel.Pivot = holder;
		weaponModel.Animate = viewModel;
		weaponModel.Punch = motion.Punch;
		weaponModel.ReloadDuration = motion.ReloadDuration;
		weaponModel.IncrementalReload = motion.IncrementalReload;
		weaponModel.DeployDuration = motion.DeployDuration;
		weaponModel.Cycle = motion.Cycle;
		weaponModel.CycleDuration = motion.CycleDuration;
		weaponModel.Sidearm = motion.Sidearm;

		var b = model.Bounds;
		float back = b.Mins.x;
		weaponModel.RotationCenter = new Vector3( back + (muzzle.x - back) * 0.35f, b.Center.y, b.Center.z );
		return weaponModel;
	}

	// The auto-fit frames the skinned renderer's bounds, which take in bones far from the gun.
	public static void AddThumbnailCamera( GameObject root, Model model, Vector3 muzzle )
	{
		var b = model.Bounds;
		float back = b.Mins.x;
		float length = MathF.Max( muzzle.x - back, 4 );
		var center = new Vector3( back + length * 0.5f, b.Center.y, b.Center.z );

		const float fov = 20;
		float distance = length * 0.56f / MathF.Tan( fov * 0.5f * MathF.PI / 180f );

		var go = new GameObject( root, true, "thumbnail_camera" );
		go.LocalPosition = center + new Vector3( 0, -distance, 0 );
		go.LocalRotation = Rotation.LookAt( Vector3.Left ); // +X (the muzzle) reads to the right

		var camera = go.AddComponent<ThumbnailCamera>();
		camera.FieldOfView = fov;
		camera.FitToBounds = false;
	}

	// The front-most point of the mesh: weapon meshes point down +X after conversion.
	public static Vector3 MuzzlePosition( Frostbite.AssetDatabase db, string meshName, Model model )
	{
		try
		{
			var res = db.Res[meshName];
			var meshSet = db.ReadMeshSet( res );
			var lod = meshSet.Lods[0];
			var buffer = db.GetLodBuffer( lod );

			float maxX = float.MinValue;
			var tips = new List<Vector3>();
			foreach ( var section in lod.Sections )
			{
				if ( string.IsNullOrEmpty( section.MaterialName ) ) continue;
				foreach ( var p in db.DecodeSection( buffer, lod, section ).Positions )
				{
					var v = FrostbiteModelLoader.ConvertPosition( p );
					if ( v.x > maxX + 0.5f ) { maxX = v.x; tips.Clear(); }
					if ( v.x >= maxX - 0.5f ) tips.Add( v );
				}
			}

			if ( tips.Count > 0 )
			{
				var avg = Vector3.Zero;
				foreach ( var t in tips ) avg += t;
				return avg / tips.Count;
			}
		}
		catch { }

		var b = model.Bounds;
		return new Vector3( b.Maxs.x, b.Center.y, b.Center.z );
	}

	// Frostbite has no eject attachment on the 3p mesh, so it's placed from the bounds.
	public static Vector3 EjectPosition( Model model, Vector3 muzzle )
	{
		var b = model.Bounds;
		float x = MathF.Max( b.Mins.x, 0 ) + MathF.Max( muzzle.x - MathF.Max( b.Mins.x, 0 ), 1 ) * 0.2f;
		return new Vector3( x, b.Mins.y * 0.5f + b.Center.y * 0.5f, muzzle.z + 0.6f );
	}
}
