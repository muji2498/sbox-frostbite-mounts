using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts.PvzGw2;

/// <summary>
/// A Plants vs. Zombies Garden Warfare 2 character as a spawnable NPC prefab, assembled from its native body, head,
/// arms and gear meshes and animated on its own skeleton.
/// </summary>
sealed class PvzCharacterPrefab( PvzCharacterPrefab.Spec spec ) : ResourceLoader<Mount>
{
	public sealed record Spec(
		string Id,
		string Title,
		string Team,
		string FolderKey,
		string Stem,
		string Skeleton,
		string AnimPrefix,
		string IdleClip,
		string MoveClip,
		string AttackClip,
		float Health,
		float Speed,
		float Range,
		float Damage,
		float Cooldown,
		bool IsMelee,
		Color ProjectileColor,
		float Radius = 20f,
		float Height = 64f )
	{
		public string Path => $"entities/npcs/pvzgw2_{Id}.prefab";
	}

	static readonly string[] Slots = { "body", "costume", "head", "arms", "backpack", "headprop", "faceprop" };

	public static readonly Spec[] Roster =
	{
		// Plants
		new( "peashooter", "Peashooter", "Plants", "peashooter", "defaultpea",
			"characters/plants/playable/peashooter/peashooter_skeleton", "Peashooter",
			"PeaShooter_Idle_Face", "Peashooter_Loco_Walk_Fwd_Aim_Up", "PeaShooter_Primary_Fire_Rapid",
			125f, 175f, 900f, 25f, 0.85f, false, new Color( 0.25f, 0.95f, 0.25f ), 18f, 54f ),
		new( "sunflower", "Sunflower", "Plants", "sunflower", "defaultflower",
			"characters/plants/playable/sunflower/sunflower_skeleton", "Sunflower",
			"Sunflower_Idle_Face", "Sunflower_Loco_Run_Fwd_Aim_Up", "Sunflower_Primary_Fire",
			110f, 180f, 850f, 14f, 0.35f, false, new Color( 1.0f, 0.9f, 0.2f ), 18f, 56f ),
		new( "chomper", "Chomper", "Plants", "chomper", "chomper",
			"characters/plants/playable/chomper/chomper_skeleton", "Chomper",
			"Chomper_Idle_Layer_Body", "Chomper_Loco_Walk_Fwd_Aim_Down", "Chomper_Chomp_Attack_Loop",
			175f, 195f, 85f, 35f, 0.75f, true, new Color( 0.7f, 0.2f, 0.9f ), 24f, 58f ),
		new( "cactus", "Cactus", "Plants", "cactus", "defaultcactus",
			"characters/plants/playable/cactus/cactus_skeleton", "Cactus",
			"Cactus_Idle_Face", "SniperCactus_Loco_Run_Left_Aim_Up", "SniperCactus_Primary_Fire_Gatling",
			125f, 155f, 1300f, 30f, 0.95f, false, new Color( 0.4f, 0.85f, 0.3f ), 18f, 68f ),
		new( "citron", "Citron", "Plants", "citron", "citrus",
			"characters/plants/playable/citron/citron_skeleton", "Citron",
			"Citron_Idle_Poses", "Citron_Loco_Walk_Fwd", "Citron_Primary_Fire_Down",
			200f, 170f, 850f, 18f, 0.45f, false, new Color( 1.0f, 0.55f, 0.1f ), 26f, 56f ),
		new( "rose", "Rose", "Plants", "rose", "defaultrose",
			"characters/plants/playable/rose/rose_skeleton", "Rose",
			"Rose_Idle", "Rose_Loco_Walk_Fwd", "Rose_Primary_Fire_Down",
			100f, 170f, 950f, 16f, 0.5f, false, new Color( 1.0f, 0.3f, 0.7f ), 18f, 66f ),
		new( "corn", "Kernel Corn", "Plants", "assaultcorn", "defaultcorn",
			"characters/plants/playable/assaultcorn/assaultcorn_skeleton", "AssaultCorn",
			"AssaultCorn_Loco_Idle_Pose", "AssaultCorn_Loco_Primary_Walk_Fwd_Up", "AssaultCorn_Ability_Leap_Attack",
			150f, 170f, 900f, 15f, 0.35f, false, new Color( 1.0f, 0.82f, 0.2f ), 20f, 64f ),
		new( "torchwood", "Torchwood", "Plants", "torchwood", "torchwood",
			"characters/plants/playable/torchwood/torchwood_skeleton", "Torchwood",
			"Torchwood_Idle_LookAround", "Torchwood_Loco_Walk_Fwd", "Torchwood_FireBreath",
			275f, 145f, 750f, 22f, 0.4f, false, new Color( 1.0f, 0.4f, 0.08f ), 30f, 82f ),

		// Zombies
		new( "soldier", "Foot Soldier", "Zombies", "soldier", "soldier",
			"characters/zombie/playable/soldier/soldier_skeleton", "Soldier",
			"Soldier_Soldier_Quest_Idle", "Soldier_Walk_Fwd_Aim_Down", "Soldier_RPG_Fire_ParkRanger",
			125f, 175f, 950f, 16f, 0.4f, false, new Color( 0.65f, 0.25f, 1.0f ), 18f, 68f ),
		new( "scientist", "Scientist", "Zombies", "scientist", "scientist",
			"characters/zombie/playable/scientist/scientist_skeleton", "Scientist",
			"Scientist_Idle_Layer_Body", "Scientist_Loco_Walk_Fwd", null,
			100f, 185f, 550f, 32f, 0.9f, false, new Color( 0.8f, 0.3f, 1.0f ), 18f, 66f ),
		new( "engineer", "Engineer", "Zombies", "engineer", "engineer",
			"characters/zombie/playable/engineer/engineer_skeleton", "Engineer",
			"Engineer_BoltThrower_Idle", "Engineer_Jackhammer_Loco_Run_Fwd", "Engineer_BoltThrower_Fire",
			125f, 155f, 850f, 26f, 0.9f, false, new Color( 0.95f, 0.65f, 0.2f ), 22f, 64f ),
		new( "allstar", "All-Star", "Zombies", "allstar", "allstar",
			"characters/zombie/playable/allstar/allstar_skeleton", "AllStar",
			"AllStar_Loco_Idle", "AllStar_Loco_Walk_Fwd_Aim_Up", null,
			200f, 155f, 850f, 14f, 0.28f, false, new Color( 0.9f, 0.35f, 0.15f ), 26f, 74f ),
		new( "imp", "Imp", "Zombies", "imp", "default",
			"characters/zombie/playable/imp/imp_skeleton", "Imp",
			"Imp_Idle", "Imp_Loco_Walk_Fwd", "Imp_Primary_Fire_Right",
			75f, 210f, 750f, 12f, 0.28f, false, new Color( 0.3f, 0.85f, 1.0f ), 14f, 40f ),
		new( "superbrainz", "Super Brainz", "Zombies", "superhero", "captainbrainz",
			"characters/zombie/playable/superhero/superhero_skeleton", "SuperHero",
			"SuperHero_Primary_Idle", "SuperHero_Loco_Walk_Fwd", "SuperHero_Primary_Attack_02",
			200f, 195f, 85f, 34f, 0.7f, true, new Color( 0.65f, 0.2f, 1.0f ), 22f, 76f ),
		new( "deadbeard", "Captain Deadbeard", "Zombies", "pirate", "pirate",
			"characters/zombie/playable/pirate/pirate_skeleton", "Pirate",
			"Pirate_Pirate_Quest_Idle", "Pirate_Loco_Walk_Fwd_Aim_Down", "Pirate_Primary_Fire_Gull_Loop",
			125f, 160f, 1250f, 28f, 0.95f, false, new Color( 1.0f, 0.55f, 0.2f ), 18f, 68f ),
		new( "hovergoat", "Hover Goat-3000", "Zombies", "goat", "default",
			"characters/zombie/playable/goat/goat_skeleton", "Goat",
			null, null, null,
			125f, 190f, 900f, 15f, 0.35f, false, new Color( 0.2f, 0.95f, 1.0f ), 20f, 62f ),
		new( "browncoat", "Browncoat Zombie", "Zombies", "browncoat", "default",
			"_pvz/animations/characters/zombies/browncoatzombie/rigandmodel/browncoatzombie_skeleton", "Browncoat",
			"Browncoat_Idle_Turn_Left", "Browncoat_Loco_Walk_Fwd", "Browncoat_Action_Melee_Attack",
			80f, 130f, 70f, 18f, 1.0f, true, new Color( 0.55f, 0.85f, 0.35f ), 16f, 64f ),
	};

