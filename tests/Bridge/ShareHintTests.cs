using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Screen share in exclusive full screen may capture black: the F8 panel says so once a share starts.</summary>
    public class ShareHintTests
    {
        [Fact]
        public void Hint_shows_in_exclusive_full_screen_once_the_share_starts()
        {
            Assert.Equal(CoopHub.ExclusiveFullScreenHint, CoopHub.ShareHint(new ShareStatus { PageOpen = true }, false, true));
            Assert.Equal(CoopHub.ExclusiveFullScreenHint, CoopHub.ShareHint(new ShareStatus { PageOpen = true, On = true }, false, true));
            Assert.Equal(CoopHub.ExclusiveFullScreenHint, CoopHub.ShareHint(null, true, true));   // the share window opened, page not there yet
            Assert.StartsWith("Switch to borderless or windowed for screen share", CoopHub.ExclusiveFullScreenHint);
        }

        [Fact]
        public void No_hint_when_borderless_or_windowed_or_not_sharing()
        {
            Assert.Null(CoopHub.ShareHint(new ShareStatus { PageOpen = true, On = true }, true, false));
            Assert.Null(CoopHub.ShareHint(new ShareStatus(), false, true));
            Assert.Null(CoopHub.ShareHint(null, false, true));
        }
    }
}
