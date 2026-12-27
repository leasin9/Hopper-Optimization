using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HopperOptimization
{
    internal sealed class PeerHighlightGraphic : MaskableGraphic
    {
        internal float thickness = 2.5f;
        internal float fillAlpha = 0.14f;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 0f || r.height <= 0f) return;

            float t = Mathf.Min(thickness, Mathf.Min(r.width, r.height) * 0.5f);
            Color c = color;
            Color32 borderCol = c;
            Color32 fillCol = new Color(c.r, c.g, c.b, c.a * fillAlpha);

            if (fillAlpha > 0f && r.width > t * 2f && r.height > t * 2f)
                AddQuad(vh, r.xMin + t, r.yMin + t, r.xMax - t, r.yMax - t, fillCol);

            AddQuad(vh, r.xMin, r.yMax - t, r.xMax, r.yMax, borderCol);
            AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMin + t, borderCol);
            AddQuad(vh, r.xMin, r.yMin + t, r.xMin + t, r.yMax - t, borderCol);
            AddQuad(vh, r.xMax - t, r.yMin + t, r.xMax, r.yMax - t, borderCol);
        }

        private static void AddQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color32 col)
        {
            if (x1 <= x0 || y1 <= y0) return;
            int i = vh.currentVertCount;
            vh.AddVert(new Vector3(x0, y0, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(x0, y1, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(x1, y1, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(x1, y0, 0f), col, Vector2.zero);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }
    }

    [HarmonyPatch(typeof(HopperHelper))]
    internal static class HopperLocations
    {
        private const string LinksTag = "HOPPER_OPTIMIZATION_LINKS_STRING";
        private const string OutletsBoxId = "hopper_optimization_outlets_box";
        private const string OverlayNodeName = "HopperOpt_PeerHighlight";

        private static readonly Color DirectColor = new Color(0.20f, 0.96f, 1.00f, 1.00f);
        private static readonly Color ContainerColor = new Color(1.00f, 0.77f, 0.22f, 1.00f);

        private sealed class OverlayEntry
        {
            internal GameObject Root;
            internal PeerHighlightGraphic Graphic;
            internal Color BaseColor;
        }

        private static readonly Dictionary<RectTransform, OverlayEntry> activeOverlays =
            new Dictionary<RectTransform, OverlayEntry>();

        private static int cachedFrame = -1;
        private static readonly Dictionary<int, GameItem> frameOutlets = new Dictionary<int, GameItem>();
        private static readonly List<GameItem> frameIntakes = new List<GameItem>();

        private static RectTransform intakeOutletsHost;
        private static GameObject intakeOutletsBox;
        private static string lastIntakeSignature;
        private static float nextRefresh;

        private static readonly System.Reflection.MethodInfo refreshLink =
            AccessTools.Method(typeof(HopperHelper), "RefreshLink");
        private static readonly System.Reflection.MethodInfo fitWindowHeight =
            AccessTools.Method(typeof(HopperHelper), "FitWindowHeight", new System.Type[0]);

        private static void InvalidateFrameIndex()
        {
            cachedFrame = -1;
            frameOutlets.Clear();
            frameIntakes.Clear();
        }

        private static bool EnsureFrameIndex()
        {
            if (SaveManager.IsDecoding || PlayerStore.Instance == null || EmporiumEntry.Instance == null)
                return false;
            int frame = Time.frameCount;
            if (cachedFrame == frame) return true;

            cachedFrame = frame;
            frameOutlets.Clear();
            frameIntakes.Clear();
            foreach (GameItem item in PlayerStore.Instance.FindAllItem())
            {
                if (!Alive(item) || !GeneralHelper.IsItemOwned(item)) continue;
                if (HopperHelper.IsOutlet(item) && item.uniqueId != 0)
                    frameOutlets[item.uniqueId] = item;
                else if (HopperHelper.IsIntake(item))
                    frameIntakes.Add(item);
            }
            return true;
        }

        [HarmonyPostfix, HarmonyPatch("ResetForNewScene")]
        internal static void Reset()
        {
            ClearHighlights();
            InvalidateFrameIndex();
            intakeOutletsHost = null;
            intakeOutletsBox = null;
            lastIntakeSignature = null;
            nextRefresh = 0;
        }

        internal static bool Alive(GameItem item) =>
            item != null && !(item is GameItemElement element && element.IsDestroyed());

        internal static List<int> GetOutletIds(GameItem intake)
        {
            if (intake == null) return new List<int>();
            return TransferRules.ParseLinks(
                intake.ReadTagString(LinksTag),
                intake.ReadTagInt(HopperHelper.LINK_INT));
        }

        internal static void SetOutletIds(GameItem intake, IEnumerable<int> ids)
        {
            if (intake == null) return;
            string formatted = TransferRules.FormatLinks(ids);
            var clean = TransferRules.ParseLinks(formatted);
            int primary = clean.Count > 0 ? clean[0] : 0;
            intake.ModifyTag(LinksTag, state => state.Enable().SetString(formatted));
            intake.ModifyTag(HopperHelper.LINK_INT, state => state.Enable().SetInt(primary));
        }

        private static Dictionary<int, GameItem> FindOutletMap(List<int> ids)
        {
            var resolved = new Dictionary<int, GameItem>();
            if (ids == null || ids.Count == 0 || !EnsureFrameIndex())
                return resolved;
            foreach (int id in ids)
            {
                if (frameOutlets.TryGetValue(id, out var outlet)
                    && Alive(outlet) && HopperHelper.IsOutlet(outlet) && GeneralHelper.IsItemOwned(outlet))
                {
                    resolved[id] = outlet;
                }
            }
            return resolved;
        }

        internal static List<GameItem> FindOutlets(GameItem intake)
        {
            var list = new List<GameItem>();
            var ids = GetOutletIds(intake);
            if (ids.Count == 0) return list;
            var map = FindOutletMap(ids);
            foreach (int id in ids)
            {
                if (map.TryGetValue(id, out var outlet))
                    list.Add(outlet);
            }
            return list;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(HopperHelper.FindOutlet))]
        internal static bool LookupFirstOutlet(GameItem intake, ref GameItem __result)
        {
            if (SaveManager.IsDecoding || intake == null) return true;
            var found = FindOutlets(intake);
            __result = found.Count > 0 ? found[0] : null;
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(HopperHelper.FindIntakesOf))]
        internal static bool FindAllIntakes(GameItem outlet, ref List<GameItem> __result)
        {
            var list = new List<GameItem>();
            if (outlet == null || outlet.uniqueId == 0 || !EnsureFrameIndex())
            {
                __result = list;
                return false;
            }
            int targetId = outlet.uniqueId;
            foreach (GameItem item in frameIntakes)
            {
                if (Alive(item) && HopperHelper.IsIntake(item) && GeneralHelper.IsItemOwned(item)
                    && TransferRules.ContainsLink(
                        item.ReadTagString(LinksTag),
                        item.ReadTagInt(HopperHelper.LINK_INT),
                        targetId))
                {
                    list.Add(item);
                }
            }
            __result = list;
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(nameof(HopperHelper.Link))]
        internal static bool LinkAppend(GameItem intake, GameItem outlet)
        {
            if (!HopperHelper.CanLink(intake, outlet)) return false;
            int id = outlet.GetUniqueID();
            var next = TransferRules.AddLink(GetOutletIds(intake), id);
            SetOutletIds(intake, next);
            Changed();
            return false;
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.Unlink))]
        internal static void UnlinkAll(GameItem intake)
        {
            if (intake != null)
                intake.ModifyTag(LinksTag, state => state.Enable().SetString(""));
            Changed();
        }

        internal static void Changed()
        {
            InvalidateFrameIndex();
            lastIntakeSignature = null;
            nextRefresh = 0;
        }

        private static void PlayClick() =>
            AudioManager.Instance?.Play("interface_click");

        private static void StyleCompactButton(CustomUIElement btn, string tooltip)
        {
            if (btn?.root == null) return;
            var group = btn.root.GetComponent<HorizontalLayoutGroup>();
            if (group != null) group.padding = new RectOffset(0, 0, 0, 0);
            btn.SetPreferredSize(26f, 26f);
            btn.SetFixedWidth(26f);
            btn.SetTooltip(tooltip);
        }

        private static void MoveOutlet(GameItem intake, int index, int delta)
        {
            PlayClick();
            var next = TransferRules.MoveLink(GetOutletIds(intake), index, delta);
            SetOutletIds(intake, next);
            Changed();
            refreshLink?.Invoke(null, null);
        }

        private static void UnlinkSingle(GameItem intake, int outletId)
        {
            PlayClick();
            var next = TransferRules.RemoveLink(GetOutletIds(intake), outletId);
            SetOutletIds(intake, next);
            Changed();
            refreshLink?.Invoke(null, null);
        }

        [HarmonyPostfix, HarmonyPriority(Priority.High), HarmonyPatch("AddColorRow")]
        internal static void AddMultiOutletPanel(CustomUIBuilder builder, GameItem hopper)
        {
            if (HopperHelper.IsIntake(hopper))
            {
                builder.BeginScroll(84f);
                intakeOutletsHost = builder.CurrentContainer;
                var scroll = intakeOutletsHost != null
                    ? intakeOutletsHost.GetComponentInParent<ScrollRect>(includeInactive: true)
                    : null;
                intakeOutletsBox = scroll != null ? scroll.gameObject : null;
                if (intakeOutletsBox != null)
                {
                    builder.Handle.RegisterElement(CustomUIElement.Bind(intakeOutletsBox, OutletsBoxId));
                    intakeOutletsBox.SetActive(GetOutletIds(hopper).Count > 1);
                }
                builder.End();
                lastIntakeSignature = null;
            }
            nextRefresh = 0;
        }

        [HarmonyPostfix, HarmonyPatch("RefreshLink")]
        internal static void RefreshIntakeTitle(GameItem ___openItem)
        {
            var window = CustomUIManager.Instance?.GetWindow(HopperHelper.INTAKE_ID);
            if (window == null || !window.IsAlive || ___openItem == null) return;
            var ids = GetOutletIds(___openItem);
            if (ids.Count == 0) return;

            window.Get("unlink")?.SetInteractable(true);
            if (ids.Count > 1)
            {
                var map = FindOutletMap(ids);
                string status = map.Count == ids.Count
                    ? $"已连接 {ids.Count} 个出料口"
                    : $"已连接 {map.Count}/{ids.Count} 个出料口";
                string title = GeneralHelper.HasCustomName(___openItem)
                    ? $"{___openItem.GetDisplayName(preferCustomName: true)} ({___openItem.name})"
                    : ___openItem.name;
                window.SetTitle(title + " · " + RichTextBuilder.Color(status, RenderHandler.ColorPalette.LightCyan));
            }
        }

        [HarmonyPostfix, HarmonyPatch("ResetWindowState")]
        internal static void OnIntakeWindowClosed()
        {
            intakeOutletsHost = null;
            intakeOutletsBox = null;
            lastIntakeSignature = null;
            nextRefresh = 0;
        }

        private static void RebuildIntakeOutlets(CustomUIManager ui, CustomUIWindow window, GameItem intake,
            List<(int id, string text)> entries)
        {
            bool show = entries.Count > 1;
            if (intakeOutletsBox != null && intakeOutletsBox.activeSelf != show)
            {
                intakeOutletsBox.SetActive(show);
                fitWindowHeight?.Invoke(null, null);
            }
            if (!show || intakeOutletsHost == null) return;

            CustomUIBuilder.ClearContainer(intakeOutletsHost);
            var builder = new CustomUIBuilder(ui, window, intakeOutletsHost);
            for (int i = 0; i < entries.Count; i++)
            {
                int index = i;
                int outletId = entries[i].id;
                string caption = entries[i].text;

                builder.BeginRow(4f, TextAnchor.MiddleLeft);

                builder.AddLabel(caption).WithTooltip(caption);
                var textEl = builder.Last;
                if (textEl?.text != null)
                {
                    textEl.text.enableWordWrapping = false;
                    textEl.text.overflowMode = TextOverflowModes.Ellipsis;
                }

                builder.AddFlexibleSpace();

                builder.AddButton("↑", () => MoveOutlet(intake, index, -1));
                StyleCompactButton(builder.Last, "上移（提高顺序优先级）");
                builder.Last?.SetInteractable(index > 0);

                builder.AddButton("↓", () => MoveOutlet(intake, index, 1));
                StyleCompactButton(builder.Last, "下移（降低顺序优先级）");
                builder.Last?.SetInteractable(index < entries.Count - 1);

                builder.AddCloseButton(() => UnlinkSingle(intake, outletId))
                    .WithTooltip("断开此出料口");
                builder.Last?.SetPreferredSize(26f, 26f);
                builder.Last?.SetFixedWidth(26f);

                builder.End();
            }

            CustomUIBuilder.RebuildLayout(intakeOutletsHost);
        }

        private static RectTransform AnchorOf(GameItemElement element)
        {
            if (element == null || element.IsDestroyed()) return null;
            if (element.rotator != null && element.rotator.rectTransform != null)
                return element.rotator.rectTransform;
            return element.rectTransform;
        }

        private static MachineryTabs FindTabs(MachineryPanelRow row)
        {
            var storagePanel = row.GetPanel("storage");
            if (storagePanel?.content is MachineryTabs storageTabs)
                return storageTabs;
            var panels = row.Panels;
            if (panels == null) return null;
            for (int i = 0; i < panels.Count; i++)
            {
                if (panels[i]?.content is MachineryTabs tabs)
                    return tabs;
            }
            return null;
        }

        private static List<RectTransform> FindTabPlates(MachineryTabs tabs, int count)
        {
            var result = new List<RectTransform>();
            if (tabs == null || count <= 0 || tabs.rectTransform == null) return result;
            Transform root = tabs.rectTransform;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child == null) continue;
                var plates = new List<RectTransform>();
                for (int j = 0; j < child.childCount; j++)
                {
                    Transform leaf = child.GetChild(j);
                    if (leaf == null) continue;
                    bool isPlate = true;
                    for (int k = 0; k < leaf.childCount; k++)
                    {
                        var sub = leaf.GetChild(k);
                        if (sub != null && sub.GetComponent<TreeNodeRender>() != null)
                        {
                            isPlate = false;
                            break;
                        }
                    }
                    if (!isPlate) continue;
                    var render = leaf.GetComponent<TreeNodeRender>();
                    if (render != null && render.eventHandler != null && leaf is RectTransform rt)
                        plates.Add(rt);
                }
                if (plates.Count == count) return plates;
            }
            return result;
        }

        private static void CollectPeerTargets(GameItem peer, Dictionary<RectTransform, (Color color, float thickness, float fillAlpha)> desired)
        {
            if (!Alive(peer)) return;
            if (peer is GameItemElement peerElem)
            {
                var anchor = AnchorOf(peerElem);
                if (anchor != null)
                    desired[anchor] = (DirectColor, 2.5f, 0.16f);
            }

            // Highlight ancestor containers (and active multi-tab headers) so peers inside closed boxes/tabs are easy to locate.
            var inv = peer.parentInventory;
            for (int depth = 0; inv != null && depth < 32; depth++)
            {
                var container = inv.GetParentItem();
                if (!Alive(container)) break;

                if (container is GameItemElement containerElem)
                {
                    var anchor = AnchorOf(containerElem);
                    if (anchor != null && !desired.ContainsKey(anchor))
                        desired[anchor] = (ContainerColor, 2.5f, 0.10f);
                }

                if (container.contentWindow != null && container.contentWindow.IsVisible()
                    && container.contentWindow.childElement is MachineryPanelRow row)
                {
                    var tabs = FindTabs(row);
                    if (tabs != null && tabs.count > 0)
                    {
                        var plates = FindTabPlates(tabs, tabs.count);
                        if (plates.Count == tabs.count)
                        {
                            for (int t = 0; t < tabs.count; t++)
                            {
                                var pageStorage = MachineryContainerUtils.Collect(tabs.GetPage(t));
                                if (pageStorage.Contains(inv))
                                {
                                    var plate = plates[t];
                                    if (plate != null && !desired.ContainsKey(plate))
                                        desired[plate] = (ContainerColor, 2f, 0.14f);
                                    break;
                                }
                            }
                        }
                    }
                }

                inv = container.parentInventory;
            }
        }

        private static void SyncHighlights(Dictionary<RectTransform, (Color color, float thickness, float fillAlpha)> desired)
        {
            if (desired.Count == 0)
            {
                ClearHighlights();
                return;
            }

            List<RectTransform> toRemove = null;
            foreach (var kv in activeOverlays)
            {
                if (kv.Key == null || kv.Value.Root == null || kv.Value.Graphic == null || !desired.ContainsKey(kv.Key))
                {
                    if (toRemove == null) toRemove = new List<RectTransform>();
                    toRemove.Add(kv.Key);
                }
            }
            if (toRemove != null)
            {
                foreach (var key in toRemove)
                {
                    if (activeOverlays.TryGetValue(key, out var entry) && entry.Root != null)
                        Object.Destroy(entry.Root);
                    activeOverlays.Remove(key);
                }
            }

            foreach (var kv in desired)
            {
                var anchor = kv.Key;
                var spec = kv.Value;
                if (anchor == null) continue;

                if (!activeOverlays.TryGetValue(anchor, out var entry) || entry.Root == null || entry.Graphic == null)
                {
                    var go = new GameObject(OverlayNodeName, typeof(RectTransform));
                    go.transform.SetParent(anchor, worldPositionStays: false);
                    var rt = go.transform as RectTransform;
                    rt.anchorMin = Vector2.zero;
                    rt.anchorMax = Vector2.one;
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.offsetMin = Vector2.zero;
                    rt.offsetMax = Vector2.zero;
                    rt.localRotation = Quaternion.identity;
                    rt.localScale = Vector3.one;

                    var graphic = go.AddComponent<PeerHighlightGraphic>();
                    graphic.raycastTarget = false;
                    graphic.color = spec.color;
                    entry = new OverlayEntry { Root = go, Graphic = graphic, BaseColor = spec.color };
                    activeOverlays[anchor] = entry;
                }

                if (entry.BaseColor != spec.color)
                {
                    entry.BaseColor = spec.color;
                    entry.Graphic.color = spec.color;
                }
                if (!Mathf.Approximately(entry.Graphic.thickness, spec.thickness)
                    || !Mathf.Approximately(entry.Graphic.fillAlpha, spec.fillAlpha))
                {
                    entry.Graphic.thickness = spec.thickness;
                    entry.Graphic.fillAlpha = spec.fillAlpha;
                    entry.Graphic.SetVerticesDirty();
                }
                if (entry.Root.transform.GetSiblingIndex() != anchor.childCount - 1)
                    entry.Root.transform.SetAsLastSibling();
            }
        }

        private static void PulseHighlights()
        {
            if (activeOverlays.Count == 0) return;
            float pulse = 0.65f + 0.35f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5f));
            foreach (var kv in activeOverlays)
            {
                var g = kv.Value.Graphic;
                if (g == null) continue;
                var cr = g.canvasRenderer;
                if (cr != null) cr.SetAlpha(pulse);
            }
        }

        internal static void ClearHighlights()
        {
            if (activeOverlays.Count == 0) return;
            foreach (var kv in activeOverlays)
            {
                if (kv.Value.Root != null)
                    Object.Destroy(kv.Value.Root);
            }
            activeOverlays.Clear();
        }

        [HarmonyPostfix, HarmonyPatch(nameof(HopperHelper.HandleInput))]
        internal static void Refresh(GameItem ___openItem, GameItem ___openOutlet)
        {
            if (___openItem == null)
            {
                intakeOutletsHost = null;
                intakeOutletsBox = null;
                lastIntakeSignature = null;
            }

            if (___openItem == null && ___openOutlet == null)
            {
                ClearHighlights();
                return;
            }

            PulseHighlights();

            var ui = CustomUIManager.Instance;
            if (ui == null || SaveManager.IsDecoding || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.5f;

            var desiredHighlights = new Dictionary<RectTransform, (Color color, float thickness, float fillAlpha)>();

            if (Alive(___openItem))
            {
                var window = ui.GetWindow(HopperHelper.INTAKE_ID);
                if (window != null && window.IsAlive)
                {
                    var ids = GetOutletIds(___openItem);
                    var map = FindOutletMap(ids);

                    var entries = new List<(int id, string text)>(ids.Count);
                    for (int i = 0; i < ids.Count; i++)
                    {
                        int id = ids[i];
                        if (map.TryGetValue(id, out var peer))
                        {
                            CollectPeerTargets(peer, desiredHighlights);
                            string label = peer.GetDisplayName(preferCustomName: true);
                            entries.Add((id, $"{i + 1}. {label}"));
                        }
                        else
                        {
                            entries.Add((id, $"{i + 1}. 暂未找到"));
                        }
                    }

                    string signature = entries.Count <= 1
                        ? "SINGLE"
                        : string.Join("\n", entries.Select(e => e.id + "|" + e.text));
                    if (signature != lastIntakeSignature)
                    {
                        lastIntakeSignature = signature;
                        RebuildIntakeOutlets(ui, window, ___openItem, entries);
                        refreshLink?.Invoke(null, null);
                    }
                }
            }

            if (Alive(___openOutlet))
            {
                var window = ui.GetWindow(HopperHelper.OUTLET_ID);
                if (window != null && window.IsAlive)
                {
                    foreach (var intake in HopperHelper.FindIntakesOf(___openOutlet))
                        CollectPeerTargets(intake, desiredHighlights);
                }
            }

            SyncHighlights(desiredHighlights);
            PulseHighlights();
        }
    }
}
