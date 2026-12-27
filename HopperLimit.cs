using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Bot
{
    public sealed class Entry : IMod
    {
        public void Init(ModManifest manifest) { }
        public void OnEnable() { }
        public void OnDisable() => HopperLocations.Reset();
    }

    [HarmonyPatch(typeof(HopperHelper))]
    internal static class HopperLimit
    {
        private const string LimitTag = "BOT_HOPPER_LIMIT_INT";
        private const string ItemLimitsTag = "BOT_HOPPER_LIMITS_STRING";
        private const int MaxLimit = 100;
        private static (int common, string items)? clipboard;
        private static readonly MethodInfo RebuildListMethod = AccessTools.Method(typeof(HopperHelper), "RebuildList");

        private static int Read(GameItem intake) =>
            Math.Clamp(intake.ReadTagInt(LimitTag), 0, MaxLimit);

        private static void Write(GameItem intake, int limit)
        {
            int clamped = Math.Clamp(limit, 0, MaxLimit);
            intake.ModifyTag(LimitTag, state => state.Enable().SetInt(clamped));
        }

        // HopperHelper already uses ';' as the separator between item identifiers.
        private static Dictionary<string, int> ReadItems(GameItem intake)
        {
            var limits = new Dictionary<string, int>();
            foreach (string entry in intake.ReadTagString(ItemLimitsTag).Split(';'))
            {
                int sep = entry.LastIndexOf('=');
                if (sep > 0 && int.TryParse(entry.Substring(sep + 1), out int count)
                    && count > 0 && count <= MaxLimit)
                    limits[entry.Substring(0, sep)] = count;
            }
            return limits;
        }

        private static string FormatItems(Dictionary<string, int> limits, IEnumerable<string> allowedIds = null)
        {
            if (limits == null || limits.Count == 0) return "";
            if (allowedIds != null)
            {
                var seen = new HashSet<string>();
                var entries = new List<string>();
                foreach (string id in allowedIds)
                {
                    if (seen.Add(id) && limits.TryGetValue(id, out int count) && count > 0 && count <= MaxLimit)
                        entries.Add(id + "=" + count);
                }
                return string.Join(";", entries);
            }
            return string.Join(";", limits
                .Where(kv => kv.Value > 0 && kv.Value <= MaxLimit)
                .Select(kv => kv.Key + "=" + kv.Value));
        }

        private static void WriteItems(GameItem intake, string data) =>
            intake.ModifyTag(ItemLimitsTag, state => state.Enable().SetString(data ?? ""));

        private static void PlayClick() =>
            AudioManager.Instance?.Play("interface_click");

        private static int StepDelta() =>
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? 10 : 1;

        private static void StyleStepButton(CustomUIElement btn, string tooltip)
        {
            if (btn?.root == null) return;
            var group = btn.root.GetComponent<HorizontalLayoutGroup>();
            if (group != null) group.padding = new RectOffset(0, 0, 0, 0);
            btn.SetPreferredSize(32f, 32f);
            btn.SetFixedWidth(32f);
            btn.SetTooltip(tooltip);
        }

        [HarmonyPostfix, HarmonyPatch("AddColorRow")]
        internal static void AddControl(CustomUIBuilder builder, GameItem hopper)
        {
            if (!HopperHelper.IsIntake(hopper)) return;
            int current = Read(hopper);
            string Caption(int n) => "每种物品每次传送上限" + (n == 0 ? "：不限" : $"：{n} 件");
            builder.AddLabel(Caption(current), "bot_common");
            var label = builder.Last;

            builder.BeginRow(6f, TextAnchor.MiddleLeft);
            builder.Handle.RegisterElement(CustomUIElement.Bind(builder.CurrentContainer.gameObject, "bot_common_row"));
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
            window.Get("bot_common")?.SetVisible(show);
            window.Get("bot_common_row")?.SetVisible(show);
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
            if (HopperHelper.GetFilterMode(item) == HopperHelper.FILTER_ALLOW)
            {
                var limits = ReadItems(item);
                int count = HopperHelper.GetFilterList(item).Count(limits.ContainsKey);
                if (count > 0)
                    builder.AddLine($"单次传送上限：已设置 {count} 种物品", ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
            }
            else
            {
                int common = Read(item);
                if (common > 0)
                    builder.AddLine($"每种每次上限：{common} 件", ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);
            }
        }

        private static int Units(GameItem item) => Math.Max(1, item.unitCount);

        private static void Flush(GameInventory target)
        {
            MachineFeedDispenser.FlushPendingAutoBlend(target);
            MachineBlender.FlushPendingAutoBlend(target);
        }

        // Run still owns the reentrancy guard. Unlimited intakes use the original loop.
        [HarmonyPrefix, HarmonyPatch("RunUnguarded")]
        internal static bool Transfer(GameItem intake, ref (int moved, int stuck) __result)
        {
            if (!HopperHelper.IsIntake(intake) || !GeneralHelper.IsItemOwned(intake)) return true;
            int mode = HopperHelper.GetFilterMode(intake);
            bool allow = mode == HopperHelper.FILTER_ALLOW;
            var filter = new HashSet<string>(HopperHelper.GetFilterList(intake));
            int common = allow ? 0 : Read(intake);
            var limits = allow ? ReadItems(intake) : null;
            if (allow ? !filter.Any(limits.ContainsKey) : common == 0) return true;

            var source = intake.parentInventory;
            var target = HopperHelper.FindOutlet(intake)?.parentInventory;
            if (source == null || target == null || source == target) return true;

            int keep = HopperHelper.GetKeep(intake);
            var groups = source.childItems.Where(i =>
                i != intake && !HopperHelper.IsHopper(i) && GeneralHelper.IsItemOwned(i)
                && !string.IsNullOrEmpty(i.identifier) && i.MayRemove() && !ItemPinHelper.IsPinned(i)
                && (mode == HopperHelper.FILTER_ALL ||
                    filter.Contains(i.identifier) == allow))
                .ToList()
                .GroupBy(i => i.identifier);

            int moved = 0, stuck = 0;
            foreach (var group in groups)
            {
                // All stacks of the same identifier share one quota per run.
                int limit = common;
                if (allow) limits.TryGetValue(group.Key, out limit);
                int available = group.Sum(Units) - keep;
                if (limit > 0) available = Math.Min(available, limit);
                foreach (var item in group)
                {
                    if (available <= 0) break;
                    int requested = Math.Min(Units(item), available);
                    Flush(target);
                    // TryAcceptAll returns the number left behind.
                    int remaining = GraphUtils.CanAccept(target, item)
                        ? Math.Max(0, GraphUtils.TryAcceptAll(target, item, requested))
                        : requested;
                    int accepted = requested - remaining;
                    moved += accepted;
                    stuck += remaining;
                    available -= accepted;
                }
            }
            if (moved > 0) Flush(target);
            __result = (moved, stuck);
            return false;
        }
    }
}
