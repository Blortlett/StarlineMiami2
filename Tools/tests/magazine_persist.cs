// Magazine rounds belong to the gun: fresh guns come full, and a half-used gun keeps its count through a crate, a
// death-style drop + pickup, and an NPC's dropped gun.
// PLAY MODE (the player on foot inside something with an interior). Returns a JSON summary.
// Expect: fresh 12; after 5 shots 7; slot round trip 7; pickup keeps 7 (Loaded on the pickup 7); encoded "pistol,1,7";
//         NPC gun after 3 shots dropped with 9; a new pistol is 12.
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
if ( !ch.IsOnFoot ) pilot.LeaveHelm();
var r = new System.Collections.Generic.Dictionary<string, object>();
var pistol = SpaceBox.Items.Pistol;

inv.Clear();
inv.Add( pistol, 1, preferHotbar: true );
inv.Add( SpaceBox.Items.SmallRounds, 50 );
inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == pistol );
await Task.Delay( 300 );
r["fresh"] = ch.LoadedRounds( pistol );

var aimAway = ch.WorldPosition + ch.WorldRotation.Forward * 300f;
for ( int i = 0; i < 5; i++ ) { ch.FireHandWeapon( aimAway ); await Task.Delay( (int)(pistol.FireInterval * 1000) + 60 ); }
int slot = inv.ActiveHotbar;
r["after 5 shots"] = new { Held = ch.LoadedRounds( pistol ), Stack = inv.Slots[slot]?.Loaded };

// Take it out and put it back in another slot (the crate path copies stacks like this).
var taken = inv.TakeSlot( slot );
int other = slot == 0 ? 1 : 0;
inv.PutInSlot( other, taken );
inv.ActiveHotbar = other;
await Task.Delay( 2200 );   // past the holder's own count: read the stack
r["moved slot"] = ch.LoadedRounds( pistol );

// Drop it as a pickup at our feet (as a death drop does) and walk over it.
var stack = inv.TakeSlot( other );
var kept = SpaceBox.CargoLoss.Apply( new[] { stack }, 0f );
var p = SpaceBox.Pickup.SpawnInterior( ch.Ship, ch.LocalPosition, kept[0].Item, kept[0].Count, kept[0].Loaded );
r["pickup loaded"] = p.Loaded;
await Task.Delay( 900 );
int back = Array.FindIndex( inv.Slots, s => s?.Item == pistol );
if ( back > 5 ) { inv.Move( back, 0 ); back = 0; }   // landed in the bag: into the hotbar to hold it
inv.ActiveHotbar = back;
await Task.Delay( 200 );
r["picked up"] = new { Slot = back, Loaded = back >= 0 ? inv.Slots[back].Loaded : -99, Held = ch.LoadedRounds( pistol ) };

// Network text round trip.
var enc = typeof( SpaceBox.ItemContainer ).GetMethod( "Encode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static );
r["encoded"] = enc?.Invoke( null, new object[] { inv.Slots } );

// An NPC fires 3 and dies: its gun drops with 9.
var npc = SpaceBox.NpcCharacter.Spawn( ch.Interior, ch.LocalPosition + new Vector3( 200, 0, 0 ) );
npc.Weapon = pistol;
await Task.Delay( 100 );
for ( int i = 0; i < 3; i++ ) { npc.FireHandWeapon( npc.WorldPosition + Vector3.Forward * 300f ); await Task.Delay( (int)(pistol.FireInterval * 1000) + 60 ); }
r["npc loaded"] = npc.WeaponLoaded;
npc.ApplyDamage( 9999f, ch.GameObject );
await Task.Delay( 300 );
r["npc dead"] = new { npc.IsDead, npc.Health, Ship = npc.Ship.IsValid() };
r["npc drop"] = Game.ActiveScene.GetAllComponents<SpaceBox.Pickup>().Where( x => x.Item == pistol ).Select( x => x.Loaded ).ToList();

inv.Add( pistol, 1 );
r["new pistol"] = inv.Slots.Where( s => s?.Item == pistol ).Select( s => SpaceBox.ItemStack.Magazine( pistol, s.Loaded ) ).ToList();
foreach ( var x in Game.ActiveScene.GetAllComponents<SpaceBox.Pickup>().Where( x => x.Item == pistol ).ToList() ) x.GameObject.Destroy();
return System.Text.Json.JsonSerializer.Serialize( r );
