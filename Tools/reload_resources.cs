// Reloads every Item and Recipe resource instance from its source file. Needed after creating assets with
// sbox-cli create_asset: the editor registers the new resource with default values and doesn't refresh the
// in-memory instance when the JSON is written. (An editor restart also fixes it.) Run via run_csharp.
int n = 0;
void Reload<T>() where T : GameResource
{
	foreach ( var r in ResourceLibrary.GetAll<T>() )
	{
		var asset = Editor.AssetSystem.FindByPath( r.ResourcePath );
		if ( asset is null ) continue;
		r.LoadFromJson( System.IO.File.ReadAllText( asset.AbsolutePath ) );
		n++;
	}
}
Reload<SpaceBox.ItemDefinition>();
Reload<SpaceBox.RecipeDefinition>();
return $"{n} reloaded; rock={SpaceBox.Items.Rock?.DisplayName}, pulse kind={SpaceBox.Items.Get( "items/pulse_laser.item" )?.Kind}";
