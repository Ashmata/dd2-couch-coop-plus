using System;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Red Hook's notice for mods as a slide between the studio logo and the title screen, in the game's own fonts, with
    /// "Do not show again". It lies over the menu, so no click or key reaches the menu before it is closed.
    /// </summary>
    internal sealed partial class NoticeSlide : MonoBehaviour
    {
        private const float Fade = 0.4f;
        private static readonly Color Gold = new Color32(0xA7, 0x8B, 0x59, 255), Grey = new Color32(0x98, 0x92, 0x8A, 255), Line = new Color32(0x6F, 0x59, 0x2F, 255);
        private Action<bool> _closed;
        private CanvasGroup _group;
        private GameObject _tick;
        private bool _never;
        private float _opened, _closedAt = -1f;
        private EventSystem _events;

        public static bool IsOpen { get; private set; }

        /// <param name="like">The title screen: its texts lend their fonts. May be null.</param>
        /// <param name="closed">Called once with "do not show again".</param>
        public static void Open(Component like, Action<bool> closed)
        {
            var go = new GameObject("CouchCoopPlusNotice", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            try
            {
                var slide = go.AddComponent<NoticeSlide>();
                slide._closed = closed;
                slide.Build(like);
                IsOpen = true;
                s_open = slide;
            }
            catch { Destroy(go); throw; }
        }

        private void Build(Component like)
        {
            DontDestroyOnLoad(gameObject);
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            _group = GetComponent<CanvasGroup>();
            _opened = Time.unscaledTime;

            // The longest text on the title screen is the game's own opening message: that is its reading font.
            TMP_FontAsset head = null, body = null;
            int longest = 0, shortest = int.MaxValue;
            if (like != null)
                foreach (TextMeshProUGUI x in like.GetComponentsInChildren<TextMeshProUGUI>(true))
                {
                    int n = x.font == null || x.text == null ? 0 : x.text.Length;
                    if (n > longest) { longest = n; body = x.font; }
                    if (n > 2 && n < shortest && x.GetComponentInParent<Button>() != null) { shortest = n; head = x.font; }
                }
            Box(transform, "Back", Vector2.zero, Vector2.zero, Color.black, true).anchorMax = Vector2.one;
            Say(head ?? body, "DD2 Couch Co-op+", 54f, Gold, 250f, 70f, 1200f);
            Box(transform, "Rule", new Vector2(0f, 200f), new Vector2(560f, 3f), Line, false);
            Say(body ?? head, HostPanelModel.Legal, 27f, Grey, 45f, 260f, 1060f);

            // The box and its words are one button.
            RectTransform never = Box(transform, "Never", new Vector2(0f, -175f), new Vector2(380f, 56f), Color.clear, true);
            RectTransform frame = Box(never, "Frame", new Vector2(-150f, 0f), new Vector2(34f, 34f), Line, false);
            Box(frame, "Hole", Vector2.zero, new Vector2(28f, 28f), Color.black, false);
            _tick = Box(frame, "Tick", Vector2.zero, new Vector2(18f, 18f), Gold, false).gameObject;
            _tick.SetActive(false);
            Say(body ?? head, "Do not show again", 26f, Grey, 0f, 50f, 280f, never, 20f);
            On(never, Toggle);

            RectTransform go = Box(transform, "Go", new Vector2(0f, -275f), new Vector2(340f, 72f), Color.clear, true);
            Box(go, "Top", new Vector2(0f, 34f), new Vector2(340f, 3f), Line, false);
            Box(go, "Low", new Vector2(0f, -34f), new Vector2(340f, 3f), Line, false);
            Say(head ?? body, "Continue", 38f, Gold, 0f, 60f, 340f, go);
            On(go, Close);
        }

        private static RectTransform Box(Transform parent, string name, Vector2 at, Vector2 size, Color colour, bool solid)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var r = (RectTransform)go.transform;
            r.SetParent(parent, false);
            if (size == Vector2.zero) r.anchorMin = Vector2.zero; // stretched by the caller
            r.anchoredPosition = at;
            r.sizeDelta = size;
            var image = go.GetComponent<Image>();
            image.color = colour;
            image.raycastTarget = solid;
            return r;
        }

        private void Say(TMP_FontAsset font, string text, float size, Color colour, float y, float high, float wide, Transform parent = null, float x = 0f)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var r = (RectTransform)go.transform;
            r.SetParent(parent ?? transform, false);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(wide, high);
            var t = go.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = colour;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.richText = false;
            t.text = text;
        }

        private static void On(RectTransform r, Action act)
        {
            var b = r.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.onClick.AddListener(() => act());
        }

        private static NoticeSlide s_open;

        private void Toggle() { _never = !_never; _tick.SetActive(_never); }

        private void Close()
        {
            if (_closedAt >= 0f) return;
            _closedAt = Time.unscaledTime;
            try { _closed(_never); }
            catch (Exception e) { Plugin.Log?.LogWarning("[Dd2CouchCoopPlus][title] the notice's choice was not saved: " + e.GetType().Name + " " + e.Message); }
        }

        private void Update()
        {
            // The menu behind must not be steered by keys or a gamepad meanwhile.
            if (EventSystem.current != null && EventSystem.current.sendNavigationEvents) { _events = EventSystem.current; _events.sendNavigationEvents = false; }
            float now = Time.unscaledTime;
            if (_closedAt >= 0f)
            {
                _group.alpha = 1f - (now - _closedAt) / Fade;
                if (now - _closedAt >= Fade) Destroy(gameObject);
                return;
            }
            if (now - _opened < 0.6f) return; // still under the fading logo
            Keyboard k = Keyboard.current;
            Gamepad g = Gamepad.current;
            if (k != null && k.spaceKey.wasPressedThisFrame || g != null && g.buttonWest.wasPressedThisFrame) Toggle();
            if (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) || g != null && (g.buttonSouth.wasPressedThisFrame || g.startButton.wasPressedThisFrame)) Close();
        }

        private void OnDestroy() { IsOpen = false; if (s_open == this) s_open = null; if (_events != null) _events.sendNavigationEvents = true; }
    }
}
