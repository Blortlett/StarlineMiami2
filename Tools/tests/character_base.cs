// M3: the player is a CharacterBase; registry, health and hit test behave as before. PLAY MODE (WalkableShip).
// Expect: IsBase true, Registered true; damage inside -> 100 (unchanged); damage on EVA -> 70;
// SegmentHits Through true, Beside false; back inside at the end.
var pilot = SpaceBox.PlayerPilot.Local;
var ch = pilot?.Character;
if ( ch is null ) return "Need play mode";
var r = new System.Collections.Generic.Dictionary<string, object>();
SpaceBox.CharacterBase b = ch;
r["is CharacterBase, registered"] = new { IsBase = b is not null, Registered = SpaceBox.CharacterBase.All.Contains( b ), OnSpacewalk = SpaceBox.CharacterBase.Spacewalkers.Contains( b ) };

// Inside: ship weapons can't hurt you (unchanged rule).
ch.Health = ch.MaxHealth;
ch.ApplyDamage( 30, attacker: null ); await Task.Delay( 100 );
r["damage inside from nowhere"] = ch.Health;            // 100

// Outside: damage applies; the hit test matches the old SegmentHits.
var airlock = pilot.HomeShip.GetComponentInChildren<SpaceBox.Airlock>();
ch.PlaceAt( airlock.GameObject ); airlock.Interact( ch ); await Task.Delay( 100 );
r["on spacewalk"] = new { ch.IsEva, Listed = SpaceBox.CharacterBase.Spacewalkers.Contains( b ) };
ch.ApplyDamage( 30, attacker: null ); await Task.Delay( 100 );
r["damage on EVA"] = MathF.Round( ch.Health );          // 70
var p = ch.WorldPosition;
r["SegmentHits through / beside"] = new { Through = ch.SegmentHits( p - new Vector3( 100, 0, 0 ), p + new Vector3( 100, 0, 0 ) ), Beside = ch.SegmentHits( p + new Vector3( -100, 200, 0 ), p + new Vector3( 100, 200, 0 ) ) };
airlock.Interact( ch ); await Task.Delay( 100 );
r["back inside"] = new { ch.IsEva, Listed = SpaceBox.CharacterBase.Spacewalkers.Contains( b ) };
ch.Health = ch.MaxHealth;
var report = string.Join( "\n", r.Select( kv => $"{kv.Key}: {System.Text.Json.JsonSerializer.Serialize( kv.Value )}" ) );
Log.Info( report );
return report;
