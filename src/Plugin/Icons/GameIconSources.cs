using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Code.Actor;
using Assets.Code.Combat;
using Assets.Code.Item;
using Assets.Code.Library;
using Assets.Code.UI;
using Assets.Code.UI.DataContext;
using Assets.Code.UI.Items;
using Assets.Code.Utils;
using UnityEngine;
using UnityEngine.UI;

namespace Dd2CouchCoopPlus.Plugin.Icons
{
    /// <summary>
    /// Every game type the icon feature touches lives in this file. Unity main thread only.
    /// Each lookup is its own non-inlined method, so a member that a game update removed breaks
    /// only that one route (the caller catches the load error) and never the plugin.
    ///
    /// Members were chosen from signatures and from which game methods reference them
    /// (see docs/experiments/s14-icons.md); none of it has run in the game yet.
    /// </summary>
    internal static class GameIconSources
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private const int MaxParentDepth = 6;

        // Reflection: private serialized fields only, looked up once, always null-checked.
        private static readonly Lazy<FieldInfo> s_skillImage = Field(() => typeof(SelectableSkillButton), "m_SkillImage");
        private static readonly Lazy<FieldInfo> s_buttonResource = Field(() => typeof(SkillButtonBhv), "m_skillResource");
        private static readonly Lazy<FieldInfo> s_turnOrderActor = Field(() => typeof(TurnOrderPortrait), "m_CombatActorBhv");
        private static readonly Lazy<FieldInfo> s_portraitImage = Field(() => typeof(UiDisplayActorPortraitBhv), "m_Image");

        private static readonly ResourceActor.PortraitIconType[] HeroPortraitOrder =
        {
            // In-game finding (2026-12-06): CombatBar is a wide strip, not a face. Square kinds first.
            ResourceActor.PortraitIconType.TurnOrder, ResourceActor.PortraitIconType.Color,
            ResourceActor.PortraitIconType.BlackAndWhite, ResourceActor.PortraitIconType.CombatBar
        };
        private static readonly ResourceActor.PortraitIconType[] EnemyPortraitOrder =
        {
            ResourceActor.PortraitIconType.TurnOrder, ResourceActor.PortraitIconType.CombatBar,
            ResourceActor.PortraitIconType.Color, ResourceActor.PortraitIconType.BlackAndWhite
        };

        private static Lazy<FieldInfo> Field(Func<Type> type, string name)
        {
            return new Lazy<FieldInfo>(() =>
            {
                try { return type().GetField(name, Private); } catch { return null; }
            });
        }

        /// <summary>Scene lookups shared by every key handled in one frame. Each list is found at most once.</summary>
        internal sealed class Scene
        {
            private CombatActorBhv[] _actors;
            private SkillButtonBhv[] _buttons;
            private TurnOrderPortrait[] _portraits;
            private InventoryItemBhv[] _items;

            public CombatActorBhv[] Actors { get { return _actors ?? (_actors = UnityEngine.Object.FindObjectsOfType<CombatActorBhv>() ?? new CombatActorBhv[0]); } }
            public SkillButtonBhv[] Buttons { get { return _buttons ?? (_buttons = UnityEngine.Object.FindObjectsOfType<SkillButtonBhv>() ?? new SkillButtonBhv[0]); } }
            public TurnOrderPortrait[] Portraits { get { return _portraits ?? (_portraits = UnityEngine.Object.FindObjectsOfType<TurnOrderPortrait>() ?? new TurnOrderPortrait[0]); } }

            /// <summary>Item slots currently on screen (bag, character sheet, loot, shop).</summary>
            public InventoryItemBhv[] Items { get { return _items ?? (_items = UnityEngine.Object.FindObjectsOfType<InventoryItemBhv>() ?? new InventoryItemBhv[0]); } }

            public CombatActorBhv ActorBhv(uint guid)
            {
                var all = Actors;
                for (int i = 0; i < all.Length; i++)
                    if (all[i] != null && all[i].GetActorGuid() == guid) return all[i];
                return null;
            }
        }

        // ================================================================ skills

