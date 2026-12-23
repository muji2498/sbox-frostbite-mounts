using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;

namespace FrostbiteMounts;

static class LoadProfile
{
	static readonly ConcurrentDictionary<string, long> _ticks = new();

	public static void Add( string step, long startTimestamp ) =>
		_ticks.AddOrUpdate( step, Stopwatch.GetTimestamp() - startTimestamp, ( _, t ) => t + Stopwatch.GetTimestamp() - startTimestamp );

	public static string Take()
	{
		var steps = _ticks.OrderByDescending( kv => kv.Value ).Select( kv => $"{kv.Key} {kv.Value / (double)Stopwatch.Frequency:0.0}s" ).ToList();
		_ticks.Clear();
		return string.Join( ", ", steps );
	}
}
