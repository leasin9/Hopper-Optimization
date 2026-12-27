using System;
using static HopperOptimization.TransferRules;

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

Check(Available(10, 2, 0) == 8, "unlimited respects keep");
Check(Available(7, 6, 3) == 1, "keep takes precedence");
Check(Available(2, 6, 3) == 0, "no surplus");
Check(Available(2 + 9, 0, 3) == 3, "shared stack quota");
Check(Parse(null).Count == 0, "no saved configuration");
var values = Parse("ore=3;wood=100;broken;bad=101;zero=0;=4;neg=-2;tool=a=5");
Check(values.Count == 3 && values["tool=a"] == 5, "parse valid identifiers and limits");
var saved = FormatItems(values, new[] { "wood", "ore", "wood", "removed" });
Check(saved == "wood=100;ore=3", "filter order, pruning and deduplication");
Check(Parse(saved)["ore"] == 3, "save and restore");
