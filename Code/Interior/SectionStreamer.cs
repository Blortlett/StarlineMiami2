using System;

namespace SpaceBox;

/// <summary>
/// Loads and unloads the <see cref="StationSection"/>s of a big interior. Put it beside the <see cref="ShipInterior"/>.
///
/// <b>Visuals (every machine, for its own camera):</b> a section's content is cloned in while the camera can see into the
/// interior (the hull is hidden: you're aboard on foot, or flying over a dock) and the section's bounds overlap what the
/// camera sees, plus <see cref="ViewMargin"/>. It's dropped <see cref="UnloadDelay"/> seconds after it's last wanted.
/// At most <see cref="LoadsPerFrame"/> sections clone in per frame, nearest first, except the one you're standing in, which
/// loads at once. A dedicated server has no camera, so it never loads any. Nothing here is networked.
///
/// <b>Activity (host):</b> a section is <see cref="StationSection.IsActive"/> while any player is within
/// <see cref="ActiveRange"/> of it. <see cref="IsHallActive"/> stays true for <see cref="IdleTime"/> after the last
/// player leaves a ring hall; <see cref="CivilianSpawner"/> uses it to fill a hall with people only while someone's there.
/// Walls never depend on any of this: they're baked into the sections (see <see cref="StationSection"/>).
/// </summary>
[Title( "Section Streamer" ), Category( "SpaceBox/Interior" ), Icon( "layers" )]
public class SectionStreamer : Component
{
	/// <summary>Load this far beyond the edge of what the camera sees (walking speed x load time, with room to spare).</summary>
	[Property] public float ViewMargin { get; set; } = 1500f;

	/// <summary>Seconds a section stays loaded after it's last wanted (no flicker at the edge).</summary>
	[Property] public float UnloadDelay { get; set; } = 4f;

	[Property] public int LoadsPerFrame { get; set; } = 1;

	/// <summary>At most this many sections are dropped per frame: destroying a section's content is a big job, and a teleport
	/// used to drop five at once (a 35 ms frame).</summary>
	[Property] public int UnloadsPerFrame { get; set; } = 1;

	/// <summary>Host: a section is active while a player is this close to it.</summary>
	[Property] public float ActiveRange { get; set; } = 7000f;

	/// <summary>Host: a ring hall stays active this long after its last player leaves.</summary>
	[Property] public float IdleTime { get; set; } = 20f;

	/// <summary>Debug: load every section all the time (as before streaming).</summary>
	[Property] public bool LoadEverything { get; set; }

	ShipInterior _interior;
	ShipInterior Interior => _interior ??= GetComponent<ShipInterior>();

	IReadOnlyList<StationSection> Sections => Interior.IsValid() ? Interior.Sections : Array.Empty<StationSection>();

