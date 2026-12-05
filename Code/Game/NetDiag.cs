using System;

namespace SpaceBox;

/// <summary>
/// Multiplayer test helper: the host asks every machine to describe its world (<see cref="RequestReports"/>), and each
/// one sends back a line - the stations it has, their ids, sections loaded, and where every character is parented - which
/// the host logs (and keeps in <see cref="Reports"/>). Used by Tools/tests to check clients see the same world as the host.
/// </summary>
public static class NetDiag
{
	public static readonly List<string> Reports = new();

	/// <summary>Host: ask everyone (the host included) for a report.</summary>
	public static void RequestReports()
	{
		Reports.Clear();
		Report();
	}

	[Rpc.Broadcast]
	static void Report()
	{
		var scene = Game.ActiveScene;
		if ( scene is null ) return;
		var who = Networking.IsHost ? "host" : $"client {Connection.Local?.DisplayName}";
		var stations = scene.GetAllComponents<Ship>().Where( s => s.IsStatic ).Select( s =>
		{
			var it = s.GetComponentInChildren<ShipInterior>();
			return $"{s.GameObject.Name}#{s.GameObject.Id.ToString()[..8]} sections {it?.Sections.Count(x => x.IsLoaded)}/{it?.Sections.Count} walls {it?.Walls.Count} houses {StationHouse.In( s ).Count()}";
		} );
		var chars = CharacterBase.All.Where( c => c.IsValid() ).Select( c =>
			$"{(c is PlayerCharacter ? "P" : "N")}:{c.GameObject.Parent?.Name ?? "(root)"}" ).GroupBy( x => x ).Select( g => $"{g.Key} x{g.Count()}" );
		var at = CharacterBase.All.Where( c => c.IsValid() ).OrderBy( c => c.GameObject.Id )
			.Select( c => $"{c.GameObject.Id.ToString()[..6]}@{MathF.Round( c.WorldPosition.x / 100 )},{MathF.Round( c.WorldPosition.y / 100 )}" );
		var nps = scene.GetAllComponents<NetParent>().ToList();
		var np = $"netparent {nps.Count}: empty {nps.Count( n => n.ParentId == Guid.Empty )}, found {nps.Count( n => n.ParentId != Guid.Empty && scene.Directory.FindByGuid( n.ParentId ).IsValid() )}, proxies {nps.Count( n => n.IsProxy )}, attached {nps.Count( n => n.GameObject.Parent is { } p && !(p is Scene) && p.Id == n.ParentId )}";
		var streamer = SectorStreamer.Of( scene );
		var sectors = streamer is null ? "-" : string.Join( ",", streamer.LoadedSectors.Select( x => $"{x.DisplayName}#{streamer.RootOf( x ).Id.ToString()[..8]}" ) )
			+ $" (roots {scene.Children.Count( c => c.Name.StartsWith( "Sector " ) )})";
		var field = scene.GetAllComponents<AsteroidField>().FirstOrDefault();
		var rocks = field is null ? "-" : $"field#{field.GameObject.Id.ToString()[..8]} " + string.Join( " ", Enumerable.Range( 0, 8 ).Select( i => field.RockById( i ) )
			.Where( r => r is not null ).Select( r => $"{r.RockId}:{(r.IsDepleted ? "x" : r.Remaining.ToString())}" ) );
		var line = $"[{who}] sectors: {sectors} | rocks: {rocks} | {np} | stations: {string.Join( "; ", stations )} | chars: {string.Join( ", ", chars )} | at: {string.Join( " ", at )}";
		Log.Info( "NetDiag " + line );
		Back( line );
	}

	/// <summary>Test of a site appearing mid-game (as a sector loading will): every machine builds the same station at
	/// <paramref name="position"/> with ids from <paramref name="siteId"/>; nothing about it is sent over the network.</summary>
	[Rpc.Broadcast]
	public static void BuildTestSite( Guid siteId, Vector3 position )
	{
		var prefab = ResourceLibrary.Get<PrefabFile>( "prefabs/stations/trade_station.prefab" );
		var holder = new GameObject( true, "Test Site" );
		holder.NetworkMode = NetworkMode.Never;
		holder.WorldPosition = position;
		var site = SiteSpawn.Instantiate( prefab, siteId, holder );
		site.Name = "Test Station";
		Log.Info( $"NetDiag built test site {site.Id}" );
	}

	[Rpc.Host]
	static void Back( string line )
	{
		Reports.Add( line );
		Log.Info( "NetDiag got " + line );
	}
}
