using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DrvInstaller
{
    // UI language. The Korean text in the code is the key: T("설치") gives its translation, or the Korean itself.
    // Translations: lang\<language>.txt in the repo, built into the exes (en), and a lang\<language>.txt beside the exe,
    // which changes single texts or adds a language without a build. drvsetupxp reads the same files (engine.cpp).
    static class Lang
    {
        static Dictionary<string, string> _texts;
        static readonly object Gate = new object();

        static string Dir { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lang"); } }

        // The texts as the code has them, whatever the ini and Windows say.
        public static void Korean() { lock (Gate) _texts = new Dictionary<string, string>(); }

        // White space around the text is the layout's, not the translator's: it is kept as the code has it.
        public static string T(string ko)
        {
            lock (Gate) if (_texts == null) _texts = Load(Current());
            string core = ko.Trim(), to;
            if (core.Length == 0 || !_texts.TryGetValue(core, out to)) return ko;
            int at = ko.IndexOf(core, StringComparison.Ordinal);
            return ko.Substring(0, at) + to + ko.Substring(at + core.Length);
        }

        // The ini's Language, or for auto the language Windows is shown in: "ko" = the texts in the code.
        static string Current()
        {
            if (IsCode(DriverService.Language)) return DriverService.Language;
            var ui = CultureInfo.CurrentUICulture;
            return new[] { ui.Name, ui.TwoLetterISOLanguageName }.FirstOrDefault(c => c == "ko" || Available().Contains(c, StringComparer.OrdinalIgnoreCase)) ?? "en";
        }

        // "en", "zh-TW": it becomes a file name, so nothing else is let through. "auto" isn't one.
        static bool IsCode(string code) { return Regex.IsMatch(code, @"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$"); }

        public static List<string> Available()
        {
            var codes = new List<string> { "ko", "en" };
            try { codes.AddRange(Directory.GetFiles(Dir, "*.txt").Select(Path.GetFileNameWithoutExtension).Where(IsCode)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return codes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string NameOf(string code)
        {
            try { return new CultureInfo(code).NativeName; } catch (CultureNotFoundException) { return code; }
        }

        // English underneath, so a language that lacks a text shows English rather than Korean.
        static Dictionary<string, string> Load(string code)
        {
            var d = new Dictionary<string, string>();
            bool ko = code.Equals("ko", StringComparison.OrdinalIgnoreCase);
            if (!ko) Read(BuiltIn(), d);
            foreach (var c in ko ? new[] { "ko" } : new[] { "en", code }.Distinct(StringComparer.OrdinalIgnoreCase))
                try { string f = Path.Combine(Dir, c + ".txt"); if (File.Exists(f)) Read(File.ReadAllText(f), d); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return d;
        }

        internal static string BuiltIn()
        {
            using (var s = typeof(Lang).Assembly.GetManifestResourceStream("en.txt"))
            {
                if (s == null) return "";
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        // "<Korean" then ">translation", \n and \\ escaped; other lines are comments. An entry whose {0}s would not
        // format is left out: a slip in a file beside the exe must not stop an install.
        internal static void Read(string text, Dictionary<string, string> into)
        {
            string key = null;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("<")) { key = Unescape(line.Substring(1)).Trim(); continue; }
                if (!line.StartsWith(">") || key == null) continue;
                string to = Unescape(line.Substring(1)).Trim();
                if (to.Length > 0 && SameHoles(key, to)) into[key] = to;
                key = null;
            }
        }

        static string Unescape(string s) { return Regex.Replace(s, @"\\(.)", m => m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value == "r" ? "\r" : m.Groups[1].Value); }

        internal static bool SameHoles(string ko, string to)
        {
            Func<string, IEnumerable<string>> holes = s => Regex.Matches(s, @"\{(\d+)").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x);
            var want = holes(ko).ToList();
            if (!want.SequenceEqual(holes(to))) return false;
            if (want.Count == 0) return true;
            try { string.Format(to, Enumerable.Repeat((object)0, 10).ToArray()); return true; }
            catch (FormatException) { return false; }
        }

        // Null = fine.
        internal static string SelfTest()
        {
            var d = new Dictionary<string, string>();
            Read("# x\r\n<가\\n나 {0}\r\n>a\\nb {0}\r\n<다 {0}\n>no hole\n<라 {0}\n>{0} {\n<마\n>\n<바\n> c ", d);
            if (d.Count != 2 || d["가\n나 {0}"] != "a\nb {0}" || d["바"] != "c") return "language file: " + string.Join(",", d.Keys);
            if (IsCode("auto") || IsCode(@"..\x") || !IsCode("zh-TW")) return "language code";
            string built = BuiltIn();
            d.Clear();
            Read(built, d);
            int keys = built.Split('\n').Count(l => l.StartsWith("<"));
            return keys > 0 && d.Count == keys ? null : string.Format("en.txt: {0} of {1} texts usable (a double, an empty one or other {{0}}s)", d.Count, keys);
        }
    }
}
