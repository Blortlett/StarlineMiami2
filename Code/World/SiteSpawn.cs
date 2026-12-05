using System;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace SpaceBox;

/// <summary>
/// Builds a site - a station - from its prefab, here, on every machine, with the same object ids everywhere.
///
/// Every machine builds the site itself, and each object's id is worked out from <see cref="SiteId"/> and its id in the
/// prefab. So the trader, the houses and the docks have the same ids on the host and every client: quests that refer to a
/// house by id, and players and NPCs whose parent is the station, find the same object everywhere.
///
/// The site's objects keep the default (snapshot) network mode: the engine only parents a networked object (a player, an
/// NPC) to a parent that is networkable, otherwise the client puts it at the scene root. A client joining mid-game gets
/// the site in the host's snapshot and adopts it (same root id) instead of building a second copy. The streamed section
/// visuals and runtime meshes are never networked (see <see cref="SetNeverNetworked"/>).
///
/// In the editor the site is shown as a preview (not saved).
/// </summary>
[Title( "Site Spawn" ), Category( "SpaceBox/World" ), Icon( "satellite_alt" )]
public class SiteSpawn : Component, Component.ExecuteInEditor
{
	/// <summary>The site's prefab (e.g. prefabs/stations/trade_station.prefab).</summary>
	[Property] public PrefabFile Prefab { get; set; }

	/// <summary>This site's identity. Every object id in it is derived from this, so two copies of one prefab need
	/// different ids, and an id must never change once players have quests there.</summary>
	[Property] public string SiteId { get; set; }

	/// <summary>Show the site in the editor.</summary>
	[Property] public bool PreviewInEditor { get; set; } = true;

	/// <summary>The built site's root (the station's Ship object), or null.</summary>
	public GameObject Site => _site;
	GameObject _site;

	protected override void OnAwake()
	{
		if ( !Scene.IsEditor ) Build();
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor && PreviewInEditor ) Build();
	}

	protected override void OnDisabled()
	{
		if ( Scene.IsEditor ) Unbuild();
	}

	protected override void OnDestroy() => Unbuild();

	protected override void OnValidate()
	{
		if ( !Scene.IsEditor ) return;
		Unbuild();
		if ( PreviewInEditor && Active ) Build();
	}

	void Build()
	{
		if ( _site.IsValid() || Prefab is null ) return;
		if ( !Guid.TryParse( SiteId, out var siteId ) )
		{
			Log.Warning( $"SiteSpawn {GameObject.Name}: SiteId '{SiteId}' isn't a guid" );
			return;
		}
		// A client joining a game in progress may already have the site: the host's scene snapshot includes it (same ids).
		var rootId = Guid.TryParse( Prefab.RootObject?["__guid"]?.ToString(), out var prefabRoot ) ? Derive( siteId, prefabRoot ) : Guid.Empty;
		var existing = Scene.Directory.FindByGuid( rootId );
		_site = existing.IsValid() ? existing : Instantiate( Prefab, siteId, GameObject );
		if ( _site.IsValid() ) _site.Name = GameObject.Name;    // "Haven Station", not the prefab's file name
		if ( _site.IsValid() && Scene.IsEditor ) _site.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
	}

	void Unbuild()
	{
		if ( _site.IsValid() ) _site.Destroy();
		_site = null;
	}

	/// <summary>
	/// Make <paramref name="prefab"/> as a child of <paramref name="parent"/> (identity local transform), with every id
	/// derived from <paramref name="siteId"/> - the same on every machine. Its objects keep the default (snapshot) network mode:
	/// the engine only networks a parent that can be networked, so players and NPCs standing in it need that.
	/// </summary>
	public static GameObject Instantiate( PrefabFile prefab, Guid siteId, GameObject parent )
	{
		var text = prefab.RootObject.ToJsonString();

		// Every id in the prefab -> one derived from the site's id; then rewrite the ids and every reference to them
		// (on the text, so the engine reads them back as parsed JSON, as it does when loading a scene).
		var map = new Dictionary<string, string>();
		CollectIds( JsonNode.Parse( text ), siteId, map );
		text = System.Text.RegularExpressions.Regex.Replace( text, "\"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\"",
			m => map.TryGetValue( m.Groups[1].Value.ToLowerInvariant(), out var to ) ? $"\"{to}\"" : m.Value );
		var remapped = JsonNode.Parse( text ).AsObject();

		var go = new GameObject( false );
		go.Deserialize( remapped );
		go.SetParent( parent, false );
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		go.LocalScale = Vector3.One;
		go.Enabled = true;
		return go;
	}

	/// <summary>Mark a whole hierarchy as local-only (every machine builds its own copy).</summary>
	public static void SetNeverNetworked( GameObject go )
	{
		go.NetworkMode = NetworkMode.Never;
		foreach ( var c in go.Children ) SetNeverNetworked( c );
	}

	static void CollectIds( JsonNode node, Guid siteId, Dictionary<string, string> map )
	{
		if ( node is JsonObject o )
		{
			if ( o["__guid"] is JsonValue v && v.TryGetValue<string>( out var id ) && Guid.TryParse( id, out var g ) )
				map[g.ToString()] = Derive( siteId, g ).ToString();   // "D" format, lower case
			foreach ( var (_, child) in o ) CollectIds( child, siteId, map );
		}
		else if ( node is JsonArray a )
			foreach ( var child in a ) CollectIds( child, siteId, map );
	}

	/// <summary>A name-based id (like a version 5 UUID): the same inputs give the same id on every machine.</summary>
	public static Guid Derive( Guid site, Guid original )
	{
		var bytes = new byte[32];
		site.ToByteArray().CopyTo( bytes, 0 );
		original.ToByteArray().CopyTo( bytes, 16 );
		var hash = SHA1.HashData( bytes );
		var g = new byte[16];
		Array.Copy( hash, g, 16 );
		g[7] = (byte)((g[7] & 0x0F) | 0x50);   // version 5
		g[8] = (byte)((g[8] & 0x3F) | 0x80);   // RFC 4122 variant
		return new Guid( g );
	}
}
