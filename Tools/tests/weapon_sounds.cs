// Weapon sounds + whole-magazine reload (pistol, rifle).
// PLAY MODE (the player on foot inside something with an interior). Returns a JSON summary.
// Expect:
//  - sounds: every weapon item's sound slots resolve to a SoundEvent whose sound files load;
//  - fresh: a new pistol reads 12 loaded (emptied for the rest);
//  - pistol: empty pull starts a reload (Empty, IsReloading); firing mid-swap is refused (Cooldown, still 0 loaded);
//    after ~1.4 s Loaded 12, 12 Small Rounds used, IsReloading false; a shot leaves 11;
//  - R on 11/12 tops up to 12 using 1 round.
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
if ( !ch.IsOnFoot ) pilot.LeaveHelm();
var r = new System.Collections.Generic.Dictionary<string, object>();

var sounds = new System.Collections.Generic.Dictionary<string, object>();
foreach ( var item in new[] { SpaceBox.Items.Pistol, SpaceBox.Items.Rifle, SpaceBox.Items.Shotgun, SpaceBox.Items.BaseballBat } )
{
	foreach ( var (slot, ev) in new[] { ("Fire", item.FireSound), ("Dry", item.DryFireSound), ("MagOut", item.MagOutSound), ("MagIn", item.MagInSound), ("Rack", item.RackSound), ("Hit", item.HitSound) } )
	{
		if ( ev is null ) continue;
		var files = ev.Sounds?.Select( s => s.IsValid() && !s.IsError ).ToArray();
		sounds[$"{item.DisplayName}.{slot}"] = files is { Length: > 0 } && files.All( x => x ) ? "ok" : $"BAD {ev.ResourcePath}";
	}
}
r["sounds"] = sounds;

inv.Clear();
pilot.GiveAdminKit();
await Task.Delay( 100 );
inv.Move( Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Pistol ), 0 );   // into the hotbar
inv.ActiveHotbar = 0;
await Task.Delay( 300 );
var gun = ch.HeldWeapon;
r["held"] = gun?.DisplayName;

r["fresh"] = ch.LoadedRounds( gun );   // a gun nobody has used comes full (12)
ch.SetLoadedRoundsForTest( 0 );
int rounds0 = inv.Count( SpaceBox.Items.SmallRounds );
var aimAway = ch.WorldPosition + ch.WorldRotation.Forward * 300f;
var res = ch.FireHandWeapon( aimAway );
r["empty pull"] = new { Result = res.ToString(), ch.IsReloading };
await Task.Delay( 400 );
res = ch.FireHandWeapon( aimAway );
r["fire mid swap"] = new { Result = res.ToString(), Loaded = ch.LoadedRounds( gun ) };
await Task.Delay( 1200 );
r["after reload"] = new { Loaded = ch.LoadedRounds( gun ), ch.IsReloading, RoundsUsed = rounds0 - inv.Count( SpaceBox.Items.SmallRounds ) };
res = ch.FireHandWeapon( aimAway );
r["shot"] = new { Result = res.ToString(), Loaded = ch.LoadedRounds( gun ) };

await Task.Delay( 400 );
int rounds1 = inv.Count( SpaceBox.Items.SmallRounds );
r["R top up"] = ch.StartReload();
await Task.Delay( 1600 );
r["after top up"] = new { Loaded = ch.LoadedRounds( gun ), RoundsUsed = rounds1 - inv.Count( SpaceBox.Items.SmallRounds ) };

return System.Text.Json.JsonSerializer.Serialize( r );
