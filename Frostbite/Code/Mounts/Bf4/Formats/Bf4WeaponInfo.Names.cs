using System;
using System.Collections.Generic;
using System.Linq;
using Frostbite;
using Frostbite.Ebx;

namespace FrostbiteMounts.Bf4;

public sealed partial class Bf4WeaponInfo
{
	// WeaponClass values seen on BF4 guns.
	const int ClassAssault = 16, ClassShotgun = 17, ClassSidearmSmg = 18, ClassLmg = 19, ClassMarksman = 20, ClassMachinePistol = 14;

	static readonly string[] Pistols = { "m9", "qsz92", "mp443", "glock", "fn57", "m1911", "93r", "cz75", "p226", "hk45c", "mp412", "taurus", "deagle", "unica" };
	static readonly string[] Carbines = { "a91", "ak5c", "aku12", "g36c", "m4a1", "m416", "sg553", "type95b", "ace21", "ace52", "galilace52", "mtar" };

	static string Categorize( Bf4WeaponInfo w )
	{
		bool Has( string[] words ) => words.Any( word => w.Id.Contains( word, StringComparison.OrdinalIgnoreCase ) );

		if ( w.Projectile is not null && SplitExpansion( w.Blueprint ).Path.StartsWith( "gameplay/gadgets/", StringComparison.OrdinalIgnoreCase ) ) return "launcher";

		switch ( w.WeaponClass )
		{
			case ClassShotgun: return "shotgun";
			case ClassLmg: return "lmg";
			case ClassMarksman: return w.BoltAction || w.Damage >= 80 ? "sniper" : "dmr";
			case ClassMachinePistol: return "pistol";
			case ClassSidearmSmg: return Has( Pistols ) || (!w.Automatic && w.MagazineCapacity <= 15) ? "pistol" : "smg";
			case ClassAssault: return Has( Carbines ) ? "carbine" : "assault";
		}

		if ( w.Pellets > 1 ) return "shotgun";
		if ( w.BoltAction ) return "sniper";
		if ( Has( Pistols ) ) return "pistol";
		return w.MagazineCapacity >= 75 ? "lmg" : "assault";
	}

	static readonly Dictionary<string, string> Titles = new( StringComparer.OrdinalIgnoreCase )
	{
		["a91"] = "A-91", ["acr"] = "ACW-R", ["aek971"] = "AEK-971", ["ak12"] = "AK-12", ["ak5c"] = "AK 5C", ["aku12"] = "AKU-12", ["amr2"] = "AMR-2",
		["cbj-ms"] = "CBJ-MS", ["cs-lr4"] = "CS-LR4", ["cz75"] = "CZ-75", ["cz805"] = "CZ-805 BREN", ["famas"] = "FAMAS", ["fn57"] = "FN57",
		["fy-js"] = "FY-JS", ["g36c"] = "G36C", ["galilace23"] = "ACE 23", ["galilace52"] = "ACE 52 CQB", ["galilace53"] = "ACE 53 SV",
		["glock18"] = "G18", ["hawk"] = "HAWK 12G", ["hk45c"] = "HK45C", ["jng90"] = "JNG-90", ["js2"] = "JS2", ["lsat"] = "LSAT",
		["m1014"] = "M1014", ["m16a4"] = "M16A4", ["m1911"] = "M1911", ["m200"] = "338-Recon", ["m240"] = "M240B", ["m249"] = "M249",
		["m39ebr"] = "M39 EMR", ["m40a5"] = "M40A5", ["m416"] = "M416", ["m4a1"] = "M4", ["m82a3"] = "M82A3", ["m93r"] = "93R", ["m9"] = "M9",
		["magpulpdr"] = "PDW-R", ["mg4"] = "MG4", ["mk11"] = "MK11 MOD 0", ["mp412rex"] = "MP412 REX", ["mp443"] = "MP443", ["mx4"] = "MX4",
		["p226"] = "P226", ["p90"] = "P90", ["pecheneg"] = "PKP Pecheneg", ["pp2000"] = "PP-2000", ["qbb95"] = "QBB-95-1", ["qbs09"] = "QBS-09",
		["qbu88"] = "QBU-88", ["qbz951"] = "QBZ-95-1", ["qsz92"] = "QSZ-92", ["rfb"] = "RFB", ["sar21"] = "SAR-21", ["scar-h"] = "SCAR-H",
		["scar-hsv"] = "SCAR-H SV", ["scorpion"] = "CZ-3A1", ["scoutelite"] = "Scout Elite", ["serbushorty"] = "Shorty 12G", ["sg553lb"] = "SG553",
		["sks"] = "SKS", ["spas12"] = "SPAS-12", ["srs"] = "SRS", ["steyraug"] = "AUG A3", ["sv98"] = "SV-98", ["taurus44"] = ".44 Magnum",
		["type88"] = "Type 88 LMG", ["type95b"] = "Type-95B-1", ["ultimax"] = "U-100 MK5", ["ump45"] = "UMP-45", ["ump9"] = "UMP-9",
		["usas-12"] = "USAS-12", ["utas"] = "UTS 15", ["mp7"] = "MP7", ["svd12"] = "SVD-12", ["l96a1"] = "L96A1", ["870"] = "870 MCS",
		["saiga12"] = "SAIGA 12K", ["dbv12"] = "DBV-12", ["dao12"] = "DAO-12", ["l85a2"] = "L85A2", ["f2000"] = "F2000", ["asval"] = "AS VAL",
		["rpk12"] = "RPK-12", ["deagle"] = "Deagle 44", ["unica6"] = "Unica 6", ["m98b"] = "M98B", ["sw40"] = "SW40",
		["mgl"] = "M32 MGL", ["at4"] = "M136 CS", ["starstreak"] = "Starstreak", ["rpg7"] = "RPG-7V2", ["smaw"] = "MK153 SMAW",
		["nlaw"] = "MBT LAW", ["fim92a"] = "FIM-92 Stinger", ["sa18igla"] = "SA-18 IGLA", ["m320"] = "M320 HE", ["xm25"] = "XM25 Airburst",
	};
	// "ak12" -> "AK-12"; unknown ids are upper-cased.
	public static string Humanize( string id )
	{
		if ( Titles.TryGetValue( id, out var title ) ) return title;
		var words = id.Split( '_', '-' ).Where( w => w.Length > 0 );
		return string.Join( " ", words.Select( w => w.Length <= 5 ? w.ToUpperInvariant() : char.ToUpperInvariant( w[0] ) + w[1..] ) );
	}
}
