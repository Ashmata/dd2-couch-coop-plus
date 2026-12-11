namespace Dd2CouchCoopPlus.Plugin.Coop.Decisions
{
    /// <summary>An open ready check, as the host panel shows it.</summary>
    public sealed class HostReadyCheck
    {
        public int Id;
        public string Title, Button;
        public bool CanDecline, HostIsReady;
    }
}