	public static IEnumerable<(Spec Spec, string[] Meshes)> Available( Frostbite.AssetDatabase db )
	{
		foreach ( var spec in Roster )
		{
			if ( !db.Ebx.ContainsKey( spec.Skeleton ) ) continue;
			var meshes = FindMeshes( db, spec );
			if ( meshes.Length > 0 ) yield return (spec, meshes);
		}
	}

	static string[] FindMeshes( Frostbite.AssetDatabase db, Spec spec )
	{
		var parts = new List<string>();
		foreach ( var slot in Slots )
		{
			var match = db.Res.Keys.Where( k => k.StartsWith( "characters/", StringComparison.OrdinalIgnoreCase )
				&& k.Contains( $"/{spec.FolderKey}/{slot}/", StringComparison.OrdinalIgnoreCase )
				&& k.EndsWith( "_mesh", StringComparison.OrdinalIgnoreCase )
				&& (k.EndsWith( $"_{spec.Stem}_mesh", StringComparison.OrdinalIgnoreCase )
					|| k.EndsWith( "_default_mesh", StringComparison.OrdinalIgnoreCase )
					|| k.EndsWith( $"_{spec.FolderKey}_mesh", StringComparison.OrdinalIgnoreCase )) )
				.OrderBy( k => k.EndsWith( $"_{spec.Stem}_mesh", StringComparison.OrdinalIgnoreCase ) ? 0 : 1 )
				.ThenBy( k => k.Length )
				.FirstOrDefault();
			if ( match is not null ) parts.Add( match );
		}
		return parts.ToArray();
	}

