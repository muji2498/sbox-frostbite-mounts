using System;
using System.Linq;
using Frostbite.Levels;

namespace FrostbiteMounts;

/// <summary>
/// A prop that blows up when destroyed.
/// </summary>
public sealed class FrostbiteExplosive : Component, Component.IDamageable
{
	/// <summary>
	/// Names the prop the same on every player's machine.
	/// </summary>
	[Property] public string Key { get; set; }

	[Property] public string Mount { get; set; }

	[Property] public float Health { get; set; } = 1;

	/// <summary>
	/// What it's made of, in its level's material grid.
	/// </summary>
	[Property] public int[] Materials { get; set; }

	/// <summary>
	/// The level it's placed in, whose material grid scales a hit's damage by the material that dealt it against this
	/// one's, for games that do so.
	/// </summary>
	[Property] public string Level { get; set; }

	MaterialGrid _grid;

	MaterialGrid Grid
	{
		get
		{
			if ( _grid is null && Level is not null && Sandbox.Mounting.Directory.Get( Mount ) is FrostbiteGameMount { Database: { Conventions.MaterialGridDamage: true } db } )
				_grid = MaterialGrid.Of( db, Level );
			return _grid;
		}
	}

	/// <summary>
	/// Down to this health it burns, going off by itself after FuseMin to FuseMax seconds (FuseMax 0: it doesn't).
	/// </summary>
	[Property] public float FuseHealth { get; set; }
	[Property] public float FuseMin { get; set; }
	[Property] public float FuseMax { get; set; }
	[Property] public string FuseEffect { get; set; }

	/// <summary>
	/// Damage at the middle of the blast, falling to none at BlastRadius.
	/// </summary>
	[Property] public float BlastDamage { get; set; } = 150;
	[Property] public float BlastRadius { get; set; } = 200;

	/// <summary>
	/// Out to here (units) another explosive takes the blast's whole damage; past it the damage falls off to none at BlastRadius.
	/// </summary>
	[Property] public float InnerBlastRadius { get; set; }

	/// <summary>
	/// How hard the blast pushes what it hits.
	/// </summary>
	[Property] public float BlastForce { get; set; } = 1;

	/// <summary>
	/// What the blast hits with, in its level's material grid (-1: not known).
	/// </summary>
	[Property] public int BlastMaterial { get; set; } = -1;

	[Property] public string Effect { get; set; }
	[Property] public string Sound { get; set; }

	/// <summary>
	/// Seconds before it's back (0: it stays gone).
	/// </summary>
	[Property] public float RespawnMin { get; set; }
	[Property] public float RespawnMax { get; set; }

	float _damage;
	bool _gone;
	TimeUntil? _respawn;

	// The blast is dealt a moment after the damage that set it off, so a chain goes one after another.
	TimeUntil? _pending;

