using System;

namespace SpaceBox;

/// <summary>
/// Ship-mounted mining beam: hold the trigger to project a continuous beam (with a little gimbal toward
/// the aim point). Asteroids it touches yield Rock straight into the ship owner's inventory (or, on an
/// NPC ship, its <see cref="ShipCargo"/>), far faster than the Hand Miner. Ships it touches take light
/// damage. The beam state is synced so everyone sees it.
/// </summary>
[Title( "Mining Laser" ), Category( "SpaceBox/Weapons" ), Icon( "flare" )]
public class MiningLaser : Weapon
{
	public override string DisplayName => "Mining Laser";

	[Property] public float Range { get; set; } = 2600f;
	/// <summary>Rock per second (about 5x the Hand Miner).</summary>
	[Property] public float MineRate { get; set; } = 4.25f;
	/// <summary>Damage per second to ships.</summary>
	[Property] public float ShipDamagePerSecond { get; set; } = 4f;
	public override float MaxReach => Range;
	public override float MaxDps => ShipDamagePerSecond;
	public override float MaxHit => ShipDamagePerSecond * 0.25f;   // applied a frame's worth at a time
	[Property] public Color BeamColor { get; set; } = new Color( 0.35f, 1f, 0.85f );

	/// <summary>The beam, published through the hardpoint (see <see cref="Hardpoint.BeamOn"/>).</summary>
	public bool BeamOn { get => Hardpoint?.BeamOn ?? false; set { if ( Hardpoint is Hardpoint h && h.BeamOn != value ) h.BeamOn = value; } }
	public Vector3 BeamEnd { get => Hardpoint?.BeamEnd ?? default; set { if ( Hardpoint is Hardpoint h ) h.BeamEnd = value; } }

	GameObject _beam;

	/// <summary>Where mined Rock goes: the owning player's inventory, otherwise this ship's <see cref="ShipCargo"/>.</summary>
	public ItemContainer Destination => (ItemContainer)Ship?.OwnerInventory ?? Ship?.GetComponent<ShipCargo>();

	public MiningLaser()
	{
		GimbalAngle = 10f;
		FireInterval = 0.1f;
		Damage = 0f;
	}

	protected override void Fire( in ShipInput input ) { } // continuous: handled in OnTrigger

	protected override void OnTrigger( bool held, float dt )
	{
		if ( !held || Ship is null || Ship.IsDead ) { BeamOn = false; return; }

		var dir = AimDirection( LastAimPoint );
		var start = WorldPosition;
		var tr = Scene.Trace.Ray( start, start + dir * Range ).IgnoreGameObjectHierarchy( Ship.GameObject ).Run();
		BeamOn = true;
		BeamEnd = tr.Hit ? tr.HitPosition : start + dir * Range;
		if ( !tr.Hit ) return;

		if ( tr.GameObject?.GetComponentInParent<Mineable>() is Mineable rock )
		{
			// A player's ship mines into their inventory; an NPC ship into its own hold.
			rock.Mine( MineRate * dt, Destination );
		}
		else if ( tr.GameObject?.GetComponentInParent<Ship>() is Ship target && target != Ship )
		{
			target.ApplyDamage( ShipDamagePerSecond * dt * DamageScale, tr.HitPosition, Ship.GameObject );
		}
	}

	protected override void OnUpdate()
	{
		if ( !BeamOn || Ship?.IsDead == true ) { if ( _beam.IsValid() ) _beam.Enabled = false; return; }

		if ( !_beam.IsValid() )
		{
			_beam = new GameObject( true, "Mining Beam" );
			_beam.NetworkMode = NetworkMode.Never;
			_beam.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NoInterpolation;
			Effects.CreateGlow( _beam, BeamColor * 2f, Vector3.One * 64f );
			Effects.CreateLight( _beam, BeamColor, 200f );
		}
		_beam.Enabled = true;
		var a = WorldPosition; var b = BeamEnd;
		_beam.WorldPosition = (a + b) * 0.5f;
		_beam.WorldRotation = Rotation.LookAt( (b - a).Normal );
		var glow = _beam.Children.FirstOrDefault();
		if ( glow is not null )
		{
			float w = 9f + MathF.Sin( Time.Now * 35f ) * 2f;
			glow.LocalScale = new Vector3( MathF.Max( 1f, a.Distance( b ) ), w, w ) / 64f;
		}
	}

	protected override void OnDestroy() => _beam?.Destroy();
}
