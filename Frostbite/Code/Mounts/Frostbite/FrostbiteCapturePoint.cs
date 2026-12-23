using System;
using System.Collections.Generic;
using System.Linq;

namespace FrostbiteMounts;

/// <summary>
/// A level's capture point: who holds it and how far its flag is raised, shown on the flag.
/// The host owns the state. A menu or a game mode sets it outright with <see cref="SetState"/>; with <see cref="TeamOf"/> set,
/// players standing in the area take it the way the level's data says, faster the more of them there are.
/// </summary>
[Title( "Frostbite Capture Point" ), Category( "Frostbite" ), Icon( "flag" )]
public sealed class FrostbiteCapturePoint : Component
{
	/// <summary>
	/// The team (1 or 2) a player counts for, 0 for none. Set by a game mode; while it's null no one captures by standing in an area.
	/// </summary>
	public static Func<GameObject, int> TeamOf { get; set; }

	/// <summary>
	/// The level this point is in, as its logic names it.
	/// </summary>
	[Property] public string Key { get; set; }
	[Property] public int Index { get; set; }
	[Property] public string Label { get; set; }
	[Property] public string GameMode { get; set; }

	/// <summary>
	/// The area's outline on the ground, world space; with none, Radius around the point.
	/// </summary>
	[Property] public List<Vector3> Area { get; set; } = new();
	[Property] public float AreaHeight { get; set; }
	[Property] public float Radius { get; set; } = 400;

	[Property] public int InitialTeam { get; set; }
	[Property] public float TimeToGetControl { get; set; } = 20;
	[Property] public float TimeToLoseControl { get; set; } = 20;
	[Property] public float ReturnMultiplier { get; set; } = 1;
	[Property] public int MinPlayers { get; set; } = 1;
	[Property] public float MaxMultiplier { get; set; } = 4;
	[Property] public float AddedMultiplierPerPlayer { get; set; } = 0.34f;

	/// <summary>
	/// The faction id each team plays, team 1 first.
	/// </summary>
	[Property] public List<int> Factions { get; set; } = new() { 0, 1 };

	/// <summary>
	/// Display names for factions, indexed by faction id.
	/// </summary>
	[Property] public List<string> FactionNames { get; set; } = new();

	/// <summary>
	/// The flag's colour map per faction, then neutral; mount texture paths.
	/// </summary>
	[Property] public List<string> FlagTextures { get; set; } = new();

	/// <summary>
	/// The flag on the pole: its height follows <see cref="Control"/>.
	/// </summary>
	[Property] public FrostbiteMover Flag { get; set; }

	/// <summary>
	/// The team holding the point, 0 for none.
	/// </summary>
	public int Owner { get; private set; }

	/// <summary>
	/// The team raising an unheld point's flag, 0 for none.
	/// </summary>
	public int Raiser { get; private set; }

	/// <summary>
	/// How far the flag is up, 0 to 1: a held point's full is 1, and an unheld one is taken at 1.
	/// </summary>
	public float Control { get; private set; }

	/// <summary>
	/// The team whose flag flies, 0 for the neutral one.
	/// </summary>
	public int ShownTeam => Owner != 0 ? Owner : Raiser;

	public string FactionName( int faction ) => faction >= 0 && faction < FactionNames.Count ? FactionNames[faction] : faction >= 0 ? $"Faction {faction + 1}" : "Neutral";

	public string TeamName( int team ) => team is 1 or 2 && team - 1 < Factions.Count ? $"Team {team} ({FactionName( Factions[team - 1] )})" : "Neutral";

	protected override void OnStart()
	{
		Owner = InitialTeam;
		Control = Owner != 0 ? 1 : 0;
		Show();
	}

	public bool Contains( Vector3 position )
	{
		if ( Area.Count < 3 )
		{
			var d = position - WorldPosition;
			return d.WithZ( 0 ).Length <= Radius && MathF.Abs( d.z ) <= Radius;
		}
		float bottom = Area.Min( p => p.z );
		if ( position.z < bottom - 100 || position.z > bottom + AreaHeight ) return false;
		bool inside = false;
		for ( int i = 0, j = Area.Count - 1; i < Area.Count; j = i++ )
		{
			var a = Area[i];
			var b = Area[j];
			if ( (a.y > position.y) != (b.y > position.y) && position.x < (b.x - a.x) * (position.y - a.y) / (b.y - a.y) + a.x ) inside = !inside;
		}
		return inside;
	}

	/// <summary>
	/// Sets who holds the point and how far its flag is up, for everyone. Host only.
	/// </summary>
	public void SetState( int owner, float control, int raiser = 0 )
	{
		if ( Networking.IsActive && !Networking.IsHost ) return;
		Broadcast( Key, Index, owner, owner != 0 ? 0 : raiser, Math.Clamp( control, 0, 1 ) );
	}