        /// <summary>
        /// Data route, no loading: the fight's own actor object -> its art resource -> the skill
        /// resources listed on it -> ResourceSkillBase.m_SkillSprite.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite SkillFromActorResource(Scene scene, uint actorGuid, string skillId, out string note)
        {
            note = null;
            CombatActorBhv bhv = scene.ActorBhv(actorGuid);
            if (bhv == null) { note = "no CombatActorBhv for actor " + actorGuid; return null; }
            ResourceActor res = bhv.CurrentResource;
            if (res == null) { note = "CombatActorBhv.CurrentResource is null"; return null; }
            int seen = 0;
            for (int depth = 0; res != null && depth < MaxParentDepth; depth++, res = res.m_ParentClass)
            {
                ResourceSkillBase skill = FindSkill(res.m_StartingCombatSkills, skillId, ref seen) ?? FindSkill(res.m_AdditionalCombatSkills, skillId, ref seen);
                if (skill == null) continue;
                Sprite sprite = skill.m_SkillSprite;
                note = "resource '" + skill.name + "' on actor resource '" + res.name + "'" + (sprite == null ? " has no m_SkillSprite" : "");
                return sprite;
            }
            note = "skill not among the " + seen + " skill resources listed on the actor resource";
            return null;
        }

        private static ResourceSkillBase FindSkill(List<ResourceSkillBase> list, string skillId, ref int seen)
        {
            for (int i = 0; list != null && i < list.Count; i++)
            {
                ResourceSkillBase s = list[i];
                if (s == null) continue;
                seen++;
                if (s.GetSkillId() == skillId || s.GetSelectSkillId() == skillId ||
                    string.Equals(s.name, skillId, StringComparison.OrdinalIgnoreCase)) return s;
            }
            return null;
        }

        /// <summary>
        /// UI route: the skill-bar button on screen for this skill -> its icon Image (private field
        /// m_SkillImage on SelectableSkillButton), else the skill resource the button was filled from.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite SkillFromButton(Scene scene, uint actorGuid, string skillId, out string note)
        {
            note = null;
            var buttons = scene.Buttons;
            int matches = 0;
            for (int i = 0; i < buttons.Length; i++)
            {
                SkillButtonBhv b = buttons[i];
                if (b == null || b.SkillId != skillId) continue;
                if (actorGuid != 0 && b.ActorGuid != actorGuid) continue;
                matches++;

                var selectable = b as SelectableSkillButton;
                FieldInfo imageField = s_skillImage.Value;
                if (selectable != null && imageField != null)
                {
                    var image = imageField.GetValue(selectable) as Image;
                    Sprite shown = image == null ? null : image.overrideSprite; // falls back to .sprite inside Unity
                    if (shown != null) { note = "Image '" + image.name + "' on " + b.GetType().Name + " '" + b.name + "'"; return shown; }
                }
                FieldInfo resField = s_buttonResource.Value;
                var res = resField == null ? null : resField.GetValue(b) as ResourceSkillBase;
                if (res != null && res.m_SkillSprite != null)
                {
                    note = "skill resource '" + res.name + "' held by " + b.GetType().Name + " '" + b.name + "'";
                    return res.m_SkillSprite;
                }
            }
            note = matches == 0
                ? "no active skill button shows this skill (" + buttons.Length + " buttons on screen)"
                : matches + " button(s) show this skill but none had a sprite" +
                  (s_skillImage.Value == null ? " (field m_SkillImage not found)" : "") + (s_buttonResource.Value == null ? " (field m_skillResource not found)" : "");
            return null;
        }

        /// <summary>
        /// Data route through the game's skill database, the call the skill bar itself makes.
        /// Side effects to know about: the game counts a reference for the asset, and if the asset
        /// were not loaded yet this call would wait for it. Used last, and only for skills the
        /// game is already showing.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite SkillFromDatabase(string skillId, out string note)
        {
            note = null;
            if (!Singleton<ResourceDatabaseSkills>.HasInstance()) { note = "skill database not ready"; return null; }
            ResourceSkillBase res = Singleton<ResourceDatabaseSkills>.Instance.GetResource(skillId);
            if (res == null) { note = "skill database has no resource for this id"; return null; }
            note = "resource '" + res.name + "' from ResourceDatabaseSkills" + (res.m_SkillSprite == null ? " has no m_SkillSprite" : "");
            return res.m_SkillSprite;
        }

