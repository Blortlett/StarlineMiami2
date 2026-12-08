// Shotgun: admin kit gives it + shells, crafting works, 5-shell tube loads one shell per 0.5 s, pellets hit an NPC dummy.
// PLAY MODE (any start; the player must be on foot inside something with an interior). Returns a JSON-ish summary.
// Expect:
//  - kit: Shotgun 1, Shells 40; craft_shotgun true (14 Metal), craft_shotgun_shells true (+12);
//  - held: hold type Shotgun, model shown;
//  - fresh: a new shotgun reads 5 loaded (emptied for the rest);
//  - empty pull: Empty, starts a reload; after ~2.7 s Loaded 5, shells down by 5, IsReloading false;
//  - close shot at the dummy: several pellets land (damage > 9), Loaded 4, shells unchanged by firing;
//  - partial reload stops when fired: R-load 1 shell then fire -> IsReloading false.
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
if ( !ch.IsOnFoot ) pilot.LeaveHelm();
var r = new System.Collections.Generic.Dictionary<string, object>();

inv.Clear();
pilot.GiveAdminKit();
await Task.Delay( 100 );
r["kit"] = new { Shotgun = inv.Count( SpaceBox.Items.Shotgun ), Shells = inv.Count( SpaceBox.Items.Shells ) };
inv.Add( SpaceBox.Items.Metal, 20 );
r["craft"] = new { Gun = SpaceBox.Recipes.Get( "craft_shotgun" ).TryCraft( inv ), Shells = SpaceBox.Recipes.Get( "craft_shotgun_shells" ).TryCraft( inv ), Shotguns = inv.Count( SpaceBox.Items.Shotgun ), ShellsNow = inv.Count( SpaceBox.Items.Shells ) };

inv.Move( Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.Shotgun ), 0 );   // into the hotbar
inv.ActiveHotbar = 0;
await Task.Delay( 300 );
var gun = ch.HeldWeapon;
r["held"] = new { Gun = gun?.DisplayName, Hold = ch.ShownWeapon?.HoldType.ToString(), Model = ch.HeldModelObject.IsValid(), ActiveHotbar = inv.ActiveHotbar };

r["fresh"] = ch.LoadedRounds( gun );   // a gun nobody has used comes full (5)
ch.SetLoadedRoundsForTest( 0 );
int shells0 = inv.Count( SpaceBox.Items.Shells );
var aimAway = ch.WorldPosition + ch.WorldRotation.Forward * 300f;
var res = ch.FireHandWeapon( aimAway );
r["empty pull"] = new { Result = res.ToString(), ch.IsReloading };
await Task.Delay( 2800 );
r["after reload"] = new { Loaded = ch.LoadedRounds( gun ), ch.IsReloading, ShellsUsed = shells0 - inv.Count( SpaceBox.Items.Shells ) };

// Dummy right in front of us.
var dummy = SpaceBox.NpcCharacter.Spawn( ch.Interior, ch.LocalPosition + new Vector3( 120, 0, 0 ) );
await Task.Delay( 200 );
int shells1 = inv.Count( SpaceBox.Items.Shells );
float hp = dummy.Health;
res = ch.FireHandWeapon( dummy.WorldPosition );
await Task.Delay( 200 );
r["blast"] = new { Result = res.ToString(), Damage = hp - dummy.Health, Loaded = ch.LoadedRounds( gun ), ShellsTaken = shells1 - inv.Count( SpaceBox.Items.Shells ) };

// Reload interrupted by firing.
await Task.Delay( 900 );
r["start reload"] = ch.StartReload();
await Task.Delay( 600 );
int loadedMid = ch.LoadedRounds( gun );
res = ch.FireHandWeapon( aimAway );
r["interrupt"] = new { LoadedBefore = loadedMid, Result = res.ToString(), ch.IsReloading, LoadedAfter = ch.LoadedRounds( gun ) };

dummy.GameObject.Destroy();
return System.Text.Json.JsonSerializer.Serialize( r );
