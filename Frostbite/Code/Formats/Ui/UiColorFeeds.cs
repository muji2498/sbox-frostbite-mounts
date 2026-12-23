using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite.Ebx;

namespace Frostbite.Ui;

/// <summary>What gives an element's field its colour: a colour, or the field of its widget's interface that whoever places the widget gives one.</summary>
public readonly record struct UiColorFeed( Color? Color, int Field );

/// <summary>
/// The colours a widget's property connections give its elements, and the widgets it places, over the ones they're laid
/// out in: picked from the game's palette, and passed through the logic between as it stands before anything happens.
/// </summary>
public sealed class UiColorFeeds
{
	static readonly int ColorField = Hash( "Color" ), Out = Hash( "Out" ), In = Hash( "In" ), IfTrue = Hash( "ValueIfTrue" ), IfFalse = Hash( "ValueIfFalse" );

	// The operations of a math entity's program that matter to a colour: loading an input, and calling a function.
	const int LoadVec3 = 7, Call = 67;
	const int Lerp = 1434757451, Select = 2087835567;

	readonly Dictionary<EbxObject, List<(int Field, EbxObject Source, int SourceField)>> _into = new( ReferenceEqualityComparer.Instance );
	readonly Func<int, Color> _palette;

	/// <summary>The feeds of a widget blueprint, whose palette entries are the colours given.</summary>
	public UiColorFeeds( EbxObject blueprint, Func<int, Color> palette )
	{
		_palette = palette;
		foreach ( var c in blueprint?.GetArray( "PropertyConnections" ).Select( EbxObject.From ) ?? Enumerable.Empty<EbxObject>() )
		{
			if ( c is null || EbxObject.From( c["Source"] ) is not { } source || EbxObject.From( c["Target"] ) is not { } target ) continue;
			if ( !_into.TryGetValue( target, out var feeds ) ) _into[target] = feeds = new();
			feeds.Add( (Id( c["TargetFieldId"] ), source, Id( c["SourceFieldId"] )) );
		}
	}

	/// <summary>What gives an element its colour; null where nothing does, or it can't be told.</summary>
	public UiColorFeed? Of( EbxObject element ) => Into( element, ColorField, 0 );

	/// <summary>What a placed widget's interface fields are given, by field; null where none is a colour.</summary>
	public IReadOnlyDictionary<int, UiColorFeed> Given( EbxObject placed )
	{
		if ( !_into.TryGetValue( placed, out var feeds ) ) return null;
		Dictionary<int, UiColorFeed> given = null;
		foreach ( var field in feeds.Select( f => f.Field ).Distinct() )
			if ( Into( placed, field, 0 ) is { } feed ) (given ??= new())[field] = feed;
		return given;
	}

	UiColorFeed? Into( EbxObject target, int field, int depth )
	{
		if ( depth > 16 || !_into.TryGetValue( target, out var feeds ) ) return null;
		foreach ( var feed in feeds )
			if ( feed.Field == field && From( feed.Source, feed.SourceField, depth + 1 ) is { } found ) return found;
		return null;
	}

	UiColorFeed? From( EbxObject source, int field, int depth ) => source.Type switch
	{
		"UIColorPalettePickerEntityData" when field == ColorField => new UiColorFeed( _palette( source.Get( "PaletteIndex", 0 ) ), 0 ),
		"InterfaceDescriptorData" => new UiColorFeed( null, field ),
		"Vec3InterpolatorEntityData" when field == Out => Into( source, In, depth ),
		"ConditionalVec3EntityData" => Into( source, source.Get( "Condition", false ) ? IfTrue : IfFalse, depth ),
		"PropertySelectEntityData" => Picked( source, "InputPropertyHashes", "SelectedIndex", depth ),
		"Vec3HubEntityData" => Picked( source, "HashedInput", "InputSelect", depth ),
		"MathEntityData" => Calculated( source, depth ),
		_ => null,
	};

	UiColorFeed? Picked( EbxObject source, string inputs, string selected, int depth )
	{
		var fields = source.GetArray( inputs );
		int index = source.Get( selected, 0 );
		return index >= 0 && index < fields.Count ? Into( source, Id( fields[index] ), depth ) : null;
	}

	// A program that blends two colours or picks one of them by a condition. At rest a blend is at its first, and a
	// condition false, which picks the second.
	UiColorFeed? Calculated( EbxObject math, int depth )
	{
		var steps = math.GetObject( "Assembly" )?.GetArray( "Instructions" ).Select( EbxObject.From ).Where( i => i is not null ).ToList();
		if ( steps is null ) return null;
		var colors = steps.Where( i => Id( i["Code"] ) == LoadVec3 ).Select( i => Id( i["Param1"] ) ).ToList();
		if ( colors.Count != 2 ) return null;
		foreach ( var step in steps.Where( i => Id( i["Code"] ) == Call ) )
		{
			int function = Id( step["Param1"] );
			if ( function is Lerp or Select ) return Into( math, colors[function == Lerp ? 0 : 1], depth );
		}
		return null;
	}

	static int Id( object value ) => value switch
	{
		int i => i,
		uint u => unchecked((int)u),
		null => 0,
		_ => unchecked((int)Convert.ToInt64( value )),
	};

	static int Hash( string name )
	{
		int hash = 5381;
		foreach ( var c in name ) hash = unchecked(hash * 33) ^ c;
		return hash;
	}
}
