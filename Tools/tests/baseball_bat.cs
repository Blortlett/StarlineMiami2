// Baseball bat: admin kit gives it, it crafts, it swings (Swing hold type, bat model in hand), the hit lands after
// HitDelay on a dummy in front (inside the arc), not one behind, and the swing rate is FireInterval.
// PLAY MODE (any start; player on foot inside something with an interior). Returns a JSON summary.
// Expect: kit Bat 1; craft true; held Hold Swing, Model true; front hit: NoDamageYet true, Damage 25 after the delay;
// behind: Damage 0; spam: 2 swings in 1.0 s (0.75 s apart).
var pilot = SpaceBox.PlayerPilot.Local;
var inv = SpaceBox.PlayerInventory.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
if ( !ch.IsOnFoot ) pilot.LeaveHelm();
var r = new System.Collections.Generic.Dictionary<string, object>();

inv.Clear();
pilot.GiveAdminKit();
await Task.Delay( 100 );
inv.Add( SpaceBox.Items.Metal, 10 );
r["kit"] = new { Bat = inv.Count( SpaceBox.Items.BaseballBat ), Craft = SpaceBox.Recipes.Get( "craft_baseball_bat" ).TryCraft( inv ), BatsNow = inv.Count( SpaceBox.Items.BaseballBat ) };

inv.ActiveHotbar = Array.FindIndex( inv.Slots, s => s?.Item == SpaceBox.Items.BaseballBat );
await Task.Delay( 300 );
var bat = ch.HeldWeapon;
r["held"] = new { Weapon = bat?.DisplayName, Hold = ch.ShownWeapon?.HoldType.ToString(), Model = ch.HeldModelObject.IsValid() };

var front = SpaceBox.NpcCharacter.Spawn( ch.Interior, ch.LocalPosition + new Vector3( 45, 0, 0 ) );
var back = SpaceBox.NpcCharacter.Spawn( ch.Interior, ch.LocalPosition + new Vector3( -60, 0, 0 ) );
await Task.Delay( 900 );
float hpF = front.Health, hpB = back.Health;
var res = ch.FireHandWeapon( front.WorldPosition );
await Task.Delay( 50 );
bool noDamageYet = front.Health == hpF;
await Task.Delay( 400 );
r["swing"] = new { Result = res.ToString(), NoDamageYet = noDamageYet, FrontDamage = hpF - front.Health, BackDamage = hpB - back.Health, WallBetween = ch.Interior.ClipSegment( ch.LocalPosition, front.LocalPosition ).Hit };

int s0 = ch.ShotsFired;
for ( int i = 0; i < 20; i++ ) { ch.FireHandWeapon( front.WorldPosition ); await Task.Delay( 50 ); }
r["spam 1 s"] = ch.ShotsFired - s0;

front.GameObject.Destroy(); back.GameObject.Destroy();
return System.Text.Json.JsonSerializer.Serialize( r );
