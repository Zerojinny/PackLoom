using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DrvInstaller
{
    // One INF as the driver pack builder lists it: what to group and filter by.
    public sealed class InfSummary
    {
        public InfRecord Record;
        public string Class, Provider, DriverVer;
        public string Device;           // its first device's name, "AMD PCI 외 12개" when it has more
        public bool HasDevices;         // false: no models (a library INF), Device is the file name
        public bool ClassKnown;         // Class is a class this PC has (Device Manager shows it)
        public string[] Os, Arch;
    }

    public static partial class DriverService
    {
        // Device class, provider, and the Windows versions and architectures the INF is for.
        // OS: from its catalogs' OSAttr (what it is signed for); without one, from the
        // [Manufacturer] decorations' minimum versions ("10/11+"); else "미지정".
        // Arch: from the models sections it has (undecorated = x86, as Windows reads it).
        public static InfSummary Summarize(InfRecord r)
        {
            var arch = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var os = new List<string>();
            var minOs = new List<string>();
            foreach (var man in r.Manufacturers)
                foreach (int pos in man.Sections.Keys)
                {
                    if (pos == 0) { arch.Add("x86"); continue; }
                    string[] p = man.Decorations[pos - 1].Split('.');
                    string head = p[0].Trim().ToLowerInvariant();
                    if (!head.StartsWith("nt")) continue;
                    arch.Add(ArchName(head.Substring(2)));
                    int major, minor;
                    if (p.Length > 2 && int.TryParse(p[1], out major) && int.TryParse(p[2], out minor))
                        minOs.Add(OsName(major, minor) + "+");
                }
            foreach (var attr in r.Cats.Values)
                foreach (Match m in Regex.Matches(attr ?? "", @"2:(\d+)\.(\d+)"))
                    os.Add(OsName(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
            if (os.Count == 0) os = minOs;
            if (os.Count == 0) os.Add("미지정");
            var devices = r.Manufacturers.SelectMany(m => m.Sections.Values).SelectMany(s => s).Select(m => m.Desc)
                           .Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            bool known;
            return new InfSummary
            {
                Record = r,
                HasDevices = devices.Count > 0,
                Device = devices.Count == 0 ? Path.GetFileName(r.Path.Replace('|', '/'))
                       : devices.Count == 1 ? devices[0] : string.Format("{0} 외 {1}개", devices[0], devices.Count - 1),
                Class = ClassName(r.VersionValue("ClassGuid"), r.VersionValue("Class"), out known),
                ClassKnown = known,
                Provider = Named(r.VersionValue("Provider")),
                DriverVer = r.VersionValue("DriverVer") ?? "",
                Os = os.Distinct().OrderBy(OsOrder).ToArray(),
                Arch = arch.Count > 0 ? arch.ToArray() : new[] { "미지정" },
            };
        }

        // INF spelling -> the usual name (amd64 is shown as x64). A spelling Windows doesn't know
        // (NTx64, NTai64...) never applies, so it is marked rather than merged.
        static string ArchName(string a)
        {
            switch (a)
            {
                case "": case "x86": return "x86";
                case "amd64": return "x64";
                case "arm64": case "ia64": case "arm": return a;
                default: return "무효(NT" + a + ")";
            }
        }

        static string Named(string v) { return string.IsNullOrWhiteSpace(v) ? "(없음)" : v.Trim(); }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetClassDescription(ref Guid classGuid, StringBuilder description, int size, out int required);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiClassGuidsFromName(string className, [Out] Guid[] list, int size, out int required);

        static readonly Dictionary<string, KeyValuePair<string, bool>> ClassNames = new Dictionary<string, KeyValuePair<string, bool>>(StringComparer.OrdinalIgnoreCase);

        // Device Manager's grouping: by ClassGuid (or the GUID its Class name is registered
        // under), shown as the class's registered description (known = true). A class this PC
        // doesn't know keeps the INF's Class name.
        static string ClassName(string guid, string name, out bool known)
        {
            string key = (guid ?? "") + "|" + (name ?? "");
            KeyValuePair<string, bool> v;
            lock (ClassNames)
                if (!ClassNames.TryGetValue(key, out v))
                {
                    string desc = LookupClass(guid, name);
                    ClassNames[key] = v = new KeyValuePair<string, bool>(desc ?? Named(name), desc != null);
                }
            known = v.Value;
            return v.Key;
        }

        // Null when this PC has no such class.
        static string LookupClass(string guid, string name)
        {
            Guid g;
            if (!Guid.TryParse((guid ?? "").Trim(), out g) && !string.IsNullOrWhiteSpace(name))
            {
                var found = new Guid[4];
                int n;
                if (SetupDiClassGuidsFromName(name.Trim(), found, found.Length, out n) && n > 0) g = found[0];
            }
            var sb = new StringBuilder(256);
            int req;
            if (g != Guid.Empty && SetupDiGetClassDescription(ref g, sb, sb.Capacity, out req) && sb.Length > 0)
                return sb.ToString();
            return null;
        }

        static readonly string[] OsNames = { "2000", "XP", "XP x64/2003", "Vista", "7", "8", "8.1", "10/11" };

        static string OsName(int major, int minor)
        {
            if (major == 5 && minor <= 2) return OsNames[minor];
            if (major == 6 && minor <= 3) return OsNames[3 + minor];
            if (major == 10 || (major == 6 && minor == 4)) return OsNames[7];   // 6.4 = Windows 10 preview
            return major + "." + minor;
        }

        public static int OsOrder(string name)
        {
            int i = Array.IndexOf(OsNames, name.TrimEnd('+'));
            return i < 0 ? 99 : i;
        }

        // Copy the folders of the given INFs (paths as ListRecords gives them) out of source into
        // one archive, by outFile's extension: .zip (built in), .7z or .wim (7-Zip). Each INF
        // takes its whole folder, subfolders included, as install does. A folder source's packs
        // become folders named after them ("sub/DP_LAN.7z|x/a.inf" -> "sub/DP_LAN/x/a.inf");
        // its loose INFs keep their paths.
        public static void BuildDriverPack(string source, IEnumerable<string> infs, string outFile, Action<string> log)
        {
            string ext = Path.GetExtension(outFile).ToLowerInvariant();
            if (ext != ".zip" && ext != ".7z" && ext != ".wim") throw new NotSupportedException("pack format must be .zip, .7z or .wim: " + outFile);
            string sevenZip = Find7z();
            if (ext != ".zip" && sevenZip == null) throw new NotSupportedException("making a " + ext + " needs 7-Zip (7z.exe)");
            bool folder = Directory.Exists(source);
            string stage = NewTempDir("drvinst_pack_");
            var gate = new object();
            Action<string> say = line => { lock (gate) log(line); };
            try
            {
                // Packs are extracted side by side: SDIO's are solid 7z with 2-3 blocks, so each one
                // costs nearly a full decompression on one core.
                var groups = infs.GroupBy(p => p.IndexOf(PackSep) >= 0 ? p.Substring(0, p.IndexOf(PackSep)) : "", StringComparer.OrdinalIgnoreCase).ToList();
                Exception failed = null;
                System.Threading.Tasks.Parallel.ForEach(groups, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Workers }, g =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        var dirs = MatchDirs(g.Select(p => p.Substring(p.IndexOf(PackSep) + 1)));
                        if (folder && g.Key.Length == 0)
                        {
                            lock (gate) CopyDirs(Path.GetFullPath(source).TrimEnd('\\'), dirs, stage);
                            say(string.Format("폴더의 INF {0}개", g.Count()));
                            return;
                        }
                        string archive = folder ? Path.Combine(source, g.Key.Replace('/', '\\')) : source;
                        string x = NewTempDir("drvinst_x_");
                        try
                        {
                            string root = ExtractDirs(archive, dirs, x);
                            lock (gate) MoveInto(root, folder ? Path.Combine(stage, Path.ChangeExtension(g.Key, null).Replace('/', '\\')) : stage);
                        }
                        finally
                        {
                            try { Directory.Delete(x, true); } catch { }
                        }
                        say(string.Format(CultureInfo.InvariantCulture, "{0}: INF {1}개 ({2:0.0}초)",
                                          g.Key.Length > 0 ? g.Key : Path.GetFileName(source), g.Count(), sw.Elapsed.TotalSeconds));
                    }
                    catch (Exception ex)
                    {
                        lock (gate) if (failed == null) failed = ex;
                    }
                });
                if (failed != null) throw new IOException((failed.Message), failed);
                string full = Path.GetFullPath(outFile);
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                if (File.Exists(full)) File.Delete(full);
                var zipTime = System.Diagnostics.Stopwatch.StartNew();
                // .7z as SDIO packs its own: solid, 128 MB dictionary, files sorted by type and name
                // (-mqs: the same file of each driver version sits side by side), BCJ2 for executables.
                // On SDIO's Synaptics touchpad set (8.4 GB): 7z defaults 3.4 GB, these 239 MB, zip 4.3 GB.
                // .zip is multithreaded too; .wim is stored uncompressed.
                string options = ext == ".7z" ? "-mx=7 -md=128m -mqs=on -mf=BCJ2 -mmt=on" : ext == ".zip" ? "-mmt=on" : "";
                if (sevenZip != null)
                    RunOrThrow(sevenZip, string.Format("a -t{0} {1} \"{2}\" \"{3}\\*\"", ext.Substring(1), options, full, stage));
                else   // not CreateFromDirectory: .NET Framework writes '\' into entry names
                    using (var za = ZipFile.Open(full, ZipArchiveMode.Create))
                        foreach (var f in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
                            za.CreateEntryFromFile(f, f.Substring(stage.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal);
                say(string.Format(CultureInfo.InvariantCulture, "만듦: {0} ({1:N0} KB, 압축 {2:0.0}초)", full, new FileInfo(full).Length / 1024, zipTime.Elapsed.TotalSeconds));
            }
            finally
            {
                try { Directory.Delete(stage, true); } catch { }
            }
        }

        // Loose driver folders (with subfolders) from a folder source; pack and index files stay out.
        static void CopyDirs(string root, HashSet<string> dirs, string dest)
        {
            var skip = new[] { ".zip", ".7z", ".wim", ".bin", IndexExt };
            foreach (var d in dirs)
                foreach (var f in Directory.EnumerateFiles(Path.Combine(root, d.Replace('/', '\\')), "*", SearchOption.AllDirectories))
                {
                    if (skip.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                    string target = Path.Combine(dest, f.Substring(root.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(f, target, true);
                }
        }

        static void MoveInto(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.GetDirectories(from)) Directory.Move(d, Path.Combine(to, Path.GetFileName(d)));
            foreach (var f in Directory.GetFiles(from)) File.Move(f, Path.Combine(to, Path.GetFileName(f)));
        }

        // Summaries (class/provider/OS/arch) and pack building, from a zip and from a folder of packs.
        static string TestDriverPack(string root, string zip, string packs)
        {
            var r = InfRecord.Parse("a.inf", "[Version]\r\nClass=Net\r\nProvider=%P%\r\nCatalogFile=a.cat\r\n[Strings]\r\nP=\"Acme\"\r\nD=\"AMD PCI\"\r\n"
                                    + "[Manufacturer]\r\n%M%=Dev,NTamd64.10.0,NTx86\r\n[Dev.NTamd64.10.0]\r\n%D%=I, PCI\\VEN_1\r\n[Dev.NTx86]\r\n%D%=I, PCI\\VEN_1\r\n");
            var s = Summarize(r);
            // Class name alone and ClassGuid alone land in the same group; an unknown GUID keeps the name.
            string net = Summarize(InfRecord.Parse("n.inf", "[Version]\r\nClassGuid={4d36e972-e325-11ce-bfc1-08002be10318}\r\n")).Class;
            string foo = Summarize(InfRecord.Parse("f.inf", "[Version]\r\nClass=Foo\r\nClassGuid={00000000-0000-0000-0000-00000000f00d}\r\n")).Class;
            if (s.Class != net || net == "Net" || foo != "Foo") return string.Format("class {0} {1} {2}", s.Class, net, foo);
            if (s.Device != "AMD PCI" || !s.HasDevices) return "device name " + s.Device;
            var lib = Summarize(InfRecord.Parse("x/lib.inf", "[Version]\r\nClass=Net\r\n"));
            if (lib.HasDevices || lib.Device != "lib.inf") return "no-model INF named " + lib.Device;
            if (!s.ClassKnown || Summarize(InfRecord.Parse("f.inf", "[Version]\r\nClass=Foo\r\n")).ClassKnown) return "class known flag";
            if (s.Provider != "Acme" ||string.Join(",", s.Arch) != "x64,x86" || string.Join(",", s.Os) != "10/11+")
                return string.Format("summary {0} {1} [{2}] [{3}]", s.Class, s.Provider, string.Join(",", s.Arch), string.Join(",", s.Os));
            var bad = Summarize(InfRecord.Parse("b.inf", "[Manufacturer]\r\n%M%=Dev,NTx64\r\n[Dev.NTx64]\r\n%D%=I, PCI\\VEN_1\r\n"));
            if (string.Join(",", bad.Arch) != "무효(NTx64)") return "summary of NTx64: " + string.Join(",", bad.Arch);
            r.Cats["a.cat"] = "2:6.1,2:10.0";
            if (string.Join(",", Summarize(r).Os) != "7,10/11") return "summary OS from OSAttr: " + string.Join(",", Summarize(r).Os);

            var log = new List<string>();
            string out1 = Path.Combine(root, "made", "one.zip"), out2 = Path.Combine(root, "made", "two.zip");
            BuildDriverPack(zip, new[] { "good/g.inf" }, out1, log.Add);
            BuildDriverPack(packs, new[] { "sub/pack.zip|good/g.inf" }, out2, log.Add);
            Func<string, string> names = f =>
            {
                using (var za = ZipFile.OpenRead(f))
                    return string.Join(",", za.Entries.Where(e => e.Name.Length > 0).Select(e => e.FullName).OrderBy(n => n));   // files; 7-Zip also adds folder entries
            };
            if (names(out1) != "good/g.cat,good/g.inf") return "pack from zip holds " + names(out1);
            if (names(out2) != "sub/pack/good/g.cat,sub/pack/good/g.inf") return "pack from folder of packs holds " + names(out2);
            return null;
        }
    }
}
