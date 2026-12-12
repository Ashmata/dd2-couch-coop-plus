using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The game window's unique title while a screen share starts (Coop/ShareTitle.cs), game-free.</summary>
    public class ShareTitleTests
    {
        private sealed class FakeTitles : IWindowTitles
        {
            public readonly Dictionary<long, string> Titles = new Dictionary<long, string>();
            public bool RefuseSet, IgnoreSet;
            public int Sets;
            public string Get(long h) { string t; return Titles.TryGetValue(h, out t) ? t : null; }
            public bool Set(long h, string t)
            {
                Sets++;
                if (RefuseSet || !Titles.ContainsKey(h)) return false;
                if (!IgnoreSet) Titles[h] = t;
                return true;
            }
        }

        private const long Game = 4242;
        private static readonly DateTime T0 = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

        private static FakeTitles Win() { var f = new FakeTitles(); f.Titles[Game] = "Darkest Dungeon II"; f.Titles[99] = "Darkest Dungeon II – decoy"; return f; }

        [Fact]
        public void Lock_gives_a_unique_ascii_title_that_no_decoy_contains_and_restore_puts_the_original_back()
        {
            var w = Win();
            var lk = new ShareTitleLock(w);
            string t = lk.Lock(Game, T0);
            Assert.NotNull(t);
            Assert.StartsWith(ShareTitleLock.Base, t);
            Assert.Equal(ShareTitleLock.Base.Length + 8, t.Length);
            Assert.True(ShareBrowser.TitleUsable(t));                               // fits the browser switch
            Assert.Equal(t, w.Titles[Game]);
            Assert.DoesNotContain(t, w.Titles[99]);                                 // the decoy cannot match the switch any more
            Assert.True(lk.Active);
            Assert.True(lk.Restore());
            Assert.Equal("Darkest Dungeon II", w.Titles[Game]);
            Assert.False(lk.Active);
            Assert.True(lk.Restore());                                              // twice is harmless
            Assert.Equal("Darkest Dungeon II", w.Titles[Game]);
        }

        [Fact]
        public void Each_lock_has_a_fresh_token_and_a_second_lock_never_saves_the_changed_title_as_original()
        {
            var w = Win();
            var lk = new ShareTitleLock(w);
            string a = lk.Lock(Game, T0), b = lk.Lock(Game, T0);
            Assert.NotEqual(a, b);
            lk.Restore();
            Assert.Equal("Darkest Dungeon II", w.Titles[Game]);
        }

        [Fact]
        public void When_Windows_refuses_or_ignores_the_change_nothing_is_locked_and_the_title_is_unchanged()
        {
            var w = Win(); w.RefuseSet = true;
            var lk = new ShareTitleLock(w);
            Assert.Null(lk.Lock(Game, T0));
            Assert.False(lk.Active);
            Assert.Equal("Darkest Dungeon II", w.Titles[Game]);

            var w2 = Win(); w2.IgnoreSet = true;
            var lk2 = new ShareTitleLock(w2);
            Assert.Null(lk2.Lock(Game, T0));
            Assert.Equal("Darkest Dungeon II", w2.Titles[Game]);

            Assert.Null(new ShareTitleLock(Win()).Lock(0, T0));                      // no window
            Assert.Null(new ShareTitleLock(Win()).Lock(7, T0));                      // a window that is gone
        }

        [Fact]
        public void A_stale_lock_restores_itself_after_the_time_limit()
        {
            var w = Win();
            var lk = new ShareTitleLock(w, () => "abcd1234");
            Assert.Equal(ShareTitleLock.Base + "abcd1234", lk.Lock(Game, T0));
            Assert.False(lk.RestoreIfStale(T0.AddSeconds(ShareTitleLock.MaxSeconds - 1)));
            Assert.True(lk.Active);
            Assert.True(lk.RestoreIfStale(T0.AddSeconds(ShareTitleLock.MaxSeconds)));
            Assert.Equal("Darkest Dungeon II", w.Titles[Game]);
        }

        [Fact]
        public void Tokens_are_eight_lowercase_letters_or_digits()
        {
            var seen = new HashSet<string>();
            for (int i = 0; i < 50; i++)
            {
                string t = ShareTitleLock.NewToken();
                Assert.Matches("^[a-z0-9]{8}$", t);
                seen.Add(t);
            }
            Assert.True(seen.Count > 45);
        }

        [Fact]
        public void The_capture_id_gives_the_window_handle_for_the_log()
        {
            long h;
            Assert.True(ShareBrowser.TryHandleOfSource("window:4242:0", out h));
            Assert.Equal(4242, h);
            Assert.False(ShareBrowser.TryHandleOfSource("screen:0:0", out h));
            Assert.False(ShareBrowser.TryHandleOfSource(null, out h));
            Assert.False(ShareBrowser.TryHandleOfSource("window:x:0", out h));
        }
    }
}
