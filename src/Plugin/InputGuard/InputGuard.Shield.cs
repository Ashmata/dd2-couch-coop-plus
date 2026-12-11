using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Code.Inputs;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>The independent parts of the panel shield. Alt+F8 steps through sets of them for comparison in the game.</summary>
    [Flags]
    public enum ShieldLayer
    {
        None = 0,
        /// <summary>
        /// A transparent uGUI rectangle on a top-most overlay canvas, exactly over the panel. Unity's EventSystem then
        /// delivers clicks, hover, drags and wheel to it instead of the game's buttons, hitboxes and scroll lists.
        /// </summary>
        Canvas = 1,
        /// <summary>
        /// For game code that asks for the mouse itself (InputSystemBhv.GetPointerValues, UiUtils.IsHoveredByMouse):
        /// while the pointer is over the panel it is told "no button down, nothing hovered".
        /// </summary>
        Pointer = 2,
        /// <summary>
        /// For the game's input actions (InputSource_Unity.OnInput): while the pointer is over the panel, actions set off
        /// by a mouse button or the wheel are dropped; while a text box of the panel has the keyboard, the game is told
        /// it is in text entry, as it is for its own name boxes.
        /// </summary>
        Actions = 4,
        All = Canvas | Pointer | Actions,
    }

    /// <summary>
    /// The panel shield: mouse clicks, hover and wheel on the host panel do not also reach the game underneath.
    /// The panel tells it each frame which screen rectangle it covers. Keyboard and gamepad are left alone, except
    /// while a text box of the panel has the keyboard. IMGUI (which draws the panel) is not part of Unity's
    /// EventSystem, so nothing here can take the panel's own clicks away. Main thread only; nothing throws.
    /// </summary>
    public static partial class NativeInputGuard
    {
        private const int ShieldSortingOrder = 32000;
        private const int UiLayer = 5;
        private static readonly ShieldLayer[] s_shieldSets = { ShieldLayer.All, ShieldLayer.Canvas, ShieldLayer.Pointer | ShieldLayer.Actions, ShieldLayer.None };

        private static Harmony s_shieldHarmony;
        private static Transform s_shieldHost;
        private static readonly List<string> s_shieldActive = new List<string>();
        private static readonly List<string> s_shieldMissing = new List<string>();
        private static GameObject s_shieldCanvas;
        private static RectTransform s_shieldBlock;
        private static bool s_shieldCanvasDead, s_shieldCanvasOn, s_shieldMouseDead, s_shieldPatchErrorLogged;
        private static Rect s_shieldPlaced;
        private static int s_shieldScreenHeight;
        private static bool s_shieldEnabled = true;
        private static ShieldLayer s_shieldLayers = ShieldLayer.All;
        private static int s_shieldSet;
        private static bool s_uiTextFocus;
        private static int s_pointerFrame = -1;
        private static bool s_pointerInside;

        /// <summary>Panel rectangle in IMGUI screen coordinates (origin top-left, pixels), or null when the panel is hidden.</summary>
        public static Rect? UiShieldRect { get; private set; }

        /// <summary>The shield covers the dice plate, not the F8 panel.</summary>
        public static bool ShieldIsDice;

        /// <summary>The host's switch ("Clicks on this panel don't reach the game"). Off = every layer is idle.</summary>
        public static bool ShieldEnabled
        {
            get { return s_shieldEnabled; }
            set
            {
                if (s_shieldEnabled == value) return;
                s_shieldEnabled = value;
                Info("shield " + (value ? "on: " + DescribeShield(s_shieldLayers) : "off: clicks on the panel reach the game again"));
                ApplyShield();
            }
        }

        /// <summary>The layers in use (Alt+F8 steps through sets of them).</summary>
        public static ShieldLayer ShieldLayers { get { return s_shieldLayers; } }

        /// <summary>How many times a patch layer kept something from the game; for the log and for comparing layers.</summary>
        public static int ShieldBlockedCount { get; private set; }

        /// <summary>True while the shield has something to do this frame.</summary>
        public static bool ShieldActive { get { return s_shieldEnabled && s_shieldLayers != ShieldLayer.None && UiShieldRect.HasValue; } }

        /// <summary>
        /// Sets up the shield's patches. The canvas is made on first use, as a child of <paramref name="host"/>
        /// (our hidden object that survives scene changes). Whatever cannot be set up is logged once and left out.
        /// </summary>
        public static void InstallShield(Harmony harmony, Transform host)
        {
            if (s_shieldHarmony != null || harmony == null) return;
            s_shieldHarmony = harmony;
            s_shieldHost = host;
            ShieldPatch("Assets.Code.Inputs.InputSystemBhv", "GetPointerValues", Type.EmptyTypes, null, nameof(Post_ShieldPointerValues));
            ShieldPatch("Assets.Code.Utils.UiUtils", "IsHoveredByMouse", new[] { typeof(GameObject) }, nameof(Pre_ShieldIsHovered), null);
            ShieldPatch("Assets.Code.Inputs.InputSource_Unity", "OnInput", new[] { typeof(UnityEngine.InputSystem.InputAction.CallbackContext) }, nameof(Pre_ShieldOnInput), null);
            ShieldPatch("Assets.Code.Inputs.InputSource_Unity", "get_InTextEntryMode", Type.EmptyTypes, null, nameof(Post_ShieldTextEntry));
            Info("shield ready: " + DescribeShield(s_shieldLayers) + ". Patched: " + (s_shieldActive.Count == 0 ? "nothing" : string.Join(", ", s_shieldActive.ToArray()))
                + (s_shieldMissing.Count == 0 ? "" : ". Not found (that part is left out): " + string.Join(", ", s_shieldMissing.ToArray())));
        }

        private static void ShieldPatch(string typeName, string method, Type[] args, string prefix, string postfix)
        {
            string label = typeName.Substring(typeName.LastIndexOf('.') + 1) + "." + method;
            try
            {
                Type type = AccessTools.TypeByName(typeName);
                MethodInfo target = type == null ? null : AccessTools.Method(type, method, args);
                if (target == null) { s_shieldMissing.Add(label); return; }
                const BindingFlags mine = BindingFlags.Static | BindingFlags.NonPublic;
                MethodInfo pre = prefix == null ? null : typeof(NativeInputGuard).GetMethod(prefix, mine);
                MethodInfo post = postfix == null ? null : typeof(NativeInputGuard).GetMethod(postfix, mine);
                s_shieldHarmony.Patch(target, prefix: pre == null ? null : new HarmonyMethod(pre), postfix: post == null ? null : new HarmonyMethod(post));
                s_shieldActive.Add(label);
            }
            catch (Exception e)
            {
                s_shieldMissing.Add(label + " (" + e.GetType().Name + ")");
            }
        }

        /// <summary>Call every frame from the panel. Pass null when nothing should be shielded (panel hidden, drawing failed).</summary>
        public static void SetUiShield(Rect? panelRect)
        {
            UiShieldRect = panelRect;
            if (!panelRect.HasValue) s_uiTextFocus = false;
            ApplyShield();
        }

        /// <summary>The panel says whether one of its text boxes has the keyboard. Cleared whenever the panel is hidden.</summary>
        public static void SetUiTextFocus(bool focused)
        {
            s_uiTextFocus = focused && UiShieldRect.HasValue;
        }

        /// <summary>Alt+F8: the next set of layers. Returns a sentence for the log.</summary>
        public static string CycleShieldLayers()
        {
            s_shieldSet = (s_shieldSet + 1) % s_shieldSets.Length;
            s_shieldLayers = s_shieldSets[s_shieldSet];
            ApplyShield();
            string line = "shield set " + (s_shieldSet + 1) + " of " + s_shieldSets.Length + ": " + DescribeShield(s_shieldLayers)
                + (s_shieldEnabled ? "" : " (the panel's own switch is off, so nothing is shielded)")
                + ". Kept from the game so far: " + ShieldBlockedCount + ". Alt+F8 for the next set";
            Info(line);
            return line;
        }

        public static string DescribeShield(ShieldLayer layers)
        {
            if (layers == ShieldLayer.None) return "no layers (clicks on the panel reach the game)";
            var parts = new List<string>();
            if ((layers & ShieldLayer.Canvas) != 0) parts.Add("canvas (EventSystem clicks, hover, wheel)");
            if ((layers & ShieldLayer.Pointer) != 0) parts.Add("pointer polls");
            if ((layers & ShieldLayer.Actions) != 0) parts.Add("mouse actions and text entry");
            return string.Join(" + ", parts.ToArray());
        }

        /// <summary>Takes everything down: the canvas is destroyed and the patches are removed. Safe to call twice.</summary>
        public static void DisposeShield()
        {
            UiShieldRect = null;
            s_uiTextFocus = false;
            try { if (s_shieldCanvas != null) UnityEngine.Object.Destroy(s_shieldCanvas); } catch { }
            s_shieldCanvas = null;
            s_shieldBlock = null;
            s_shieldCanvasOn = false;
            try { if (s_shieldHarmony != null) s_shieldHarmony.UnpatchSelf(); } catch (Exception e) { Warn("shield uninstall: " + e.GetType().Name + " " + e.Message); }
            s_shieldHarmony = null;
            s_shieldHost = null;
            s_shieldActive.Clear();
            s_shieldMissing.Clear();
        }

        // ---------------------------------------------------------------- layer a: the canvas

        private static void ApplyShield()
        {
            bool want = ShieldActive && (s_shieldLayers & ShieldLayer.Canvas) != 0 && !s_shieldCanvasDead;
            try
            {
                if (!want)
                {
                    if (s_shieldCanvasOn && s_shieldCanvas != null) s_shieldCanvas.SetActive(false);
                    s_shieldCanvasOn = false;
                    return;
                }
                if (s_shieldCanvas == null) BuildShieldCanvas();
                if (!s_shieldCanvasOn) { s_shieldCanvas.SetActive(true); s_shieldCanvasOn = true; s_shieldPlaced = new Rect(-1f, -1f, 0f, 0f); }
                Rect r = UiShieldRect.Value;
                int h = Screen.height;
                if (r != s_shieldPlaced || h != s_shieldScreenHeight)
                {
                    // IMGUI counts from the top-left; the canvas (one unit = one pixel) from the bottom-left.
                    s_shieldBlock.anchoredPosition = new Vector2(r.x, h - r.yMax);
                    s_shieldBlock.sizeDelta = new Vector2(r.width, r.height);
                    s_shieldPlaced = r;
                    s_shieldScreenHeight = h;
                }
            }
            catch (Exception e)
            {
                // Never leave a blocker behind that the panel no longer controls.
                s_shieldCanvasDead = true;
                s_shieldCanvasOn = false;
                try { if (s_shieldCanvas != null) UnityEngine.Object.Destroy(s_shieldCanvas); } catch { }
                s_shieldCanvas = null;
                s_shieldBlock = null;
                Warn("shield canvas could not be used and is off (the other layers carry on): " + e.GetType().Name + " " + e.Message);
            }
        }

        private static void BuildShieldCanvas()
        {
            var go = new GameObject("Dd2CouchCoopPlusShield");
            go.hideFlags = HideFlags.HideAndDontSave;
            go.layer = UiLayer;
            if (s_shieldHost != null) go.transform.SetParent(s_shieldHost, false);
            else UnityEngine.Object.DontDestroyOnLoad(go);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = ShieldSortingOrder; // above every canvas of the game: the EventSystem asks us first
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            go.AddComponent<GraphicRaycaster>();

            var block = new GameObject("Block");
            block.hideFlags = HideFlags.HideAndDontSave;
            block.layer = UiLayer;
            block.transform.SetParent(go.transform, false);
            var image = block.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0f); // nothing to see; it only has to be hit
            image.raycastTarget = true;
            image.canvasRenderer.cullTransparentMesh = false; // a culled mesh would not count as a hit
            RectTransform rt = image.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = Vector2.zero;
            s_shieldCanvas = go;
            s_shieldBlock = rt;
            Info("shield canvas made (overlay, sorting order " + ShieldSortingOrder + ")");
        }

        // ---------------------------------------------------------------- layers b and c: the patches

        /// <summary>Is the mouse over the panel right now? Worked out once per frame.</summary>
        private static bool PointerInShield()
        {
            if (!ShieldActive) return false;
            int frame = Time.frameCount;
            if (frame == s_pointerFrame) return s_pointerInside;
            s_pointerFrame = frame;
            s_pointerInside = false;
            if (s_shieldMouseDead) return false;
            try
            {
                Vector2 p;
                if (ReadMouse(out p))
                {
                    Rect r = UiShieldRect.Value;
                    s_pointerInside = r.Contains(new Vector2(p.x, Screen.height - p.y));
                }
            }
            catch (Exception e)
            {
                s_shieldMouseDead = true;
                Warn("shield cannot read the mouse position (" + e.GetType().Name + "); the pointer and action layers are idle");
            }
            return s_pointerInside;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadMouse(out Vector2 position)
        {
            position = default(Vector2);
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return false;
            position = mouse.position.ReadValue(); // pixels from the bottom-left
            return true;
        }

        private static void ShieldPatchError(Exception e)
        {
            if (s_shieldPatchErrorLogged) return;
            s_shieldPatchErrorLogged = true;
            Warn("shield patch error (the game call is let through): " + e.GetType().Name + " " + e.Message);
        }

        /// <summary>InputSystemBhv.GetPointerValues: over the panel, the position stays true but no button is down, pressed or released.</summary>
        private static void Post_ShieldPointerValues(ref InputPointerValues __result)
        {
            try
            {
                if ((s_shieldLayers & ShieldLayer.Pointer) == 0 || !PointerInShield()) return;
                InputPointerValues v = __result;
                if (v.m_leftButton.m_isDown || v.m_leftButton.m_wasPressed || v.m_leftButton.m_wasReleased
                    || v.m_rightButton.m_isDown || v.m_rightButton.m_wasPressed || v.m_rightButton.m_wasReleased
                    || v.m_middleButton.m_isDown || v.m_middleButton.m_wasPressed || v.m_middleButton.m_wasReleased)
                    ShieldBlockedCount++;
                var none = default(InputPointerValues.ButtonValues);
                __result = new InputPointerValues(v.m_position, none, none, none);
            }
            catch (Exception e) { ShieldPatchError(e); }
        }

        /// <summary>UiUtils.IsHoveredByMouse (combat hitboxes, the embark button): over the panel, nothing of the game is hovered.</summary>
        private static bool Pre_ShieldIsHovered(ref bool __result)
        {
            try
            {
                if ((s_shieldLayers & ShieldLayer.Pointer) == 0 || !PointerInShield()) return true;
                __result = false;
                return false;
            }
            catch (Exception e) { ShieldPatchError(e); return true; }
        }

        /// <summary>
        /// InputSource_Unity.OnInput: over the panel, an action that a mouse button or the wheel started is dropped.
        /// The "let go" half of an action is always let through, so nothing in the game is left held down.
        /// Pointer movement, keyboard and gamepad are never touched here.
        /// </summary>
        private static bool Pre_ShieldOnInput(UnityEngine.InputSystem.InputAction.CallbackContext eventData)
        {
            try
            {
                if ((s_shieldLayers & ShieldLayer.Actions) == 0 || !PointerInShield()) return true;
                if (eventData.canceled) return true;
                UnityEngine.InputSystem.InputControl c = eventData.control;
                if (c == null || !(c.device is UnityEngine.InputSystem.Pointer)) return true;
                if (!IsMouseButtonOrWheel(c)) return true;
                ShieldBlockedCount++;
                return false;
            }
            catch (Exception e) { ShieldPatchError(e); return true; }
        }

        private static bool IsMouseButtonOrWheel(UnityEngine.InputSystem.InputControl c)
        {
            // Everything on a pointer device except where it is and how far it moved.
            for (UnityEngine.InputSystem.InputControl x = c; x != null && !(x is UnityEngine.InputSystem.InputDevice); x = x.parent)
            {
                string n = x.name;
                if (n == "position" || n == "delta" || n == "radius" || n == "pressure") return false;
            }
            return true;
        }

        /// <summary>
        /// InputSource_Unity.InTextEntryMode: true while a text box of the panel has the keyboard, so typed keys are
        /// treated by the game the way it treats them while one of its own name boxes is open.
        /// </summary>
        private static void Post_ShieldTextEntry(ref bool __result)
        {
            if (s_uiTextFocus && ShieldActive && (s_shieldLayers & ShieldLayer.Actions) != 0) __result = true;
        }
    }
}
