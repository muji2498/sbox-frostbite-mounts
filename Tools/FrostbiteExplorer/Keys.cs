using System;
using System.Linq;
using Frostbite;
static partial class Program
{
    static void RunKeys(AssetDatabase db, string re)
    {
        foreach (var k in db.Ebx.Keys.Where(k => System.Text.RegularExpressions.Regex.IsMatch(k, re)).OrderBy(k => k)) Console.WriteLine(k);
    }
}
