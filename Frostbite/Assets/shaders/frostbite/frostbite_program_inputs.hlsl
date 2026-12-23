// What a material's own program reads: its textures, and what picks it (frostbite_program.hlsl).

#ifndef FROSTBITE_PROGRAM_INPUTS_HLSL
#define FROSTBITE_PROGRAM_INPUTS_HLSL

// which of the shader's programs the material runs; -1 none
float g_flProgram < UiGroup( ",0/,0/0" ); Default1( -1 ); >;
// what the light it gives off is in the scene's
float g_flProgramLuminance < UiGroup( ",0/,0/0" ); Default1( 1 ); >;

// 1 when that light is a factor of the glow the material's parameters give it
float g_flProgramGlow < UiGroup( ",0/,0/0" ); Default1( 0 ); >;

// the textures it reads, by slot
CreateInputTexture2D( Slot0, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot0 < Channel( RGBA, Box( Slot0 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot1, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot1 < Channel( RGBA, Box( Slot1 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot2, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot2 < Channel( RGBA, Box( Slot2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot3, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot3 < Channel( RGBA, Box( Slot3 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot4, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot4 < Channel( RGBA, Box( Slot4 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot5, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot5 < Channel( RGBA, Box( Slot5 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot6, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot6 < Channel( RGBA, Box( Slot6 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot7, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot7 < Channel( RGBA, Box( Slot7 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot8, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot8 < Channel( RGBA, Box( Slot8 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot9, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot9 < Channel( RGBA, Box( Slot9 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot10, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot10 < Channel( RGBA, Box( Slot10 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot11, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot11 < Channel( RGBA, Box( Slot11 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot12, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot12 < Channel( RGBA, Box( Slot12 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot13, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot13 < Channel( RGBA, Box( Slot13 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot14, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot14 < Channel( RGBA, Box( Slot14 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;
CreateInputTexture2D( Slot15, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tSlot15 < Channel( RGBA, Box( Slot15 ), Linear ); OutputFormat( DXT5 ); SrgbRead( False ); >;

// the arrays among them, by their place in the bindless table: a material only binds 2D textures of its own
float g_flArray0 < UiGroup( ",0/,0/0" ); Default1( 0 ); >;
float g_flArray1 < UiGroup( ",0/,0/0" ); Default1( 0 ); >;
float g_flArray2 < UiGroup( ",0/,0/0" ); Default1( 0 ); >;
float g_flArray3 < UiGroup( ",0/,0/0" ); Default1( 0 ); >;

Texture2DArray ProgramArray( float index ) { return Bindless::GetTexture2DArray( (int)index ); }

SamplerState g_sProgram < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;

float3 SrgbToLinearProgram( float3 c ) { return c <= 0.04045 ? c / 12.92 : pow( ( abs( c ) + 0.055 ) / 1.055, 2.4 ); }

#endif
