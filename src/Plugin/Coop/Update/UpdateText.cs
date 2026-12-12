using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Update
{
    public enum UpdateChoice { Notes, Install, Cancel, Retry, Dismiss }

    /// <summary>The update line's words and links, the same in the themed and the plain panel.</summary>
    public static class UpdateText
    {
        public static string Line(UpdateView v)
        {
            switch (v.Phase)
            {
                case UpdatePhase.Available: return "Update available: " + v.Version;
                case UpdatePhase.Downloading: return "Downloading " + v.Version + (v.Percent >= 0 ? "… " + v.Percent + "%" : "…");
                case UpdatePhase.Ready: return v.Version + " installs when you close the game";
                case UpdatePhase.Failed: return "Update failed: " + (v.Problem ?? "unknown reason");
            }
            return v.UpdatedTo != null ? "Updated to " + v.UpdatedTo : null;
        }

        public static List<UpdateChoice> Choices(UpdateView v)
        {
            var c = new List<UpdateChoice>();
            bool notes = !string.IsNullOrEmpty(v.Notes);
            switch (v.Phase)
            {
                case UpdatePhase.Available:
                    if (notes) c.Add(UpdateChoice.Notes);
                    c.Add(UpdateChoice.Install);
                    c.Add(UpdateChoice.Dismiss);
                    return c;
                case UpdatePhase.Downloading:
                case UpdatePhase.Ready:
                    if (notes) c.Add(UpdateChoice.Notes);
                    c.Add(UpdateChoice.Cancel);
                    return c;
                case UpdatePhase.Failed:
                    c.Add(UpdateChoice.Retry);
                    c.Add(UpdateChoice.Dismiss);
                    return c;
            }
            if (v.UpdatedTo != null) c.Add(UpdateChoice.Dismiss);
            return c;
        }

        public static string Label(UpdateChoice c)
        {
            switch (c)
            {
                case UpdateChoice.Notes: return "What's new";
                case UpdateChoice.Install: return "Update when I close the game";
                case UpdateChoice.Cancel: return "Cancel";
                case UpdateChoice.Retry: return "Try again";
                default: return "Dismiss";
            }
        }
    }
}
