using System;

namespace SpaceBox;

/// <summary>
/// An asteroid you can mine: holds an amount of Rock, shrinks as it's mined, and disappears when empty,
/// coming back elsewhere in its field after <see cref="RespawnTime"/>. Static - it doesn't drift when hit.
/// Mining (hand miner or ship mining laser) puts Rock straight into the miner's container: a player's
/// inventory, or an NPC ship's <see cref="ShipCargo"/>.
///
/// Asteroids are made on every machine from the field's seed (never networked), so each has an <see cref="RockId"/> that's
/// the same everywhere. The host owns how much is left and where it respawns: a client's mining is batched into
/// requests (<see cref="AsteroidField.RequestMine"/>) and the host broadcasts the result (<see cref="ApplyState"/>).
/// </summary>
[Title( "Mineable" ), Category( "SpaceBox/World" ), Icon( "diamond" )]
public class Mineable : Component
{
	[Property] public ItemDefinition Yield { get; set; }
	[Property] public int MaxAmount { get; set; } = 40;
	[Property] public float RespawnTime { get; set; } = 60f;

	public int Remaining { get; private set; }

	/// <summary>Same on every machine (generation order in its <see cref="Field"/>).</summary>
	public int RockId { get; set; } = -1;
	public AsteroidField Field { get; set; }

	/// <summary>The host has changed this rock since it was generated (so a joining player needs its state).</summary>
	public bool Touched { get; private set; }
	public float Fraction => MaxAmount > 0 ? (float)Remaining / MaxAmount : 0f;

	/// <summary>Mined out and waiting to respawn.</summary>
	public bool IsDepleted => _depleted || Remaining <= 0;

	/// <summary>Set while something is mining it (for a highlight).</summary>
	public bool BeingMined => _sinceMined < 0.15f;

	/// <summary>Called when depleted, to pick where it comes back. Null = same place.</summary>
	public Func<Vector3> RespawnPosition { get; set; }

	Vector3 _fullScale;
	ModelRenderer _renderer;
	Color _tint;
	float _bank;
	TimeSince _sinceMined = 999f;
	TimeUntil _respawnAt;
	bool _depleted;

	/// <summary>Host: state to restore on start (the rock was changed before its sector last unloaded).</summary>
	internal AsteroidField.RockSave? Pending { get; set; }

	protected override void OnStart()
	{
		Remaining = MaxAmount;
		_fullScale = WorldScale;
		_renderer = GetComponent<ModelRenderer>();
		_tint = _renderer?.Tint ?? Color.White;
		if ( Pending is { } p ) Restore( p );
		Pending = null;
	}

	/// <summary>Host: this rock's state, to keep while its sector is unloaded.</summary>
	public AsteroidField.RockSave Save() =>
		new( RockId, Remaining, IsDepleted, WorldPosition, _depleted ? Time.Now + _respawnAt : 0f );

	void Restore( AsteroidField.RockSave save )
	{
		Touched = true;
		WorldPosition = save.Position;
		if ( save.Depleted )
		{
			Remaining = 0;
			_depleted = true;
			_respawnAt = MathF.Max( 0f, save.RespawnAt - Time.Now );   // may be due already: it respawns next update
			foreach ( var r in Components.GetAll<Renderer>() ) r.Enabled = false;
			foreach ( var c in Components.GetAll<Collider>() ) c.Enabled = false;
			return;
		}
		Remaining = Math.Clamp( save.Remaining, 1, MaxAmount );
		WorldScale = _fullScale * MathF.Max( 0.35f, MathF.Pow( Fraction, 1f / 3f ) );
	}

	/// <summary>
	/// Mine <paramref name="amount"/> Rock-worth (fractions accumulate) into <paramref name="into"/>.
	/// Returns false if nothing more can be mined (empty, or the container is full). Only a player's
	/// inventory gets the "full" toast; an NPC's hold fills up quietly.
	/// </summary>
	public bool Mine( float amount, ItemContainer into )
	{
		if ( _depleted || Remaining <= 0 || into is null ) return false;
		var item = Yield ?? Items.Rock;
		_sinceMined = 0f;

		// A client asks the host (batched); the Rock arrives in its inventory from there.
		if ( !Net.IsAuthority )
		{
			if ( !into.CanAdd( item, 1 ) ) { if ( into is PlayerInventory ) Toast.Warn( "Inventory full - make room" ); return false; }
			Field?.QueueMine( this, amount );
			return true;
		}


		_bank += amount;
		int whole = Math.Min( (int)_bank, Remaining );
		if ( whole <= 0 ) return true;

		if ( !into.CanAdd( item, whole ) )
		{
			if ( into is PlayerInventory inv ) inv.Notify( "Inventory full - make room", true );
			_bank = MathF.Min( _bank, 1f );   // don't bank up a pile while full (a capped NPC hold mines forever)
			return false;
		}
		into.Add( item, whole );
		_bank -= whole;
		Remaining -= whole;

		// Shrink with what's left (by volume), but never to nothing until it's gone.
		WorldScale = _fullScale * MathF.Max( 0.35f, MathF.Pow( Fraction, 1f / 3f ) );
		if ( Remaining <= 0 ) Deplete();
		Touched = true;
		Field?.Publish( this );
		return true;
	}

	/// <summary>Client side: the host's state for this rock.</summary>
	public void ApplyState( int remaining, bool depleted, Vector3 position )
	{
		if ( depleted && !_depleted ) { Remaining = 0; Deplete(); }
		else if ( !depleted && _depleted ) { WorldPosition = position; Respawned(); }
		Remaining = remaining;
		if ( !depleted ) WorldScale = _fullScale * MathF.Max( 0.35f, MathF.Pow( Fraction, 1f / 3f ) );
		Touched = true;
	}

	void Respawned()
	{
		WorldScale = _fullScale;
		Remaining = MaxAmount;
		_bank = 0f;
		_depleted = false;
		foreach ( var r in Components.GetAll<Renderer>() ) r.Enabled = true;
		foreach ( var c in Components.GetAll<Collider>() ) c.Enabled = true;
	}

	void Deplete()
	{
		_depleted = true;
		_respawnAt = RespawnTime;
		foreach ( var r in Components.GetAll<Renderer>() ) r.Enabled = false;
		foreach ( var c in Components.GetAll<Collider>() ) c.Enabled = false;
		Effects.Flash( Scene, WorldPosition, _tint * 1.5f, _fullScale.x * 60f, 0.4f, 0f );
	}

	protected override void OnUpdate()
	{
		if ( _depleted )
		{
			// Only the host brings it back (somewhere new); clients wait for its broadcast.
			if ( _respawnAt > 0f || !Net.IsAuthority ) return;
			if ( RespawnPosition is not null ) WorldPosition = RespawnPosition();
			Respawned();
			Field?.Publish( this );
			return;
		}

		// Brighten while being mined so it's obvious the beam is doing something.
		if ( _renderer.IsValid() ) _renderer.Tint = BeingMined ? _tint * 1.35f : _tint;
	}
}
