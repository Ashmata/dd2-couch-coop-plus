using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Assets.Code.Game;
using Assets.Code.UI.Managers;
using Assets.Code.UI.Screens;
using Assets.Code.Utils;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Starting the game: the studio logo covers the loading after Red Hook's own opening, the click-through message is
    /// pressed away behind it, and the title screen carries the Couch Co-op+ art. Any failure leaves the game's own screens as they are.
    /// </summary>
    internal sealed class TitleScreen : MonoBehaviour
    {
        // Seconds. The logo stays for Least even when loading is quicker, and never longer than Most.
        private const float FadeIn = 0.5f, Least = 2.5f, FadeOut = 0.6f, Most = 40f;
        private static TitleScreen s_me;
        private static bool s_logo, s_art;
        private static ConfigEntry<bool> s_notice;
        private static readonly FieldInfo s_buttons = AccessTools.Field(typeof(MainMenuUiScreenBhv), "m_buttonsGO");
        private static readonly FieldInfo s_shown = AccessTools.Field(typeof(MainMenuUiScreenBhv), "m_disclaimerShown");
        private static readonly FieldInfo s_chosen = AccessTools.Field(typeof(MainMenuUiScreenBhv), "m_choiceSelected");
        private static readonly MethodInfo s_press = AccessTools.DeclaredMethod(typeof(MainMenuUiScreenBhv), "OnMainMenuPress");
        private static readonly MethodInfo s_cancel = AccessTools.DeclaredMethod(typeof(MainMenuUiScreenBhv), "CancelChoice");
        private static readonly string[] s_lists = { "ProfileSelect/ProfileSelectionPanel", "CinematicsPanel" };

        private Texture2D _studio, _title;
        private float _since = -1f, _endAt = -1f, _nextFit;
        private bool _menuSeen, _done;
        private MainMenuUiScreenBhv _menu;
        private float _pressAt = -1f, _pressedAt = -1f;
        private int _clicksLogged;
        private bool _asked;
        private float _unanswered = -1f;
        private RectTransform _couch;
        private readonly Vector3[] _corners = new Vector3[4];

        public static void Install(GameObject host, ConfigFile config)
        {
            try
            {
                s_logo = config.Bind("Title screen", "Studio logo", true, "On = the Ashmatonia Studios logo shows while the game loads, and the opening message that needs a click is skipped. Off = the game's own opening.").Value;
                s_art = config.Bind("Title screen", "Couch Co-op+ art", true, "On = the title screen shows the Couch Co-op+ art.").Value;
                s_notice = config.Bind("Title screen", "Show the notice", true, "On = Red Hook's notice about mods shows when the game starts. \"Do not show again\" on that slide switches this off.");
                if (!s_logo && !s_art && !s_notice.Value) return;
                s_me = host.AddComponent<TitleScreen>();
                var harmony = new Harmony(Plugin.Guid + ".title");
                harmony.Patch(AccessTools.DeclaredMethod(typeof(MainMenuUiScreenBhv), "OnGameModeEnterStart"), prefix: new HarmonyMethod(typeof(TitleScreen), nameof(MenuEntering)), postfix: new HarmonyMethod(typeof(TitleScreen), nameof(MenuEntered)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(UiScreenBhv), "OnPointerClick"), prefix: new HarmonyMethod(typeof(TitleScreen), nameof(ScreenClicked)));
                if (!s_logo) return;
                harmony.Patch(AccessTools.DeclaredMethod(typeof(MainMenuUiScreenBhv), "ShowNextMainMenuSection"), postfix: new HarmonyMethod(typeof(TitleScreen), nameof(SectionShown)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(RedHookSplashSceneBhv), "ShowLoadingThrobberCoroutine"), prefix: new HarmonyMethod(typeof(TitleScreen), nameof(LoadingStarts)));
            }
            catch (Exception e) { Say("not set up", e); }
        }

        /// <summary>The studio logo, the game's opening message or the notice is still up. False when none of them is in use.</summary>
        public static bool Opening
        {
            get
            {
                if (NoticeSlide.IsOpen) return true;
                if (s_me == null) return false;
                return s_me._since >= 0f && !s_me._done || (s_me._menu == null ? !s_me._menuSeen : !s_me._menu.HasDisclaimerShown);
            }
        }

        private static void Say(string what, Exception e) { Plugin.Log?.LogWarning("[Dd2CouchCoopPlus][title] " + what + ": " + e.GetType().Name + " " + e.Message); }

        // ---------------------------------------------------------------- the game's moments

        private static void LoadingStarts() { if (s_me != null) s_me.ShowLogo(); }

        private static void MenuEntering(GameModeType __0)
        {
            if (s_logo && s_me != null && ReferenceEquals(__0, GameModeType.MAIN_MENU)) s_me.ShowLogo();
        }

        private static void MenuEntered(MainMenuUiScreenBhv __instance, GameModeType __0)
        {
            if (s_me == null || !ReferenceEquals(__0, GameModeType.MAIN_MENU)) return;
            s_me._menu = __instance;
            if (!s_logo) s_me.ShowNotice();
            try { if (s_art) s_me.AddArt(__instance); }
            catch (Exception e) { Say("no art on the title screen", e); }
        }

        /// <summary>
        /// The game shows its opening message, a new player's questions, or the title. The message is closed with the game's
        /// own "press any key", a moment later as a player would: marking it as already shown left the menu in a state the
        /// game never has on a fresh start.
        /// </summary>
        private static void SectionShown(MainMenuUiScreenBhv __instance)
        {
            try
            {
                if (s_me == null) return;
                s_me._menu = __instance;
                if ((bool)s_shown.GetValue(__instance)) { s_me._menuSeen = true; return; }
                s_me._pressAt = Time.unscaledTime + (s_me._done ? 0.1f : 0.5f);
            }
            catch (Exception e) { if (s_me != null) s_me._menuSeen = true; Say("the opening message stays", e); }
        }

        private void Update()
        {
            try
            {
                if (_menu == null) return;
                float now = Time.unscaledTime;
                if (_pressAt >= 0f && now >= _pressAt)
                {
                    _pressAt = -1f;
                    _pressedAt = now;
                    if (!(bool)s_shown.GetValue(_menu)) s_press.Invoke(_menu, null); // does nothing while a new player's questions are open
                    if (!(bool)s_shown.GetValue(_menu)) _menuSeen = true;
                }
                // The logo stays until the message has slid away.
                if (_pressedAt >= 0f && !_menuSeen && (now - _pressedAt > 3f || now - _pressedAt > 0.2f && _menu.HasDisclaimerShown)) _menuSeen = true;
                LogClick();
                FreeMenu(now);
            }
            catch (Exception e)
            {
                _menu = null;
                _menuSeen = true;
                Say("the opening message stays", e);
            }
        }

        /// <summary>A right click closes a window in the game. "Abandon the run?" stays until it is answered.</summary>
        private static bool ScreenClicked(UiScreenBhv __instance, PointerEventData __0)
        {
            try
            {
                if (__0 == null || __0.button != PointerEventData.InputButton.Right) return true;
                var question = __instance.GetWidget<Assets.Code.UI.Widgets.ConfirmationDialogBhv>();
                return question == null || question.DialogType != CommonUiBhv.ConfirmationDialogType.AbandonRunMainMenu;
            }
            catch (Exception e) { Say("right click on a window", e); return true; }
        }

        /// <summary>
        /// New Confession asks "abandon the run?" and the menu ignores its buttons until that is answered. The game can close
        /// the question without an answer (a right click does it), which leaves the menu dead: take the choice back then.
        /// </summary>
        private void FreeMenu(float now)
        {
            if (!_menu.isActiveAndEnabled || !(bool)s_chosen.GetValue(_menu)) { _asked = false; _unanswered = -1f; return; }
            if (!SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false)) return;
            if (SingletonMonoBehaviour<CommonUiBhv>.Instance.IsConfirmationDialogActive) { _asked = true; _unanswered = -1f; return; }
            if (!_asked || Singleton<GameModeMgr>.Instance.IsChangingState()) { _unanswered = -1f; return; }
            if (_unanswered < 0f) { _unanswered = now; return; }
            if (now - _unanswered < 0.75f) return;
            _asked = false;
            _unanswered = -1f;
            s_cancel.Invoke(_menu, null);
            Plugin.Log?.LogWarning("[Dd2CouchCoopPlus][title] the game's question closed without an answer; the menu works again");
        }

        /// <summary>The first clicks on the title screen: what they landed on and whether it could be pressed.</summary>
        private void LogClick()
        {
            if (_clicksLogged >= 30 || !_menu.isActiveAndEnabled) return;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            EventSystem events = EventSystem.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame && !mouse.rightButton.wasPressedThisFrame) return;
            _clicksLogged++;
            string line = "nothing";
            if (events == null) line = "no event system";
            else
            {
                var hits = new List<RaycastResult>();
                events.RaycastAll(new PointerEventData(events) { position = mouse.position.ReadValue() }, hits);
                if (hits.Count > 0)
                {
                    // The F8 panel is open over the menu and took the click (the guard's own blocker): nothing to learn, not logged.
                    Transform top = hits[0].gameObject.transform;
                    if (top.name == "Block" && top.parent != null && top.parent.name.EndsWith("Shield", StringComparison.Ordinal)) { _clicksLogged--; return; }
                    line = "";
                    for (int i = 0; i < hits.Count && i < 3; i++)
                    {
                        Transform t = hits[i].gameObject.transform;
                        var button = t.GetComponentInParent<Selectable>();
                        line += (i == 0 ? "" : " | ") + (t.parent == null ? "" : t.parent.name + "/") + t.name + (button == null ? " (no button)" : " (" + button.name + (button.IsInteractable() ? ", on)" : ", OFF)"));
                    }
                }
            }
            Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][title] " + (mouse.rightButton.wasPressedThisFrame ? "right " : "") + "click " + (unchecked((uint)(Environment.TickCount - Adapter.PcInput.LastClick)) < 300u ? "from a controller " : "") + "on " + line + "; message closed=" + s_shown.GetValue(_menu) + ", chosen=" + s_chosen.GetValue(_menu) + ", opening=" + _menu.IsPlayingOpenTimeline);
        }

        // ---------------------------------------------------------------- the studio logo

        private static Texture2D Picture(string file)
        {
            Assembly asm = typeof(TitleScreen).Assembly;
            string name = Array.Find(asm.GetManifestResourceNames(), x => x.EndsWith("brand." + file, StringComparison.Ordinal));
            using (Stream st = asm.GetManifestResourceStream(name))
            using (var ms = new MemoryStream())
            {
                st.CopyTo(ms);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
                if (!ImageConversion.LoadImage(tex, ms.ToArray(), true)) throw new InvalidDataException(file);
                return tex;
            }
        }

        private void ShowLogo()
        {
            if (_done || _since >= 0f) return;
            try { _studio = Picture("studio.png"); _since = Time.unscaledTime; }
            catch (Exception e) { _done = true; Say("no studio logo", e); ShowNotice(); }
        }

        private bool _noticed;

        /// <summary>Once per start of the game, unless the host ticked "Do not show again".</summary>
        private void ShowNotice()
        {
            if (_noticed || s_notice == null || !s_notice.Value) return;
            _noticed = true;
            try { NoticeSlide.Open(_menu, never => { if (never) s_notice.Value = false; }); }
            catch (Exception e) { Say("no notice", e); }
        }

        private GUIStyle _versionStyle;
        private bool _versionDead;

        /// <summary>
        /// "DD2 Couch Co-op+ 1.0.1", small and dim in the top right corner of the main menu only. The game puts its profile
        /// name and button in the bottom right and its Origin / Supporter Pack buttons in the bottom left, the F8 panel opens on
        /// the left, and the Couch Co-op+ art sits well below the top edge: the top right holds nothing of the game's at any
        /// resolution or UI scale. The number is the plugin's one version constant. A problem here only costs the line.
        /// </summary>
        private void DrawVersion()
        {
            if (_versionDead || Opening || !Adapter.Journey.GameJourneyApi.AtMainMenu) return;
            try
            {
                int size = Mathf.Max(11, Mathf.RoundToInt(Screen.height / 68f));
                if (_versionStyle == null) _versionStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperRight, wordWrap = false };
                _versionStyle.fontSize = size;
                _versionStyle.normal.textColor = new Color(0.85f, 0.80f, 0.72f, 0.55f);
                float pad = Screen.height / 60f;
                GUI.Label(new Rect(Screen.width - 600f - pad, pad, 600f, size * 4f), Panel.HostFlow.VersionLine(Plugin.Version) + "\n" + Panel.HostFlow.MenuHint, _versionStyle);
            }
            catch (ExitGUIException) { throw; }
            catch (Exception e) { _versionDead = true; Say("no version line on the main menu", e); }
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            DrawVersion();
            if (_done || _since < 0f) return;
            float now = Time.unscaledTime, t = now - _since;
            if (_endAt < 0f && (_menuSeen && t >= Least || t >= Most)) { _endAt = now; ShowNotice(); } // the slide is there as the logo fades
            float all = _endAt < 0f ? 1f : 1f - (now - _endAt) / FadeOut;
            if (all <= 0f)
            {
                _done = true;
                Destroy(_studio);
                return;
            }
            GUI.depth = -1000;
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, all);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, all * Mathf.Clamp01(t / FadeIn));
            float size = Screen.height * 0.7f;
            GUI.DrawTexture(new Rect((Screen.width - size) / 2f, (Screen.height - size) / 2f, size, size), _studio);
            if (_endAt < 0f && t > Least)
            {
                // Still loading: three dots take turns, so it never looks frozen.
                float dot = Mathf.Max(4f, Screen.height / 180f);
                for (int i = 0; i < 3; i++)
                {
                    GUI.color = new Color(0.79f, 0.64f, 0.36f, 0.25f + 0.6f * Mathf.Max(0f, Mathf.Sin(now * 4f - i)));
                    GUI.DrawTexture(new Rect(Screen.width / 2f + (i - 1) * dot * 4f - dot / 2f, Screen.height * 0.9f, dot, dot), Texture2D.whiteTexture);
                }
            }
            GUI.color = old;
        }

        // ---------------------------------------------------------------- the art on the title screen

        /// <summary>Beside the menu buttons in the game's own layout and behind them, so it fades and hides with them.</summary>
        private void AddArt(MainMenuUiScreenBhv menu)
        {
            if (_couch != null) return;
            var buttons = s_buttons.GetValue(menu) as GameObject;
            if (buttons == null || !(buttons.transform.parent is RectTransform)) return;
            if (_title == null) _title = Picture("title.png");
            var go = new GameObject("CouchCoopPlusArt", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage)) { layer = buttons.layer };
            var image = go.GetComponent<RawImage>();
            image.texture = _title;
            image.raycastTarget = false; // never in the way of a click
            _couch = (RectTransform)go.transform;
            _couch.SetParent(buttons.transform.parent, false);
            _couch.SetSiblingIndex(buttons.transform.GetSiblingIndex());
            _couch.sizeDelta = Vector2.zero;
            _nextFit = 0f;
        }

        private void LateUpdate()
        {
            if (_couch == null || Time.unscaledTime < _nextFit) return;
            _nextFit = Time.unscaledTime + 0.1f;
            try { Fit(); }
            catch (Exception e)
            {
                Say("the title art was taken off", e);
                Destroy(_couch.gameObject);
                _couch = null;
            }
        }

        /// <summary>To the right of the game's title, which sits at a fixed place from the middle of the screen. A narrower screen makes it smaller.</summary>
        private void Fit()
        {
            var area = (RectTransform)_couch.parent;
            Rect r = area.rect;
            float unit = r.height / 1080f, left = 405f * unit;
            float width = Mathf.Min(500f * unit, r.width / 2f - 24f * unit - left);
            if (width < 180f * unit || Covered(area, r.center.x + left + width)) width = 0f;
            _couch.anchorMin = _couch.anchorMax = _couch.pivot = new Vector2(0.5f, 0.5f);
            _couch.sizeDelta = new Vector2(width, width * _title.height / _title.width);
            _couch.anchoredPosition = new Vector2(left + width / 2f, 240f * unit);
        }

        /// <summary>The game's profile and cinematics lists open over the same place.</summary>
        private bool Covered(RectTransform area, float right)
        {
            foreach (string name in s_lists)
            {
                var list = area.Find(name) as RectTransform;
                if (list == null || !list.gameObject.activeInHierarchy) continue;
                var group = list.GetComponent<CanvasGroup>();
                if (group != null && group.alpha < 0.05f) continue;
                list.GetWorldCorners(_corners);
                if (area.InverseTransformPoint(_corners[0]).x < right) return true;
            }
            return false;
        }
    }
}
