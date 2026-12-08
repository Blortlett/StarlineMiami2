using System;

namespace SpaceBox;

/// <summary>
/// A street radio in the slums (prefabs/props/radio.prefab, placed by Tools/setup_station.py): it plays one of the
/// <see cref="Tracks"/> on a loop, loud next to it and fading out by <see cref="Range"/>; while you can hear it, its model
/// (the "Body" child) bounces to the music and its <see cref="RadioWaves"/> panel sends sound waves off it.
/// Client-only and purely local, like <see cref="AmbienceSystem"/>: the top-down camera (the listener) is far overhead, so
/// the song is a 2D sound whose volume follows your character's distance from the radio, not the camera's.
/// The song runs on the clock like a broadcast: walk away and come back and it has moved on.
/// </summary>
public sealed class Radio : Component
{
	/// <summary>The songs, with their lengths in seconds (the engine can't report a streamed mp3's length in play).</summary>
	public static readonly (string Sound, float Length)[] Tracks =
	{
		("sounds/music/radio_coolguy.sound", 76.8f),
		("sounds/music/radio_clubfight.sound", 65.9f),
		("sounds/music/radio_streetfight.sound", 132.2f),
		("sounds/music/radio_vaporwave.sound", 136.2f),
	};

	/// <summary>Which of <see cref="Tracks"/> it plays (wraps round).</summary>
	[Property] public int Track { get; set; }
	/// <summary>Full volume (on top of the .sound's own).</summary>
	[Property, Range( 0, 1 )] public float Volume { get; set; } = 0.36f;
	/// <summary>Silent from this far away (units, flat distance).</summary>
	[Property] public float Range { get; set; } = 1200f;
	/// <summary>Full volume within this distance.</summary>
	[Property] public float Near { get; set; } = 200f;

	/// <summary>How loud it is for the local player right now, 0-1 of <see cref="Volume"/> (for the waves, tests, debugging).</summary>
	public float Level { get; private set; }
	/// <summary>How strongly it shows it's playing, 0-1: full while you can hear it, faint out to <see cref="ShowWithin"/>
	/// so you can spot it from further off and walk over.</summary>
	public float Waves { get; private set; }
	/// <summary>Waves (and the bounce) show, faintly, out to this far (units, flat distance).</summary>
	[Property] public float ShowWithin { get; set; } = 2800f;
	/// <summary>A 0-1 pulse on the beat while it shows: drives the bounce and the waves.</summary>
	public float Beat { get; private set; }
	/// <summary>Seconds into the song (for tests).</summary>
	public float SongTime => _handle.IsValid() ? _handle.Time : 0f;
	public bool IsPlaying => _handle.IsValid() && _handle.IsPlaying;

	/// <summary>Every radio in the scene, for the waves and tests.</summary>
	public static IEnumerable<Radio> All( Scene scene ) => scene?.GetAllComponents<Radio>() ?? Enumerable.Empty<Radio>();

	const float Bpm = 120f;
	const float Squash = 0.14f;     // scale swing on the beat
	const float Tilt = 5f;          // degrees of rock side to side

	SoundHandle _handle;
	GameObject _body;
	Vector3 _bodyScale;
	Rotation _bodyRot;
	float _env;

	(string Sound, float Length) Song => Tracks[((Track % Tracks.Length) + Tracks.Length) % Tracks.Length];

	protected override void OnStart()
	{
		_body = GameObject.Children.FirstOrDefault( c => c.Name == "Body" );
		if ( _body.IsValid() ) { _bodyScale = _body.LocalScale; _bodyRot = _body.LocalRotation; }
	}

	protected override void OnDisabled() => Stop();
	protected override void OnDestroy() => Stop();

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;

		var ch = PlayerPilot.Local?.Character;
		float target = 0f, show = 0f;
		if ( ch.IsValid() && !ch.IsEva )
		{
			float d = (ch.WorldPosition - WorldPosition).WithZ( 0 ).Length;
			float t = Math.Clamp( (Range - d) / MathF.Max( 1f, Range - Near ), 0f, 1f );
			target = t * t * (3f - 2f * t);     // smoothstep: eases in and out
			float far = Math.Clamp( (ShowWithin - d) / MathF.Max( 1f, ShowWithin - Range ), 0f, 1f );
			show = MathF.Max( target, 0.35f * far );
		}
		Level = target;
		Waves = show;
		PlaySong( Volume * target );
		Animate();
	}

	void PlaySong( float volume )
	{
		if ( volume <= 0.001f ) { Stop(); return; }
		if ( !_handle.IsValid() || !_handle.IsPlaying )
		{
			var (path, length) = Song;
			if ( ResourceLibrary.Get<SoundEvent>( path ) is not SoundEvent sound ) return;
			_handle = Sound.Play( sound );
			// Where the "broadcast" is now: the clock, offset per radio so neighbours don't play in step.
			if ( _handle.IsValid() ) _handle.Time = (Time.Now + Track * 17.3f + GameObject.Id.GetHashCode() % 97) % (length - 1f);
		}
		if ( _handle.IsValid() ) _handle.Volume = volume;
	}

	void Stop()
	{
		if ( _handle.IsValid() ) _handle.Stop();
		_handle = default;
	}

	void Animate()
	{
		// A beat at Bpm (sharp attack, quick fall), louder bars when the song itself is loud.
		float phase = (Time.Now * Bpm / 60f) % 1f;
		float kick = MathF.Pow( 1f - phase, 3f );
		float amp = IsPlaying ? Math.Clamp( _handle.Amplitude * 3f, 0f, 1f ) : 0f;
		_env = MathF.Max( amp, _env - Time.Delta * 2f );
		Beat = Waves > 0f ? kick * (0.6f + 0.4f * _env) : 0f;

		if ( !_body.IsValid() ) return;
		float s = Squash * Beat * MathF.Min( 1f, Waves * 2f );
		_body.LocalScale = _bodyScale * new Vector3( 1f + s * 0.5f, 1f + s * 0.5f, 1f - s );
		// Rock side to side once per two beats: a twist (yaw) reads from the camera overhead, a tilt from the side.
		float rock = MathF.Sin( Time.Now * MathF.PI * Bpm / 60f ) * Tilt * MathF.Min( 1f, Waves * 2f );
		_body.LocalRotation = _bodyRot * Rotation.From( 0, rock, rock * 0.5f );
	}
}