	/// <summary>The camera's view of the floor last frame (interior space), or null when it can't see in.</summary>
	public (Vector2 Min, Vector2 Max)? View { get; private set; }

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Interior.IsValid() ) return;
		UpdateVisuals();
		if ( Net.IsAuthority ) UpdateActivity();
	}

	protected override void OnDisabled()
	{
		foreach ( var s in Sections ) if ( s.IsValid() ) s.Unload();
	}

	// ───────────────────────────── Visuals ─────────────────────────────

	void UpdateVisuals()
	{
		View = LoadEverything ? (new Vector2( -1e9f ), new Vector2( 1e9f )) : ViewRect();
		Vector2? focus = null;
		if ( View.HasValue )
		{
			var (min, max) = View.Value;
			var margin = new Vector2( ViewMargin );
			focus = (min + max) * 0.5f;
			if ( PlayerCharacter.Local is PlayerCharacter me && me.IsValid() && me.Interior == Interior )
				focus = new Vector2( me.LocalPosition.x, me.LocalPosition.y );
			foreach ( var s in Sections )
			{
				if ( !s.IsValid() || !s.Overlaps( min - margin, max + margin ) ) continue;
				s.SinceWanted = 0f;
				if ( !s.IsLoaded && s.DistanceTo( focus.Value ) <= 0f ) s.Load();   // standing in it: now
			}
		}

		// Load the nearest wanted ones, a few a frame; drop the ones not wanted for a while, a few a frame.
		// (Plain loops: this runs every frame and LINQ here was steady garbage.)
		var f = focus ?? Vector2.Zero;
		var sections = Sections;
		for ( int load = 0; load < LoadsPerFrame; load++ )
		{
			StationSection nearest = null;
			float best = float.MaxValue;
			for ( int i = 0; i < sections.Count; i++ )
			{
				var s = sections[i];
				if ( !s.IsValid() || s.IsLoaded || s.SinceWanted >= 0.1f ) continue;
				float d = s.DistanceTo( f );
				if ( d < best ) { best = d; nearest = s; }
			}
			if ( nearest is null ) break;
			nearest.Load();
		}
		int unloads = UnloadsPerFrame;
		for ( int i = 0; i < sections.Count && unloads > 0; i++ )
		{
			var s = sections[i];
			if ( s.IsValid() && s.IsLoaded && s.SinceWanted > UnloadDelay ) { s.Unload(); unloads--; }
		}
	}

	static readonly Vector2[] _corners = new Vector2[4];

	/// <summary>What the local camera sees of the interior's floor, as a box in interior space. Null when the camera
	/// can't see in (the hull's drawn over it) or there's no camera (dedicated server).</summary>
	(Vector2, Vector2)? ViewRect()
	{
		var cam = Scene.Camera;
		if ( !cam.IsValid() || Application.IsDedicatedServer || !Interior.LocalViewInside ) return null;

		var frame = Interior.WorldTransform;
		float floorZ = frame.PointToWorld( new Vector3( 0, 0, Interior.FloorHeight ) ).z;
		var min = new Vector2( float.MaxValue );
		var max = new Vector2( float.MinValue );
		_corners[0] = Vector2.Zero; _corners[1] = new Vector2( Screen.Width, 0 ); _corners[2] = new Vector2( 0, Screen.Height ); _corners[3] = Screen.Size;
		foreach ( var corner in _corners )
		{
			var ray = cam.ScreenPixelToRay( corner );
			Vector3 hit;
			if ( ray.Forward.z < -0.05f ) hit = ray.Position + ray.Forward * ((floorZ - ray.Position.z) / ray.Forward.z);
			else hit = ray.Position + ray.Forward.WithZ( 0 ).Normal * 50000f;     // looking at the horizon: far enough
			var local = frame.PointToLocal( hit );
			min = Vector2.Min( min, new Vector2( local.x, local.y ) );
			max = Vector2.Max( max, new Vector2( local.x, local.y ) );
		}
		return (min, max);
	}

	// ───────────────────────────── Activity (host) ─────────────────────────────

	readonly List<Vector2> _players = new();
	readonly Dictionary<string, RealTimeSince> _hallSeen = new();

	void UpdateActivity()
	{
		_players.Clear();
		var frame = Interior.WorldTransform;
		foreach ( var c in CharacterBase.All )
			if ( c is PlayerCharacter p && p.IsValid() )
			{
				var local = frame.PointToLocal( p.WorldPosition );
				if ( MathF.Abs( local.z ) < 20000f ) _players.Add( new Vector2( local.x, local.y ) );
			}

		foreach ( var s in Sections )
		{
			if ( !s.IsValid() ) continue;
			bool active = false;
			foreach ( var p in _players )
				if ( s.DistanceTo( p ) < ActiveRange ) { active = true; break; }
			s.IsActive = active;
			if ( active )
			{
				s.SinceActive = 0f;
				if ( !string.IsNullOrEmpty( s.Hall ) ) _hallSeen[s.Hall] = 0f;
			}
		}
	}

	/// <summary>Host: has a player been near any part of this ring hall in the last <see cref="IdleTime"/> seconds?</summary>
	public bool IsHallActive( string hall ) => _hallSeen.TryGetValue( hall, out var t ) && t < IdleTime;

	/// <summary>Host: is any player near any part of this interior right now?</summary>
	public bool AnyActive => Sections.Any( s => s.IsValid() && s.IsActive );
}
