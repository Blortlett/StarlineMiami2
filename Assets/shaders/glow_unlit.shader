// SpaceBox - unlit glow. Outputs the renderer's tint colour (ModelRenderer.Tint) times Brightness,
// ignoring lighting. Used for laser bolts, tracers, missile exhaust, impact flashes, stars and dust,
// so their colour is exactly what code sets. Values above 1 feed the camera's bloom.

HEADER
{
	Description = "SpaceBox unlit glow (tint colour only)";
}

FEATURES
{
	#include "common/features.hlsl"
}

MODES
{
	Forward();
	Depth();
}

COMMON
{
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput i )
	{
		PixelInput o = ProcessVertex( i );
		return FinalizeVertex( o );
	}
}

PS
{
	#include "common/pixel.hlsl"

	float g_flBrightness < Default( 1.0 ); Range( 0.0, 20.0 ); UiGroup( "Glow" ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		return float4( i.vVertexColor.rgb * g_flBrightness, 1.0 );
	}
}
