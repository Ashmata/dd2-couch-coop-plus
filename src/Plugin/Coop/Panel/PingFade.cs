namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// When the ping line under the fight banner shows and how strongly. The hub only says "this line, for now"
    /// (<see cref="CoopHub.SignalLine"/>, null once its time is up); this remembers the last line so it can fade out
    /// instead of vanishing. Unity-free, so tests/Bridge can check it.
    /// </summary>
    public sealed class PingFade
    {
        public const float InSeconds = 0.25f, OutSeconds = 0.6f;

        private float _since, _gone = -1f;

        /// <summary>The line on screen (may be fading out), or null.</summary>
        public string Text { get; private set; }

        /// <summary>Once per frame, on the layout pass: the hub's line right now and the time in seconds.</summary>
        public void Take(string line, float now)
        {
            if (!string.IsNullOrEmpty(line))
            {
                if (line != Text) _since = now; // a new line fades in; the same one again just stays
                Text = line;
                _gone = -1f;
            }
            else if (Text != null && _gone < 0f) _gone = now;
        }

        /// <summary>0 to 1. Reduced motion: on or off, no fading. Clears <see cref="Text"/> once fully gone.</summary>
        public float Opacity(float now, bool reducedMotion)
        {
            if (Text == null) return 0f;
            float k;
            if (_gone >= 0f)
            {
                k = reducedMotion ? 0f : 1f - (now - _gone) / OutSeconds;
                if (k <= 0f) { Text = null; _gone = -1f; return 0f; }
            }
            else k = reducedMotion ? 1f : (now - _since) / InSeconds;
            if (k >= 1f) return 1f;
            if (k <= 0f) return 0f;
            return k * k * (3f - 2f * k);
        }
    }
}
