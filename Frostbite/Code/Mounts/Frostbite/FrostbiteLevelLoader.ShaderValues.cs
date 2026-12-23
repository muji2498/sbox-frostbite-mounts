using Frostbite.Levels;

namespace FrostbiteMounts;

sealed partial class FrostbiteLevelLoader
{
	const string LightningShader = "shaders/frostbite/frostbite_lightning.shader";

	// The values are named from the mesh's shader graph: a value's handle is its name's hash there.
	bool AddShaderValues( GameObject go, ModelRenderer renderer, LevelReader level, string mesh, int[] indices, uint variation )
	{
		var db = Host.Database;
		var names = db.Formats.Materials.ShaderValueNames( db, mesh );
		var component = go.AddComponent<FrostbiteShaderValues>();
		foreach ( var i in indices )
		{
			var v = level.ShaderValues[i];
			component.Values.Add( new FrostbiteShaderValues.Value
			{
				Timeline = v.Timeline,
				Track = v.Track,
				Name = names.GetValueOrDefault( v.Handle, v.Handle.ToString() ),
				Rest = new Vector4( v.Rest.x, v.Rest.y, v.Rest.z, v.Rest.w ),
			} );
		}

		SetDrivenGlow( component, mesh, variation );

		if ( !names.ContainsValue( "LightningGlow" ) ) return false;
		component.Shader = LightningShader;
		if ( db.Formats.Materials.ShaderValueMask( db, mesh ) is { } mask ) component.Mask = $"mount://{Host.Ident}/{mask}.vtex";
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		component.FlashValue = "Brightness";
		return true;
	}
}
