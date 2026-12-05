using System;

namespace SpaceBox;

/// <summary>
/// Keeps a networked object attached to the right parent on machines that build that parent themselves.
///
/// Every machine builds its own copy of a station (<see cref="SiteSpawn"/>), with the same ids. But a client can receive a networked object - a player, an NPC, a pickup - before it has built the station that object
/// stands in (joining a game in progress, or later arriving in a sector). The engine then can't find the parent and
/// leaves the object at the scene root. So the owner keeps the parent's id in <see cref="ParentId"/>, and everyone else
/// re-attaches the object as soon as an object with that id exists here. Add it before the object is network-spawned.
/// </summary>
[Title( "Net Parent" ), Category( "SpaceBox" ), Icon( "account_tree" )]
public sealed class NetParent : Component
{
	/// <summary>The parent's id on the owner's machine (empty = the scene root).</summary>
	[Sync] public Guid ParentId { get; set; }

	protected override void OnUpdate()
	{
		if ( !Networking.IsActive ) return;
		var parent = GameObject.Parent;
		var current = parent is null || parent is Scene ? Guid.Empty : parent.Id;

		if ( !IsProxy )
		{
			if ( ParentId != current ) ParentId = current;
			return;
		}

		if ( current == ParentId ) return;
		if ( ParentId == Guid.Empty ) { GameObject.SetParent( null, false ); return; }
		var want = Scene.Directory.FindByGuid( ParentId );
		if ( want.IsValid() ) GameObject.SetParent( want, false );   // not built here yet: try again next frame
	}
}