	// Burning: when it goes off (host), and its fire.
	TimeUntil? _fuse;
	bool _burning;
	GameObject _fire;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _gone || Key is null ) return;
		// Another explosive's blast: dealt below, with its falloff.
		if ( damage.Attacker?.Components.Get<FrostbiteExplosive>() is not null ) return;
		float amount = damage.Damage;
		if ( Grid is { } grid && FrostbiteCombatWeapon.MaterialOf( damage ) is var material and >= 0 )
			amount = grid.Damage( material, Materials ?? Array.Empty<int>() ).Apply( amount );
		if ( amount > 0 ) RequestDamage( Key, amount );
	}

	static FrostbiteExplosive Find( string key ) => Game.ActiveScene?.GetAllComponents<FrostbiteExplosive>().FirstOrDefault( e => e.Key == key );

	[Rpc.Host]
	static void RequestDamage( string key, float amount )
	{
		if ( Find( key ) is not { _gone: false, _pending: null } prop ) return;
		prop._damage += amount;
		if ( prop._damage >= prop.Health ) prop.SetOff();
		else if ( prop.FuseMax > 0 && !prop._burning && prop.Health - prop._damage <= prop.FuseHealth )
		{
			prop._fuse = Game.Random.Float( prop.FuseMin, prop.FuseMax );
			BroadcastIgnite( key );
		}
	}

	// Host only.
	void SetOff()
	{
		_fuse = null;
		float respawn = RespawnMax > 0 ? Game.Random.Float( RespawnMin, RespawnMax ) : 0;
		_pending = 0.1f;
		BroadcastExplode( Key, respawn );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastIgnite( string key ) => FrostbiteStreaming.Tell( () => Find( key ), prop => prop.Ignite() );

	void Ignite()
	{
		if ( _gone || _burning ) return;
		_burning = true;
		if ( string.IsNullOrEmpty( FuseEffect ) ) return;
		_fire = new GameObject( GameObject, true, "Fire" );
		_fire.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_fire.LocalPosition = Components.Get<ModelRenderer>()?.Model?.Bounds.Center ?? Vector3.Zero;
		var effect = _fire.AddComponent<FrostbiteEffect>( false );
		effect.Mount = Mount;
		effect.Effect = FuseEffect;
		effect.Enabled = true;
	}

	void Extinguish()
	{
		_burning = false;
		_fuse = null;
		if ( _fire.IsValid() ) _fire.Destroy();
		_fire = null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastExplode( string key, float respawn ) => FrostbiteStreaming.Tell( () => Find( key ), prop => prop.Explode( respawn ) );

	void Explode( float respawn )
	{
		if ( _gone ) return;
		_gone = true;
		_respawn = respawn > 0 ? respawn : null;
		Extinguish();
		SetVisible( false );

		var at = WorldTransform.PointToWorld( Components.Get<ModelRenderer>()?.Model?.Bounds.Center ?? Vector3.Zero );
		if ( !string.IsNullOrEmpty( Effect ) )
		{
			var go = new GameObject( true, "Explosion" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.WorldPosition = at;
			var effect = go.AddComponent<FrostbiteEffect>( false );
			effect.Mount = Mount;
			effect.Effect = Effect;
			effect.OneShot = true;
			effect.Enabled = true;
		}
		if ( !string.IsNullOrEmpty( Sound ) && SoundFile.Load( Sound ) is { } file )
		{
			var handle = Sandbox.Sound.PlayFile( file, 1, 1, 0, 0 );
			if ( handle.IsValid() ) { handle.Position = at; handle.Distance = 15000; }
		}
		_blastAt = at;
	}

	Vector3 _blastAt;

	protected override void OnUpdate()
	{
		if ( _fuse is { } fuse && fuse && !_gone && _pending is null && (Networking.IsHost || !Networking.IsActive) ) SetOff();
		if ( _pending is { } pending && pending )
		{
			_pending = null;
			if ( Networking.IsHost || !Networking.IsActive ) Blast( _blastAt );
		}
		if ( _gone && _respawn is { } back && back )
		{
			_gone = false;
			_respawn = null;
			_damage = 0;
			SetVisible( true );
		}
	}

	void Blast( Vector3 at )
	{
		var go = new GameObject( true, "Blast" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = at;
		var blast = go.AddComponent<RadiusDamage>( false );
		blast.Radius = BlastRadius;
		blast.DamageAmount = BlastDamage;
		blast.PhysicsForceScale = BlastForce;
		blast.Occlusion = true;
		blast.DamageOnEnabled = false;
		blast.Attacker = GameObject;
		go.AddComponent<FrostbiteBlast>().Material = BlastMaterial;
		blast.Apply();
		go.Destroy();

		foreach ( var other in Scene.GetAllComponents<FrostbiteExplosive>().ToList() )
		{
			if ( other == this || other._gone || other.Key is null ) continue;
			float distance = other.WorldTransform.PointToWorld( other.Components.Get<ModelRenderer>()?.Model?.Bounds.Center ?? Vector3.Zero ).Distance( at );
			if ( distance >= BlastRadius ) continue;
			float falloff = distance <= InnerBlastRadius ? 1 : 1 - (distance - InnerBlastRadius) / MathF.Max( BlastRadius - InnerBlastRadius, 1 );
			RequestDamage( other.Key, BlastDamage * falloff );
		}
	}

	void SetVisible( bool visible )
	{
		foreach ( var r in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) ) r.Enabled = visible;
		foreach ( var c in Components.GetAll<Collider>( FindMode.EverythingInSelf ) ) c.Enabled = visible;
	}
}
