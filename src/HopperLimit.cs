using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using static HopperOptimization.TransferRules;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HopperOptimization
{
    [HarmonyPatch(typeof(HopperHelper))]
    internal static class HopperLimit
    {
        private const string LimitTag = "HOPPER_OPTIMIZATION_LIMIT_INT";
        private const string ItemLimitsTag = "HOPPER_OPTIMIZATION_LIMITS_STRING";
        private static (int common, string items)? clipboard;
        private static GameItem forcedOutlet;
        private static readonly MethodInfo RebuildListMethod = AccessTools.Method(typeof(HopperHelper), "RebuildList");

        private static int Read(GameItem intake) =>
            Math.Clamp(intake.ReadTagInt(LimitTag), 0, MaxLimit);

        private static void Write(GameItem intake, int limit)
        {
            int clamped = Math.Clamp(limit, 0, MaxLimit);
            intake.ModifyTag(LimitTag, state => state.Enable().SetInt(clamped));
        }

        private static Dictionary<string, int> ReadItems(GameItem intake) =>
            TransferRules.Parse(intake.ReadTagString(ItemLimitsTag));

        private static void WriteItems(GameItem intake, string data) =>
            intake.ModifyTag(ItemLimitsTag, state => state.Enable().SetString(data ?? ""));

        private static void PlayClick() =>
            AudioManager.Instance?.Play("interface_click");

        private static int StepDelta() =>
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? 10 : 1;

        private static bool IsAway() =>
            MapUIManager.Instance != null && MapUIManager.Instance.IsOutside;

        private static bool Passes(int mode, HashSet<string> list, GameItem item)
        {
            if (mode == HopperHelper.FILTER_ALL) return true;
            bool listed = list.Contains(item.identifier);
            return mode == HopperHelper.FILTER_ALLOW ? listed : !listed;
        }

        private static void StyleStepButton(CustomUIElement btn, string tooltip)
        {
            if (btn?.root == null) return;
            var group = btn.root.GetComponent<HorizontalLayoutGroup>();
            if (group != null) group.padding = new RectOffset(0, 0, 0, 0);
            btn.SetPreferredSize(32f, 32f);
            btn.SetFixedWidth(32f);
            btn.SetTooltip(tooltip);
        }

        [HarmonyPostfix, HarmonyPriority(Priority.Normal), HarmonyPatch("AddColorRow")]
        internal static void AddControl(CustomUIBuilder builder, GameItem hopper)
        {
            if (!HopperHelper.IsIntake(hopper)) return;
            int current = Read(hopper);
            string Caption(int n) => "每种物品每次传送上限" + (n == 0 ? "：不限" : $"：{n} 件");
            builder.AddLabel(Caption(current), "hopper_optimization_common");
            var label = builder.Last;

            builder.BeginRow(6f, TextAnchor.MiddleLeft);
            builder.Handle.RegisterElement(CustomUIElement.Bind(builder.CurrentContainer.gameObject, "hopper_optimization_common_row"));
            CustomUIElement minus = null, slider = null, plus = null;
            void Apply(int next, bool syncSlider)
            {
                current = Math.Clamp(next, 0, MaxLimit);
                Write(hopper, current);
                label?.SetText(Caption(current));
                if (syncSlider) slider?.SetFloat(current);
                minus?.SetInteractable(current > 0);
                plus?.SetInteractable(current < MaxLimit);
            }

            builder.AddButton("-", () => { PlayClick(); Apply(current - StepDelta(), true); });
            minus = builder.Last;
            StyleStepButton(minus, "减少 1（按住 Shift -10）");

            builder.AddSlider(0f, MaxLimit, current, v => Apply((int)Math.Round(v), false), wholeNumbers: true);
            slider = builder.Last;

            builder.AddButton("+", () => { PlayClick(); Apply(current + StepDelta(), true); });
            plus = builder.Last;
            StyleStepButton(plus, "增加 1（按住 Shift +10）");

            minus?.SetInteractable(current > 0);
            plus?.SetInteractable(current < MaxLimit);
            builder.End();
        }

        // Set visibility before the game measures the window in FillList.
        [HarmonyPrefix, HarmonyPatch("FillList")]
        internal static void ShowCommon(CustomUIWindow window, GameItem ___openItem)
        {
            if (window == null || ___openItem == null) return;
            bool show = HopperHelper.GetFilterMode(___openItem) != HopperHelper.FILTER_ALLOW;
            window.Get("hopper_optimization_common")?.SetVisible(show);
            window.Get("hopper_optimization_common_row")?.SetVisible(show);
        }

        [HarmonyPostfix, HarmonyPatch("FillList")]
        internal static void AddItemLimits(CustomUIWindow window, GameItem ___openItem,
            RectTransform ___listHost, Dictionary<string, (string name, Sprite sprite)> ___describeCache)
        {
            var intake = ___openItem;
            if (window == null || intake == null || ___listHost == null) return;
            if (HopperHelper.GetFilterMode(intake) != HopperHelper.FILTER_ALLOW) return;
            var ids = HopperHelper.GetFilterList(intake);
            if (ids.Count == 0) return;

            // The original list has just populated its display-name cache; replace the chip grid with unified rows.
            CustomUIBuilder.ClearContainer(___listHost);
            var builder = new CustomUIBuilder(CustomUIManager.Instance, window, ___listHost);
            var limits = ReadItems(intake);
            builder.AddLabel("单次传送上限（按物品设置，0 为不限）");

            foreach (string rawId in ids)
            {
                string id = rawId;
                (string name, Sprite sprite) = ___describeCache != null && ___describeCache.TryGetValue(id, out var info)
                    ? info
                    : (id, null);
                limits.TryGetValue(id, out int current);
                string ValueCaption(int n) => n == 0 ? "不限" : $"{n} 件";

                builder.BeginRow(6f, TextAnchor.MiddleLeft);

                builder.AddImage(sprite, 32f, 32f);
                var icon = builder.Last;
                icon?.SetPreferredSize(32f, 32f);
                icon?.SetFixedWidth(32f);
                if (sprite == null) icon?.SetImageColor(new Color(1f, 1f, 1f, 0.15f));

                builder.AddLabel(name).WithTooltip(name);
                var nameEl = builder.Last;
                if (nameEl?.text != null)
                {
                    nameEl.text.enableWordWrapping = false;
                    nameEl.text.overflowMode = TextOverflowModes.Ellipsis;
                }

                builder.AddFlexibleSpace();

                builder.AddLabel(ValueCaption(current));
                var valEl = builder.Last;
                valEl?.SetFixedWidth(64f);
                if (valEl?.text != null)
                {
                    valEl.text.horizontalAlignment = HorizontalAlignmentOptions.Right;
                    valEl.text.enableWordWrapping = false;
                }

                CustomUIElement minus = null, slider = null, plus = null;
                void ApplyItem(int next, bool syncSlider)
                {
                    current = Math.Clamp(next, 0, MaxLimit);
                    if (current == 0) limits.Remove(id);
                    else limits[id] = current;
                    WriteItems(intake, FormatItems(limits, ids));
                    valEl?.SetText(ValueCaption(current));
                    if (syncSlider) slider?.SetFloat(current);
                    minus?.SetInteractable(current > 0);
                    plus?.SetInteractable(current < MaxLimit);
                }

                builder.AddButton("-", () => { PlayClick(); ApplyItem(current - StepDelta(), true); });
                minus = builder.Last;
                StyleStepButton(minus, "减少 1（按住 Shift -10）");

                builder.AddSlider(0f, MaxLimit, current, v => ApplyItem((int)Math.Round(v), false), wholeNumbers: true);
                slider = builder.Last;
                slider?.SetFixedWidth(176f);

                builder.AddButton("+", () => { PlayClick(); ApplyItem(current + StepDelta(), true); });
                plus = builder.Last;
                StyleStepButton(plus, "增加 1（按住 Shift +10）");

                minus?.SetInteractable(current > 0);
                plus?.SetInteractable(current < MaxLimit);

                builder.AddCloseButton(() =>
                {
                    PlayClick();
                    var nextList = HopperHelper.GetFilterList(intake);
                    nextList.Remove(id);
                    HopperHelper.SetFilterList(intake, nextList);
                    RebuildListMethod?.Invoke(null, null);
                }).WithTooltip(LocHelper.GetLocalizedMechanic("mech_hopper_chip_remove", name));
                builder.Last?.SetFixedWidth(32f);

                builder.End();
            }

            CustomUIBuilder.RebuildLayout(___listHost);
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.SetFilterList))]
        internal static void PruneItems(GameItem intake, List<string> identifiers)
        {
            if (intake == null) return;
            var limits = ReadItems(intake);
            if (limits.Count == 0) return;
            WriteItems(intake, FormatItems(limits, identifiers));
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.CopySettings))]
        internal static void Copy(GameItem intake)
        {
            if (intake == null) return;
            clipboard = (Read(intake), FormatItems(ReadItems(intake), HopperHelper.GetFilterList(intake)));
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.PasteSettings))]
        internal static void Paste(GameItem intake, bool __result)
        {
            if (!__result || !clipboard.HasValue || intake == null) return;
            Write(intake, clipboard.Value.common);
            WriteItems(intake, clipboard.Value.items);
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.CreateTooltip))]
        internal static void AppendTooltip(RichTextBuilder builder, GameItem item)
        {
            if (builder == null || !HopperHelper.IsIntake(item)) return;

            var outlets = HopperLocations.FindOutlets(item);
            if (outlets.Count > 1)
            {
                string extra = string.Join(", ", outlets.Skip(1).Select(o => o.GetDisplayName(preferCustomName: true)));
                builder.AddLine($"其他出料口：{extra}", ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
            }

            if (HopperHelper.GetFilterMode(item) == HopperHelper.FILTER_ALLOW)
            {
                var limits = ReadItems(item);
                int count = HopperHelper.GetFilterList(item).Count(limits.ContainsKey);
                if (count > 0)
                    builder.AddLine($"单次传送上限（每出料口）：已设置 {count} 种物品", ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
            }
            else
            {
                int common = Read(item);
                if (common > 0)
                    builder.AddLine($"每种每次上限（每出料口）：{common} 件", ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
            }
        }

        private static int Units(GameItem item) => Math.Max(1, item.unitCount);

        private static void Flush(GameInventory target)
        {
            MachineFeedDispenser.FlushPendingAutoBlend(target);
            MachineBlender.FlushPendingAutoBlend(target);
        }

        // Pulling from a specific outlet only transfers into that outlet.
        [HarmonyPrefix, HarmonyPatch("RunOutlet")]
        internal static void BeginForcedOutlet(GameItem outlet) => forcedOutlet = outlet;

        [HarmonyFinalizer, HarmonyPatch("RunOutlet")]
        internal static void EndForcedOutlet() => forcedOutlet = null;

        private static List<GameInventory> ResolveTargetInventories(GameItem intake, GameInventory source)
        {
            var targets = new List<GameInventory>();
            if (forcedOutlet != null)
            {
                if (HopperLocations.Alive(forcedOutlet) && HopperHelper.IsOutlet(forcedOutlet)
                    && GeneralHelper.IsItemOwned(forcedOutlet))
                {
                    var inv = forcedOutlet.parentInventory;
                    if (inv != null && inv != source) targets.Add(inv);
                }
                return targets;
            }

            var seen = new HashSet<GameInventory>();
            foreach (var outlet in HopperLocations.FindOutlets(intake))
            {
                var inv = outlet?.parentInventory;
                if (inv != null && inv != source && seen.Add(inv))
                    targets.Add(inv);
            }
            return targets;
        }

        // Run still owns the reentrancy guard.
        // Supports sequential overflow across multiple linked outlets with per-outlet quota sharing the intake's limit.
        [HarmonyPrefix, HarmonyPatch("RunUnguarded")]
        internal static bool Transfer(GameItem intake, ref (int moved, int stuck) __result)
        {
            if (!HopperHelper.IsIntake(intake) || !GeneralHelper.IsItemOwned(intake))
            {
                __result = (0, 0);
                return false;
            }

            var source = intake.parentInventory;
            if (source == null)
            {
                __result = (0, 0);
                return false;
            }

            var targets = ResolveTargetInventories(intake, source);
            if (targets.Count == 0)
            {
                __result = (0, 0);
                return false;
            }

            int mode = HopperHelper.GetFilterMode(intake);
            bool allow = mode == HopperHelper.FILTER_ALLOW;
            var filter = new HashSet<string>(HopperHelper.GetFilterList(intake));
            int common = allow ? 0 : Read(intake);
            var limits = allow ? ReadItems(intake) : null;
            int keep = HopperHelper.GetKeep(intake);

            var groups = source.childItems.Where(i =>
                i != intake && !HopperHelper.IsHopper(i) && GeneralHelper.IsItemOwned(i)
                && !string.IsNullOrEmpty(i.identifier) && i.MayRemove() && !ItemPinHelper.IsPinned(i)
                && Passes(mode, filter, i))
                .ToList()
                .GroupBy(i => i.identifier);

            int moved = 0, stuck = 0;
            foreach (var group in groups)
            {
                int limit = common;
                if (allow) limits.TryGetValue(group.Key, out limit);

                int surplus = Math.Max(0, group.Sum(Units) - keep);
                if (surplus <= 0) continue;

                int lastRejected = 0;
                foreach (var target in targets)
                {
                    if (surplus <= 0) break;
                    // Each outlet independently receives up to `limit`, while total transfers respect `keep`.
                    int budget = OutletQuota(surplus, limit);
                    int targetMoved = 0;
                    int targetRejected = 0;
                    foreach (var item in group)
                    {
                        if (budget <= 0 || surplus <= 0) break;
                        if (!HopperLocations.Alive(item) || item.parentInventory != source || !item.MayRemove())
                            continue;
                        int requested = Math.Min(Units(item), Math.Min(budget, surplus));
                        Flush(target);
                        // TryAcceptAll returns the number left behind.
                        int remaining = GraphUtils.CanAccept(target, item)
                            ? Math.Max(0, GraphUtils.TryAcceptAll(target, item, requested))
                            : requested;
                        int accepted = requested - remaining;
                        moved += accepted;
                        targetMoved += accepted;
                        targetRejected += remaining;
                        budget -= accepted;
                        surplus -= accepted;
                    }
                    if (targetMoved > 0) Flush(target);
                    lastRejected = targetRejected;
                }
                stuck += lastRejected;
            }

            __result = (moved, stuck);
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(HopperHelper.TryRouteOverflow))]
        internal static bool RouteOverflowMulti(GameInventory grid, GameItem item, ref bool ___transferring, ref bool __result)
        {
            if (grid == null || item == null || ___transferring || IsAway())
            {
                __result = false;
                return false;
            }
            ___transferring = true;
            try
            {
                var intakes = grid.childItems
                    .Where(i => HopperHelper.IsIntake(i) && GeneralHelper.IsItemOwned(i))
                    .OrderBy(HopperHelper.GetOrder)
                    .ThenBy(i => i.uniqueId)
                    .ToList();
                foreach (var intake in intakes)
                {
                    if (!Passes(HopperHelper.GetFilterMode(intake), new HashSet<string>(HopperHelper.GetFilterList(intake)), item))
                        continue;
                    foreach (var outlet in HopperLocations.FindOutlets(intake))
                    {
                        var target = outlet?.parentInventory;
                        if (target == null || target == grid) continue;
                        Flush(target);
                        if (GraphUtils.CanAccept(target, item) && GraphUtils.TryAcceptAll(target, item) <= 0)
                        {
                            if (item.parentInventory == null)
                                GraphUtils.DestroyIfUnplaced(item);
                            __result = true;
                            return false;
                        }
                    }
                }
                __result = false;
                return false;
            }
            finally
            {
                ___transferring = false;
            }
        }

        [HarmonyPrefix, HarmonyPatch(nameof(HopperHelper.TryRouteOverflowInto))]
        internal static bool RouteOverflowIntoMulti(GameInventory grid, GameItem filtered, Func<GameInventory, bool> place,
            ref bool ___transferring, ref bool __result)
        {
            if (grid == null || filtered == null || place == null || ___transferring || IsAway())
            {
                __result = false;
                return false;
            }
            ___transferring = true;
            try
            {
                var intakes = grid.childItems
                    .Where(i => HopperHelper.IsIntake(i) && GeneralHelper.IsItemOwned(i))
                    .OrderBy(HopperHelper.GetOrder)
                    .ThenBy(i => i.uniqueId)
                    .ToList();
                foreach (var intake in intakes)
                {
                    if (!Passes(HopperHelper.GetFilterMode(intake), new HashSet<string>(HopperHelper.GetFilterList(intake)), filtered))
                        continue;
                    foreach (var outlet in HopperLocations.FindOutlets(intake))
                    {
                        var target = outlet?.parentInventory;
                        if (target != null && target != grid && place(target))
                        {
                            __result = true;
                            return false;
                        }
                    }
                }
                __result = false;
                return false;
            }
            finally
            {
                ___transferring = false;
            }
        }
    }
}
