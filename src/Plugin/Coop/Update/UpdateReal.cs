using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;

namespace Dd2CouchCoopPlus.Plugin.Coop.Update
{
    /// <summary>The real network: one HTTPS GET, no redirects followed (Updater checks every hop), a User-Agent and nothing else.</summary>
    public sealed class RealUpdateWeb : IUpdateWeb
    {
        private readonly string _agent;
        public RealUpdateWeb(string version) { _agent = "dd2-couch-coop-plus/" + version; }

        public WebAnswer Get(string url, int timeoutMs)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
#pragma warning disable SYSLIB0014 // HttpWebRequest is what net472 / Unity Mono offer without extra references
            var req = (HttpWebRequest)WebRequest.Create(url);
#pragma warning restore SYSLIB0014
            req.Method = "GET";
            req.AllowAutoRedirect = false;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = _agent;
            req.Accept = url.StartsWith("https://api.github.com/", StringComparison.Ordinal) ? "application/vnd.github+json" : "application/octet-stream";
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException e)
            {
                resp = e.Response as HttpWebResponse;
                if (resp == null) throw;
            }
            return new WebAnswer
            {
                Status = (int)resp.StatusCode,
                Location = resp.Headers[HttpResponseHeader.Location],
                Length = resp.ContentLength,
                Body = resp.GetResponseStream(),
                OnDispose = resp.Close
            };
        }
    }

    /// <summary>The mod's own folder in the user's temp folder.</summary>
    public sealed class RealUpdateFiles : IUpdateFiles
    {
        public string Folder
        {
            get
            {
                string f = Path.Combine(Path.GetTempPath(), "Dd2CouchCoopPlus-update");
                Directory.CreateDirectory(f);
                return f;
            }
        }
        public Stream Create(string path) { return File.Create(path); }
        public Stream OpenRead(string path) { return File.OpenRead(path); }
        public bool Exists(string path) { return File.Exists(path); }
        public void Move(string from, string to) { File.Move(from, to); }
        public void Delete(string path) { File.Delete(path); }
        public IEnumerable<string> List() { return Directory.GetFiles(Folder); }
    }

    public sealed class RealUpdateStarter : IUpdateStarter
    {
        public bool Start(string exe, string args, string workDir)
        {
            var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = workDir });
            return p != null;
        }
    }
}
