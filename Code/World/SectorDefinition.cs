using System;

namespace SpaceBox;

/// <summary>
/// One sector of the solar system, as a data asset (<c>.sector</c>): a planet's patch of space. Where it sits in the
/// world, how big it is, and the prefab with everything in it (asteroid field, set dressing, stations as
/// <see cref="SiteSpawn"/>s). <see cref="SectorStreamer"/> builds the prefab at <see cref="Position"/> while a player is
/// there, on every machine, with object ids derived from <see cref="Id"/> (see <see cref="SiteSpawn.Instantiate"/>).
/// The system is simply every sector asset, ordered by <see cref="Order"/> (distance from the star).
/// </summary>
[AssetType( Name = "Sector", Extension = "sector", Category = "SpaceBox" )]
public class SectorDefinition : GameResource
{
	[Property] public string DisplayName { get; set; } = "Sector";
	[Property, TextArea] public string Description { get; set; }

	/// <summary>This sector's identity: every object id in it is derived from this. Never change it once set.</summary>
	[Property] public string Id { get; set; }

	/// <summary>Order out from the star (1 = closest).</summary>
	[Property] public int Order { get; set; } = 1;

	/// <summary>World position of the sector's centre (the prefab's origin goes here).</summary>
	[Property] public Vector3 Position { get; set; }

	/// <summary>A player within this distance (XY) of <see cref="Position"/> is in the sector. It unloads a bit further
	/// out (<see cref="SectorStreamer.UnloadMargin"/>).</summary>
	[Property] public float Radius { get; set; } = 60000f;

	/// <summary>Everything in the sector, built at <see cref="Position"/>.</summary>
	[Property] public PrefabFile Prefab { get; set; }

	/// <summary>New players start at this sector's station.</summary>
	[Property] public bool IsStarter { get; set; }

	/// <summary>Colour on the system map.</summary>
	[Property, Group( "Map" )] public Color MapColor { get; set; } = Color.White;

	public Guid Guid => Guid.TryParse( Id, out var g ) ? g : Guid.Empty;

	public bool Contains( Vector3 worldPosition, float scale = 1f ) =>
		worldPosition.WithZ( 0 ).Distance( Position.WithZ( 0 ) ) < Radius * scale;

	public override string ToString() => DisplayName;
}
