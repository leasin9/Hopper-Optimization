using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace HopperOptimization
{
    [HarmonyPatch(typeof(HopperHelper))]
    internal static class HopperLocations
    {
        // Keep the endpoint, never its inventory or coordinates.
        private static readonly Dictionary<int, GameItem> outlets = new Dictionary<int, GameItem>();
        private static PlayerStore store;
        private static GameItem displayedOutlet;
        private static List<GameItem> sources;
        private const string TransferId = "bot_outlet_transfer";
        private static float nextSourceScan;
        private static float nextRefresh;
        private static float retryAt;
        private static readonly System.Reflection.MethodInfo refreshLink =
            AccessTools.Method(typeof(HopperHelper), "RefreshLink");
        private const string LocationId = "bot_location";

        [HarmonyPostfix, HarmonyPatch("ResetForNewScene")]
        internal static void Reset()
        {
            outlets.Clear();
            store = null;
            displayedOutlet = null;
            sources = null;
            nextRefresh = retryAt = 0;
        }

        private static bool Alive(GameItem item) =>
            item != null && !(item is GameItemElement element && element.IsDestroyed());

        // Same roots as PlayerStore.FindAllItem. A carried or detached container
        // must not remain reachable just because its contents are still owned.
        private static string Root(GraphNodeStorage node, EmporiumEntry shop)
        {
            if (node == shop.invWindow) return "库存";
            if (node == shop.frontInvWindow) return "前柜台";
            if (node == shop.backInvWindow || node == shop.backInvinvElementCounter) return "后柜台";
            if (node == shop.showcaseWindow) return "展示柜";
            if (node == shop.trashInvWindow) return "垃圾桶";
            if (node == shop.docInvWindow) return "文件栏";
            if (node == shop.hiddenWindow) return "隐藏库存";
            if (node == shop.afterhourWindow) return "夜间库存";
            if (node == shop.vendingFountainWindow) return "饮料机";
            if (node == shop.vendingMachineWindow) return "自动售货机";
            return null;
        }

        private static string Trace(GameItem endpoint, List<string> path = null)
        {
            var shop = EmporiumEntry.Instance;
            if (shop == null) return null;
            GraphNodeStorage node = endpoint;
            // Ambiguous or unusually deep graphs fall back to vanilla lookup.
            for (int depth = 0; node != null && depth < 128; depth++)
            {
                if (node is GameItem item)
                {
                    if (!Alive(item) || item.parentInventory == null) return null;
                    if (path != null)
                    {
                        string name = item.GetDisplayName(preferCustomName: true);
                        var shape = item.modifiedShape;
                        if (item.parentInventory is GameGridInventory && shape != null)
                            name += $"（{shape.minY + 1}行{shape.minX + 1}列）";
                        path.Add(name);
                    }
                    node = item.parentInventory;
                    continue;
                }
                string root = Root(node, shop);
                if (root != null) return root;
                if (node is GameInventory inv) node = inv.parent;
                else
                {
                    var parents = node.parents;
                    if (parents == null || parents.Count != 1) return null;
                    node = parents[0];
                }
            }
            return null;
        }

        private static string Location(GameItem endpoint)
        {
            var path = new List<string>();
            string root = Trace(endpoint, path);
            path.Add(root ?? "位置待确认");
            path.Reverse();
            return string.Join(" → ", path);
        }

        [HarmonyPrefix, HarmonyPatch(nameof(HopperHelper.FindOutlet))]
        internal static bool Lookup(GameItem intake, ref GameItem __result)
        {
            if (!ReferenceEquals(store, PlayerStore.Instance))
            {
                Reset();
                store = PlayerStore.Instance;
            }
            if (SaveManager.IsDecoding || store == null || intake == null) return true;
            int id = intake.ReadTagInt(HopperHelper.LINK_INT);
            if (id == 0 || !outlets.TryGetValue(id, out var outlet)) return true;
            if (!Alive(outlet) || outlet.uniqueId != id || !HopperHelper.IsOutlet(outlet)
                || !GeneralHelper.IsItemOwned(outlet) || Trace(outlet) == null)
            {
                outlets.Remove(id);
                return true;
            }
            __result = outlet;
            return false;
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.FindOutlet))]
        internal static void Remember(GameItem __result)
        {
            if (!SaveManager.IsDecoding && Alive(__result) && __result.uniqueId != 0)
                outlets[__result.uniqueId] = __result;
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.Link))]
        internal static void Linked() => Changed();

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.Unlink))]
        internal static void Changed()
        {
            sources = null;
            nextRefresh = retryAt = 0;
        }

        [HarmonyPostfix, HarmonyPatch("AddColorRow")]
        internal static void AddLocation(CustomUIBuilder builder, GameItem hopper)
        {
            bool outlet = HopperHelper.IsOutlet(hopper);
            if (outlet)
            {
                displayedOutlet = hopper;
                sources = null;
                builder.BeginScroll(100f);
            }
            builder.AddLabel(outlet ? "进料口：未连接" : "出料口：未连接", LocationId);
            if (builder.Last?.text != null) builder.Last.text.enableWordWrapping = true;
            if (outlet) builder.End();
            nextRefresh = retryAt = 0;
        }

        // OpenOutletWindow passes only the unnamed transfer button to this helper.
        [HarmonyPostfix, HarmonyPatch("SizeButtonsToCloseButton")]
        internal static void CaptureTransferButton(CustomUIWindow window, List<CustomUIElement> buttons)
        {
            if (window?.id != HopperHelper.OUTLET_ID || buttons?.Count != 1 || buttons[0] == null) return;
            buttons[0].id = TransferId;
            window.RegisterElement(buttons[0]);
        }

        // Reuse the reverse lookup already performed by OpenOutletWindow.
        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.FindIntakesOf))]
        internal static void RememberSources(GameItem outlet, List<GameItem> __result, GameItem ___openOutlet)
        {
            if (outlet == null || outlet != ___openOutlet || __result == null) return;
            displayedOutlet = outlet;
            sources = __result.ToList();
            nextSourceScan = Time.unscaledTime + 3f;
        }

        private static void UpdateText(CustomUIElement label, string text)
        {
            if (label != null && label.GetText() != text) label.SetText(text);
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.HandleInput))]
        internal static void Refresh(GameItem ___openItem, GameItem ___openOutlet)
        {
            if (___openOutlet == null)
            {
                sources = null;
                displayedOutlet = null;
            }
            if (___openItem == null && ___openOutlet == null) return;
            var ui = CustomUIManager.Instance;
            if (ui == null || SaveManager.IsDecoding || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.5f;
            if (Alive(___openItem))
            {
                var label = ui.GetWindow(HopperHelper.INTAKE_ID)?.Get(LocationId);
                int id = ___openItem.ReadTagInt(HopperHelper.LINK_INT);
                if (label != null && (id == 0 || outlets.ContainsKey(id) || Time.unscaledTime >= retryAt))
                {
                    var peer = id == 0 ? null : HopperHelper.FindOutlet(___openItem);
                    if (peer == null) retryAt = Time.unscaledTime + 3f;
                    string text = "出料口：" + (id == 0 ? "未连接" :
                        peer == null ? "暂未找到" : Location(peer));
                    if (label.GetText() != text)
                    {
                        label.SetText(text);
                        refreshLink?.Invoke(null, null);
                    }
                }
            }
            if (Alive(___openOutlet))
            {
                var window = ui.GetWindow(HopperHelper.OUTLET_ID);
                if (window == null || !window.IsAlive) return;
                var label = window.Get(LocationId);
                // Moving a linked container across inventory roots does not fire Link or Unlink.
                if (sources == null || displayedOutlet != ___openOutlet || Time.unscaledTime >= nextSourceScan)
                    HopperHelper.FindIntakesOf(___openOutlet);
                var lines = sources?.Where(i => Alive(i) && GeneralHelper.IsItemOwned(i)
                    && i.ReadTagInt(HopperHelper.LINK_INT) == ___openOutlet.uniqueId)
                    .Select(i => "进料口：" + Location(i)).ToList();
                bool connected = lines != null && lines.Count > 0;
                UpdateText(label, connected ? string.Join("\n", lines) : "进料口：未连接");
                var transferButton = window.Get(TransferId);
                if (transferButton != null && transferButton.IsAlive && transferButton.button != null
                    && transferButton.button.interactable != connected)
                    transferButton.SetInteractable(connected);
            }
        }
    }

    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.DecodeNodes))]
    internal static class ClearLocationsOnLoad
    {
        [HarmonyPrefix]
        internal static void BeforeDecode() => HopperLocations.Reset();
    }
}
