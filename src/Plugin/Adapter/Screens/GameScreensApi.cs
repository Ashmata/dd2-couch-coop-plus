using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Assets.Code.Actor;
using Assets.Code.Campaign;
using Assets.Code.Game;
using Assets.Code.Item;
using Assets.Code.Locale;
using Assets.Code.Tutorial;
using Assets.Code.UI;
using Assets.Code.UI.Managers;
using Assets.Code.UI.Screens;
using Assets.Code.UI.Widgets;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.InputGuard;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Screens
{
    /// <summary>
    /// The game screens behind <see cref="ScreenFeed"/>: the run's results (<c>GameOverScreenWidgetBhv</c>, up while
    /// <c>CommonUiBhv.IsGameResultsActive</c>), a tutorial page (<c>TutorialArchiveWidgetBhv</c>, up while
    /// <c>IsTutorialArchiveDisplaying</c>; its words are the game's own <c>tutorial_t&lt;id&gt;_title/_description</c>)
    /// and the Altar of Hope's memory picker (<c>AltarMemorySelectionPanelBhv</c>). Every action is the screen's own
    /// button or close, inside <see cref="NativeInputGuard.Trusted"/>. Main thread only; nothing throws except
    /// <see cref="Read"/> when the game itself fails, which the feed turns into "The Shared Screen needs a click".
    /// Names and fields come from the installed game's assembly (tools/sigdump); none of this has run in the game yet.
    /// </summary>
    internal sealed class GameScreensApi : IGameScreens
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo s_continue = typeof(GameOverScreenWidgetBhv).GetField("m_continueButton", Any);
        private static readonly FieldInfo s_tutorialScreen = typeof(TutorialArchiveWidgetBhv).GetField("m_screenBhv", Any);
        private static readonly FieldInfo s_tutorialSelected = typeof(TutorialArchiveWidgetBhv).GetField("m_selectedTutorial", Any);
        private static readonly FieldInfo s_optionType = typeof(TutorialArchiveOptionBhv).GetField("m_type", Any);
        private static readonly FieldInfo s_panelMemory = typeof(AltarMemorySelectionPanelBhv).GetField("m_memoryBhv", Any);
        private static readonly FieldInfo s_panelObjects = typeof(AltarMemorySelectionPanelBhv).GetField("m_activeObjects", Any);
        private static readonly FieldInfo s_memoryActor = typeof(AltarMemoryBhv).GetField("m_actor", Any);
        private static readonly FieldInfo s_choiceItem = typeof(AltarSelectMemoryBhv).GetField("m_memoryInstance", Any);
        private static readonly Regex InputName = new Regex(@"\[([^\[\]]*@\{[^\[\]]*)\]", RegexOptions.CultureInvariant);
        private static readonly Regex InputPart = new Regex(@"@\{([A-Za-z]+)(?::[A-Za-z]+)?\}", RegexOptions.CultureInvariant);

        private readonly HashSet<string> _logged = new HashSet<string>();
        private GameOverScreenWidgetBhv _results;
        private TutorialArchiveWidgetBhv _tutorial;
        private AltarMemorySelectionPanelBhv _memory;
        private int _resultsSeq;
        private bool _resultsUp;

        private static CommonUiBhv Ui { get { return SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null; } }

        private void Once(string what, Exception e)
        {
            Exception x = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
            if (_logged.Add(what + x.GetType().Name)) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][screens] " + what + " failed (logged once): " + x.GetType().Name + " " + x.Message);
        }

        private static T Find<T>(ref T cached) where T : MonoBehaviour
        {
            if (cached == null || !cached.isActiveAndEnabled) cached = UnityEngine.Object.FindObjectOfType<T>();
            return cached;
        }

        // ------------------------------------------------------------ read

        public ScreenRead Read()
        {
            CommonUiBhv ui = Ui;
            if (ui == null) return null;
            bool results = ui.IsGameResultsActive;
            if (results && !_resultsUp) _resultsSeq++;
            _resultsUp = results;
            if (results) return Guarded("results", ReadResults);
            if (ui.IsTutorialArchiveDisplaying) return Guarded("tutorial", ReadTutorial);
            if (MemoryOpen()) return Guarded("memory", ReadMemory);
            return null;
        }

        /// <summary>A screen we know is up, read; when reading it fails, the "needs a click" card for it.</summary>
        private ScreenRead Guarded(string what, Func<ScreenRead> read)
        {
            try { return read() ?? ScreenFeed.Stuck(what); }
            catch (Exception e) { Once("read " + what, e); return ScreenFeed.Stuck(what); }
        }

        private ScreenRead ReadResults()
        {
            var s = new ScreenRead { Kind = ScreenKinds.RunEnd, Key = "runEnd:" + _resultsSeq, Title = "The expedition is over" };
            ScoreInstance score = null;
            try { score = SingletonMonoBehaviour<CampaignBhv>.HasInstance(false) ? SingletonMonoBehaviour<CampaignBhv>.Instance.LastRunScore : null; }
            catch (Exception e) { Once("score", e); }
            if (score != null)
            {
                GameOverReason why = null;
                try { why = score.GetGameOverReason(); } catch (Exception e) { Once("reason", e); }
                string name = why == null ? null : why.GetName();
                s.Title = name == GameOverReason.VICTORY?.GetName() ? "Victory"
                    : name == GameOverReason.PARTY_DEAD?.GetName() ? "The party has fallen"
                    : name == GameOverReason.ABANDON?.GetName() ? "The expedition was abandoned"
                    : name == GameOverReason.CASH_OUT?.GetName() ? "The expedition ends here"
                    : s.Title;
                try { s.Lines.Add("Score: " + score.GetTotalScore()); } catch (Exception e) { Once("total", e); }
            }
            s.Text = "The results are on the Shared Screen. When everyone is ready, Continue is pressed for you.";
            return s;
        }

        private ScreenRead ReadTutorial()
        {
            TutorialArchiveWidgetBhv w = Find(ref _tutorial);
            if (w == null) return null;
            TutorialType type = null;
            var screen = s_tutorialScreen.GetValue(w) as UiScreenBhv;
            var p = screen == null ? null : screen.PushParams as TutorialArchivePushParams;
            if (p != null) type = p.m_type;
            if (type == null)
            {
                var picked = s_tutorialSelected.GetValue(w) as GameObject;
                TutorialArchiveOptionBhv option = picked == null ? null : picked.GetComponent<TutorialArchiveOptionBhv>();
                if (option != null) type = s_optionType.GetValue(option) as TutorialType;
            }
            var s = new ScreenRead { Kind = ScreenKinds.Tutorial, Title = "Tutorial" };
            if (type == null) { s.Key = "tutorial:?"; s.Text = "A tutorial is open on the Shared Screen."; return s; }
            s.Key = "tutorial:" + type.m_eventId;
            s.Title = Local("tutorial_t" + type.m_eventId + "_title") ?? Words(type.GetName());
            string body = Local("tutorial_t" + type.m_eventId + "_description");
            if (body != null)
            {
                // Written for a mouse and keyboard ("[DRAG]", "[SHIFT-<mouse picture>]"): TutorialText makes it readable on a phone.
                var pictures = new List<string>();
                foreach (string part in body.Replace("\\n", "\n").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = TutorialText.ForPhones(Inputs(part), pictures);
                    if (line.Length > 0 && s.Lines.Count < 12) s.Lines.Add(line);
                }
                if (pictures.Count > 0) try { Icons.IconHarvester.RequestUi(pictures); } catch { }
            }
            return s;
        }

        /// <summary>The picker only exists at the Altar; away from it the scene is searched at most every 2 s.</summary>
        private bool MemoryOpen()
        {
            try
            {
                if (_memory == null || !_memory.isActiveAndEnabled)
                {
                    float now = Time.unscaledTime;
                    if (now < _memorySearchAt) return false;
                    _memorySearchAt = now + 2f;
                }
                AltarMemorySelectionPanelBhv p = Find(ref _memory);
                return p != null && p.IsActive;
            }
            catch (Exception e) { Once("memory open", e); return false; }
        }
        private float _memorySearchAt;

        private ScreenRead ReadMemory()
        {
            AltarMemorySelectionPanelBhv panel = Find(ref _memory);
            if (panel == null) return null;
            var slot = s_panelMemory.GetValue(panel) as AltarMemoryBhv;
            var actor = slot == null ? null : s_memoryActor.GetValue(slot) as ActorInstance;
            var s = new ScreenRead { Kind = ScreenKinds.Memory, Title = "Choose a memory" };
            if (actor != null) { s.Hero = actor.ActorGuid; s.HeroName = actor.ActorName; s.Title = "Choose a memory for " + TextClean.Plain(actor.ActorName, "this hero"); }
            s.Key = "memory:" + s.Hero + (panel.IsRerolling ? ":reroll" : "");
            s.Text = "The memory goes with this hero into the next expedition.";
            foreach (AltarSelectMemoryBhv choice in Choices(panel))
            {
                var item = s_choiceItem.GetValue(choice) as IReadOnlyItemInstance;
                ItemLine line = ItemUtils.IsValid(item) ? GamePartyApi.ReadShopItem(item, s.Options.Count) : null;
                if (line == null) continue;
                s.Options.Add(new ScreenOption { Id = s.Options.Count + ":" + line.Id, Name = line.Name, Desc = line.Description, ItemId = line.Id });
            }
            return s.Options.Count == 0 ? null : s;
        }

        private static List<AltarSelectMemoryBhv> Choices(AltarMemorySelectionPanelBhv panel)
        {
            var list = new List<AltarSelectMemoryBhv>();
            var objects = panel == null ? null : s_panelObjects.GetValue(panel) as List<GameObject>;
            if (objects == null) return list;
            foreach (GameObject o in objects)
            {
                AltarSelectMemoryBhv c = o == null || !o.activeInHierarchy ? null : o.GetComponent<AltarSelectMemoryBhv>();
                if (c != null) list.Add(c);
            }
            return list;
        }

        // ------------------------------------------------------------ act

        public string Continue(ScreenRead screen)
        {
            string what = screen.Key ?? "";
            return Act("continue " + what, () =>
            {
                CommonUiBhv ui = Ui;
                if (ui == null) return "The Shared Screen is not ready";
                if (ui.IsConfirmationDialogActive) return "The game is asking something on the Shared Screen";
                bool any = what.StartsWith("stuck:read-error", StringComparison.Ordinal);
                if ((what.StartsWith("runEnd:", StringComparison.Ordinal) || what == "stuck:results" || any) && ui.IsGameResultsActive) return PressResults();
                if ((what.StartsWith("tutorial:", StringComparison.Ordinal) || what == "stuck:tutorial" || any) && ui.IsTutorialArchiveDisplaying) return CloseTutorial();
                if ((what == "stuck:memory" || any) && MemoryOpen()) { Find(ref _memory).Close(false); return null; }
                return "That screen has already moved on";
            });
        }

        public string Choose(ScreenRead screen, string optionId)
        {
            return Act("choose memory", () =>
            {
                if (!MemoryOpen()) return "The memories are no longer shown";
                List<AltarSelectMemoryBhv> choices = Choices(_memory);
                int index;
                int colon = (optionId ?? "").IndexOf(':');
                if (colon <= 0 || !int.TryParse(optionId.Substring(0, colon), out index)) return "That memory is no longer offered";
                // The index counts readable choices only, as in ReadMemory.
                int n = 0;
                foreach (AltarSelectMemoryBhv c in choices)
                {
                    var item = s_choiceItem.GetValue(c) as IReadOnlyItemInstance;
                    if (!ItemUtils.IsValid(item)) continue;
                    if (n++ != index) continue;
                    if (item.GetItemDefinition().m_id != optionId.Substring(colon + 1)) return "That memory is no longer offered";
                    c.SelectMemory(); // the game's own choice button
                    return null;
                }
                return "That memory is no longer offered";
            });
        }

        private string Act(string what, Func<string> work)
        {
            try
            {
                using (NativeInputGuard.Trusted())
                {
                    string r = work();
                    Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][screens] " + what + " from a phone: " + (r ?? "done"));
                    return r;
                }
            }
            catch (Exception e) { Once(what, e); return "The game reported an error. Use the Shared Screen"; }
        }

        private string PressResults()
        {
            GameOverScreenWidgetBhv w = Find(ref _results);
            var button = w == null ? null : s_continue.GetValue(w) as GameObject;
            if (button == null || !button.activeInHierarchy) return "The results are still being shown. Try again in a moment";
            return Press(button) ? null : "The game did not take the press. Use the Shared Screen";
        }

        private string CloseTutorial()
        {
            TutorialArchiveWidgetBhv w = Find(ref _tutorial);
            var screen = w == null ? null : s_tutorialScreen.GetValue(w) as UiScreenBhv;
            if (screen == null) return "The tutorial could not be closed. Use the Shared Screen";
            screen.TryCloseScreen(); // what the game's own close button and Esc do
            return null;
        }

        /// <summary>The same press a click gives: the button's own handler, else the click and submit events.</summary>
        private static bool Press(GameObject target)
        {
            var b = target.GetComponent<UnityEngine.UI.Button>();
            if (b != null && b.interactable) { b.onClick.Invoke(); return true; }
            EventSystem es = EventSystem.current;
            if (es == null) return false;
            var data = new PointerEventData(es) { button = PointerEventData.InputButton.Left };
            if (ExecuteEvents.Execute(target, data, ExecuteEvents.pointerClickHandler)) return true;
            return ExecuteEvents.Execute(target, new BaseEventData(es), ExecuteEvents.submitHandler);
        }

        // ------------------------------------------------------------ words

        private static string Local(string key)
        {
            try
            {
                string text = Singleton<Localization>.Instance.GetString(key);
                return string.IsNullOrEmpty(text) || text.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ? null : text;
            }
            catch { return null; }
        }

        /// <summary>"Press [@{Move:positive}] once" -> "Press “Move” once": the game's key pictures as the action's name.</summary>
        private static string Inputs(string s)
        {
            return InputName.Replace(s, m => "“" + InputPart.Replace(m.Groups[1].Value, x => x.Groups[1].Value) + "”");
        }

        private static string Words(string id)
        {
            id = (id ?? "").Replace('_', ' ').Trim().ToLowerInvariant();
            return id.Length == 0 ? "Tutorial" : char.ToUpperInvariant(id[0]) + id.Substring(1);
        }
    }
}
