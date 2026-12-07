using System;

namespace SpaceBox;

/// <summary>
/// Background ambience for the local player, crossfaded by where they're standing in a station's housing halls:
///  - <b>House</b>: inside a house that's still standing (past the doorway, <see cref="HouseLocks.IsInside(StationHouse, Vector2)"/>).
///  - <b>Street</b>: anywhere else in a housing hall - the road, the alleys, and the wrecked ("ruin") houses.
///  - <b>None</b>: everywhere else (ships, the plaza, spacewalks) - both fade out.
/// Client-only and purely local: each machine plays its own player's ambience as a 2D (UI) loop. The loops themselves
/// are set to loop in their audio files' .meta ("loop": true).
/// </summary>
public sealed class AmbienceSystem : GameObjectSystem
{
	public enum Zone { None, Street, House }

	public const string StreetSound = "sounds/ambience/street_ambience.sound";
	public const string HouseSound = "sounds/ambience/apartment_ambience.sound";
	/// <summary>Length of each loop in seconds, for the random start point (the engine can't report a streamed mp3's
	/// length in play). Update these when swapping the audio.</summary>
	public const float StreetLength = 36.5f;
	public const float HouseLength = 817.9f;

	/// <summary>Volume of each loop at full (on top of the .sound's own volume).</summary>
	public const float StreetVolume = 0.2f;
	public const float HouseVolume = 0.5f;
	/// <summary>Seconds to crossfade between zones.</summary>
	public const float FadeTime = 1.5f;

	/// <summary>The zone the local player is in (for tests and debugging).</summary>
	public static Zone Current { get; private set; }
	/// <summary>Current volume of each loop, 0 when stopped (for tests and debugging).</summary>
	public static float StreetLevel { get; private set; }
	public static float HouseLevel { get; private set; }
	/// <summary>Where the street loop is, in seconds (for tests: each start should be somewhere random).</summary>
	public static float StreetTime { get; private set; }

	const float CheckInterval = 0.25f;
	/// <summary>A hall's area reaches this far past its outermost rooms (units round the ring, and in/out).</summary>
	const float HallPad = 120f;

	readonly Loop _street = new();
	readonly Loop _house = new();
	float _wait;

	// Per station: its houses and the area of each housing hall, rebuilt when the station changes or now and then.
	Ship _station;
	List<StationHouse> _houses = new();
	readonly List<HallArea> _halls = new();
	TimeSince _sinceCache = 999f;