        // ================================================================ items

        /// <summary>
        /// UI route, no loading: an item slot on screen that shows this item -> the game's own
        /// InventoryItemBhv.ItemImage for that slot. Only finds items whose slot is on screen right now.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite ItemFromInventoryUi(Scene scene, string itemId, out string note)
        {
            note = null;
            var slots = scene.Items;
            int matches = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                InventoryItemBhv b = slots[i];
                if (b == null) continue;
                IReadOnlyItemInstance item = b.Item;
                ItemDefinition def = item == null ? null : item.GetItemDefinition();
                if (def == null || def.m_id != itemId) continue;
                matches++;
                Image image = null;
                try { image = b.ItemImage; } catch { } // the game's own "this slot's item picture"; not there until the icon has spawned
                Sprite s = image == null ? null : image.overrideSprite; // falls back to .sprite inside Unity
                if (s != null) { note = "Image '" + image.name + "' (InventoryItemBhv.ItemImage) of " + b.GetType().Name + " '" + b.name + "'"; return s; }
            }
            note = matches == 0
                ? "no item slot on screen shows this item (" + slots.Length + " slots on screen)"
                : matches + " slot(s) show this item but none had a picture yet";
            return null;
        }

        /// <summary>
        /// Data route: the game's item list -> the icon prefab the game has ALREADY loaded for this item
        /// (InventoryUiUtils.IsItemIconLoaded / GetItemIconPrefab, the calls the item slots themselves make)
        /// -> the largest picture inside. Never starts a load of the prefab; it does ask the item resource
        /// database for the item's resource entry, as the game's slots do.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite ItemFromLoadedPrefab(string itemId, out string note)
        {
            note = null;
            if (!SingletonMonoBehaviour<Library<string, ItemDefinition>>.HasInstance(false)) { note = "item list not ready"; return null; }
            ItemDefinition def;
            if (!SingletonMonoBehaviour<Library<string, ItemDefinition>>.Instance.TryGetLibraryElement(itemId, out def) || def == null)
            {
                note = "the game's item list has no such id";
                return null;
            }
            GameObject prefab;
            if (InventoryUiUtils.IsItemIconLoaded(def)) prefab = InventoryUiUtils.GetItemIconPrefab(def);
            else if (!s_icons.TryGetValue(itemId, out prefab) || prefab == null) { note = LoadIcon(itemId); return null; }
            if (prefab == null) { note = "icon prefab reported loaded but came back empty"; return null; }
            string which;
            Sprite s = LargestSprite(prefab, out which);
            note = s == null ? "icon prefab '" + prefab.name + "' holds no picture" : which + " in icon prefab '" + prefab.name + "'";
            return s;
        }

        private static readonly Dictionary<string, GameObject> s_icons = new Dictionary<string, GameObject>();
        private static readonly HashSet<string> s_loading = new HashSet<string>();

        /// <summary>A shop or the Altar names items the game has not drawn yet: load the picture in the background, with the game's own loader.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string LoadIcon(string itemId)
        {
            if (!s_loading.Add(itemId)) return LoadingNote;
            Assets.Code.Item.ResourceItem res = Singleton<Assets.Code.Item.ResourceDatabaseItem>.HasInstance() ? Singleton<Assets.Code.Item.ResourceDatabaseItem>.Instance.GetResource(itemId) : null;
            if (res == null || res.m_iconPrefab == null || Loader == null) return "the game has no icon prefab for this item";
            Loader.StartCoroutine(AddressableUtils.SafeLoad(res.m_iconPrefab, (ok, prefab) => { if (ok && prefab != null) s_icons[itemId] = prefab; }));
            return LoadingNote;
        }

        /// <summary>What <see cref="ItemFromLoadedPrefab"/> says while the game is loading the picture we asked for. The harvester looks again soon then.</summary>
        public const string LoadingNote = "its icon prefab is being loaded";

        /// <summary>Runs the loads; set by CoopBridge.</summary>
        internal static MonoBehaviour Loader;

        /// <summary>The biggest sprite shown by any Image or SpriteRenderer under this object (icon art, not its small overlays).</summary>
        private static Sprite LargestSprite(GameObject root, out string which)
        {
            which = null;
            Sprite best = null;
            float bestArea = 0f;
            var images = root.GetComponentsInChildren<Image>(true);
            for (int i = 0; images != null && i < images.Length; i++)
            {
                Sprite s = images[i] == null ? null : images[i].sprite;
                if (s == null) continue;
                float area = s.rect.width * s.rect.height;
                if (area > bestArea) { best = s; bestArea = area; which = "Image '" + images[i].name + "'"; }
            }
            var renderers = root.GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; renderers != null && i < renderers.Length; i++)
            {
                Sprite s = renderers[i] == null ? null : renderers[i].sprite;
                if (s == null) continue;
                float area = s.rect.width * s.rect.height;
                if (area > bestArea) { best = s; bestArea = area; which = "SpriteRenderer '" + renderers[i].name + "'"; }
            }
            return best;
        }

        // ================================================================ portraits

        /// <summary>Data route, no loading: the fight's own actor object -> its art resource -> GetPortraitIconByType.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite PortraitFromCombatActor(Scene scene, uint actorGuid, bool hero, out string note)
        {
            note = null;
            CombatActorBhv bhv = scene.ActorBhv(actorGuid);
            if (bhv == null) { note = "no CombatActorBhv for actor " + actorGuid; return null; }
            ResourceActor res = bhv.CurrentResource;
            if (res == null) { note = "CombatActorBhv.CurrentResource is null"; return null; }
            return PickPortrait(res, ModeOf(bhv.ActorInstance), hero, out note);
        }

        /// <summary>
        /// UI route: the turn-order portrait on screen for this actor (private field m_CombatActorBhv)
        /// -> a portrait display component beneath it (private field m_Image). Whether such a
        /// component sits there is NOT known from signatures; the note lists what was found instead.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite PortraitFromTurnOrder(Scene scene, uint actorGuid, out string note)
        {
            note = null;
            FieldInfo actorField = s_turnOrderActor.Value;
            if (actorField == null) { note = "field TurnOrderPortrait.m_CombatActorBhv not found"; return null; }
            var portraits = scene.Portraits;
            for (int i = 0; i < portraits.Length; i++)
            {
                TurnOrderPortrait p = portraits[i];
                if (p == null) continue;
                var bhv = actorField.GetValue(p) as CombatActorBhv;
                if (bhv == null || bhv.GetActorGuid() != actorGuid) continue;

                FieldInfo imageField = s_portraitImage.Value;
                var displays = p.GetComponentsInChildren<UiDisplayActorPortraitBhv>(true);
                for (int d = 0; imageField != null && displays != null && d < displays.Length; d++)
                {
                    var image = displays[d] == null ? null : imageField.GetValue(displays[d]) as Image;
                    Sprite shown = image == null ? null : image.overrideSprite;
                    if (shown != null) { note = "Image '" + image.name + "' of UiDisplayActorPortraitBhv under '" + p.name + "'"; return shown; }
                }

                // Not used as an icon (cannot tell frame from face), but listed so one test run settles it.
                var images = p.GetComponentsInChildren<Image>(true);
                var names = new List<string>();
                for (int k = 0; images != null && k < images.Length && names.Count < 8; k++)
                {
                    Sprite sp = images[k] == null ? null : images[k].overrideSprite;
                    if (sp != null) names.Add(images[k].name + "=" + sp.name);
                }
                note = "turn-order portrait '" + p.name + "' found, but no portrait display component with a sprite under it; child images: " +
                       (names.Count == 0 ? "(none)" : string.Join(", ", names));
                return null;
            }
            note = "no turn-order portrait on screen for actor " + actorGuid + " (" + portraits.Length + " on screen)";
            return null;
        }

        /// <summary>
        /// Data route through the game's actor database, the call the game's portrait widgets make.
        /// Same side effects as <see cref="SkillFromDatabase"/>; used last.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Sprite PortraitFromDatabase(uint actorGuid, string actorDataId, bool hero, out string note)
        {
            note = null;
            if (string.IsNullOrEmpty(actorDataId)) { note = "no actor data id"; return null; }
            if (!Singleton<ResourceDatabaseActors>.HasInstance()) { note = "actor database not ready"; return null; }
            ResourceActor res = Singleton<ResourceDatabaseActors>.Instance.GetResource(actorDataId);
            if (res == null) { note = "actor database has no resource for this id"; return null; }
            ActorInstance inst = null;
            if (SingletonMonoBehaviour<Library<uint, ActorInstance>>.HasInstance(false))
                SingletonMonoBehaviour<Library<uint, ActorInstance>>.Instance.TryGetLibraryElement(actorGuid, out inst);
            Sprite s = PickPortrait(res, ModeOf(inst), hero, out note);
            note = "ResourceDatabaseActors: " + note;
            return s;
        }

        /// <summary>For the F6 report: which portrait kinds this actor's art resource has.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string PortraitKinds(Scene scene, uint actorGuid)
        {
            CombatActorBhv bhv = scene.ActorBhv(actorGuid);
            ResourceActor res = bhv == null ? null : bhv.CurrentResource;
            if (res == null) return "(no actor resource)";
            string mode = ModeOf(bhv.ActorInstance);
            var parts = new List<string>();
            foreach (ResourceActor.PortraitIconType t in Enum.GetValues(typeof(ResourceActor.PortraitIconType)))
            {
                Sprite s = null;
                try { s = Portrait(res, t, mode); } catch { }
                string size = "";
                try { if (s != null) size = " " + Mathf.RoundToInt(s.rect.width) + "x" + Mathf.RoundToInt(s.rect.height); } catch { }
                parts.Add(t + "=" + (s == null ? "none" : "'" + s.name + "'" + size));
            }
            return "resource '" + res.name + "' mode=" + (mode ?? "(none)") + ": " + string.Join(", ", parts);
        }

        private static string ModeOf(ActorInstance inst)
        {
            if (inst == null) return null;
            ActorDataMode mode = inst.ActorDataMode;
            string id = mode == null ? null : mode.Id;
            return string.IsNullOrEmpty(id) ? null : id;
        }

        private static Sprite Portrait(ResourceActor res, ResourceActor.PortraitIconType type, string mode)
        {
            return mode == null ? res.GetPortraitIconByType(type) : res.GetPortraitIconByType(type, mode);
        }

        private static Sprite PickPortrait(ResourceActor res, string mode, bool hero, out string note)
        {
            var order = hero ? HeroPortraitOrder : EnemyPortraitOrder;
            string first = res.name;
            Sprite stripFallback = null;
            for (int depth = 0; res != null && depth < MaxParentDepth; depth++, res = res.m_ParentClass)
            {
                for (int i = 0; i < order.Length; i++)
                {
                    Sprite s = Portrait(res, order[i], mode);
                    if (s == null) continue;
                    if (IsStrip(s)) { stripFallback = stripFallback ?? s; continue; }
                    note = "GetPortraitIconByType(" + order[i] + (mode == null ? "" : ", \"" + mode + "\"") + ") on actor resource '" + res.name + "'";
                    return s;
                }
            }
            if (stripFallback != null)
            {
                note = "only a strip-shaped portrait was found on actor resource '" + first + "'";
                return stripFallback;
            }
            note = "actor resource '" + first + "' (and its parent classes) returned no portrait of any kind";
            return null;
        }

        /// <summary>True for very wide or very tall sprites, which are bar graphics rather than a face.</summary>
        private static bool IsStrip(Sprite s)
        {
            try
            {
                Rect r = s.rect;
                if (r.width < 1f || r.height < 1f) return false;
                float ratio = r.width > r.height ? r.width / r.height : r.height / r.width;
                return ratio > 2.5f;
            }
            catch { return false; }
        }
    }
}
