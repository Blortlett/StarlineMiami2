namespace SpaceBox;

/// <summary>
/// Something an on-foot character can use with the Use key (E): the helm now; chests, furnaces and
/// other ship modules later. The character picks the nearest one in range (in ship-local space) and
/// the HUD shows its <see cref="Prompt"/>.
/// </summary>
public abstract class Interactable : Component
{
	/// <summary>Shown on the HUD, e.g. "Take helm".</summary>
	[Property] public string Prompt { get; set; } = "Use";

	/// <summary>How close (units) the character must be.</summary>
	[Property] public float Range { get; set; } = 110f;

	/// <summary>The ship this belongs to (if any).</summary>
	public Ship Ship => _ship.IsValid() ? _ship : _ship = GetComponentInParent<Ship>();
	Ship _ship;

	/// <summary>Every enabled interactable (so finding what's in reach doesn't search a whole station's tree each frame).</summary>
	public static readonly List<Interactable> All = new();

	protected override void OnEnabled() { _ship = null; All.Add( this ); }
	protected override void OnDisabled() => All.Remove( this );

	public virtual bool CanInteract( PlayerCharacter character ) => Active;

	/// <summary>Why this is shown but can't be used (e.g. "Locked - this isn't your ship"), or null. A refused
	/// interactable still gets the focus prompt; pressing E shows this as a toast instead of <see cref="Interact"/>.</summary>
	public virtual string Refusal( PlayerCharacter character ) => null;

	/// <summary>Prompt text for this character (e.g. the airlock says "Enter ship" from outside).</summary>
	public virtual string GetPrompt( PlayerCharacter character ) => Prompt;

	public abstract void Interact( PlayerCharacter character );

	/// <summary>Seconds the Use key must be held to use this (0 = a tap). The prompt then has no "[E]" in front: it says
	/// how itself, and <see cref="PlayerCharacter.HoldProgress"/> runs 0..1 while E is held.</summary>
	public virtual float HoldTime => 0f;

	/// <summary>Staff (trader, dealer...): dress the citizen body on this object from <paramref name="wardrobePath"/>.
	/// Static station NPCs exist on every machine, so each dresses its own copy, seeded by the station and its name so
	/// everyone sees the same person.</summary>
	protected void DressStaff( string wardrobePath )
	{
		if ( GetComponent<SkinnedModelRenderer>() is not SkinnedModelRenderer body ) return;
		Outfits.Dress( body, Wardrobe.Get( wardrobePath ), StableHash( $"{Ship?.GameObject.Name}/{GameObject.Name}" ) );
	}

	/// <summary>A string hash that's the same on every machine and every run (string.GetHashCode isn't).</summary>
	public static int StableHash( string s )
	{
		uint h = 2166136261;
		foreach ( char c in s ?? "" ) { h ^= c; h *= 16777619; }
		return (int)(h & 0x7fffffff);
	}
}
