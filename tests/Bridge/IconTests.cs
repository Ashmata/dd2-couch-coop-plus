using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.Web;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class IconStoreTests
    {
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };

        [Fact]
        public void Put_then_get_and_revision_rises_once_per_stored_icon()
        {
            var s = new IconStore();
            Assert.Equal(0, s.Revision);
            Assert.False(s.Has("skill/slice"));
            Assert.True(s.Put("skill/slice", Png));
            Assert.True(s.Has("skill/slice"));
            Assert.True(s.TryGet("skill/slice", out var got));
            Assert.Same(Png, got);
            Assert.Equal(1, s.Revision);
            Assert.Equal(Png.Length, s.TotalBytes);

            Assert.False(s.Put("skill/slice", new byte[] { 9 })); // first one stays
            Assert.Equal(1, s.Revision);
            Assert.False(s.TryGet("skill/other", out _));
            Assert.False(s.TryGet(null, out _));
            Assert.False(s.Has(null));
        }

        [Fact]
        public void Bad_keys_empty_bytes_and_oversize_entries_are_refused()
        {
            var s = new IconStore();
            foreach (string bad in new[] { null, "", "slice", "skill/", "/slice", "skill/Slice", "skill/a/b", "skill/../x", "skill/a.png", "skill/" + new string('a', 65) })
                Assert.False(s.Put(bad, Png), bad ?? "null");
            Assert.False(s.Put("skill/a", null));
            Assert.False(s.Put("skill/a", new byte[0]));
            Assert.False(s.Put("skill/a", new byte[IconStore.MaxEntryBytes + 1], out string why));
            Assert.Contains("limit", why);
            Assert.True(s.Put("skill/a", new byte[IconStore.MaxEntryBytes]));
            Assert.Equal(1, s.Count);
        }

        [Fact]
        public void Entry_count_and_total_size_are_capped()
        {
            var s = new IconStore();
            for (int i = 0; i < IconStore.MaxEntries; i++) Assert.True(s.Put("enemy/e" + i, Png));
            Assert.False(s.Put("enemy/one_too_many", Png, out string why));
            Assert.Contains("full", why);
            Assert.Equal(IconStore.MaxEntries, s.Revision);

            var big = new IconStore();
            var chunk = new byte[IconStore.MaxEntryBytes];
            int fit = (int)(IconStore.MaxTotalBytes / IconStore.MaxEntryBytes);
            for (int i = 0; i < fit; i++) Assert.True(big.Put("hero/h" + i, chunk));
            Assert.False(big.Put("hero/over", Png));
            Assert.Equal(IconStore.MaxTotalBytes, big.TotalBytes);
        }

        [Fact]
        public void Names_keys_and_addresses_round_trip()
        {
            Assert.Equal("skill/hwm_wicked_slice", IconStore.Key(IconStore.Skill, "hwm_wicked_slice"));
            Assert.Equal("enemy/cultist_a_2", IconStore.Key(IconStore.Enemy, "Cultist-A.2"));
            Assert.Null(IconStore.Key(IconStore.Hero, ""));
            Assert.Null(IconStore.Key(IconStore.Hero, null));
            Assert.Null(IconStore.Key(IconStore.Hero, new string('a', 65)));
            Assert.Equal("/icon/skill/hwm_wicked_slice.png", IconStore.Url("skill/hwm_wicked_slice"));
            Assert.Equal("skill/hwm_wicked_slice", IconStore.KeyFromPath("/icon/skill/hwm_wicked_slice.png"));
            foreach (string bad in new[] { null, "/icon/skill/a", "/icon/skill/a.jpg", "/icon/a.png", "/icon/skill/A.png", "/icon/skill/a/b.png", "/icons/skill/a.png", "/icon/skill/..png", "/icon//a.png" })
                Assert.Null(IconStore.KeyFromPath(bad));
        }
    }

    public class IconViewTests
    {
        private static CombatSnapshot WithDataIds(CombatSnapshot s)
        {
            s.FindActor(Fight.Dismas).DataId = "highwayman";
            s.FindActor(Fight.Vann).DataId = "man_at_arms";
            s.FindActor(Fight.EnemyA).DataId = "lost_soul";
            s.FindActor(Fight.EnemyB).DataId = "Cultist-A"; // made safe: cultist_a
            return s;
        }

        private static JsonElement ById(JsonElement array, long id)
        {
            return array.EnumerateArray().First(e => e.GetProperty("id").GetInt64() == id);
        }

        [Fact]
        public void No_icon_fields_without_an_icon_index_or_with_an_empty_one()
        {
            var r = new Rig();
            r.Show(WithDataIds(Fight.Select(Fight.Vann)));
            Assert.DoesNotContain("\"icon\"", r.Hub.BuildViewJson(2));

            r.Hub.Icons = new IconStore();
            Assert.DoesNotContain("\"icon\"", r.Hub.BuildViewJson(2));
        }

        [Fact]
        public void Icon_field_appears_only_where_the_store_has_that_key()
        {
            var r = new Rig();
            var store = new IconStore();
            r.Hub.Icons = store;
            r.Show(WithDataIds(Fight.Select(Fight.Vann)));
            store.Put("skill/slice", new byte[] { 1 });
            store.Put("hero/man_at_arms", new byte[] { 1 });
            store.Put("enemy/cultist_a", new byte[] { 1 });
            store.Put("enemy/highwayman", new byte[] { 1 }); // wrong kind for a hero: must not show up

            JsonElement v = JsonDocument.Parse(r.Hub.BuildViewJson(2)).RootElement;
            var skills = v.GetProperty("turn").GetProperty("skills");
            Assert.Equal("/icon/skill/slice.png", skills[0].GetProperty("icon").GetString());
            Assert.Equal(new[] { "id", "name", "kind", "icon", "targets" }, skills[0].EnumerateObject().Select(p => p.Name).ToArray());
            Assert.False(skills[1].TryGetProperty("icon", out _));

            Assert.Equal("/icon/hero/man_at_arms.png", ById(v.GetProperty("heroes"), Fight.Vann).GetProperty("icon").GetString());
            Assert.False(ById(v.GetProperty("heroes"), Fight.Dismas).TryGetProperty("icon", out _));
            Assert.False(ById(v.GetProperty("heroes"), 274).TryGetProperty("icon", out _)); // no data id at all

            Assert.Equal("/icon/enemy/cultist_a.png", ById(v.GetProperty("enemies"), Fight.EnemyB).GetProperty("icon").GetString());
            Assert.False(ById(v.GetProperty("enemies"), Fight.EnemyA).TryGetProperty("icon", out _));
        }

        [Fact]
        public void A_newly_stored_icon_sends_a_fresh_view_with_a_higher_v()
        {
            var r = new Rig();
            var store = new IconStore();
            r.Hub.Icons = store;
            r.Show(WithDataIds(Fight.Select(Fight.Vann)));
            ulong v1 = r.View(Rig.GuestConn).GetProperty("v").GetUInt64();
            ulong turnV = r.TurnV(Rig.GuestConn);
            r.Net.Clear();

            r.Step();
            Assert.Empty(r.Net.Sent); // nothing changed, nothing sent

            store.Put("skill/slice", new byte[] { 1 });
            r.Step();
            var v = r.View(Rig.GuestConn);
            Assert.True(v.GetProperty("v").GetUInt64() > v1);
            Assert.Equal("/icon/skill/slice.png", v.GetProperty("turn").GetProperty("skills")[0].GetProperty("icon").GetString());
            Assert.Equal(turnV, v.GetProperty("turn").GetProperty("v").GetUInt64()); // the open choice is untouched
            Assert.Single(r.Net.For(Rig.HostConn, "view"));

            r.Net.Clear();
            r.Step();
            Assert.Empty(r.Net.Sent);

            // The tap still works against the same turn version.
            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, v: turnV)));
        }
    }

    /// <summary>The real server on a loopback port, asked with raw requests.</summary>
    public class IconRouteTests : IDisposable
    {
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 1, 2, 3, 254, 255 };
        private readonly MiniServer _server;
        private readonly IconStore _store = new IconStore();
        private readonly List<string> _asked = new List<string>();
        private readonly string _host;

        public IconRouteTests()
        {
            _server = new MiniServer(Encoding.UTF8.GetBytes("<html>page</html>"), s => { });
            _server.ExtraGet = path =>
            {
                lock (_asked) _asked.Add(path);
                return _store.TryGet(IconStore.KeyFromPath(path), out byte[] png)
                    ? new HttpAsset { Body = png, ContentType = "image/png", CacheControl = "public, max-age=86400" }
                    : null;
            };
            _server.Start(0);
            _host = "127.0.0.1:" + _server.Port;
            _store.Put("skill/hwm_wicked_slice", Png);
        }

        public void Dispose() { _server.Stop(); }

        private byte[] Raw(string request)
        {
            using (var c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, _server.Port);
                c.ReceiveTimeout = 5000;
                var s = c.GetStream();
                byte[] req = Encoding.ASCII.GetBytes(request);
                s.Write(req, 0, req.Length);
                var all = new List<byte>();
                var buf = new byte[4096];
                try
                {
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) all.AddRange(buf.Take(n));
                }
                catch (System.IO.IOException) { }
                return all.ToArray();
            }
        }

        private byte[] Get(string path, string host = null) { return Raw("GET " + path + " HTTP/1.1\r\nHost: " + (host ?? _host) + "\r\n\r\n"); }

        private static int Status(byte[] response)
        {
            string head = Encoding.ASCII.GetString(response, 0, Math.Min(response.Length, 12));
            return head.StartsWith("HTTP/1.1 ") ? int.Parse(head.Substring(9, 3)) : 0;
        }

        private static string Head(byte[] response, out byte[] body)
        {
            for (int i = 0; i + 3 < response.Length; i++)
            {
                if (response[i] != 13 || response[i + 1] != 10 || response[i + 2] != 13 || response[i + 3] != 10) continue;
                body = response.Skip(i + 4).ToArray();
                return Encoding.ASCII.GetString(response, 0, i);
            }
            body = new byte[0];
            return Encoding.ASCII.GetString(response);
        }

        [Fact]
        public void Stored_icon_is_served_byte_for_byte_as_a_cacheable_png_without_a_token()
        {
            byte[] r = Get("/icon/skill/hwm_wicked_slice.png");
            Assert.Equal(200, Status(r));
            string head = Head(r, out byte[] body);
            Assert.Equal(Png, body);
            Assert.Contains("Content-Type: image/png\r\n", head);
            Assert.Contains("Content-Length: " + Png.Length + "\r\n", head);
            Assert.Contains("Cache-Control: public, max-age=86400\r\n", head);
            Assert.Contains("X-Content-Type-Options: nosniff", head);
            Assert.DoesNotContain("no-store", head);

            // A query string (cache buster) does not change the answer.
            Assert.Equal(200, Status(Get("/icon/skill/hwm_wicked_slice.png?x=1")));
        }

        [Fact]
        public void Unknown_icon_is_404_and_other_pages_keep_no_store()
        {
            Assert.Equal(404, Status(Get("/icon/skill/not_stored.png")));
            Assert.Equal(404, Status(Get("/icon/hero/hwm_wicked_slice.png")));
            string head = Head(Get("/"), out byte[] page);
            Assert.Contains("Cache-Control: no-store", head);
            Assert.Equal("<html>page</html>", Encoding.UTF8.GetString(page));
        }

        [Fact]
        public void Bad_names_are_404_and_never_reach_the_handler()
        {
            string[] bad =
            {
                "/icon/", "/icon/skill", "/icon/skill/", "/icon/skill/hwm_wicked_slice", "/icon/skill/hwm_wicked_slice.jpg",
                "/icon/skill/HWM_wicked_slice.png", "/icon/skill/a-b.png", "/icon/skill/a.b.png", "/icon/skill/../skill/hwm_wicked_slice.png",
                "/icon/skill/%2e%2e.png", "/icon/skill/a/b.png", "/icon//hwm_wicked_slice.png", "/icon/skill/.png",
                "/icon/skill/" + new string('a', 65) + ".png", "/icon/" + new string('k', 65) + "/a.png", "/icon/hwm_wicked_slice.png",
                "/Icon/skill/hwm_wicked_slice.png", "/iconx/skill/hwm_wicked_slice.png"
            };
            foreach (string path in bad) Assert.True(Status(Get(path)) == 404, path);
            lock (_asked) Assert.Empty(_asked);

            // A well-formed name does reach it, exactly as written and without the query.
            Get("/icon/enemy/lost_soul.png?t=1");
            lock (_asked) Assert.Equal(new[] { "/icon/enemy/lost_soul.png" }, _asked.ToArray());
        }

        [Fact]
        public void Host_check_and_method_check_still_stand_in_front_of_icons()
        {
            Assert.Equal(403, Status(Get("/icon/skill/hwm_wicked_slice.png", "evil.example:" + _server.Port)));
            Assert.Equal(403, Status(Get("/icon/skill/hwm_wicked_slice.png", "127.0.0.1:1")));
            Assert.Equal(403, Status(Get("/icon/skill/hwm_wicked_slice.png", "127.0.0.1")));
            Assert.Equal(403, Status(Raw("GET /icon/skill/hwm_wicked_slice.png HTTP/1.1\r\n\r\n")));
            Assert.Equal(400, Status(Raw("GET /icon/skill/hwm_wicked_slice.png HTTP/1.1\r\nHost: " + _host + "\r\nHost: evil.example\r\n\r\n")));
            Assert.Equal(405, Status(Raw("POST /icon/skill/hwm_wicked_slice.png HTTP/1.1\r\nHost: " + _host + "\r\nContent-Length: 0\r\n\r\n")));
            lock (_asked) Assert.Empty(_asked);
            Assert.Equal(200, Status(Get("/icon/skill/hwm_wicked_slice.png", "localhost:" + _server.Port)));
        }

        [Fact]
        public void Without_a_handler_or_with_a_faulty_one_icons_are_404()
        {
            _server.ExtraGet = path => throw new InvalidOperationException("boom");
            Assert.Equal(404, Status(Get("/icon/skill/hwm_wicked_slice.png")));
            _server.ExtraGet = path => new HttpAsset { Body = Png, ContentType = "image/png\r\nX-Evil: 1" };
            Assert.Equal(404, Status(Get("/icon/skill/hwm_wicked_slice.png")));
            _server.ExtraGet = null;
            Assert.Equal(404, Status(Get("/icon/skill/hwm_wicked_slice.png")));
            Assert.Equal(200, Status(Get("/health")));
        }
    }
}
