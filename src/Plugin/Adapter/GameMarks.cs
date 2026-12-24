using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Code.Actor;
using Assets.Code.Inn.Presentation;
using Assets.Code.UI;
using Assets.Code.UI.HeroSelect;
using Assets.Code.UI.Items;
using Assets.Code.UI.Screens;
using Assets.Code.UI.Story;
using Assets.Code.Unlock;
using Assets.Code.Utils;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>
    /// Names for things on the Shared Screen ("unit:12", "skill:hwm_wicked_slice", "opt:1"), the same names the phones use.
    /// Finds what the host's mouse rests on, and where a named thing is. Main thread only; nothing throws.
    /// </summary>
    internal static class GameMarks
    {
        private static readonly Dictionary<string, FieldInfo> s_fields = new Dictionary<string, FieldInfo>();
        private static readonly Dictionary<string, Component> s_found = new Dictionary<string, Component>();
        private static readonly Dictionary<string, float> s_retry = new Dictionary<string, float>();
        private static readonly List<RaycastResult> s_hits = new List<RaycastResult>();
        private static readonly Vector3[] s_corners = new Vector3[4];
        private static bool s_logged;

        private static object Field(object target, string name)
        {
            string key = target.GetType().FullName + "." + name;
            FieldInfo f;
            if (!s_fields.TryGetValue(key, out f))
            {
                for (Type t = target.GetType(); t != null && f == null; t = t.BaseType)
                    f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                s_fields[key] = f;
            }
            return f == null ? null : f.GetValue(target);
        }

        private static string NameOf(Component c)
        {
            if (c is CombatActorHitboxBhv)
            {
                var actor = Field(c, "m_CachedActorBhv") as ActorBhv;
                return actor == null ? null : "unit:" + actor.GetActorGuid();
            }
            if (c is SelectableSkillButton) return "skill:" + Field(c, "m_SkillId");
            if (c is UpgradeSkillButton) return "master:" + Field(c, "m_ActorGuid") + ":" + Field(c, "m_SkillId");
            if (c is BiomeChoiceBhv) return "opt:" + Field(c, "m_index");
            if (c is RoadIndicatorUIBhv) return "opt:" + Field(c, "m_intersectionOptionIndex");
            if (c is StoryChoiceButtonBhv story) return "opt:" + story.ActorGuid;
            if (c is HeroSelectActorUIBhv hero) return hero.ActorGuid == 0 ? null : "hero:" + hero.ActorGuid;
            if (c is StoreInventoryItemBhv item && ItemUtils.IsValid(item.Item)) return "sale:shop:" + item.ItemIndex + ":" + item.Item.GetItemDefinition().m_id;
            if (c is AltarProgressTrackBaseBhv) return Field(c, "m_unlockTrackDefinition") is UnlockTrackDefinition track ? "offer:track:" + track.m_Id : null;
            if (c is AltarItemRewardButtonBhv) return Field(c, "m_unlockTableIds") is List<string> tables && tables.Count > 0 ? "offer:table:" + tables[0] : null;
            return null;
        }

        private static Type[] TypesFor(string kind)
        {
            switch (kind)
            {
                case "unit": return new[] { typeof(CombatActorHitboxBhv) };
                case "skill": return new[] { typeof(SelectableSkillButton) };
                case "master": return new[] { typeof(UpgradeSkillButton) };
                case "opt": return new[] { typeof(BiomeChoiceBhv), typeof(RoadIndicatorUIBhv), typeof(StoryChoiceButtonBhv) };
                case "hero": return new[] { typeof(HeroSelectActorUIBhv) };
                case "sale": return new[] { typeof(StoreInventoryItemBhv) };
                case "offer": return new[] { typeof(AltarProgressTrackBaseBhv), typeof(AltarItemRewardButtonBhv) };
                default: return new Type[0];
            }
        }

        private static void Once(Exception e)
        {
            if (!s_logged) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][marks] failed (logged once): " + e.GetType().Name + " " + e.Message);
            s_logged = true;
        }

        /// <summary>What the host's mouse rests on; null = nothing with a name.</summary>
        public static string UnderMouse()
        {
            try { return UnderMouseCore(); }
            catch (Exception e) { Once(e); return null; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string UnderMouseCore()
        {
            EventSystem events = EventSystem.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (events == null || mouse == null || !Application.isFocused) return null;
            s_hits.Clear();
            events.RaycastAll(new PointerEventData(events) { position = mouse.position.ReadValue() }, s_hits);
            if (s_hits.Count == 0 || s_hits[0].gameObject == null) return null;
            for (Transform t = s_hits[0].gameObject.transform; t != null; t = t.parent) // only the thing on top counts
                foreach (MonoBehaviour b in t.GetComponents<MonoBehaviour>())
                {
                    string name = b == null ? null : NameOf(b);
                    if (name != null) return name;
                }
            return null;
        }

        /// <summary>Where the named thing is, in pixels from the top left. False when it is not on screen. Searches the scene at most once a second per name.</summary>
        public static bool TryFind(string name, out Rect rect)
        {
            rect = default(Rect);
            try
            {
                Component c;
                if (!s_found.TryGetValue(name, out c) || c == null || !c.gameObject.activeInHierarchy || NameOf(c) != name)
                {
                    float at;
                    if (s_retry.TryGetValue(name, out at) && Time.unscaledTime < at) return false;
                    if (s_found.Count > 60) { s_found.Clear(); s_retry.Clear(); }
                    s_retry[name] = Time.unscaledTime + 1f;
                    c = null;
                    foreach (Type type in TypesFor(name.Substring(0, name.IndexOf(':'))))
                        foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(type))
                            if (c == null && NameOf((Component)o) == name) c = (Component)o;
                    s_found[name] = c;
                    if (c == null) return false;
                }
                return c is StoryChoiceButtonBhv ? PlaceStory(c, out rect) : Place(c, out rect);
            }
            catch (Exception e) { Once(e); return false; }
        }

        /// <summary>A hero in a fight or at an encounter, in pixels from the top left. False on every screen where heroes do not stand.</summary>
        public static bool TryHero(uint id, out Rect rect)
        {
            if (TryFind("unit:" + id, out rect)) return true;
            Component c;
            string story = "opt:" + id;
            return TryFind(story, out rect) && s_found.TryGetValue(story, out c) && c is StoryChoiceButtonBhv; // "opt:1" can also be a road or a region
        }

        private static bool s_storyLogged;

        /// <summary>A hero at an encounter. The choice's own area lies below the picture, so the frame runs from the head (under the speech mark) to the health bar, as wide as that bar.</summary>
        private static bool PlaceStory(Component c, out Rect rect)
        {
            Rect pic, bars = default(Rect), bark = default(Rect);
            var portrait = Field(c, "m_heroPortrait") as Component;
            if (portrait == null || !Place(portrait, out pic)) return Place(c, out rect);
            var status = Field(c, "m_statusBars") as Component;
            var mark = Field(c, "m_barkIndicator") as GameObject;
            bool hasBars = status != null && Place(status, out bars), hasMark = mark != null && mark.activeInHierarchy && Place(mark.transform, out bark);
            float unit = Screen.height / 100f;
            bool fits = hasBars && bars.width > 8f * unit && bars.width < 30f * unit;
            float x0 = fits ? bars.x - unit : pic.center.x - 9f * unit, x1 = fits ? bars.xMax + unit : pic.center.x + 9f * unit;
            float y0 = hasMark && bark.yMax > pic.y && bark.yMax < pic.center.y ? bark.yMax : pic.y, y1 = fits && bars.yMax > pic.center.y ? bars.yMax + unit : pic.yMax;
            rect = Rect.MinMaxRect(x0, Mathf.Max(unit, y0), x1, Mathf.Min(Screen.height - unit, y1));
            if (!s_storyLogged) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][marks] encounter hero: screen " + Screen.width + "x" + Screen.height + ", portrait " + pic + ", bars " + bars + ", speech mark " + bark + " -> " + rect);
            s_storyLogged = true;
            return true;
        }

        private static readonly List<Rect> s_tips = new List<Rect>();
        private static int s_tipsFrame = -1;
        private static bool s_tipsLogged;

        /// <summary>
        /// The game's tooltips open right now, in pixels from the top left (once per frame). A tooltip that is open but
        /// cannot be placed counts as the whole screen, so nothing of ours is drawn over it. Empty = none open.
        /// From the game's tooltip canvas (TooltipCanvasUiBhv): its panels, each asked IsTooltipActive.
        /// </summary>
        public static List<Rect> Tooltips()
        {
            if (s_tipsFrame == Time.frameCount) return s_tips;
            s_tipsFrame = Time.frameCount;
            s_tips.Clear();
            try { ReadTooltips(); }
            catch (Exception e) { Once(e); }
            if (s_tips.Count > 0 && !s_tipsLogged)
            {
                s_tipsLogged = true;
                Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][marks] a game tooltip is open at " + s_tips[0] + ": player highlights touching it are left out while it shows (logged once)");
            }
            return s_tips;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadTooltips()
        {
            if (!Assets.Code.Utils.SingletonMonoBehaviour<Assets.Code.UI.Canvases.TooltipCanvasUiBhv>.HasInstance(false)) return;
            var canvas = Assets.Code.Utils.SingletonMonoBehaviour<Assets.Code.UI.Canvases.TooltipCanvasUiBhv>.Instance;
            if (canvas == null || !canvas.isActiveAndEnabled) return;
            var panels = Field(canvas, "m_tooltipInstanceDict") as System.Collections.IDictionary;
            if (panels == null) return;
            foreach (System.Collections.DictionaryEntry kv in panels)
            {
                var tip = kv.Key as Assets.Code.UI.Tooltips.TooltipUiBhv;
                var panel = kv.Value as GameObject;
                if (tip == null || panel == null || !panel.activeInHierarchy || !canvas.IsTooltipActive(tip)) continue;
                var group = panel.GetComponentInParent<CanvasGroup>();
                if (group != null && group.alpha < 0.05f) continue;
                Rect r;
                s_tips.Add(Place(panel.transform, out r) ? r : new Rect(0f, 0f, Screen.width, Screen.height));
            }
        }

        private static UnityEngine.UI.ScrollRect s_shelf;
        private static float s_shelfRetry;

        /// <summary>The list of goods in the shop that is open on the PC, in pixels from the top left. False = no shop on screen.</summary>
        public static bool TryShelf(out Rect rect)
        {
            rect = default(Rect);
            try
            {
                if (s_shelf == null || !s_shelf.isActiveAndEnabled)
                {
                    if (Time.unscaledTime < s_shelfRetry) return false;
                    s_shelfRetry = Time.unscaledTime + 0.25f;
                    Component shop = InputGuard.ShopGate.Store;
                    if (shop == null || !shop.gameObject.activeInHierarchy) shop = UnityEngine.Object.FindObjectOfType<InnStoreUiBhv>();
                    s_shelf = shop == null ? null : Field(shop, shop is StoreUiBhv ? "m_storeScroll" : "m_itemScrollRect") as UnityEngine.UI.ScrollRect;
                    if (s_shelf == null || !s_shelf.isActiveAndEnabled) return false;
                }
                return Place(s_shelf.viewport != null ? s_shelf.viewport : s_shelf.transform, out rect);
            }
            catch (Exception e) { Once(e); return false; }
        }

        /// <summary>The Altar's own Embark button; the game hides it while one of the areas is open.</summary>
        public static bool TryAltarEmbark(out Rect rect)
        {
            rect = default(Rect);
            try
            {
                AltarOfHopeUiBhv ui = Camp.GameCampApi.AltarUi();
                if (ui == null) return false;
                foreach (string name in new[] { "m_mouseEmbarkBtn", "m_embarkBtn" })
                {
                    var button = Field(ui, name) as GameObject;
                    if (button != null && button.activeInHierarchy && Place(button.transform, out rect)) return true;
                }
                return false;
            }
            catch (Exception e) { Once(e); return false; }
        }

        private static bool Place(Component c, out Rect rect)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            var area = c.transform as RectTransform;
            rect = default(Rect);
            if (area != null)
            {
                Canvas canvas = c.GetComponentInParent<Canvas>();
                Canvas root = canvas == null ? null : canvas.rootCanvas;
                Camera cam = root == null || root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera != null ? root.worldCamera : Camera.main;
                area.GetWorldCorners(s_corners);
                // A hero scrolled out of the Altar's list is still "on screen": no ring over whatever is drawn there.
                var list = c is AltarProgressTrackBaseBhv ? c.GetComponentInParent<UnityEngine.UI.ScrollRect>() : null;
                if (list != null && !RectTransformUtility.RectangleContainsScreenPoint(list.viewport != null ? list.viewport : (RectTransform)list.transform, RectTransformUtility.WorldToScreenPoint(cam, (s_corners[0] + s_corners[2]) / 2f), cam)) return false;
                foreach (Vector3 corner in s_corners) Grow(RectTransformUtility.WorldToScreenPoint(cam, corner), ref x0, ref y0, ref x1, ref y1);
            }
            else
            {
                var solid = c.GetComponentInChildren<Collider>();
                if (solid == null || Camera.main == null) return false;
                Bounds b = solid.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = Camera.main.WorldToScreenPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
                    if (p.z <= 0f) return false;
                    Grow(p, ref x0, ref y0, ref x1, ref y1);
                }
            }
            rect = Rect.MinMaxRect(x0, Screen.height - y1, x1, Screen.height - y0);
            return rect.width > 4f && rect.height > 4f && rect.width < Screen.width * 0.8f && rect.Overlaps(new Rect(0f, 0f, Screen.width, Screen.height));
        }

        private static void Grow(Vector2 p, ref float x0, ref float y0, ref float x1, ref float y1)
        {
            x0 = Mathf.Min(x0, p.x);
            x1 = Mathf.Max(x1, p.x);
            y0 = Mathf.Min(y0, p.y);
            y1 = Mathf.Max(y1, p.y);
        }
    }
}
