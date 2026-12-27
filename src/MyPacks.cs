using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DrvInstaller
{
    // A pack made here keeps a record at its root (drvpack.txt): when, from which source, and each INF
    // with where it came from. 만든 팩 열기 reads it to compare the pack with a newer source.
    public sealed class PackManifest
    {
        public string File;              // the pack
        public DateTime Created;
        public string Source = "";
        public readonly List<PackEntry> Infs = new List<PackEntry>();
        public int PcLists;              // device lists it was picked with, kept in the pack (drvpack.pcs\)
        public PickMode PickMode;
        public int Split;                // made as one of a set split by class (1) or source pack (2), as the pack window's split choices
        public string Text;              // the record as it is in the pack; null when it has none
        public string Set = "";          // the set's name: "drivers" of drivers_DP_LAN_26111.7z
    }

    public sealed class PackEntry
    {
        public string SourcePath = "", PackPath = "", DriverVer = "", Class = "", Device = "";
        public bool FromPcs;             // picked for the PC lists (a rebuild picks again); else ticked by hand
    }

    // The PC device lists a pack was picked with: kept in it, so a rebuild can pick for them again.
    public sealed class PackPcs
    {
        public List<PcDevices> Pcs;
        public PickMode Mode;
        public HashSet<string> Paths;    // the INFs those picks chose
    }

    // One INF of a pack against a source: what to build it from now.
    public sealed class PackUpdate
    {
        public PackEntry Entry;
        public string Status = "";
        public string NewVer = "";
        public bool Newer, Missing, Moved;   // Missing: some or all of its IDs have nothing in the source; Moved: same driver, other path
        public readonly List<string> Paths = new List<string>();   // source INFs that replace it
    }

    // A driver list against a source: what to tick there (DriverService.FitList).
    public sealed class ListFit
    {
        public readonly HashSet<string> Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public int Total, Exact, Older;   // INFs of the list: all, there as they are, stood in for by an older one
        public readonly List<string> Similar = new List<string>(), Missing = new List<string>();   // "list's INF -> source's" for the log; list's INFs with nothing
    }

    public static partial class DriverService
    {
        public const string ManifestName = "drvpack.txt", PcListsDir = "drvpack.pcs";
        const string ManifestHeader = "# drvinst my pack 1";

        // Where 만든 팩 열기 and saving a pack start (setting "MyPackFolder").
        public static string MyPackFolder = "";

        public static void RememberMyPackFolder(string dir)
        {
            if (string.IsNullOrEmpty(dir) || string.Equals(MyPackFolder, dir, StringComparison.OrdinalIgnoreCase)) return;
            MyPackFolder = dir;
            try { SaveSettings(SettingsFile); } catch (Exception) { }
        }

        // Where BuildDriverPack puts a source INF: a folder source's packs become folders named after them.
        public static string PackPathOf(string sourcePath)
        {
            int sep = sourcePath.IndexOf(PackSep);
            if (sep < 0) return sourcePath;
            string pack = sourcePath.Substring(0, sep);
            int dot = pack.LastIndexOf('.');
            return (dot > pack.LastIndexOf('/') ? pack.Substring(0, dot) : pack) + "/" + sourcePath.Substring(sep + 1);
        }

        static string ManifestText(string source, IEnumerable<string> infs, IDictionary<string, InfSummary> info, PackPcs pcs, DateTime? created = null, int split = 0, string set = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine(ManifestHeader);
            sb.AppendLine("created=" + (created ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            sb.AppendLine("source=" + source);
            if (split > 0) { sb.AppendLine("split=" + split); sb.AppendLine("set=" + set); }
            if (pcs != null) { sb.AppendLine("pclists=" + pcs.Pcs.Count); sb.AppendLine("pickmode=" + pcs.Mode); }
            foreach (var p in infs)
            {
                InfSummary s = null;
                if (info != null) info.TryGetValue(p, out s);
                Func<string, string> clean = v => (v ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
                sb.AppendLine("inf=" + string.Join("\t", p, PackPathOf(p), clean(s == null ? "" : s.DriverVer), clean(s == null ? "" : s.Class), clean(s == null ? "" : s.Device),
                                                   pcs != null && pcs.Paths.Contains(p) ? "pc" : ""));
            }
            return sb.ToString();
        }

        // The record (and the PC lists) go in after the drivers, as their own entries: in a solid .7z they are a
        // block of their own, so reading them back does not decompress the drivers. A .wim gets them in its folder before
        // it is written (WriteManifestFiles): a WIM compresses each file alone, so one is read back quickly anyway.
        static void AddManifest(string outFile, string text, PackPcs pcs, Action<string> say)
        {
            string ext = Path.GetExtension(outFile).ToLowerInvariant();
            string dir = NewTempDir("drvinst_man_");
            try
            {
                var files = WriteManifestFiles(dir, text, pcs);
                string sevenZip = Find7z();
                if (sevenZip != null)
                    RunOrThrow(sevenZip, string.Format("a -t{0} \"{1}\" \"{2}\"{3}", ext.Substring(1), Path.GetFullPath(outFile), files[0],
                                                       pcs != null && pcs.Pcs.Count > 0 ? " \"" + Path.Combine(dir, PcListsDir) + "\"" : ""));
                else
                    using (var za = ZipFile.Open(outFile, ZipArchiveMode.Update))
                        foreach (var f in files) za.CreateEntryFromFile(f, f.Substring(dir.Length + 1).Replace('\\', '/'));
            }
            finally { DeleteTree(dir); }
        }

        // The record (and the PC lists) as files in dir; returns them.
        static List<string> WriteManifestFiles(string dir, string text, PackPcs pcs)
        {
            var files = new List<string> { Path.Combine(dir, ManifestName) };
            File.WriteAllText(files[0], text, new UTF8Encoding(false));
            if (pcs != null)
            {
                Directory.CreateDirectory(Path.Combine(dir, PcListsDir));
                for (int i = 0; i < pcs.Pcs.Count; i++)
                {
                    string f = Path.Combine(dir, PcListsDir, "pc" + (i + 1) + DeviceListExt);
                    SaveDeviceList(f, pcs.Pcs[i]);
                    files.Add(f);
                }
            }
            return files;
        }

        // A pack made without a record (before records, or elsewhere) as if all its INFs were ticked by hand. Their source
        // paths are not known: CheckPack follows hardware IDs, not paths.
        public static PackManifest ManifestOf(string pack, IEnumerable<InfRecord> records)
        {
            var m = new PackManifest { File = pack, Created = File.GetLastWriteTime(pack) };
            foreach (var r in records.OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase)) m.Infs.Add(new PackEntry { SourcePath = r.Path, PackPath = r.Path });
            return m;
        }

        // The PC lists a pack keeps, extracted to files in the run's temp folder (none: empty).
        public static string[] ExtractPcLists(string pack)
        {
            string dir = NewTempDir("drvinst_pcs_");
            if (Path.GetExtension(pack).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                using (var za = ZipFile.OpenRead(pack))
                    ExtractAllEntries(za, dir, name => name.StartsWith(PcListsDir + "/", StringComparison.OrdinalIgnoreCase));
            else
                RunOrThrow(Find7z(), string.Format("x \"{0}\" -o\"{1}\" -y \"{2}\\*\"", pack, dir, PcListsDir));
            string sub = Path.Combine(dir, PcListsDir);
            return Directory.Exists(sub) ? DeviceListFiles(sub).ToArray() : new string[0];
        }

        // A pack's record, or null when it has none (not made here, or a .wim made before WIMs got one).
        public static PackManifest ReadManifest(string pack)
        {
            string text = ManifestTextOf(pack);
            return text == null ? null : ParseManifest(pack, text);
        }

        // The record BuildDriverPack writes. A level other than the default (.7z 7, SDIO's; .wim 2, LZX) goes in it, so
        // making the same pack at another level isn't skipped.
        static string RecordOf(string source, IEnumerable<string> infs, IDictionary<string, InfSummary> info, PackPcs pcs, int split, string set, string ext, int level)
        {
            ext = ext.ToLowerInvariant();
            return ManifestText(source, infs, info, pcs, null, split, set)
                 + (level >= 0 && (ext == ".7z" ? level != 7 : ext == ".wim" && level != 2) ? "level=" + level + Environment.NewLine : "");
        }

        // A pack already made from the same versioned SDIO packs (DP_..._26111: one version never changes) with the same
        // record but its date holds the same drivers, so it isn't compressed again. Loose INFs or PC lists (their content
        // isn't in the record) are always made again. Not compared: the source's path (a moved SDIO holds the same packs), the INFs' paths
        // in it and their order (DP_X_26111.7z|a.inf in SDIO's folder is DP_X_26111/a.inf in the SDIO base; both have that path in the
        // pack), and the class and device names (in the language the pack was made in).
        static bool SameAsMade(Func<string> old, string text, IEnumerable<string> infs, PackPcs pcs)
        {
            if (pcs != null || !infs.All(p => PackFolderName.IsMatch(SourcePackName(p) ?? p.Split('/')[0]))) return false;
            Func<string, string> body = t => string.Join("\n", Regex.Replace(Regex.Replace(t.Replace("\r\n", "\n"), "^(created|source)=.*\n", "", RegexOptions.Multiline),
                                                           "^inf=[^\t\n]*\t([^\t\n]*\t[^\t\n]*)\t[^\t\n]*\t[^\t\n]*", "inf=$1", RegexOptions.Multiline)
                                                           .Split('\n').OrderBy(l => l, StringComparer.Ordinal));
            string was = old();
            return was != null && body(was) == body(text);
        }

        // Whether BuildDriverPack would leave this pack as it is, from its record already read (the pack window's 만들 팩).
        public static bool WouldSkip(PackManifest old, string source, List<string> infs, IDictionary<string, InfSummary> info, PackPcs pcs, int split, string set, int level)
        {
            return SameAsMade(() => old.Text, RecordOf(source, infs, info, pcs, split, set, Path.GetExtension(old.File), level), infs, pcs);
        }

        static string ManifestTextOf(string pack)
        {
            string ext = Path.GetExtension(pack).ToLowerInvariant(), text = null;
            if (ext == ".zip")
                using (var za = ZipFile.OpenRead(pack))
                {
                    var e = za.GetEntry(ManifestName);
                    if (e != null) using (var r = new StreamReader(e.Open(), Encoding.UTF8)) text = r.ReadToEnd();
                }
            else if (ext == ".7z" || ext == ".wim")
            {
                string sevenZip = Find7z();
                if (sevenZip == null) return null;
                string dir = NewTempDir("drvinst_man_");
                try
                {
                    RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y \"{2}\"", pack, dir, ManifestName));
                    string f = Path.Combine(dir, ManifestName);
                    if (File.Exists(f)) text = File.ReadAllText(f, Encoding.UTF8);
                }
                finally { DeleteTree(dir); }
            }
            return text;
        }

        static PackManifest ParseManifest(string pack, string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != ManifestHeader) return null;
            var m = new PackManifest { File = pack, Text = text };
            foreach (var line in lines.Skip(1))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq), value = line.Substring(eq + 1);
                if (key == "created") DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out m.Created);
                else if (key == "source") m.Source = value;
                else if (key == "pclists") int.TryParse(value, out m.PcLists);
                // Used as they are by the pack window: one it doesn't know (a newer version's?) is refused here, not guessed.
                else if (key == "pickmode") { if (!Enum.TryParse(value, out m.PickMode) || !Enum.IsDefined(typeof(PickMode), m.PickMode)) throw BadRecord(line); }
                else if (key == "split") { if (!int.TryParse(value, out m.Split) || m.Split < 0 || m.Split > 2) throw BadRecord(line); }
                else if (key == "set") m.Set = value;
                else if (key == "inf")
                {
                    var f = value.Split('\t');
                    m.Infs.Add(new PackEntry
                    {
                        SourcePath = f[0], PackPath = f.Length > 1 ? f[1] : PackPathOf(f[0]),
                        DriverVer = f.Length > 2 ? f[2] : "", Class = f.Length > 3 ? f[3] : "", Device = f.Length > 4 ? f[4] : "",
                        FromPcs = f.Length > 5 && f[5] == "pc",
                    });
                }
            }
            if (m.Split == 0) GuessSplit(m);
            return m;
        }

        static InvalidDataException BadRecord(string line)
        {
            return new InvalidDataException(string.Format(Lang.T("팩의 기록에 이 버전이 모르는 값이 있습니다({0}). 더 새 버전으로 만든 팩일 수 있습니다."), line.Trim()));
        }

        // A name for a file: characters a file name cannot have become "_".
        public static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim().Length > 0 ? s.Trim() : "_";
        }

        // "sub/DP_LAN_26111.7z|x/a.inf" -> "DP_LAN_26111"; a loose INF -> null.
        public static string SourcePackName(string sourcePath)
        {
            int sep = sourcePath.IndexOf(PackSep);
            return sep < 0 ? null : Path.GetFileNameWithoutExtension(sourcePath.Substring(0, sep).Replace('/', '\\'));
        }

        // A record from before split= was written: one of a split set when the file is named <set>_<key> and
        // all its INFs share that key (their source pack, else their class), as the pack window names them.
        static void GuessSplit(PackManifest m)
        {
            string name = Path.GetFileNameWithoutExtension(m.File);
            var keys = new[] { m.Infs.Select(e => SourcePackName(e.SourcePath)).Distinct().ToList(), m.Infs.Select(e => e.Class).Distinct().ToList() };
            for (int k = 0; k < 2; k++)
            {
                if (keys[k].Count != 1 || string.IsNullOrEmpty(keys[k][0])) continue;
                string tail = "_" + SafeName(keys[k][0]);
                if (name.Length <= tail.Length || !name.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) continue;
                m.Split = k == 0 ? 2 : 1;
                m.Set = name.Substring(0, name.Length - tail.Length);
                return;
            }
        }

        // The packs made with m as one split set (same folder, set name, split, file type), newest first; m alone if not split.
        // Not by source: a pack skipped as unchanged keeps the path the source had before it moved.
        public static List<PackManifest> SetOf(PackManifest m, IEnumerable<PackManifest> all)
        {
            if (m.Split == 0) return new List<PackManifest> { m };
            Func<PackManifest, string> key = p => string.Join("|", Path.GetDirectoryName(p.File), p.Set, p.Split, Path.GetExtension(p.File)).ToLowerInvariant();
            var set = all.Where(p => key(p) == key(m)).ToList();
            if (!set.Contains(m)) set.Add(m);
            return set;
        }

        // The packs with a record in a folder (not its subfolders), newest first. Unreadable packs go to errors.
        public static List<PackManifest> ListMyPacks(string folder, List<string> errors)
        {
            var files = Directory.GetFiles(folder).Where(f => new[] { ".7z", ".zip", ".wim" }.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
            var found = new PackManifest[files.Count];
            System.Threading.Tasks.Parallel.For(0, files.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Workers }, i =>
            {
                try { found[i] = ReadManifest(files[i]); }
                catch (Exception ex) { lock (errors) errors.Add(Path.GetFileName(files[i]) + ": " + ex.Message); }
            });
            return found.Where(m => m != null).OrderByDescending(m => m.Created).ToList();
        }

        // "mm/dd/yyyy,1.2.3.4" as a comparable pair.
        static Tuple<DateTime, Version> DriverVerOf(InfRecord r)
        {
            var f = (r.VersionValue("DriverVer") ?? "").Split(',');
            return Tuple.Create(Inf.ParseDate(f[0]), (f.Length > 1 ? Inf.ParseVersion(f[1]) : null) ?? new Version(0, 0));
        }

        static int CompareVer(Tuple<DateTime, Version> a, Tuple<DateTime, Version> b)
        {
            int c = a.Item1.CompareTo(b.Item1);
            return c != 0 ? c : a.Item2.CompareTo(b.Item2);
        }

        // An INF's hardware IDs per architecture ("x64|PCI\VEN_8086&DEV_1234"), each with the oldest Windows
        // its models section is for (NTamd64.10.0...22000 = 10.0 build 22000; none = any): a newer INF must
        // serve the same ID on the same architecture, on that Windows or older, to stand in for it (a Windows
        // 11-only driver does not replace a Windows 10 one). Compatible IDs are left out (too broad).
        static Dictionary<string, long> ArchIds(InfRecord r)
        {
            var ids = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var man in r.Manufacturers)
                foreach (var sec in man.Sections)
                {
                    string arch = "x86";
                    long minOs = 0;
                    if (sec.Key > 0)
                    {
                        string[] p = man.Decorations[sec.Key - 1].Split('.');
                        string head = p[0].Trim().ToLowerInvariant();
                        if (!head.StartsWith("nt")) continue;
                        arch = ArchName(head.Substring(2));
                        int major, minor, build;
                        if (p.Length > 2 && int.TryParse(p[1], out major) && int.TryParse(p[2], out minor))
                            minOs = ((long)major << 40) | ((long)minor << 32) | (p.Length > 5 && int.TryParse(p[5], out build) ? (uint)build : 0u);
                    }
                    foreach (var model in sec.Value)
                    {
                        if (model.Fields.Length < 2 || model.Fields[1].Length == 0) continue;
                        string key = arch + "|" + model.Fields[1].ToUpperInvariant();
                        long have;
                        if (!ids.TryGetValue(key, out have) || minOs < have) ids[key] = minOs;
                    }
                }
            return ids;
        }

        // ArchIds' minimum Windows without the build, Windows 11 (10.0 build 22000 and up) kept apart from Windows 10:
        // 10.0...16225 and 10.0...17763 are the same Windows, 10.0...22000 is not.
        internal static long OsFamily(long os)
        {
            long v = os & ~0xFFFFFFFFL;
            return os >> 40 == 10 && (uint)os >= 22000 ? v | 22000 : v;
        }

        // The Windows versions an INF's catalogs are signed for ("7", "10/11"), null when it has none.
        static string[] CatOs(InfRecord r)
        {
            var os = new HashSet<string>();
            foreach (var attr in r.Cats.Values)
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(attr ?? "", @"2:(\d+)\.(\d+)"))
                    os.Add(OsName(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
            return os.Count > 0 ? os.ToArray() : null;
        }

        static string InfFileName(string path) { return path.Substring(path.LastIndexOfAny(new[] { '/', '|' }) + 1); }

        // A source's INFs by path and by the hardware IDs asked for (ArchIds' keys).
        sealed class InfFinder
        {
            public readonly Dictionary<string, int> ByPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public readonly Tuple<DateTime, Version>[] Vers;
            readonly Dictionary<string, List<KeyValuePair<int, long>>> _byId = new Dictionary<string, List<KeyValuePair<int, long>>>(StringComparer.Ordinal);   // ID -> (source INF, its oldest Windows)
            readonly Dictionary<int, string[]> _catOs = new Dictionary<int, string[]>();
            readonly IList<InfRecord> _src;

            public InfFinder(IList<InfRecord> src, HashSet<string> needed)
            {
                _src = src;
                Vers = new Tuple<DateTime, Version>[src.Count];
                for (int i = 0; i < src.Count; i++)
                {
                    ByPath[src[i].Path] = i;
                    Vers[i] = DriverVerOf(src[i]);
                    if (needed.Count == 0) continue;
                    foreach (var id in ArchIds(src[i]))
                    {
                        if (!needed.Contains(id.Key)) continue;
                        List<KeyValuePair<int, long>> l;
                        if (!_byId.TryGetValue(id.Key, out l)) _byId[id.Key] = l = new List<KeyValuePair<int, long>>();
                        l.Add(new KeyValuePair<int, long>(i, id.Value));
                    }
                }
            }

            // The INFs serving an ID on every Windows the old one does: its models section's minimum (id.Value), by
            // Windows version (OsFamily: a later Windows 10 build still stands in, as the pack window's best pick does)
            // and, when both have signed catalogs, the versions signed for (oldOs = CatOs of the old one).
            public List<int> For(KeyValuePair<string, long> id, string[] oldOs)
            {
                List<KeyValuePair<int, long>> all;
                if (!_byId.TryGetValue(id.Key, out all)) return new List<int>();
                return all.Where(c => OsFamily(c.Value) <= OsFamily(id.Value) && (oldOs == null || Os(c.Key) == null || !oldOs.Except(Os(c.Key)).Any())).Select(c => c.Key).ToList();
            }

            string[] Os(int i) { string[] o; if (!_catOs.TryGetValue(i, out o)) _catOs[i] = o = CatOs(_src[i]); return o; }
        }

        // A driver list's INFs with what their own source knows about them (an own list holds only paths).
        public static List<InfRecord> RecordsOf(IEnumerable<InfRecord> list, string source)
        {
            var bySource = new Dictionary<string, InfRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in ListRecords(source, new List<string>())) bySource[r.Path] = r;
            return list.Select(r => { InfRecord full; return bySource.TryGetValue(r.Path, out full) ? full : r; }).ToList();
        }

        // SDIO dates its pack names: DP_LAN_26104.7z|a/x.inf and DP_LAN_26114.7z|a/x.inf are one driver folder in two releases.
        static string UndatedPath(string path)
        {
            return System.Text.RegularExpressions.Regex.Replace(path, @"(_SDIO\d+)?_\d{5}(?=\.[^./|]+\|)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).ToLowerInvariant();
        }

        // A driver list against a source that may be another one: the INFs it has as they are, and for the others the
        // closest, per hardware ID the newest that serves it on the same architecture and Windows (InfFinder.For), even when
        // older than the list's. INFs without IDs (libraries, lists that hold only paths) go by the path, pack dates aside.
        public static ListFit FitList(List<InfRecord> list, IList<InfRecord> src)
        {
            var fit = new ListFit();
            var want = list.GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            var here = new HashSet<string>(src.Select(r => r.Path), StringComparer.OrdinalIgnoreCase);
            var paths = want.Select(r => r.Path).ToList();
            paths = Rebase(paths, here) ?? paths;
            fit.Total = want.Count;
            var rest = new List<InfRecord>();
            for (int i = 0; i < want.Count; i++)
                if (here.Contains(paths[i])) { fit.Exact++; fit.Paths.Add(paths[i]); } else rest.Add(want[i]);
            if (rest.Count == 0) return fit;

            var restIds = rest.Select(ArchIds).ToList();
            var finder = new InfFinder(src, new HashSet<string>(restIds.SelectMany(d => d.Keys), StringComparer.Ordinal));
            var undated = Enumerable.Range(0, src.Count).ToLookup(i => UndatedPath(src[i].Path));
            for (int n = 0; n < rest.Count; n++)
            {
                var r = rest[n];
                var ver = DriverVerOf(r);
                string path = UndatedPath(r.Path), name = InfFileName(r.Path);
                // The newest; of equals the one in the same folder of another release, then one of the same file name.
                Func<IEnumerable<int>, int> best = cands => cands.OrderByDescending(i => finder.Vers[i], Comparer<Tuple<DateTime, Version>>.Create(CompareVer))
                    .ThenByDescending(i => undated[path].Contains(i)).ThenByDescending(i => name.Equals(InfFileName(src[i].Path), StringComparison.OrdinalIgnoreCase)).First();
                var found = new HashSet<int>();
                int missing = 0;
                if (restIds[n].Count > 0)
                {
                    var os = CatOs(r);
                    // IDs of one INF mostly share their candidates: each set of them is ranked once.
                    var ranked = new Dictionary<string, int>();
                    foreach (var id in restIds[n])
                    {
                        var cands = finder.For(id, os);
                        if (cands.Count == 0) { missing++; continue; }
                        string key = string.Join(",", cands);
                        int b;
                        if (!ranked.TryGetValue(key, out b)) ranked[key] = b = best(cands);
                        found.Add(b);
                    }
                }
                else if (undated[path].Any()) found.Add(best(undated[path]));
                else if (IsKnown(r))
                    for (int i = 0; i < src.Count && found.Count == 0; i++)
                        if (CompareVer(finder.Vers[i], ver) == 0 && name.Equals(InfFileName(src[i].Path), StringComparison.OrdinalIgnoreCase)) found.Add(i);
                if (found.Count == 0) { fit.Missing.Add(r.Path); continue; }
                bool older = IsKnown(r) && found.Any(i => CompareVer(finder.Vers[i], ver) < 0);
                if (older) fit.Older++;
                fit.Similar.Add(r.Path + " -> " + string.Join(", ", found.Select(i => src[i].Path)) + (older ? Lang.T(" (더 오래된 버전)") : "")
                                + (missing > 0 ? string.Format(Lang.T(" (하드웨어 ID {0}개는 이 소스에 없음)"), missing) : ""));
                foreach (int i in found) fit.Paths.Add(src[i].Path);
            }
            return fit;
        }

        // Each INF of the pack against the source: for every hardware ID (per architecture) it serves, the
        // newest INF in the source that serves it too. Newer ones replace it (several when its IDs went to
        // different INFs); else the same version is kept, found by its path or, when that changed (SDIO renames
        // its packs on each release), by the ID. IDs with only older drivers, or none, are Missing: a rebuild
        // from this source would drop them. Library INFs (no devices) are matched by file name and version.
        // Windows: the models sections' minimum versions (ArchIds), and when both INFs have signed catalogs,
        // the newer one must be signed for every Windows the old one is (CatOs).
        // known, packRecs: the source's and the pack's records when already read (a split set as one record: all its packs').
        public static List<PackUpdate> CheckPack(PackManifest m, string source, Action<string> log, IList<InfRecord> known = null, List<InfRecord> packRecs = null)
        {
            string how;
            if (packRecs == null) packRecs = PackRecords(m.File, true, out how);
            var inPack = new Dictionary<string, InfRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in packRecs) inPack[r.Path] = r;
            var errors = new List<string>();
            var src = known ?? ListRecords(source, errors);
            foreach (var e in errors) log(Lang.T("소스를 읽지 못함: ") + e);
            log(string.Format(Lang.T("팩 INF {0}개, 소스 INF {1}개"), packRecs.Count, src.Count));

            var oldIds = m.Infs.ToDictionary(e => e, e => { InfRecord r; return inPack.TryGetValue(e.PackPath, out r) ? ArchIds(r) : new Dictionary<string, long>(); });
            var needed = new HashSet<string>(oldIds.Values.SelectMany(s => s.Keys), StringComparer.Ordinal);
            var finder = new InfFinder(src, needed);
            var byPath = finder.ByPath;
            var vers = finder.Vers;
            Func<string, string> fileName = InfFileName;
            // The record's source paths, as this source has them when it is the made source a folder level up or down.
            var srcPaths = Rebase(m.Infs.Select(e => e.SourcePath).ToList(), new HashSet<string>(byPath.Keys, StringComparer.OrdinalIgnoreCase));
            if (srcPaths != null) log(Lang.T("만든 소스와 폴더 한 단계 다른 같은 소스로 봅니다: 경로를 맞춰 찾음"));

            var result = new List<PackUpdate>();
            for (int at = 0; at < m.Infs.Count; at++)
            {
                var e = m.Infs[at];
                string sp = srcPaths != null ? srcPaths[at] : e.SourcePath;
                var u = new PackUpdate { Entry = e };
                result.Add(u);
                InfRecord old;
                if (!inPack.TryGetValue(e.PackPath, out old)) { u.Status = Lang.T("팩에서 찾지 못함"); u.Missing = true; continue; }
                var ov = DriverVerOf(old);
                var oldOs = CatOs(old);
                if (e.DriverVer.Length == 0)
                {   // a record made without them: from the INF in the pack
                    var s = Summarize(old);
                    e.DriverVer = s.DriverVer; e.Class = s.Class; e.Device = s.Device;
                }
                int samePath;
                bool pathSame = byPath.TryGetValue(sp, out samePath) && CompareVer(vers[samePath], ov) == 0;
                var newer = new HashSet<int>();
                var equal = new HashSet<int>();
                int missingIds = 0;
                var ids = oldIds[e];
                if (ids.Count == 0)
                {   // a library INF: no IDs to follow
                    if (pathSame) equal.Add(samePath);
                    else
                    {
                        for (int j = 0; j < src.Count && equal.Count == 0; j++)
                            if (string.Equals(fileName(src[j].Path), fileName(sp), StringComparison.OrdinalIgnoreCase) && CompareVer(vers[j], ov) == 0) equal.Add(j);
                        if (equal.Count == 0) missingIds = 1;
                    }
                }
                foreach (var id in ids)
                {
                    var cands = finder.For(id, oldOs);
                    if (cands.Count == 0) { missingIds++; continue; }
                    int best = cands[0];
                    foreach (int c in cands) if (CompareVer(vers[c], vers[best]) > 0) best = c;
                    if (CompareVer(vers[best], ov) > 0) { newer.Add(best); continue; }
                    var same = cands.Where(c => CompareVer(vers[c], ov) == 0).ToList();
                    if (same.Count == 0) { missingIds++; continue; }
                    int named = same.FindIndex(c => string.Equals(fileName(src[c].Path), fileName(sp), StringComparison.OrdinalIgnoreCase));
                    equal.Add(pathSame && same.Contains(samePath) ? samePath : named >= 0 ? same[named] : same[0]);
                }
                u.Paths.AddRange(newer.Concat(equal).Distinct().Select(i => src[i].Path));
                u.Newer = newer.Count > 0;
                u.Missing = missingIds > 0;
                if (u.Newer)
                {
                    var top = newer.OrderByDescending(i => vers[i], Comparer<Tuple<DateTime, Version>>.Create(CompareVer)).First();
                    u.NewVer = src[top].VersionValue("DriverVer") ?? "";
                    u.Status = newer.Count == 1 ? Lang.T("새 버전") : string.Format(Lang.T("새 버전 (INF {0}개로 나뉨)"), newer.Count);
                }
                else if (equal.Count > 0) { u.Moved = !pathSame; u.Status = pathSame ? Lang.T("같음") : Lang.T("같음 (소스 경로 바뀜)"); }
                else u.Status = Lang.T("소스에 없음");
                if (u.Missing && u.Paths.Count > 0) u.Status += string.Format(Lang.T(", ID {0}개는 소스에 없음"), missingIds);
            }
            return result;
        }

        // A pack's record and its check against the next release of its source.
        static string TestMyPack(string root)
        {
            string d = Path.Combine(root, "mypack");
            Func<string, string, string> inf = (ver, models) => "[Version]\r\nClass=Net\r\nDriverVer=" + ver + "\r\n[Manufacturer]\r\n%M%=Dev,NTamd64\r\n[Dev.NTamd64]\r\n" + models;
            const string lib = "[Version]\r\nClass=Net\r\nDriverVer=01/01/2020,1.0\r\n";
            Action<string, string[]> zipOf = (f, entries) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                using (var za = ZipFile.Open(f, ZipArchiveMode.Create))
                    for (int i = 0; i < entries.Length; i += 2)
                        using (var w = new StreamWriter(za.CreateEntry(entries[i]).Open())) w.Write(entries[i + 1]);
            };
            // Release 1: x.inf serves DEV_1 and DEV_2; l.inf has no devices.
            string s1 = Path.Combine(d, "s1"), s2 = Path.Combine(d, "s2"), s3 = Path.Combine(d, "s3"), outDir = Path.Combine(d, "out");
            zipOf(Path.Combine(s1, "DP_T_1.zip"), new[] { "a/x.inf", inf("01/01/2020,1.0", "%D%=I, PCI\\VEN_1&DEV_1\r\n%D%=I, PCI\\VEN_1&DEV_2\r\n"), "lib/l.inf", lib });
            // Release 2, renamed as SDIO does: x.inf is newer and serves DEV_1 only; DEV_2 moved, same version, to y.inf.
            // w11.inf is newer still for DEV_1 but Windows 11 only (build 22000): not a stand-in for a driver for any Windows.
            zipOf(Path.Combine(s2, "DP_T_2.zip"), new[] { "a/x.inf", inf("02/02/2024,2.0", "%D%=I, PCI\\VEN_1&DEV_1\r\n"),
                                                          "b/y.inf", inf("01/01/2020,1.0", "%D%=I, PCI\\VEN_1&DEV_2\r\n"), "lib/l.inf", lib,
                                                          "c/w11.inf", "[Version]\r\nClass=Net\r\nDriverVer=03/03/2026,3.0\r\n[Manufacturer]\r\n%M%=Dev,NTamd64.10.0...22000\r\n"
                                                                       + "[Dev.NTamd64.10.0...22000]\r\n%D%=I, PCI\\VEN_1&DEV_1\r\n" });
            Directory.CreateDirectory(s3);
            string mine = Path.Combine(outDir, "mine.zip");
            BuildDriverPack(s1, new[] { "DP_T_1.zip|a/x.inf", "DP_T_1.zip|lib/l.inf" }, mine, x => { });
            var errors = new List<string>();
            var listed = ListMyPacks(outDir, errors);
            var m = listed.Count == 1 ? listed[0] : null;
            if (m == null || m.Source != s1 || m.Infs.Count != 2 || m.Infs[0].PackPath != "DP_T_1/a/x.inf" || m.Created == DateTime.MinValue)
                return "record: " + (m == null ? listed.Count + " packs, " + string.Join("; ", errors) : m.Source + " " + string.Join(",", m.Infs.Select(e => e.PackPath)));
            long w10 = 10L << 40;
            if (OsFamily(w10 | 17763) != OsFamily(w10 | 16225) || OsFamily(w10 | 26100) != OsFamily(w10 | 22000) || OsFamily(w10 | 22000) <= OsFamily(w10 | 19041) || OsFamily(w10) <= OsFamily(0))
                return "Windows version of a models section";
            Func<string, List<PackUpdate>> check = src => CheckPack(m, src, x => { });
            Func<List<PackUpdate>, string> show = us => string.Join("; ", us.Select(u => u.Status + "=" + string.Join(",", u.Paths)));
            string same = show(check(s1)), next = show(check(s2)), none = show(check(s3));
            if (same != "같음=DP_T_1.zip|a/x.inf; 같음=DP_T_1.zip|lib/l.inf") return "same source: " + same;
            if (next != "새 버전=DP_T_2.zip|a/x.inf,DP_T_2.zip|b/y.inf; 같음 (소스 경로 바뀜)=DP_T_2.zip|lib/l.inf") return "next release: " + next;
            if (none != "소스에 없음=; 소스에 없음=") return "empty source: " + none;
            // The made source a folder level up (F:\SDIO vs F:\SDIO\drivers): the same paths, one folder deeper.
            string nest = Path.Combine(d, "nest");
            Directory.CreateDirectory(Path.Combine(nest, "drivers"));
            File.Copy(Path.Combine(s1, "DP_T_1.zip"), Path.Combine(nest, "drivers", "DP_T_1.zip"), true);
            string up = show(check(nest));
            if (up != "같음=drivers/DP_T_1.zip|a/x.inf; 같음=drivers/DP_T_1.zip|lib/l.inf") return "made source a folder up: " + up;
            var inS1 = new HashSet<string>(ListRecords(s1, null).Select(r => r.Path), StringComparer.OrdinalIgnoreCase);
            var down = Rebase(new[] { "drivers/DP_T_1.zip|a/x.inf" }, inS1);
            if (down == null || down[0] != "DP_T_1.zip|a/x.inf") return "list from a folder up: " + (down == null ? "none" : down[0]);
            // One of the list's packs is gone: no question while the list's own source lacks it too, one once that has it.
            down = Rebase(new[] { "drivers/DP_T_1.zip|a/x.inf", "drivers/DP_GONE.zip|g.inf" }, inS1);
            bool goneFits = down != null && down[0] == "DP_T_1.zip|a/x.inf" && FitsHere(nest, down, inS1);
            File.WriteAllText(Path.Combine(nest, "drivers", "DP_GONE.zip"), "x");
            if (!goneFits || FitsHere(nest, down, inS1) || FitsHere(s1, new[] { "other.zip|g.inf" }, inS1)) return "list with a pack that is gone: " + goneFits;
            // A pack made without a record: the check still follows its IDs.
            string old1 = Path.Combine(d, "old", "o1.zip");
            zipOf(old1, new[] { "DP_T_1/a/x.inf", inf("01/01/2020,1.0", "%D%=I, PCI\\VEN_1&DEV_1\r\n%D%=I, PCI\\VEN_1&DEV_2\r\n"), "DP_T_1/lib/l.inf", lib });
            if (ReadManifest(old1) != null) return "a record out of nothing";
            var r1 = ManifestOf(old1, ListRecords(old1, null));
            if (r1.Infs.Count != 2 || !show(CheckPack(r1, s2, x => { })).StartsWith("새 버전=DP_T_2.zip|a/x.inf,DP_T_2.zip|b/y.inf; 같음")) return "pack without a record: " + show(CheckPack(r1, s2, x => { }));

            // Shared, then opened on the next release: x.inf's two IDs go to two INFs (not the Windows 11-only one), the library by its
            // name and version. The other way round: the older one, said so. Without the IDs: by the path, pack dates aside.
            string selSource, sharedSel = Path.Combine(d, "shared" + SelectionExt);
            var made = ListRecords(s1, null);
            SaveSharedSelection(sharedSel, made);
            var sharedRecs = LoadSelectionRecords(sharedSel, out selSource);
            var fit = FitList(sharedRecs, ListRecords(s2, null));
            if (selSource != "" || fit.Exact != 0 || fit.Older != 0 || fit.Missing.Count != 0 || string.Join(",", fit.Paths.OrderBy(p => p)) != "DP_T_2.zip|a/x.inf,DP_T_2.zip|b/y.inf,DP_T_2.zip|lib/l.inf")
                return "shared list: " + string.Join("; ", fit.Similar.Concat(fit.Missing));
            if (FitList(sharedRecs, made).Exact != 2) return "shared list, same source";
            fit = FitList(ListRecords(s2, null).Where(r => r.Path.EndsWith("a/x.inf")).ToList(), made);
            if (fit.Older != 1 || !fit.Paths.SetEquals(new[] { "DP_T_1.zip|a/x.inf" })) return "older stand-in: " + string.Join("; ", fit.Similar.Concat(fit.Missing));
            fit = FitList(new List<InfRecord> { new InfRecord { Path = "DP_X_26104.7z|a/x.inf" }, new InfRecord { Path = "DP_X_26104.7z|b.inf" } },
                          new List<InfRecord> { new InfRecord { Path = "drivers/DP_X_26114.7z|a/x.inf" }, new InfRecord { Path = "DP_X_26114.7z|a/x.inf" } });
            if (fit.Missing.Count != 1 || !fit.Paths.SetEquals(new[] { "DP_X_26114.7z|a/x.inf" })) return "list without IDs: " + string.Join("; ", fit.Similar.Concat(fit.Missing));
            using (var f = File.OpenWrite(sharedSel)) f.SetLength(f.Length / 2);
            try { LoadSelectionRecords(sharedSel, out selSource); return "cut-off shared list opened"; } catch (InvalidDataException) { }

            // Picked for a PC list: the list goes in the pack, and a rebuild picks for it again.
            var pc = new PcDevices { Computer = "PC1", Os = new TargetOs("amd64", 10, 0, 19045, 1), Profile = "0123456789abcdef" };
            pc.Devices.Add(TestDevice("PCI\\VEN_1&DEV_1", "1/1/2020", "1.0"));
            pc.Devices[0].HardwareIds = new[] { "PCI\\VEN_1&DEV_1" };
            string withPc = Path.Combine(d, "out2", "pc.zip");
            BuildDriverPack(s1, new[] { "DP_T_1.zip|a/x.inf", "DP_T_1.zip|lib/l.inf" }, withPc, x => { }, null,
                            new PackPcs { Pcs = new List<PcDevices> { pc }, Mode = PickMode.All, Paths = new HashSet<string> { "DP_T_1.zip|a/x.inf" } });
            var mp = ReadManifest(withPc);
            if (mp == null || mp.PcLists != 1 || mp.PickMode != PickMode.All || mp.Infs.Count != 2 || !mp.Infs[0].FromPcs || mp.Infs[1].FromPcs)
                return "pc record: " + (mp == null ? "none" : mp.PcLists + " " + mp.PickMode + " " + string.Join(",", mp.Infs.Select(e => e.FromPcs)));
            if (ListRecords(withPc, null).Any(r => r.Path.StartsWith(PcListsDir, StringComparison.OrdinalIgnoreCase))) return "pc lists read as drivers";
            var pcFiles = ExtractPcLists(withPc);
            var pcsBack = LoadDeviceLists(pcFiles, x => { });
            if (pcsBack.Count != 1 || pcsBack[0].Os.Build != 19045 || pcsBack[0].Devices.Count != 1) return "pc lists back: " + pcFiles.Length;
            var rec2 = ListRecords(s2, null);
            var again = PickForPcs(rec2, pcsBack, mp.PickMode, x => { }).Select(i => rec2[i].Path).ToList();
            if (!again.Contains("DP_T_2.zip|a/x.inf")) return "pick again: " + string.Join(",", again);

            // Split sets: new records say so (split=, set=); older ones are known by the pack window's names (<set>_<key>).
            string s4 = Path.Combine(d, "s4"), sets = Path.Combine(d, "sets");
            zipOf(Path.Combine(s4, "DP_A.zip"), new[] { "a/x.inf", inf("01/01/2020,1.0", "%D%=I, PCI\\VEN_1&DEV_1\r\n") });
            zipOf(Path.Combine(s4, "DP_B.zip"), new[] { "b/y.inf", inf("01/01/2020,1.0", "%D%=I, PCI\\VEN_1&DEV_2\r\n") });
            BuildDriverPack(s4, new[] { "DP_A.zip|a/x.inf" }, Path.Combine(sets, "new_DP_A.zip"), x => { }, null, null, 2, "new");
            BuildDriverPack(s4, new[] { "DP_A.zip|a/x.inf" }, Path.Combine(sets, "old_DP_A.zip"), x => { });
            BuildDriverPack(s4, new[] { "DP_B.zip|b/y.inf" }, Path.Combine(sets, "old_DP_B.zip"), x => { });
            BuildDriverPack(s4, new[] { "DP_A.zip|a/x.inf" }, Path.Combine(sets, "whole.zip"), x => { });
            var mine2 = ListMyPacks(sets, errors);
            Func<string, PackManifest> named = n => mine2.FirstOrDefault(p => Path.GetFileName(p.File) == n);
            Func<PackManifest, string> setText = p => p == null ? "none" : p.Split + ":" + p.Set + ":" + SetOf(p, mine2).Count;
            string setsGot = string.Join(" ", new[] { "new_DP_A.zip", "old_DP_A.zip", "old_DP_B.zip", "whole.zip" }.Select(n => setText(named(n))));
            if (setsGot != "2:new:1 2:old:2 2:old:2 0::1") return "split sets: " + setsGot;

            // Values this version doesn't know are refused, in the list of packs too; the ones it knows are read.
            Func<string, string> record = extra => { try { var p = ParseManifest("x.zip", ManifestHeader + "\n" + extra); return p.Split + " " + p.PickMode; } catch (InvalidDataException) { return "refused"; } };
            foreach (var bad in new[] { "split=99\nset=x", "split=-1\nset=x", "split=x", "pickmode=Newer", "pickmode=99" })
                if (record(bad) != "refused") return "record " + bad.Replace("\n", " ") + ": " + record(bad);
            if (record("split=2\nset=x\npickmode=All") != "2 All" || record("split=0") != "0 Best") return "record values: " + record("split=2\nset=x\npickmode=All") + ", " + record("split=0");
            zipOf(Path.Combine(d, "bad", "bad.zip"), new[] { ManifestName, ManifestHeader + "\nsplit=99\nset=x\n" });
            errors.Clear();
            if (ListMyPacks(Path.Combine(d, "bad"), errors).Count != 0 || errors.Count != 1) return "a bad record in the list of packs";

            // The same versioned SDIO pack made again: left as it was; another INF, or an unversioned pack (DP_A.zip): made.
            zipOf(Path.Combine(s4, "DP_C_26111.zip"), new[] { "c/z.inf", inf("01/01/2020,1.0", "%D%=I, PCI\\VEN_1&DEV_3\r\n"),
                                                               "c/w.inf", inf("01/01/2020,1.0", "%D%=I, PCI\\VEN_1&DEV_4\r\n") });
            string samePack = Path.Combine(sets, "same.zip");
            // The same SDIO pack in another folder (source moved): still left as it was.
            string s5 = Path.Combine(d, "s5");
            Directory.CreateDirectory(s5);
            File.Copy(Path.Combine(s4, "DP_C_26111.zip"), Path.Combine(s5, "DP_C_26111.zip"));
            var builtAgain = new[] {
                BuildDriverPack(s4, new[] { "DP_C_26111.zip|c/z.inf" }, samePack, x => { }),
                BuildDriverPack(s5, new[] { "DP_C_26111.zip|c/z.inf" }, samePack, x => { }),
                BuildDriverPack(s4, new[] { "DP_C_26111.zip|c/z.inf", "DP_C_26111.zip|c/w.inf" }, samePack, x => { }),
                BuildDriverPack(s4, new[] { "DP_A.zip|a/x.inf" }, Path.Combine(sets, "whole.zip"), x => { }) };
            // What the pack window says beforehand is what happens.
            var sameNow = ReadManifest(samePack);
            Func<string[], PackPcs, int, bool> skips = (infs, p, level) => WouldSkip(sameNow, s5, infs.ToList(), null, p, 0, null, level);
            var twoInfs = new[] { "DP_C_26111.zip|c/z.inf", "DP_C_26111.zip|c/w.inf" };
            if (!skips(twoInfs, null, -1) || skips(new[] { twoInfs[0] }, null, -1) || skips(twoInfs, new PackPcs { Pcs = new List<PcDevices>(), Paths = new HashSet<string>() }, -1)
                || BuildDriverPack(s5, twoInfs, samePack, x => { })) return "skipping foretold";
            Func<string, bool> otherWords = ver => WouldSkip(sameNow, s5, twoInfs.ToList(), twoInfs.ToDictionary(p => p, p => new InfSummary { Class = "Network", Device = "Other language", DriverVer = ver }), null, 0, null, -1);
            if (!otherWords("") || otherWords("01/01/2026,9.9")) return "skipping in another language";
            // The same SDIO pack unpacked (as in the SDIO base), its INFs in another order: left as it was; fewer INFs or the next version: made.
            var unpacked = new[] { "DP_C_26111/c/w.inf", "DP_C_26111/c/z.inf" };
            if (!skips(unpacked, null, -1) || skips(new[] { unpacked[0] }, null, -1) || skips(unpacked.Select(p => p.Replace("26111", "26112")).ToArray(), null, -1)) return "skipping from an unpacked pack";
            if (string.Join(",", builtAgain) != "True,False,True,True") return "unchanged packs skipped: " + string.Join(",", builtAgain);
            // A .wim (written by wimlib) carries its record too: read back, skipped when unchanged, made again at another level.
            if (Find7z() != null)
            {
                string sameWim = Path.Combine(sets, "same.wim");
                var wimAgain = new[] {
                    BuildDriverPack(s4, new[] { "DP_C_26111.zip|c/z.inf" }, sameWim, x => { }),
                    BuildDriverPack(s4, new[] { "DP_C_26111.zip|c/z.inf" }, sameWim, x => { }),
                    BuildDriverPack(s4, new[] { "DP_C_26111.zip|c/z.inf" }, sameWim, x => { }, null, null, 0, null, 0, 3) };
                var wimRecord = ReadManifest(sameWim);
                if (string.Join(",", wimAgain) != "True,False,True" || wimRecord == null || wimRecord.Infs.Count != 1)
                    return "wim pack record: " + string.Join(",", wimAgain) + (wimRecord == null ? ", none" : ", INFs " + wimRecord.Infs.Count);
            }
            return null;
        }
    }
}
