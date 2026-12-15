using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace CoherentWarAI.Tests
{
    /// <summary>
    /// Every <c>{=CWAI_...}English</c> string in the module source has a German entry, and the
    /// module's German language file is registered the way the game expects.
    /// </summary>
    public class LocalizationKeysTests
    {
        private static readonly Regex InlineKey = new Regex(@"\{=(CWAI_[A-Za-z0-9_]+)\}", RegexOptions.Compiled);
        private static readonly Regex GermanKey = new Regex("<string id=\"(CWAI_[A-Za-z0-9_]+)\" text=\"[^\"]+\"", RegexOptions.Compiled);

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "src", "CoherentWarAI")))
            {
                dir = Path.GetDirectoryName(dir);
            }
            Assert.NotNull(dir);
            return dir;
        }

        private static HashSet<string> CodeKeys(string root)
        {
            HashSet<string> keys = new HashSet<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(root, "src", "CoherentWarAI"), "*.*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(root.Length);
                if (rel.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    || rel.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                    || rel.Contains("ModuleData"))
                {
                    continue;
                }
                if (!file.EndsWith(".cs") && !file.EndsWith(".xml"))
                {
                    continue;
                }
                foreach (Match m in InlineKey.Matches(File.ReadAllText(file)))
                {
                    keys.Add(m.Groups[1].Value);
                }
            }
            return keys;
        }

        [Fact]
        public void EveryCodeKey_HasGermanText()
        {
            string root = RepoRoot();
            string de = File.ReadAllText(Path.Combine(root, "src", "CoherentWarAI", "ModuleData", "Languages", "DE", "cwai_strings_de.xml"));
            HashSet<string> german = new HashSet<string>();
            foreach (Match m in GermanKey.Matches(de))
            {
                german.Add(m.Groups[1].Value);
            }

            HashSet<string> code = CodeKeys(root);
            Assert.NotEmpty(code);
            List<string> missing = new List<string>();
            foreach (string key in code)
            {
                if (!german.Contains(key))
                {
                    missing.Add(key);
                }
            }
            Assert.True(missing.Count == 0, "no German text for: " + string.Join(", ", missing));
        }

        private static readonly Regex InlineText = new Regex("\\{=(CWAI_[A-Za-z0-9_]+)\\}([^\"]*)\"", RegexOptions.Compiled);
        private static readonly Regex GermanText = new Regex("<string id=\"(CWAI_[A-Za-z0-9_]+)\" text=\"([^\"]*)\"", RegexOptions.Compiled);
        private static readonly Regex Placeholder = new Regex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.Compiled);

        private static SortedSet<string> Placeholders(string text)
        {
            SortedSet<string> set = new SortedSet<string>();
            foreach (Match m in Placeholder.Matches(text))
            {
                set.Add(m.Groups[1].Value);
            }
            return set;
        }

        [Fact]
        public void EnglishAndGerman_UseTheSamePlaceholders()
        {
            string root = RepoRoot();
            Dictionary<string, string> german = new Dictionary<string, string>();
            foreach (Match m in GermanText.Matches(File.ReadAllText(Path.Combine(root, "src", "CoherentWarAI", "ModuleData", "Languages", "DE", "cwai_strings_de.xml"))))
            {
                german[m.Groups[1].Value] = m.Groups[2].Value;
            }

            List<string> mismatches = new List<string>();
            int compared = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(root, "src", "CoherentWarAI"), "*.cs", SearchOption.AllDirectories))
            {
                string rel = file.Substring(root.Length);
                if (rel.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    || rel.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                {
                    continue;
                }
                foreach (Match m in InlineText.Matches(File.ReadAllText(file)))
                {
                    string key = m.Groups[1].Value;
                    if (!german.TryGetValue(key, out string de))
                    {
                        continue; // covered by EveryCodeKey_HasGermanText
                    }
                    compared++;
                    string en = string.Join(",", Placeholders(m.Groups[2].Value));
                    string deSet = string.Join(",", Placeholders(de));
                    if (en != deSet)
                    {
                        mismatches.Add(key + " EN{" + en + "} DE{" + deSet + "}");
                    }
                }
            }
            Assert.True(compared > 0, "no strings compared");
            Assert.True(mismatches.Count == 0, "placeholder mismatch: " + string.Join("; ", mismatches));
        }

        [Fact]
        public void GermanLanguageData_ListsTheStringFile()
        {
            string root = RepoRoot();
            string data = File.ReadAllText(Path.Combine(root, "src", "CoherentWarAI", "ModuleData", "Languages", "DE", "language_data.xml"));
            Assert.Contains("id=\"Deutsch\"", data);
            Assert.Contains("xml_path=\"DE/cwai_strings_de.xml\"", data);
            Assert.DoesNotContain("text_processor=", data);
        }
    }
}