	public AmbienceSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, Tick, "Ambience" );
	}

	public override void Dispose()
	{
		_street.Stop();
		_house.Stop();
		base.Dispose();
	}

	void Tick()
	{
		if ( Scene.IsEditor ) return;

		_wait -= Time.Delta;
		if ( _wait <= 0f )
		{
			_wait = CheckInterval;
			Current = ZoneOf( PlayerPilot.Local?.Character );
		}

		float step = Time.Delta / MathF.Max( 0.01f, FadeTime );
		_street.Update( StreetSound, StreetLength, Current == Zone.Street ? StreetVolume : 0f, step * StreetVolume );
		_house.Update( HouseSound, HouseLength, Current == Zone.House ? HouseVolume : 0f, step * HouseVolume );
		StreetLevel = _street.Level;
		HouseLevel = _house.Level;
		StreetTime = _street.Time;
	}

	Zone ZoneOf( CharacterBase ch )
	{
		if ( !ch.IsValid() || ch.IsEva || !ch.Ship.IsValid() ) return Zone.None;
		Refresh( ch.Ship );
		if ( _houses.Count == 0 ) return Zone.None;

		var p = new Vector2( ch.LocalPosition.x, ch.LocalPosition.y );
		foreach ( var h in _houses )
		{
			if ( !h.IsValid() || CivilianSpawner.IsRuin( h ) ) continue;
			if ( HouseLocks.IsInside( h, p ) ) return Zone.House;
		}
		foreach ( var hall in _halls )
			if ( hall.Contains( p ) ) return Zone.Street;
		return Zone.None;
	}

	void Refresh( Ship station )
	{
		if ( station == _station && _sinceCache < 5f ) return;
		_station = station;
		_sinceCache = 0f;
		_houses = StationHouse.In( station ).Where( h => h.Rooms.Count > 0 ).ToList();
		_halls.Clear();
		foreach ( var g in _houses.GroupBy( h => h.Hall ?? "" ) )
			if ( HallArea.From( g.ToList() ) is HallArea area ) _halls.Add( area );
	}

	/// <summary>A housing hall's area: the slice of the ring spanned by its houses' rooms (which also covers the road and
	/// alleys between them), in angle round the station and distance from its centre.</summary>
	sealed class HallArea
	{
		float _mid, _lo, _hi, _rIn, _rOut;

		float AngleOf( Vector2 p )
		{
			float a = MathF.Atan2( p.y, p.x ) - _mid;
			while ( a > MathF.PI ) a -= 2f * MathF.PI;
			while ( a < -MathF.PI ) a += 2f * MathF.PI;
			return a;
		}

		public bool Contains( Vector2 p )
		{
			float r = p.Length;
			if ( r < _rIn - HallPad || r > _rOut + HallPad ) return false;
			float a = AngleOf( p );
			float pad = HallPad / MathF.Max( 1f, r );
			return a >= _lo - pad && a <= _hi + pad;
		}

		public static HallArea From( List<StationHouse> houses )
		{
			var points = new List<Vector2>();
			foreach ( var h in houses )
			{
				// Room boxes reach the walls; room centres and doorways are a fallback for houses without them.
				foreach ( var b in h.RoomBoxes )
				{
					points.Add( Polar( b.x, b.z ) ); points.Add( Polar( b.y, b.z ) );
					points.Add( Polar( b.x, b.w ) ); points.Add( Polar( b.y, b.w ) );
				}
				if ( h.RoomBoxes.Count == 0 )
				{
					foreach ( var r in h.Rooms ) points.Add( new Vector2( r.x, r.y ) );
					foreach ( var d in h.Doors ) points.Add( new Vector2( d.x, d.y ) );
				}
			}
			if ( points.Count < 4 ) return null;

			var mean = points.Aggregate( Vector2.Zero, ( a, b ) => a + b.Normal );
			var area = new HallArea { _mid = MathF.Atan2( mean.y, mean.x ) };
			var angles = points.Select( area.AngleOf ).ToList();
			var radii = points.Select( p => p.Length ).ToList();
			area._lo = angles.Min(); area._hi = angles.Max();
			area._rIn = radii.Min(); area._rOut = radii.Max();
			return area;
		}

		static Vector2 Polar( float degrees, float radius )
		{
			float a = degrees.DegreeToRadian();
			return new Vector2( MathF.Cos( a ), MathF.Sin( a ) ) * radius;
		}
	}

	/// <summary>One looping ambience track: started when it needs to be heard, faded toward a target, stopped once silent.</summary>
	sealed class Loop
	{
		SoundHandle _handle;
		string _playing;
		float _volume;

		public float Time => _handle.IsValid() ? _handle.Time : 0f;

		/// <summary>Volume it's playing at (0 = stopped).</summary>
		public float Level => _handle.IsValid() && _handle.IsPlaying ? _volume : 0f;

		/// <summary>Fade toward <paramref name="target"/>, playing <paramref name="path"/> (<paramref name="length"/> seconds long; a new path takes over at once).</summary>
		public void Update( string path, float length, float target, float step )
		{
			if ( path != _playing && _handle.IsValid() ) { _handle.Stop(); _handle = default; }
			_volume = _volume < target ? MathF.Min( target, _volume + step ) : MathF.Max( target, _volume - step );
			if ( _volume <= 0.001f ) { Stop(); return; }

			if ( !_handle.IsValid() || !_handle.IsPlaying )
			{
				if ( ResourceLibrary.Get<SoundEvent>( path ) is not SoundEvent sound ) return;
				_handle = Sound.Play( sound );
				_playing = path;
				// Start somewhere random in the loop, so stepping back outside doesn't replay the same opening every time.
				if ( _handle.IsValid() && length > 2f ) _handle.Time = Game.Random.Float( 0f, length - 1f );
			}
			if ( _handle.IsValid() ) _handle.Volume = _volume;
		}

		public void Stop()
		{
			if ( _handle.IsValid() ) _handle.Stop();
			_handle = default;
			_volume = 0f;
		}
	}
}
