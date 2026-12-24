using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class SettingNamesTests
    {
        private static string Source([CallerFilePath] string here = "") { return Path.Combine(Path.GetDirectoryName(here), "..", "..", "src", "Plugin"); }

        /// <summary>BepInEx throws on these; one bad name in 1.0.4 meant none of the connection switches were remembered.</summary>
        [Fact]
        public void No_setting_has_a_name_the_settings_file_refuses()
        {
            var bad = new List<string>();
            int seen = 0;
            foreach (string file in Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\.Bind\(""((?:[^""\\]|\\.)*)"",\s*""((?:[^""\\]|\\.)*)"""))
                {
                    seen++;
                    foreach (string name in new[] { m.Groups[1].Value, m.Groups[2].Value })
                        if (name.IndexOfAny("=\n\t\\\"'[]".ToCharArray()) >= 0 || name != name.Trim()) bad.Add(Path.GetFileName(file) + ": " + name);
                }
            Assert.True(seen > 10, "found only " + seen + " settings");
            Assert.Empty(bad);
        }
    }
}