	PrefabFile _prefab;
	string[] _meshes;

	public PvzCharacterPrefab( Spec spec, string[] meshes ) : this( spec ) => _meshes = meshes;

	protected override object Load()
	{
		var meshes = _meshes ?? (Host.Database is { } db ? FindMeshes( db, spec ) : Array.Empty<string>());
		if ( meshes.Length == 0 ) return null;

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", spec.Title )
			.WithMetadata( "Group", $"{Host.Title} ({spec.Team})" );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, spec.Title );

			var collider = root.Components.Create<CapsuleCollider>();
			collider.Radius = spec.Radius;
			collider.Start = Vector3.Up * spec.Radius;
			collider.End = Vector3.Up * Math.Max( spec.Height - spec.Radius, spec.Radius + 4f );

			var agent = root.Components.Create<NavMeshAgent>();
			agent.Radius = spec.Radius;
			agent.Height = spec.Height;
			agent.MaxSpeed = spec.Speed;

			var bodyGo = new GameObject( root, true, "Body" );
			var body = bodyGo.Components.Create<SkinnedModelRenderer>();
			body.Model = Model.Load( $"mount://{Host.Ident}/{meshes[0]}.vmdl" );

			for ( int i = 1; i < meshes.Length; i++ )
			{
				var mesh = meshes[i];
				var partGo = new GameObject( bodyGo, true, mesh[(mesh.LastIndexOf( '/' ) + 1)..] );
				var part = partGo.Components.Create<SkinnedModelRenderer>();
				part.Model = Model.Load( $"mount://{Host.Ident}/{mesh}.vmdl" );
				part.BoneMergeTarget = body;
			}

			var npc = root.Components.Create<PvzNpc>();
			npc.DisplayName = spec.Title;
			npc.Team = spec.Team;
			npc.SkeletonPath = spec.Skeleton;
			npc.AnimPrefix = spec.AnimPrefix;
			npc.IdleClip = spec.IdleClip;
			npc.MoveClip = spec.MoveClip;
			npc.AttackClip = spec.AttackClip;
			npc.MaxHealth = spec.Health;
			npc.MoveSpeed = spec.Speed;
			npc.AttackRange = spec.Range;
			npc.AttackDamage = spec.Damage;
			npc.AttackCooldown = spec.Cooldown;
			npc.IsMelee = spec.IsMelee;
			npc.ProjectileColor = spec.ProjectileColor;
			npc.Renderer = body;
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( _prefab is not null ) PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
