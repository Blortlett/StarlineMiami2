// Ambience zones: house loop inside a standing house, street loop on the road / in a ruin, nothing in the hub.
// PLAY MODE (offline or as host). Teleports the local player around; returns a JSON summary.
// Expect: road Street, lived house room House, ruin room Street, hub None; sounds playing match the zone.
var pilot = SpaceBox.PlayerPilot.Local;
var me = pilot?.Character;
if ( me is null ) return "Need play mode";
if ( !me.IsOnFoot ) pilot.LeaveHelm();
var r = new System.Collections.Generic.Dictionary<string, object>();

async Task<string> At( string label, Vector2 p )
{
	me.LocalPosition = new Vector3( p.x, p.y, me.LocalPosition.z );
	await GameTask.DelayRealtimeSeconds( 2.2f );     // zone check + crossfade
	return $"{SpaceBox.AmbienceSystem.Current} (street {SpaceBox.AmbienceSystem.StreetLevel:0.00}, house {SpaceBox.AmbienceSystem.HouseLevel:0.00})";
}

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Slums );
r["slum road"] = await At( "road", new Vector2( me.LocalPosition.x, me.LocalPosition.y ) );

var station = me.Ship;
var houses = SpaceBox.StationHouse.In( station ).Where( h => h.Hall == pilot.AdminSlumHall && h.Rooms.Count > 0 ).ToList();
var lived = houses.First( h => h.State == "lived" );
var ruin = houses.FirstOrDefault( h => h.State == "ruin" );
r["lived room"] = await At( "lived", lived.RoomPoint( 0 ) );
r["back on road"] = await At( "road", lived.OutsidePoint( 140f ) );
if ( ruin is not null ) r["ruin room"] = await At( "ruin", ruin.RoomPoint( 0 ) );

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Hub );
r["hub"] = await At( "hub", new Vector2( me.LocalPosition.x, me.LocalPosition.y ) );

pilot.AdminTeleport( SpaceBox.PlayerPilot.AdminSpot.Housing );
r["upper class road"] = await At( "nwroad", new Vector2( me.LocalPosition.x, me.LocalPosition.y ) );
var nw = SpaceBox.StationHouse.In( station ).First( h => h.Hall == pilot.AdminHousingHall && h.Rooms.Count > 0 );
r["upper class room"] = await At( "nw", nw.RoomPoint( 0 ) );

return System.Text.Json.JsonSerializer.Serialize( r );
