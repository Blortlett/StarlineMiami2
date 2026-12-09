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

	/// <summary>These are test tools: only the host may send them (a client in a game build can't make everyone teleport
	/// or build stations), and the host only takes reports while it runs in the editor.</summary>
	static bool FromHost => !Networking.IsActive || Rpc.Caller is not Connection c || c.IsHost;

	/// <summary>Host: ask everyone (the host included) for a report.</summary>
	public static void RequestReports()
	{
		Reports.Clear();
		Report();
	}

	[Rpc.Broadcast]
	static void Report()
	{
		if ( !FromHost ) return;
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
		var mine = PlayerPilot.Local?.Character;
		var me = mine.IsValid() ? $"me {mine.GameObject.Parent?.Name}/{mine.Ship?.GameObject.Name} @{mine.WorldPosition.x:0},{mine.WorldPosition.y:0} cam @{scene.Camera?.WorldPosition.x:0},{scene.Camera?.WorldPosition.y:0} home {PlayerPilot.Local?.HomeShip?.DisplayName ?? "-"} credits {PlayerInventory.Local?.Credits}" : "me -";
		var traffic = string.Join( ",", scene.GetAllComponents<Ship>().Where( x => !x.IsStatic && x.GameObject.Name.Contains( "(home" ) == false )
			.GroupBy( x => SectorStreamer.At( x.WorldPosition )?.DisplayName ?? "space" ).Select( g => $"{g.Key} {g.Count()} (x sum {g.Sum( x => (int)x.WorldPosition.x )})" ) );
		var pcs = string.Join( " ", scene.GetAllComponents<PlayerCharacter>().Select( c =>
			$"{c.GameObject.Id.ToString()[..6]}{(c.IsProxy ? "p" : "")}/{c.Network.Owner?.DisplayName ?? "-"}/pilot {(c.Player.IsValid() ? c.Player.GameObject.Id.ToString()[..6] : "-")}" ) );
		var pilots = string.Join( " ", scene.GetAllComponents<PlayerPilot>().Select( p =>
			$"{p.GameObject.Id.ToString()[..6]}{(p.IsProxy ? "p" : "")}{(p.GameObject.Network.Active ? "n" : "")}" ) );
		var locks = HouseLocks.Of( scene );
		var home = PlayerPilot.Local?.HomeHouse;
		var it0 = mine.IsValid() ? mine.Interior : null;
		var houses = $"home {PlayerPilot.Local?.HomeHouseId.ToString()[..8]} = {home?.DisplayName ?? "none"} key {(mine.IsValid() ? HouseLocks.KeyOf( mine ) : "-")} owner {locks?.OwnerOf( home )} "
			+ $"locked {locks?.IsLocked( home )} allows-me {(mine.IsValid() ? locks?.Allows( home, mine ) : null)} locked-houses {locks?.LockedCount} doors {scene.GetAllComponents<Door>().Count()} "
			+ $"loaded [{(it0.IsValid() ? string.Join( ",", it0.Sections.Where( x => x.IsLoaded ).Select( x => $"{x.GameObject.Name.Replace( "Section ", "" )}:{x.GameObject.Children.Sum( c => c.Children.Count )}/{x.Content?.ResourcePath}" ) ) : "-")}] "
			+ $"renderers {scene.GetAllComponents<ModelRenderer>().Count()}";
		var line = $"[{who}] {houses} | pcs: {pcs} | pilots: {pilots} | {me} | ships: {traffic} | sectors: {sectors} | rocks: {rocks} | {np} | stations: {string.Join( "; ", stations )} | chars: {string.Join( ", ", chars )} | at: {string.Join( " ", at )}";
		Log.Info( "NetDiag " + line );
		Back( line );
	}

	/// <summary>Test of a site appearing mid-game (as a sector loading will): every machine builds the same station at
	/// <paramref name="position"/> with ids from <paramref name="siteId"/>; nothing about it is sent over the network.</summary>
	[Rpc.Broadcast]
	public static void BuildTestSite( Guid siteId, Vector3 position )
	{
		if ( !FromHost ) return;
		var prefab = ResourceLibrary.Get<PrefabFile>( "prefabs/stations/trade_station.prefab" );
		var holder = new GameObject( true, "Test Site" );
		holder.NetworkMode = NetworkMode.Never;
		holder.WorldPosition = position;
		var site = SiteSpawn.Instantiate( prefab, siteId, holder );
		site.Name = "Test Station";
		Log.Info( $"NetDiag built test site {site.Id}" );
	}

	/// <summary>Test of a client going somewhere the host hasn't loaded: every client loads the sector itself and moves its
	/// character aboard that sector's station (as the admin teleports do). The host should load the sector too (the client
	/// tells it, <see cref="SectorStreamer"/>) and see the client's character aboard.</summary>
	[Rpc.Broadcast]
	public static void ClientsToSector( string sectorName )
	{
		if ( Networking.IsHost || !FromHost ) return;
		var me = PlayerPilot.Local?.Character;
		var sector = SectorStreamer.Sectors.FirstOrDefault( s => s.DisplayName == sectorName );
		var root = SectorStreamer.Of( Game.ActiveScene )?.Ensure( sector );
		var station = root.IsValid() ? root.GetComponentsInChildren<Ship>().FirstOrDefault( s => s.IsStatic && s.GetComponentInChildren<ShipInterior>().IsValid() ) : null;
		if ( me.IsValid() && station.IsValid() ) { me.AllowAdminMove( sector ); me.MoveAboard( station ); }
		Log.Info( $"NetDiag client to {sectorName}: {(me.IsValid() && station.IsValid() ? station.GameObject.Name : "failed")} root @{root?.WorldPosition} station @{station?.WorldPosition} me @{me?.WorldPosition} local {me?.LocalPosition} parent {me?.GameObject.Parent?.Name}" );
	}

	/// <summary>Jump test: every client gets its first starter ship, boards it and parks it at <paramref name="at"/>.
	/// (The host then fills its tank: fuel is the host's.)</summary>
	[Rpc.Broadcast]
	public static async void ClientsTakeShip( Vector3 at )
	{
		if ( Networking.IsHost || !FromHost ) return;
		var pilot = PlayerPilot.Local;
		if ( pilot is null ) return;
		if ( !pilot.HomeShip.IsValid() ) pilot.SwapHomeShip( 0 );
		for ( int i = 0; i < 50 && !pilot.HomeShip.IsValid(); i++ ) await GameTask.DelayRealtimeSeconds( 0.1f );
		var ship = pilot.HomeShip;
		if ( !ship.IsValid() ) { Back( "client: no ship" ); return; }
		ship.WorldPosition = at.WithZ( ship.WorldPosition.z );
		ship.SetMotion( Vector3.Zero, 0 );
		await GameTask.DelayRealtimeSeconds( 0.5f );
		if ( pilot.Character.Ship != ship ) { pilot.Character.AllowAdminMove( null ); pilot.Character.MoveAboard( ship ); }
		await GameTask.DelayRealtimeSeconds( 1f );
		Back( $"client: aboard {pilot.Character.Ship?.DisplayName} @{ship.WorldPosition}" );
	}

	/// <summary>Jump test: every client's home ship jumps to <paramref name="sectorName"/>.</summary>
	[Rpc.Broadcast]
	public static void ClientsJump( string sectorName )
	{
		if ( Networking.IsHost || !FromHost ) return;
		var ship = PlayerPilot.Local?.HomeShip;
		var sector = SectorStreamer.Sectors.FirstOrDefault( s => s.DisplayName == sectorName );
		Back( $"client: jump to {sectorName}: {(ship.IsValid() ? ship.StartJump( sector ) ?? "started" : "no ship")}" );
	}

	[Rpc.Host]
	static void Back( string line )
	{
		if ( !Game.IsEditor ) return;
		Reports.Add( line );
		Log.Info( "NetDiag got " + line );
	}
}
