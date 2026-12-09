namespace SpaceBox;

/// <summary>
/// Switches off the bodies of characters this machine's camera can't see (<see cref="CharacterBase.BodyCulled"/>).
/// A citizen body is the most expensive thing in the scene: an animation graph, skinning, four or five bone-merged clothes
/// and their shadows, every frame, whether it's on screen or not. The station keeps ~100 NPCs alive in the loaded halls
/// but only a handful are ever in view, so culling the rest is most of the animation cost gone.
///
/// Purely visual and local: brains, walking, shooting and the networked state all carry on; only the body (renderer,
/// animator, clothes, held gun model) is disabled. On a dedicated server nothing is drawn, so every body is culled.
/// </summary>
public sealed class CharacterCulling : GameObjectSystem
{
	/// <summary>Turn on master switch (console: <c>spacebox_cull_bodies 0</c> to compare).</summary>
	[ConVar( "spacebox_cull_bodies", Help = "Switch off character bodies the camera can't see (1 = on)" )]
	public static bool Enabled { get; set; } = true;

	/// <summary>A culled body comes back once it's within this distance (units) of the view, so it's posed before it shows.</summary>
	const float ShowMargin = 220f;
	/// <summary>…and is only culled again once it's this far outside (hysteresis: no flicker on the edge).</summary>
	const float HideMargin = 480f;
	/// <summary>Never cull this close (flat units) to the local player: their footsteps are still heard.</summary>
	const float KeepNear = 600f;
	/// <summary>Height of the box tested for a character (a standing body).</summary>
	const float BodyHeight = 80f;

	public CharacterCulling( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 50, Tick, "CharacterCulling" );
	}

	void Tick()
	{
		var all = CharacterBase.All;
		if ( !Enabled || Scene.IsEditor )
		{
			for ( int i = 0; i < all.Count; i++ ) if ( all[i].IsValid() ) all[i].BodyCulled = false;
			return;
		}

		if ( Application.IsDedicatedServer )
		{
			for ( int i = 0; i < all.Count; i++ ) if ( all[i].IsValid() ) all[i].BodyCulled = true;
			return;
		}

		var cam = Scene.Camera;
		if ( !cam.IsValid() ) return;
		var frustum = cam.GetFrustum();
		var me = PlayerPilot.Local?.Character;
		var mePos = me.IsValid() ? me.WorldPosition : Vector3.Zero;

		for ( int i = 0; i < all.Count; i++ )
		{
			var c = all[i];
			if ( !c.IsValid() ) continue;
			if ( c == me ) { c.BodyCulled = false; continue; }

			var p = c.WorldPosition;
			if ( me.IsValid() && (p - mePos).WithZ( 0 ).LengthSquared < KeepNear * KeepNear ) { c.BodyCulled = false; continue; }

			float m = c.BodyCulled ? ShowMargin : HideMargin;
			var box = new BBox( p - new Vector3( m, m, m ), p + new Vector3( m, m, BodyHeight + m ) );
			c.BodyCulled = !frustum.IsInside( box, true );
		}
	}
}
