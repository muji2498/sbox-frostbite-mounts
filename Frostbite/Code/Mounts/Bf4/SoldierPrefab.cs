using System;
using System.Text.RegularExpressions;

namespace FrostbiteMounts.Bf4;

/// <summary>
/// A Battlefield 4 soldier as an NPC: the sandbox's combat NPC, its brain, senses, animation and hitboxes kept, wearing a kit's
/// own body in place of its clothes.
/// </summary>
sealed class SoldierPrefab( SoldierPrefab.Kit kit ) : ResourceLoader<Mount>
{
	/// <summary>An army's kit: the meshes its soldier is made of.</summary>
	public sealed record Kit( string Army, string Class, string[] Meshes )
	{
		public string Title => $"{ArmyTitle( Army )} {char.ToUpperInvariant( Class[0] )}{Class[1..]}";
		public string Path => $"entities/npcs/bf4_{Army}_{Class}.prefab";
	}

	// The NPC these are dressed from. Without it (outside the sandbox) there are no soldiers.
	const string Base = "entities/sents/npc/combat_npc.prefab";

	static string ArmyTitle( string army ) => army switch { "us" => "US", "ru" => "RU", "ch" => "CN", _ => army.ToUpperInvariant() };

	static readonly Regex Part = new( @"^characters/mp/(us|ru|ch)/(assault|engineer|support|recon)/\1_\2_(headgear|upperbody|lowerbody)\d*_mesh$", RegexOptions.IgnoreCase );

	/// <summary>
	/// Each army's kits, from the meshes there are: a headgear, an upper and a lower body. A kit without headgear of its own borrows
	/// its army's assault one.
	/// </summary>
	public static IEnumerable<Kit> Kits( Frostbite.AssetDatabase db )
	{
		var parts = db.Res.Keys.Select( k => Part.Match( k ) ).Where( m => m.Success )
			.GroupBy( m => (Army: m.Groups[1].Value.ToLowerInvariant(), Class: m.Groups[2].Value.ToLowerInvariant(), Part: m.Groups[3].Value.ToLowerInvariant()) )
			// The plain one before its alternatives (headgear before headgear02).
			.ToDictionary( g => g.Key, g => g.Select( m => m.Value ).OrderBy( n => n.Length ).ThenBy( n => n, StringComparer.Ordinal ).First() );

		foreach ( var (army, cls) in parts.Keys.Select( k => (k.Army, k.Class) ).Distinct().OrderBy( k => k.Army ).ThenBy( k => k.Class ) )
		{
			if ( !parts.TryGetValue( (army, cls, "upperbody"), out var upper ) || !parts.TryGetValue( (army, cls, "lowerbody"), out var lower ) ) continue;
			var head = parts.GetValueOrDefault( (army, cls, "headgear") ) ?? parts.GetValueOrDefault( (army, "assault", "headgear") );
			yield return new Kit( army, cls, head is null ? [upper, lower] : [upper, lower, head] );
		}
	}

	PrefabFile _prefab;

	protected override object Load()
	{
		if ( GameObject.GetPrefab( Base ) is not { } source ) return null;

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", kit.Title )
			.WithMetadata( "Group", Host.Title );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = source.Clone();
			root.BreakFromPrefab();
			root.Name = kit.Title;
			Dress( root );
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( _prefab is not null ) PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}

	void Dress( GameObject root )
	{
		var npc = root.Components.Get<Sandbox.Npcs.BaseNpc>( FindMode.EverythingInSelfAndDescendants );
		if ( npc?.Renderer is not SkinnedModelRenderer body ) return;
		npc.DisplayName = kit.Title;

		// Its clothes, and what picks and puts them on.
		foreach ( var worn in root.Components.GetAll<SkinnedModelRenderer>( FindMode.EverythingInDescendants ).Where( r => r.BoneMergeTarget == body ).ToList() )
			worn.GameObject.DestroyImmediate();
		foreach ( var dresser in root.Components.GetAll<Component>( FindMode.EverythingInSelfAndDescendants ).Where( c => c.GetType().Name is "NpcOutfits" or "Dresser" ).ToList() )
			dresser.Destroy();

		// The citizen still animates the soldier and takes its hits, unseen: each of its body groups has a choice of nothing.
		foreach ( var group in body.Model.Parts.All )
			if ( group.Choices.ToList().FindIndex( c => string.IsNullOrEmpty( c.Name ) ) is >= 0 and var none )
				body.SetBodyGroup( group.Name, none );

		foreach ( var mesh in kit.Meshes )
		{
			var model = Model.Load( $"mount://{Host.Ident}/{CitizenRig.PathOf( mesh )}" );
			if ( model is null || model.IsError ) continue;
			var part = new GameObject( body.GameObject, true, mesh[(mesh.LastIndexOf( '/' ) + 1)..] );
			var renderer = part.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.BoneMergeTarget = body;
		}
	}
}
