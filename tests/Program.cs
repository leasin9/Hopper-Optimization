using System;
using System.Linq;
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

// Multi-outlet link and per-outlet quota rules
Check(OutletQuota(10, 6) == 6 && OutletQuota(4, 6) == 4 && OutletQuota(4, 0) == 4, "per-outlet quota respects surplus");
Check(ParseLinks(null, 17).SequenceEqual(new[] { 17 }), "fallback to legacy primary link");
Check(ParseLinks("17;23;17;0;bad;45", 17).SequenceEqual(new[] { 17, 23, 45 }), "parse deduplicated link order");
Check(ParseLinks("23;45", 17).SequenceEqual(new[] { 17, 23, 45 }), "prepend unrecorded primary link");
Check(FormatLinks(AddLink(new[] { 17, 23 }, 45)) == "17;23;45", "append new outlet");
Check(FormatLinks(AddLink(new[] { 17, 23 }, 17)) == "17;23", "ignore duplicate outlet");
Check(FormatLinks(RemoveLink(new[] { 17, 23, 45 }, 17)) == "23;45", "remove primary promotes next");
Check(FormatLinks(MoveLink(new[] { 17, 23, 45 }, 1, -1)) == "23;17;45", "move outlet up");
Check(FormatLinks(MoveLink(new[] { 17, 23, 45 }, 1, 1)) == "17;45;23", "move outlet down");
Check(FormatLinks(MoveLink(new[] { 17, 23 }, 0, -1)) == "17;23", "move out of bounds is no-op");
Check(ContainsLink(null, 17, 17) && !ContainsLink(null, 17, 23), "contains link falls back to primary");
Check(!ContainsLink("17;23", 17, 0) && !ContainsLink("0;17", 0, 0), "contains link rejects zero target");
Check(ContainsLink("17;23;45", 17, 23) && ContainsLink("17;23;45", 17, 45) && !ContainsLink("17;23;45", 17, 2), "contains link matches exact segment");
Check(ContainsLink(";bad;;45;", 0, 45) && !ContainsLink(";bad;;", 0, 45), "contains link handles empty and invalid segments");
