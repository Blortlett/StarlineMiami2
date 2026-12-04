using System;

namespace SpaceBox;

/// <summary>
/// Network relevancy: an NPC on foot (civilians, gangs) is only sent to the players near it (<see cref="NetworkRange"/>,
/// a bit more than the widest camera view), so a busy hall on one side of a station costs nothing for a player on the
/// other side or out in space. Captains and spacewalkers are always sent (they're seen from far off with their ship).
/// </summary>
public partial class NpcCharacter : Component.INetworkVisible
{
	public const float NetworkRange = 16000f;

	public bool IsVisibleToConnection( Connection connection, in BBox worldBounds )
	{
		if ( IsCaptain || IsEva ) return true;
		var p = PlayerPositions.Of( connection.Id );
		return p is null || (p.Value - WorldPosition).WithZ( 0 ).LengthSquared < NetworkRange * NetworkRange;
	}

	/// <summary>Where each connection's player character is, refreshed at most once a frame (asked per NPC per connection).</summary>
	static class PlayerPositions
	{
		static readonly Dictionary<Guid, Vector3> _at = new();
		static float _when = -1f;

		public static Vector3? Of( Guid id )
		{
			if ( _when != Time.Now )
			{
				_when = Time.Now;
				_at.Clear();
				foreach ( var c in CharacterBase.All )
					if ( c is PlayerCharacter p && p.IsValid() ) _at[p.Network.OwnerId] = p.WorldPosition;
			}
			return _at.TryGetValue( id, out var v ) ? v : null;
		}
	}
}
