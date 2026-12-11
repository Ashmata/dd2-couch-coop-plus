using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>
    /// One RFC 6455 WebSocket connection after the HTTP upgrade has been answered.
    /// Text frames only. No UnityEngine references: runs in the game and in the test harness.
    ///
    /// Threads: the caller's thread runs <see cref="ReadLoop"/> (blocking); a private
    /// background thread writes. <see cref="SendText"/> and <see cref="Close"/> never block
    /// on the network, so they are safe to call from the game's main thread.
    /// </summary>
    internal sealed class WebSocketConnection
    {
        public const int MaxMessageBytes = 8 * 1024;
        /// <summary>
        /// Incoming limit for sealed connections: an 8 KB message grows to ceil((40 + 8192) * 4 / 3) = 10976
        /// characters once sealed (docs/sealed-channel.md).
        /// </summary>
        public const int MaxSealedMessageBytes = 10976;
        /// <summary>Largest text the server will queue for a client. A sealed 256 KB view is about 342 KB of text.</summary>
        public const int MaxOutgoingBytes = 512 * 1024;
        public const int MaxMessagesPerSecond = 30;
        private const int MaxQueuedFrames = 256;
        private const int IdleTimeoutMs = 30000;
        private const int SendTimeoutMs = 5000;
        private const int DrainMs = 1500;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public readonly int Id;
        private readonly Socket _socket;
        private readonly Action<string> _log;
        private readonly int _maxMessageBytes;
        private readonly Queue<byte[]> _outbox = new Queue<byte[]>();
        private readonly object _gate = new object();
        private bool _closeQueued;
        private bool _dead;
        private Thread _writer;

        // Rate limit window.
        private long _windowStart;
        private int _windowCount;

        /// <summary>Close code seen or sent, for logging. 1006 = dropped without a close frame.</summary>
        public int CloseCode = 1006;

        public WebSocketConnection(int id, Socket socket, Action<string> log, int maxMessageBytes = MaxMessageBytes)
        {
            Id = id;
            _socket = socket;
            _log = log ?? (s => { });
            _maxMessageBytes = maxMessageBytes > 0 ? maxMessageBytes : MaxMessageBytes;
        }

        public void StartWriter()
        {
            _socket.SendTimeout = SendTimeoutMs;
            _socket.ReceiveTimeout = IdleTimeoutMs;
            _writer = new Thread(WriteLoop) { IsBackground = true, Name = "dd2ss-ws-write-" + Id };
            _writer.Start();
        }

        /// <summary>Queue a text message. Returns false if the connection is closing or dead.</summary>
        public bool SendText(string text)
        {
            byte[] payload = Encoding.UTF8.GetBytes(text ?? "");
            if (payload.Length > MaxOutgoingBytes)
            {
                _log("conn " + Id + " outgoing message of " + payload.Length + " bytes is over the limit; not sent");
                return false;
            }
            return Enqueue(BuildFrame(0x1, payload), false);
        }

        /// <summary>Queue a close frame. The socket is released once the peer answers or goes idle.</summary>
        public void Close(int code, string reason)
        {
            var r = Encoding.UTF8.GetBytes(reason ?? "");
            if (r.Length > 100) Array.Resize(ref r, 100);
            var payload = new byte[2 + r.Length];
            payload[0] = (byte)(code >> 8);
            payload[1] = (byte)code;
            Buffer.BlockCopy(r, 0, payload, 2, r.Length);
            bool first;
            lock (_gate) first = !_closeQueued && !_dead;
            if (first) CloseCode = code;
            Enqueue(BuildFrame(0x8, payload), true);
        }

        /// <summary>Hard stop: close the socket now. Safe from any thread, safe to repeat.</summary>
        public void Abort()
        {
            lock (_gate)
            {
                _dead = true;
                _outbox.Clear();
                Monitor.PulseAll(_gate);
            }
            try { _socket.Close(); } catch { }
        }

        private bool Enqueue(byte[] frame, bool isClose)
        {
            bool overflow = false;
            lock (_gate)
            {
                if (_dead || _closeQueued) return false;
                if (_outbox.Count >= MaxQueuedFrames) overflow = true;
                else
                {
                    _outbox.Enqueue(frame);
                    if (isClose) _closeQueued = true;
                    Monitor.Pulse(_gate);
                }
            }
            if (overflow)
            {
                _log("conn " + Id + " send queue full (client not reading); dropping connection");
                Abort();
                return false;
            }
            return true;
        }

        private void WriteLoop()
        {
            try
            {
                while (true)
                {
                    byte[] frame;
                    lock (_gate)
                    {
                        while (_outbox.Count == 0 && !_dead) Monitor.Wait(_gate);
                        if (_dead) return;
                        frame = _outbox.Dequeue();
                    }
                    int sent = 0;
                    while (sent < frame.Length)
                        sent += _socket.Send(frame, sent, frame.Length - sent, SocketFlags.None);
                    if ((frame[0] & 0x0F) == 0x8)
                    {
                        // Close frame sent: stop sending, let the reader see the peer's answer.
                        try { _socket.Shutdown(SocketShutdown.Send); } catch { }
                        return;
                    }
                }
            }
            catch (Exception)
            {
                Abort();
            }
        }

        /// <summary>
        /// Blocks reading frames until the connection ends. <paramref name="onText"/> is invoked
        /// on this (network) thread for each complete text message.
        /// </summary>
        public void ReadLoop(Action<string> onText)
        {
            var head = new byte[8];
            try
            {
                while (true)
                {
                    if (!ReadExact(head, 0, 2)) return;
                    bool fin = (head[0] & 0x80) != 0;
                    int rsv = head[0] & 0x70;
                    int opcode = head[0] & 0x0F;
                    bool masked = (head[1] & 0x80) != 0;
                    long len = head[1] & 0x7F;

                    if (rsv != 0 || !masked) { Fail(1002, "protocol error"); return; }
                    bool control = opcode >= 0x8;
                    if (control && (len > 125 || !fin)) { Fail(1002, "bad control frame"); return; }

                    if (len == 126)
                    {
                        if (!ReadExact(head, 0, 2)) return;
                        len = (head[0] << 8) | head[1];
                    }
                    else if (len == 127)
                    {
                        if (!ReadExact(head, 0, 8)) return;
                        len = 0;
                        for (int i = 0; i < 8; i++) len = (len << 8) | head[i];
                        if (len < 0) { Fail(1002, "bad length"); return; }
                    }

                    if (!control && (opcode != 0x1 || !fin))
                    {
                        // Binary, continuation or fragmented: not supported in this server.
                        Fail(opcode == 0x1 || opcode == 0x0 || opcode == 0x2 ? 1003 : 1002, "text, unfragmented only");
                        return;
                    }
                    if (len > _maxMessageBytes) { Fail(1009, "message too big"); return; }

                    var mask = new byte[4];
                    if (!ReadExact(mask, 0, 4)) return;
                    var payload = new byte[(int)len];
                    if (!ReadExact(payload, 0, payload.Length)) return;
                    for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];

                    if (!WithinRate()) { Fail(1008, "too many messages"); return; }

                    switch (opcode)
                    {
                        case 0x1:
                            string text;
                            try { text = StrictUtf8.GetString(payload); }
                            catch (ArgumentException) { Fail(1007, "bad utf-8"); return; }
                            onText(text);
                            break;
                        case 0x8:
                            int code = payload.Length >= 2 ? (payload[0] << 8) | payload[1] : 1005;
                            bool weStarted;
                            lock (_gate) weStarted = _closeQueued;
                            if (!weStarted)
                            {
                                CloseCode = code;
                                // Echo the close (1005 "no code" must not be put on the wire).
                                Close(code == 1005 ? 1000 : code, "");
                                CloseCode = code;
                                WaitForWriter();
                            }
                            return;
                        case 0x9:
                            Enqueue(BuildFrame(0xA, payload), false);
                            break;
                        case 0xA:
                            break; // unsolicited pong: ignore
                        default:
                            Fail(1002, "unknown opcode");
                            return;
                    }
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                Abort();
            }
        }

        /// <summary>Send a close frame, then swallow whatever the peer still sends so it can read our close.</summary>
        private void Fail(int code, string reason)
        {
            Close(code, reason);
            WaitForWriter();
            // Closing a socket with unread input makes Windows send a reset, which can
            // destroy our close frame before the browser reads it. Drain briefly instead.
            try
            {
                var junk = new byte[2048];
                var until = DateTime.UtcNow.AddMilliseconds(DrainMs);
                while (true)
                {
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) break;
                    _socket.ReceiveTimeout = left;
                    if (_socket.Receive(junk, 0, junk.Length, SocketFlags.None) <= 0) break;
                }
            }
            catch { }
        }

        private void WaitForWriter()
        {
            var w = _writer;
            if (w != null && w != Thread.CurrentThread)
            {
                try { w.Join(SendTimeoutMs + 500); } catch { }
            }
        }

        private bool WithinRate()
        {
            long now = DateTime.UtcNow.Ticks;
            if (now - _windowStart >= TimeSpan.TicksPerSecond || now < _windowStart)
            {
                _windowStart = now;
                _windowCount = 0;
            }
            return ++_windowCount <= MaxMessagesPerSecond;
        }

        private bool ReadExact(byte[] buf, int offset, int count)
        {
            while (count > 0)
            {
                int n = _socket.Receive(buf, offset, count, SocketFlags.None);
                if (n <= 0) return false;
                offset += n;
                count -= n;
            }
            return true;
        }

        /// <summary>Server-to-client frames are never masked.</summary>
        internal static byte[] BuildFrame(int opcode, byte[] payload)
        {
            int n = payload.Length;
            byte[] f;
            int o;
            if (n < 126)
            {
                f = new byte[2 + n];
                f[1] = (byte)n;
                o = 2;
            }
            else if (n <= 0xFFFF)
            {
                f = new byte[4 + n];
                f[1] = 126;
                f[2] = (byte)(n >> 8);
                f[3] = (byte)n;
                o = 4;
            }
            else
            {
                f = new byte[10 + n];
                f[1] = 127;
                long l = n;
                for (int i = 0; i < 8; i++) f[2 + i] = (byte)(l >> (8 * (7 - i)));
                o = 10;
            }
            f[0] = (byte)(0x80 | opcode);
            Buffer.BlockCopy(payload, 0, f, o, n);
            return f;
        }
    }
}
