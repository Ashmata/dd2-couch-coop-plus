using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The sounds of a dice roll: the mod's own drum roll (the game's Drummer attack plays but cannot be heard here), then
    /// the game's critical hit; a softer sound for a tie. Rolls happen outside fights too (forks, the Inn), where the game
    /// unloads or mutes its fight sounds, so the hit is loaded again, placed at the listener and sent to the master bus. If it still cannot be heard a moment later, a sound made here is played instead. Never throws.
    /// </summary>
    internal static class DiceSound
    {
        private const string Prefix = "[Dd2CouchCoopPlus][coop] dice sound: ";
        private const int Rate = 44100;

        private sealed class Voice
        {
            public string Name;
            public FMOD.Studio.EventInstance Event;
            public float Started;
            public bool Routed, Judged, Own;
            public Func<short[]> Make;
            public FMOD.Sound Sound;      // made once, then kept
            public FMOD.Channel Channel;
        }

        private static readonly Voice s_roll = new Voice { Name = "drum roll", Make = ReadRoll };
        private static readonly Voice s_hit = new Voice { Name = "reveal", Make = MakeHit };
        private static float s_testHitAt = -1f;

        /// <summary>The throw. Runs until <see cref="Reveal"/> or <see cref="Stop"/>.</summary>
        public static void Roll()
        {
            Load("battle");
            Halt(s_roll);
            PlayOwn(s_roll);
        }

        public static void Reveal(bool tie)
        {
            Halt(s_roll);
            Start(s_hit, () => FMODUnity.RuntimeManager.GetEventDescription(tie ? Assets.Code.Audio.AudioPathsBhv.StoryNeutralOutcome : Assets.Code.Audio.AudioPathsBhv.CritHero));
        }

        public static void Stop() { Halt(s_roll); }

        /// <summary>Test key: the whole sequence without a vote.</summary>
        public static void Test()
        {
            Roll();
            s_testHitAt = Time.unscaledTime + 2.6f;
        }

        /// <summary>Once a frame.</summary>
        public static void Tick()
        {
            if (s_testHitAt > 0f && Time.unscaledTime >= s_testHitAt) { s_testHitAt = -1f; Reveal(false); }
            Follow(s_hit);
        }

        private static void Load(string bank)
        {
            try { if (!FMODUnity.RuntimeManager.HasBankLoaded(bank)) FMODUnity.RuntimeManager.LoadBank(bank, true); }
            catch (Exception e) { Say("bank " + bank + " not loaded: " + e.GetType().Name + " " + e.Message); }
        }

        private static void Start(Voice v, Func<FMOD.Studio.EventDescription> find)
        {
            Halt(v);
            v.Started = Time.unscaledTime;
            v.Routed = v.Judged = v.Own = false;
            try
            {
                FMOD.RESULT r = find().createInstance(out v.Event);
                if (r != FMOD.RESULT.OK) throw new InvalidOperationException("createInstance " + r);
                FMOD.ATTRIBUTES_3D ear;
                if (FMODUnity.RuntimeManager.StudioSystem.getListenerAttributes(0, out ear) == FMOD.RESULT.OK) v.Event.set3DAttributes(ear);
                r = v.Event.start();
                if (r != FMOD.RESULT.OK) throw new InvalidOperationException("start " + r);
            }
            catch (Exception e)
            {
                Say(v.Name + ": the game's sound is not available (" + e.GetType().Name + " " + e.Message + ")");
                PlayOwn(v);
            }
        }

        private static void Follow(Voice v)
        {
            if (v.Own || v.Judged || !v.Event.isValid()) return;
            try
            {
                FMOD.ChannelGroup group;
                bool has = v.Event.getChannelGroup(out group) == FMOD.RESULT.OK && group.hasHandle();
                if (has && !v.Routed)
                {
                    // Past the fight sounds' own bus, but still under the player's master volume.
                    FMOD.Studio.Bus master;
                    FMOD.ChannelGroup top;
                    if (FMODUnity.RuntimeManager.StudioSystem.getBus("bus:/", out master) == FMOD.RESULT.OK && master.getChannelGroup(out top) == FMOD.RESULT.OK)
                        v.Routed = top.addGroup(group) == FMOD.RESULT.OK;
                }
                if (Time.unscaledTime - v.Started < 0.3f) return;
                v.Judged = true;
                float heard = 0f;
                int playing = 0;
                if (has) { group.getAudibility(out heard); group.getNumChannels(out playing); }
                FMOD.Studio.PLAYBACK_STATE state;
                v.Event.getPlaybackState(out state);
                Say(v.Name + ": game sound, state " + state + ", audibility " + heard.ToString("0.00") + ", routed " + v.Routed);
                if (!has || heard < 0.02f || state == FMOD.Studio.PLAYBACK_STATE.STOPPED) PlayOwn(v);
            }
            catch (Exception e)
            {
                v.Judged = true;
                Say(v.Name + ": " + e.GetType().Name + " " + e.Message);
                PlayOwn(v);
            }
        }

        private static void Halt(Voice v)
        {
            try
            {
                if (v.Event.isValid())
                {
                    v.Event.stop(FMOD.Studio.STOP_MODE.IMMEDIATE);
                    v.Event.release();
                }
                v.Event.clearHandle();
                if (v.Own) FadeOut(v.Channel);
                v.Own = false;
            }
            catch { }
        }

        /// <summary>Gone in 0.3 s: a drum that is cut off dead sounds fake.</summary>
        private static void FadeOut(FMOD.Channel channel)
        {
            ulong own, now;
            int rate, raw;
            FMOD.SPEAKERMODE mode;
            if (FMODUnity.RuntimeManager.CoreSystem.getSoftwareFormat(out rate, out mode, out raw) != FMOD.RESULT.OK || channel.getDSPClock(out own, out now) != FMOD.RESULT.OK) { channel.stop(); return; }
            ulong end = now + (ulong)(rate * 0.3f);
            channel.addFadePoint(now, 1f);
            channel.addFadePoint(end, 0f);
            if (channel.setDelay(0, end, true) != FMOD.RESULT.OK) channel.stop();
        }

        // ---------------------------------------------------------------- the mod's own

        private static void PlayOwn(Voice v)
        {
            try
            {
                if (v.Event.isValid()) { v.Event.stop(FMOD.Studio.STOP_MODE.IMMEDIATE); v.Event.release(); v.Event.clearHandle(); }
                FMOD.System core = FMODUnity.RuntimeManager.CoreSystem;
                FMOD.RESULT r;
                if (!v.Sound.hasHandle())
                {
                    short[] pcm = v.Make();
                    var bytes = new byte[pcm.Length * 2];
                    Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                    var info = new FMOD.CREATESOUNDEXINFO
                    {
                        cbsize = Marshal.SizeOf(typeof(FMOD.CREATESOUNDEXINFO)), length = (uint)bytes.Length, numchannels = 1, defaultfrequency = Rate, format = FMOD.SOUND_FORMAT.PCM16
                    };
                    r = core.createSound(bytes, FMOD.MODE.OPENMEMORY | FMOD.MODE.OPENRAW | FMOD.MODE.CREATESAMPLE | FMOD.MODE._2D, ref info, out v.Sound);
                    if (r != FMOD.RESULT.OK) throw new InvalidOperationException("createSound " + r);
                }
                FMOD.ChannelGroup top;
                core.getMasterChannelGroup(out top);
                r = core.playSound(v.Sound, top, false, out v.Channel);
                if (r != FMOD.RESULT.OK) throw new InvalidOperationException("playSound " + r);
                float volume = 1f;
                FMOD.Studio.Bus master;
                if (FMODUnity.RuntimeManager.StudioSystem.getBus("bus:/", out master) == FMOD.RESULT.OK) master.getVolume(out volume);
                v.Channel.setVolume(0.7f * Mathf.Clamp01(volume));
                v.Own = true;
                Say(v.Name + ": playing the mod's own sound");
            }
            catch (Exception e) { Say(v.Name + ": no sound at all: " + e.GetType().Name + " " + e.Message); }
        }

        /// <summary>A real timpani roll over a bass drum (see THIRD-PARTY-NOTICES.md): grows for 2.6 s, then dies away.</summary>
        private static short[] ReadRoll()
        {
            var here = typeof(DiceSound).Assembly;
            string name = Array.Find(here.GetManifestResourceNames(), x => x.EndsWith("drumroll.wav", StringComparison.Ordinal));
            using (var from = here.GetManifestResourceStream(name))
            using (var to = new System.IO.MemoryStream())
            {
                from.CopyTo(to);
                var pcm = new short[(to.Length - 44) / 2]; // 44 bytes of header, then mono 16 bit
                Buffer.BlockCopy(to.ToArray(), 44, pcm, 0, pcm.Length * 2);
                return pcm;
            }
        }

        /// <summary>A deep drum hit with a short crash and a long tail.</summary>
        private static short[] MakeHit()
        {
            var rnd = new System.Random(7);
            var x = new float[2 * Rate];
            for (int i = 0; i < x.Length; i++)
            {
                float t = i / (float)Rate;
                // Pitch falls from 120 to 45 Hz; this is its running phase.
                float phase = 2f * Mathf.PI * (45f * t + 75f / 14f * (1f - Mathf.Exp(-14f * t)));
                x[i] = 0.9f * Mathf.Sin(phase) * Mathf.Exp(-t * 3.2f) + 0.45f * (float)(rnd.NextDouble() * 2 - 1) * Mathf.Exp(-t * 9f);
            }
            return Pcm(x);
        }

        private static short[] Pcm(float[] x)
        {
            float peak = 0.01f;
            foreach (float s in x) peak = Mathf.Max(peak, Mathf.Abs(s));
            var pcm = new short[x.Length];
            for (int i = 0; i < x.Length; i++) pcm[i] = (short)(30000f * x[i] / peak);
            return pcm;
        }

        private static void Say(string text) { Plugin.Log?.LogInfo(Prefix + text); }
    }
}