	/// <summary>
	/// Gives the point to a team with its flag all the way up, or leaves it unheld with the flag down. Host only.
	/// </summary>
	public void SetOwner( int team ) => SetState( team, team != 0 ? 1 : 0 );

	public void ResetState() => SetOwner( InitialTeam );

	static FrostbiteCapturePoint Find( string key, int index ) =>
		Game.ActiveScene?.GetAllComponents<FrostbiteCapturePoint>().FirstOrDefault( p => p.Key == key && p.Index == index );

	[Rpc.Host]
	public static void RequestOwner( string key, int index, int team )
	{
		if ( FrostbiteLogic.Allowed( Rpc.Caller ) ) Find( key, index )?.SetOwner( team );
	}

	[Rpc.Host]
	public static void RequestReset( string key )
	{
		if ( !FrostbiteLogic.Allowed( Rpc.Caller ) ) return;
		foreach ( var point in Game.ActiveScene.GetAllComponents<FrostbiteCapturePoint>().Where( p => p.Key == key ).ToList() ) point.ResetState();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Broadcast( string key, int index, int owner, int raiser, float control )
	{
		if ( Find( key, index ) is not { } point ) return;
		(point.Owner, point.Raiser, point.Control) = (owner, raiser, control);
		point.Show();
	}

	TimeSince _sent;

	protected override void OnFixedUpdate()
	{
		if ( TeamOf is not { } teamOf || Networking.IsActive && !Networking.IsHost ) return;
		int one = 0, two = 0;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !Contains( player.WorldPosition ) ) continue;
			switch ( teamOf( player.GameObject ) )
			{
				case 1: one++; break;
				case 2: two++; break;
			}
		}

		var (owner, raiser, control) = Step( one, two, Time.Delta );
		bool changed = owner != Owner || raiser != Raiser;
		if ( !changed && control == Control ) return;
		if ( changed || _sent > 0.25f || control is 0 or 1 )
		{
			_sent = 0;
			Broadcast( Key, Index, owner, raiser, control );
		}
		else
		{
			(Owner, Raiser, Control) = (owner, raiser, control);
			Show();
		}
	}

	// A lone side in the area winds the enemy's flag down, then raises its own; held, the flag climbs back by itself.
	(int Owner, int Raiser, float Control) Step( int one, int two, float dt )
	{
		int owner = Owner, raiser = Raiser;
		float control = Control;
		int team = one > 0 && two == 0 ? 1 : two > 0 && one == 0 ? 2 : 0;
		int count = team == 1 ? one : two;
		if ( team == 0 || count < MinPlayers )
		{
			if ( one > 0 && two > 0 ) return (owner, raiser, control);
			if ( owner != 0 ) control = MathF.Min( 1, control + ReturnMultiplier * dt / TimeToGetControl );
			else if ( control > 0 ) control = MathF.Max( 0, control - ReturnMultiplier * dt / TimeToLoseControl );
			if ( owner == 0 && control == 0 ) raiser = 0;
			return (owner, raiser, control);
		}

		float rate = MathF.Min( MaxMultiplier, 1 + AddedMultiplierPerPlayer * (count - 1) ) * dt;
		if ( owner == team ) return (owner, 0, MathF.Min( 1, control + rate / TimeToGetControl ));
		if ( owner != 0 || (raiser != team && control > 0) )
		{
			control -= rate / TimeToLoseControl;
			if ( control > 0 ) return (owner, raiser, control);
			return (0, team, 0);
		}
		control += rate / TimeToGetControl;
		return control >= 1 ? (team, 0, 1) : (0, team, control);
	}

	static readonly Dictionary<string, Material> Looks = new();
	int _shownLook = -1;

	void Show()
	{
		if ( !Flag.IsValid() ) return;
		Flag.HeldAt = Control;
		int team = ShownTeam;
		int look = team is 1 or 2 && team - 1 < Factions.Count ? Factions[team - 1] : 3;
		if ( look == _shownLook ) return;
		_shownLook = look;
		if ( look >= FlagTextures.Count || string.IsNullOrEmpty( FlagTextures[look] ) ) return;
		foreach ( var renderer in Flag.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			var baseMaterial = renderer.Model?.Materials.FirstOrDefault();
			if ( baseMaterial is null ) continue;
			var path = FlagTextures[look];
			var cacheKey = $"{baseMaterial.ResourcePath}|{path}";
			if ( !Looks.TryGetValue( cacheKey, out var material ) || material is null )
			{
				if ( Texture.Load( path, false ) is not { IsValid: true } texture ) continue;
				material = baseMaterial.CreateCopy();
				material.Set( "g_tColor", texture );
				Looks[cacheKey] = material;
			}
			renderer.MaterialOverride = material;
		}
	}
}
