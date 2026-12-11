using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Typed codes on the game's own web server (docs/typed-code.md, "Home network"): hands each <c>/ws?code=</c>
    /// guest to the desk whose code is live now, and keeps it with that desk until it leaves. Network threads call it.
    /// </summary>
    public sealed class CodeDoor : ICodeDoor
    {
        private readonly Func<TypedCodeDesk> _desk;
        private readonly Dictionary<string, TypedCodeDesk> _at = new Dictionary<string, TypedCodeDesk>();

        /// <param name="desk">The desk to use for a new guest; null = no typed codes now.</param>
        public CodeDoor(Func<TypedCodeDesk> desk) { _desk = desk; }

        public void Arrive(string guest, string firstHalf, Action<string> send, Action<int> close)
        {
            TypedCodeDesk d = _desk();
            if (d == null) { close(TypedCodeDesk.CloseNoCode); return; }
            lock (_at) _at[guest] = d;
            d.ArriveHere(guest, firstHalf, send, close);
        }

        public void Message(string guest, string text)
        {
            TypedCodeDesk d;
            lock (_at) _at.TryGetValue(guest, out d);
            if (d != null) d.Message(guest, text);
        }

        public void Left(string guest)
        {
            TypedCodeDesk d;
            lock (_at) { if (_at.TryGetValue(guest, out d)) _at.Remove(guest); }
            if (d != null) d.Left(guest);
        }
    }
}
