namespace SpaceBox;

/// <summary>
/// Cloud (sbox.game) packages the game uses. Naming one through <c>Cloud.Model</c> makes the compiler download it and
/// record it as a dependency of the game, so it's mounted every time the editor (or a player's game) starts and ships
/// when the game is published. Assets that only reference a cloud model by its path - the bat's .item, the radio prefab -
/// would otherwise only work after the package had been opened by hand in the editor that session.
/// </summary>
public static class CloudAssets
{
	/// <summary>klian.weaponmodels: the Baseball Bat's held model (items/baseball_bat.item, HeldModel).</summary>
	public static Model WeaponModels => Cloud.Model( "klian.weaponmodels" );

	/// <summary>mostudio.kavotavoradio: the slum street radio (prefabs/props/radio.prefab, Code/Interior/Radio.cs).</summary>
	public static Model Radio => Cloud.Model( "mostudio.kavotavoradio" );
}
