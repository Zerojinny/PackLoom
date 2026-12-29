using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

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
        public bool Signed;             // a catalog of it names a Windows version (the signature itself is not verified)
    }

    // One PC's devices as `drvinst collect` saves them: those with a third-party (oem*.inf)
    // driver or missing one, with that PC's Windows, to pick their drivers out of a big source.
    public sealed class PcDevices
    {
        public string Computer;          // a merged list: its PCs' names, comma-separated
        public TargetOs Os;
        public string Profile;           // HardwareProfile of all its devices; null in old lists
        public readonly List<DeviceInfo> Devices = new List<DeviceInfo>();
    }

    // Per device: the best match (SDIO order), the one with the version it has now (else the
    // best), or every match.
    public enum PickMode { Best, Installed, All }

    // What PickForPcs found for one distinct device: its matching INFs best first, and which it took.
    public sealed class DevicePick
    {
        public DeviceInfo Device;
        public TargetOs Os;
        public readonly List<PickCandidate> Candidates = new List<PickCandidate>();   // best first (SDIO order)
        public int Chosen = -1;   // index in Candidates; -1 = no driver in the source
    }

    public sealed class PickCandidate
    {
        public int Row;           // index in the records PickForPcs was given
        public InfCandidate Inf;
        public string MatchedId;
        public bool ByHardwareId; // else a compatible ID
    }

    public static partial class DriverService
    {
        public const string DeviceListExt = ".drvlist";
        public const string SelectionExt = ".drvsel";
        const string SelectionHeader = "# drvinst driver selection 1";

        // A driver pack's ticked INFs, to tick again later or elsewhere: a text file of the source
        // it was made from, then one INF path per line (as listed, "pack.7z|dir/x.inf" in a folder of packs).
        public static readonly string SelectionFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selections");

        public static void SaveSelection(string file, string source, IEnumerable<string> infPaths)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(file));
            Directory.CreateDirectory(dir);
            File.WriteAllLines(file, new[] { SelectionHeader, "source=" + source }.Concat(infPaths), new UTF8Encoding(false));
        }

        // A list to share: gzip'd, "drvsel 2", then each INF as our index keeps it (version, signed Windows, hardware IDs),
        // so that FitList finds the closest drivers on a PC that has another source. The source's path, which can name
        // the user, stays out.
        public static void SaveSharedSelection(string file, IEnumerable<InfRecord> records)
        {
            using (var w = new StreamWriter(new GZipStream(File.Create(file), CompressionLevel.Optimal), new UTF8Encoding(false)))
            {
                IndexLine(w, "drvsel", "2");
                WriteRecords(w, records);
            }
        }

        // Either kind of list. Of an own list (SaveSelection) only the paths are known; a shared one has source "".
        public static List<InfRecord> LoadSelectionRecords(string file, out string source)
        {
            bool gzip;
            using (var f = File.OpenRead(file)) gzip = f.ReadByte() == 0x1f && f.ReadByte() == 0x8b;
            if (!gzip) return LoadOwnSelection(file, out source).Select(p => new InfRecord { Path = p }).ToList();
            source = "";
            List<InfRecord> records = null;
            try
            {
                using (var r = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress), Encoding.UTF8))
                    if (r.ReadLine() == "drvsel\t2") records = ReadRecords(r);
            }
            catch (Exception) { }   // someone else's file, broken in any way: said below
            if (records == null) throw new InvalidDataException(Lang.T("드라이버 선택 목록 파일이 아니거나 손상되었습니다"));
            return records;
        }

        public static List<string> LoadSelection(string file, out string source)
        {
            return LoadSelectionRecords(file, out source).Select(r => r.Path).ToList();
        }

        static List<string> LoadOwnSelection(string file, out string source)
        {
            var lines = File.ReadAllLines(file, Encoding.UTF8);
            if (lines.Length == 0 || lines[0] != SelectionHeader) throw new InvalidDataException(Lang.T("드라이버 선택 목록 파일이 아닙니다"));
            int start = lines.Length > 1 && lines[1].StartsWith("source=", StringComparison.Ordinal) ? 2 : 1;
            source = start == 2 ? lines[1].Substring(7) : "";
            return lines.Skip(start).Where(l => l.Trim().Length > 0).ToList();
        }

        // Several lists as one: every INF once, in first-seen order. sources = each list's source,
        // distinct, a copy of one at another path counting as it (paths are relative to the source, so a
        // caller decides what differing sources mean).
        // An INF in several lists keeps what a shared one knows about it.
        public static List<InfRecord> MergeSelections(IEnumerable<string> files, out List<string> sources)
        {
            var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var merged = new List<InfRecord>();
            sources = new List<string>();
            foreach (var f in files)
            {
                string src;
                foreach (var r in LoadSelectionRecords(f, out src))
                {
                    int i;
                    if (!at.TryGetValue(r.Path, out i)) { at[r.Path] = merged.Count; merged.Add(r); }
                    else if (!IsKnown(merged[i]) && IsKnown(r)) merged[i] = r;
                }
                if (src.Length > 0 && !sources.Any(s => SameSource(s, src))) sources.Add(src);
            }
            return merged;
        }

        // False for an INF of an own list: its path is all there is.
        public static bool IsKnown(InfRecord r) { return r.Ver.Count > 0 || r.Manufacturers.Count > 0; }

        // The PC model: its built-in PCI and HD Audio devices (vendor/device/subsystem, revision
        // left out) and Windows arch + major.minor, order-free, over ALL its devices. Not the
        // collected list: which devices have a third-party driver, installed software components
        // (SWC), plugged-in USB devices and BIOS settings differ between PCs of one model.
        public static string HardwareProfile(TargetOs os, IEnumerable<DeviceInfo> all)
        {
            var ids = all.Where(d => d.DeviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)
                                  || d.DeviceId.StartsWith("HDAUDIO\\", StringComparison.OrdinalIgnoreCase))
                         .Select(d => (d.HardwareIds.FirstOrDefault(id => id.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase) < 0)
                                       ?? d.HardwareIds.FirstOrDefault() ?? d.DeviceId).ToUpperInvariant())
                         .Distinct().OrderBy(s => s, StringComparer.Ordinal);
            string text = string.Format(CultureInfo.InvariantCulture, "{0} {1}.{2}\n", os.Arch, os.Major, os.Minor) + string.Join("\n", ids);
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Take(8).Select(b => b.ToString("x2")));
        }

        public static PcDevices CollectDevices()
        {
            var all = Scan();
            var pc = new PcDevices { Computer = Environment.MachineName, Os = TargetOs.Current() };
            pc.Profile = HardwareProfile(pc.Os, all);
            pc.Devices.AddRange(all.Where(d => (d.DriverInf ?? "").StartsWith("oem", StringComparison.OrdinalIgnoreCase)
                                               || (d.HasProblem && d.ErrorCode != 22)));   // 22 = disabled
            return pc;
        }

        // UTF-8 tab-separated lines: "drvlist 1 computer arch major minor build productType profile", then per
        // device "dev name deviceId error matchingId driverInf date(M/d/yyyy) version" and its
        // "hw id" / "cc id" lines.
        public static void SaveDeviceList(string file, PcDevices pc)
        {
            using (var w = new StreamWriter(file, false, new UTF8Encoding(false)))
            {
                var os = pc.Os;
                IndexLine(w, "drvlist", "1", pc.Computer, os.Arch, os.Major.ToString(CultureInfo.InvariantCulture), os.Minor.ToString(CultureInfo.InvariantCulture),
                          os.Build.ToString(CultureInfo.InvariantCulture), os.ProductType.ToString(CultureInfo.InvariantCulture), pc.Profile);
                foreach (var d in pc.Devices)
                {
                    IndexLine(w, "dev", d.Name, d.DeviceId, d.ErrorCode.ToString(CultureInfo.InvariantCulture), d.MatchingId, d.DriverInf,
                              d.DriverDate == DateTime.MinValue ? "" : d.DriverDate.ToString("M/d/yyyy", CultureInfo.InvariantCulture),
                              d.DriverVersion == null ? "" : d.DriverVersion.ToString(), d.ClassGuid);
                    foreach (var id in d.HardwareIds) IndexLine(w, "hw", id);
                    foreach (var id in d.CompatibleIds) IndexLine(w, "cc", id);
                }
            }
        }

        // A 12-digit address (Bluetooth, network) within a device ID; a GUID's last block is not one.
        static readonly System.Text.RegularExpressions.Regex Address = new System.Text.RegularExpressions.Regex("(?<![0-9A-Za-z-])[0-9A-Fa-f]{12}(?![0-9A-Za-z])");
        // Phones and players, printers, print queues: named by their owner.
        static readonly string[] OwnerNamed = { "{eec5ad98-8080-425f-922a-dabf3de3f69a}", "{4d36e979-e325-11ce-bfc1-08002be10318}", "{1ed2bbf9-11f0-4084-b21f-ad83a8e6dcdc}" };

        // A PC's list to give to others: its drivers are picked the same, but the PC's name, the devices' instance paths
        // (serial numbers) and addresses are out, and so are names people give their devices (Bluetooth, sound endpoints, phones,
        // printers). The new name is random, so that lists from different people still count as different PCs.
        public static PcDevices ForSharing(PcDevices pc)
        {
            var shared = new PcDevices
            {
                Computer = string.Join(",", ComputersOf(pc).Select(n => "PC-" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant())),
                Os = pc.Os, Profile = pc.Profile,
            };
            foreach (var d in pc.Devices)
            {
                Func<string[], string[]> clean = ids => ids.Where(i => !Address.IsMatch(i)).ToArray();
                string[] hw = clean(d.HardwareIds), cc = clean(d.CompatibleIds);
                string id = (d.DeviceId ?? "").ToUpperInvariant(), first = hw.Concat(cc).FirstOrDefault();
                if (first == null) continue;   // nothing to find a driver by
                bool named = id.StartsWith("BTH") || id.StartsWith("SWD\\MMDEVAPI") || OwnerNamed.Contains((d.ClassGuid ?? "").ToLowerInvariant());
                shared.Devices.Add(new DeviceInfo
                {
                    Name = named ? first : d.Name, DeviceId = id.Substring(0, id.IndexOf('\\') + 1), HardwareIds = hw, CompatibleIds = cc,
                    ErrorCode = d.ErrorCode, ClassGuid = d.ClassGuid, DriverInf = d.DriverInf, DriverDate = d.DriverDate, DriverVersion = d.DriverVersion,
                    MatchingId = d.MatchingId != null && Address.IsMatch(d.MatchingId) ? null : d.MatchingId,
                });
            }
            return shared;
        }

        public static PcDevices LoadDeviceList(string file)
        {
            // Streamed line by line: a big list (100k+ devices) is read once with no array of split
            // lines, and the "hw"/"cc" lines (the bulk) take one Substring, not a Split. ~2x faster.
            using (var sr = new StreamReader(file, Encoding.UTF8))
            {
                string head = sr.ReadLine();
                var h = head == null ? new string[0] : head.Split('\t');
                if (h.Length < 8 || h[0] != "drvlist" || h[1] != "1") throw new InvalidDataException(file + Lang.T(": PackLoom 장치 목록이 아닙니다"));
                Func<string, int> N = s => int.Parse(s, CultureInfo.InvariantCulture);
                var pc = new PcDevices { Computer = h[2], Os = new TargetOs(h[3], N(h[4]), N(h[5]), N(h[6]), N(h[7])),
                                         Profile = h.Length > 8 && h[8].Length > 0 ? h[8] : null };
                DeviceInfo d = null;
                List<string> hw = null, cc = null;
                Action flush = () => { if (d != null) { d.HardwareIds = hw.ToArray(); d.CompatibleIds = cc.ToArray(); pc.Devices.Add(d); } };
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    // "hw\t.." / "cc\t.." are tag(2) + tab + value: skip Split for these, the majority.
                    if (d != null && line.Length >= 3 && line[2] == '\t')
                    {
                        if (line[0] == 'h' && line[1] == 'w') { hw.Add(line.Substring(3)); continue; }
                        if (line[0] == 'c' && line[1] == 'c') { cc.Add(line.Substring(3)); continue; }
                    }
                    var f = line.Split('\t');
                    if (f[0] == "dev" && f.Length >= 8)
                    {
                        flush();
                        d = new DeviceInfo
                        {
                            Name = f[1], DeviceId = f[2], ErrorCode = uint.Parse(f[3], CultureInfo.InvariantCulture),
                            MatchingId = f[4].Length > 0 ? f[4] : null, DriverInf = f[5].Length > 0 ? f[5] : null,
                            DriverDate = Inf.ParseDate(f[6]), DriverVersion = Inf.ParseVersion(f[7]),
                            ClassGuid = f.Length >= 9 ? f[8] : null,
                        };
                        hw = new List<string>(); cc = new List<string>();
                    }
                    else if (d != null && f.Length >= 2 && f[0] == "hw") hw.Add(f[1]);
                    else if (d != null && f.Length >= 2 && f[0] == "cc") cc.Add(f[1]);
                }
                flush();
                return pc;
            }
        }

        // The lists in a folder (not its subfolders, where merged lists are written) or the file itself.
        public static List<string> DeviceListFiles(string path)
        {
            return Directory.Exists(path)
                ? Directory.GetFiles(path, "*" + DeviceListExt).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string> { path };
        }

        // A broken or half-uploaded list is skipped with a log line, not fatal for the others.
        public static List<PcDevices> LoadDeviceLists(IEnumerable<string> files, Action<string> log)
        {
            var pcs = new List<PcDevices>();
            foreach (var f in files)
                try { pcs.Add(LoadDeviceList(f)); }
                catch (Exception ex) { log(Lang.T("건너뜀 ") + Path.GetFileName(f) + ": " + ex.Message); }
            return pcs;
        }

        // Merges the lists into outDir (one file per Windows and model); returns how many were read.
        public static int MergeListFiles(IEnumerable<string> files, string outDir, Action<string> log)
        {
            var pcs = LoadDeviceLists(files, log);
            var merged = MergeDeviceLists(pcs);
            if (merged.Count > 0) Directory.CreateDirectory(outDir);
            foreach (var m in merged)
            {
                var name = MergedListName(m);
                SaveDeviceList(Path.Combine(outDir, name), m);
                log(string.Format(Lang.T("{0}: PC {1}대, 장치 {2}개"), name, ComputersOf(m).Count(), m.Devices.Count));
            }
            return pcs.Count;
        }

        public static IEnumerable<string> ComputersOf(PcDevices pc)
        {
            return pc.Computer.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0);
        }

        // Same IDs and the same driver version = one device (Installed mode needs the versions).
        public static List<DeviceInfo> DistinctDevices(IEnumerable<DeviceInfo> devices)
        {
            return devices.GroupBy(d => string.Join(";", d.HardwareIds.Concat(d.CompatibleIds)).ToUpperInvariant() + "|" + d.DriverVersion, StringComparer.Ordinal)
                          .Select(g => g.First()).ToList();
        }

        // One list per Windows (build included: decorations can name it) and model, its devices
        // deduplicated and its PCs' names kept, so picking from it equals picking from them all.
        // Merging merged lists again gives the same lists.
        public static List<PcDevices> MergeDeviceLists(IEnumerable<PcDevices> pcs)
        {
            return pcs.GroupBy(p => p.Os + "|" + p.Profile).Select(g =>
            {
                var m = new PcDevices
                {
                    Computer = string.Join(",", g.SelectMany(ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)),
                    Os = g.First().Os, Profile = g.First().Profile,
                };
                m.Devices.AddRange(DistinctDevices(g.SelectMany(p => p.Devices)));
                return m;
            }).OrderByDescending(m => ComputersOf(m).Count()).ToList();
        }

        public static string MergedListName(PcDevices m)
        {
            return string.Format(CultureInfo.InvariantCulture, "merged_{0}_{1}_{2}.{3}.{4}{5}", m.Profile ?? "nomodel", m.Os.Arch, m.Os.Major, m.Os.Minor, m.Os.Build, DeviceListExt);
        }

        // The records (by index) to put in a pack for these PCs. Lab PCs repeat each other, so
        // PCs on the same Windows are matched together, each distinct device (IDs + the driver
        // version it has) once: the union of what any PC of a model needs. log gets the PC count,
        // models (HardwareProfile) and, per Windows, devices found / without a driver in the source.
        // signedOnly: a driver whose catalog is not signed for the PC's Windows is reported as a candidate, never picked.
        public static HashSet<int> PickForPcs(IList<InfRecord> records, IEnumerable<PcDevices> pcs, PickMode mode, Action<string> log, List<DevicePick> report = null, bool signedOnly = false)
        {
            var picked = new HashSet<int>();
            var list = pcs.ToList();
            // PCs by name: a merged list stands for all of its PCs, and a PC in two lists counts once.
            Func<IEnumerable<PcDevices>, List<string>> names = ps => ps.SelectMany(ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase)
                                                                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var models = list.GroupBy(p => p.Profile ?? "?").Select(g => new { g.Key, Names = names(g) }).OrderByDescending(g => g.Names.Count).ToList();
            log(string.Format(Lang.T("PC {0}대, 하드웨어 사양 {1}종: {2}"), names(list).Count, models.Count,
                              string.Join(", ", models.Select(g => string.Format(Lang.T("{0} {1}대({2})"), g.Key == "?" ? Lang.T("사양 정보 없음") : g.Key.Substring(0, 6), g.Names.Count,
                                                                                   string.Join(" ", g.Names.Take(4)) + (g.Names.Count > 4 ? " …" : ""))))));
            foreach (var sameOs in list.GroupBy(p => p.Os.ToString()))
            {
                var os = sameOs.First().Os;
                var devices = DistinctDevices(sameOs.SelectMany(p => p.Devices));
                var set = HwidSet.FromDevices(devices, os);
                var cands = records.AsParallel().AsOrdered().Select((r, i) => new { c = set.Match(r), i }).Where(x => x.c != null).ToList();
                var found = new HashSet<string>();
                var missing = new HashSet<string>();
                foreach (var d in devices)
                {
                    var matches = cands.Select(x => { string m; long s = Score(d, x.c, null, out m); return new { x.c, x.i, s, m }; })
                                       .Where(x => x.s != long.MaxValue).ToList();
                    string ids = string.Join(";", d.HardwareIds);
                    var pick = report == null ? null : new DevicePick { Device = d, Os = os };
                    if (pick != null)
                    {
                        var ranked = matches.ToList();
                        // Ties in record order, as the pick below keeps the first of equals: the one taken ranks first.
                        ranked.Sort((a, b) => Better(a.c, a.s, b.c, b.s) ? -1 : Better(b.c, b.s, a.c, a.s) ? 1 : a.i.CompareTo(b.i));
                        foreach (var x in ranked)
                            pick.Candidates.Add(new PickCandidate { Row = x.i, Inf = x.c, MatchedId = x.m, ByHardwareId = IdIndex(d.HardwareIds, x.m) >= 0 });
                        report.Add(pick);
                    }
                    if (signedOnly) matches = matches.Where(x => x.c.CatalogOk).ToList();
                    if (matches.Count == 0) { missing.Add(d.Name); continue; }
                    found.Add(ids);
                    if (IsDisk(d)) continue;   // a filter at best: its candidates are reported, none is chosen
                    if (mode == PickMode.All) { foreach (var x in matches) picked.Add(x.i); if (pick != null) pick.Chosen = 0; continue; }
                    var pool = mode == PickMode.Installed && d.DriverVersion != null && matches.Any(x => x.c.Version == d.DriverVersion)
                             ? matches.Where(x => x.c.Version == d.DriverVersion).ToList() : matches;
                    var best = pool[0];
                    foreach (var x in pool.Skip(1)) if (Better(x.c, x.s, best.c, best.s)) best = x;
                    picked.Add(best.i);
                    if (pick != null) pick.Chosen = pick.Candidates.FindIndex(x => x.Row == best.i);
                }
                int distinct = devices.Select(d => string.Join(";", d.HardwareIds)).Distinct().Count();
                log(string.Format(Lang.T("{0} (PC {1}대): 서로 다른 장치 {2}개 중 {3}개 찾음{4}"), os, names(sameOs).Count, distinct, found.Count,
                                  missing.Count == 0 ? "" : Lang.T(", 없음: ") + string.Join(", ", missing.Take(10)) + (missing.Count > 10 ? " …" : "")));
            }
            return picked;
        }

        // The rows a pick took though their catalog is not signed for the PC's Windows (nothing better fitted).
        public static List<int> PickedUnsigned(IEnumerable<DevicePick> report, PickMode mode)
        {
            return report.Where(p => p.Chosen >= 0).SelectMany(p => mode == PickMode.All ? p.Candidates : new List<PickCandidate> { p.Candidates[p.Chosen] })
                         .Where(c => !c.Inf.CatalogOk).Select(c => c.Row).Distinct().ToList();
        }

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
            if (os.Count == 0) os.Add(Lang.T("미지정"));
            var devices = r.Manufacturers.SelectMany(m => m.Sections.Values).SelectMany(s => s).Select(m => m.Desc)
                           .Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            bool known;
            return new InfSummary
            {
                Record = r,
                HasDevices = devices.Count > 0,
                Device = devices.Count == 0 ? Path.GetFileName(r.Path.Replace('|', '/'))
                       : devices.Count == 1 ? devices[0] : string.Format(Lang.T("{0} 외 {1}개"), devices[0], devices.Count - 1),
                Class = ClassName(r.VersionValue("ClassGuid"), r.VersionValue("Class"), out known),
                ClassKnown = known,
                Provider = Named(r.VersionValue("Provider")),
                DriverVer = r.VersionValue("DriverVer") ?? "",
                Os = os.Distinct().OrderBy(OsOrder).ToArray(),
                Signed = CatOs(r) != null,
                Arch = arch.Count > 0 ? arch.ToArray() : new[] { Lang.T("미지정") },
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
                default: return Lang.T("무효(NT") + a + ")";
            }
        }

        static string Named(string v) { return string.IsNullOrWhiteSpace(v) ? Lang.T("(없음)") : v.Trim(); }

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

        // A device's class as Device Manager names it. Lists collected before ClassGuid was
        // saved get it guessed from the IDs (guessed = true); a device without one is 기타 장치.
        public static string DeviceClass(DeviceInfo d, out bool guessed)
        {
            guessed = d.ClassGuid == null;
            string guid = guessed ? GuessClassGuid(d) : d.ClassGuid;
            bool known;
            return ClassName(string.IsNullOrEmpty(guid) ? OtherDevices : guid, null, out known);
        }

        const string OtherDevices = "{4d36e97e-e325-11ce-bfc1-08002be10318}";

        // 기타 장치: a device whose class is unknown, not a class the PC is known to have.
        public static string OtherDevicesClass { get { bool known; return ClassName(OtherDevices, null, out known); } }

        // ID prefix -> class, most specific first (PCI\CC_0403 before PCI\CC_04).
        static readonly string[][] ClassByIdPrefix =
        {
            new[] { "PCI\\CC_03", "{4d36e968-e325-11ce-bfc1-08002be10318}" },    // display
            new[] { "PCI\\CC_0403", "{4d36e97d-e325-11ce-bfc1-08002be10318}" },  // HD Audio controller: system devices
            new[] { "PCI\\CC_04", "{4d36e96c-e325-11ce-bfc1-08002be10318}" },    // sound
            new[] { "PCI\\CC_10", "{d94ee5d8-d189-4994-83d2-f68d7d41b0e6}" },    // security devices (AMD PSP)
            new[] { "USB\\COMPOSITE", "{36fc9e60-c465-11cf-8056-444553540000}" },
            new[] { "HDAUDIO\\", "{4d36e96c-e325-11ce-bfc1-08002be10318}" },
            new[] { "INTELAUDIO\\", "{4d36e96c-e325-11ce-bfc1-08002be10318}" },
            new[] { "USB\\CLASS_01", "{4d36e96c-e325-11ce-bfc1-08002be10318}" },
            new[] { "PCI\\CC_0D11", "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}" },  // bluetooth
            new[] { "USB\\CLASS_E0", "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}" },
            new[] { "BTH", "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}" },
            new[] { "PCI\\CC_02", "{4d36e972-e325-11ce-bfc1-08002be10318}" },    // network
            new[] { "PCI\\CC_0D", "{4d36e972-e325-11ce-bfc1-08002be10318}" },
            new[] { "PCI\\CC_0108", "{4d36e97b-e325-11ce-bfc1-08002be10318}" },  // storage controllers (NVMe)
            new[] { "PCI\\CC_01", "{4d36e96a-e325-11ce-bfc1-08002be10318}" },    // IDE ATA/ATAPI (SATA AHCI)
            new[] { "PCI\\CC_0C03", "{36fc9e60-c465-11cf-8056-444553540000}" },  // USB controllers
            new[] { "USB\\CLASS_08", "{36fc9e60-c465-11cf-8056-444553540000}" },
            new[] { "USB\\CLASS_09", "{36fc9e60-c465-11cf-8056-444553540000}" },
            new[] { "USB\\ROOT_HUB", "{36fc9e60-c465-11cf-8056-444553540000}" },
            new[] { "PCI\\CC_0805", "{a0a588a4-c46f-4b37-b7ea-c82fe89870c6}" },  // SD host
            new[] { "USB\\CLASS_0E", "{ca3e7ab9-b4c3-4ae6-8251-579ef933890f}" },  // camera
            new[] { "USB\\CLASS_03", "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}" },  // HID
            new[] { "HID\\", "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}" },
            new[] { "USB\\CLASS_0B", "{50dd5230-ba8a-11d1-bf5d-0000f805f530}" },  // smart card readers
            new[] { "SCSI\\CDROM", "{4d36e965-e325-11ce-bfc1-08002be10318}" },   // DVD/CD-ROM drives
            new[] { "IDE\\CDROM", "{4d36e965-e325-11ce-bfc1-08002be10318}" },
            new[] { "USBSTOR\\CDROM", "{4d36e965-e325-11ce-bfc1-08002be10318}" },
            new[] { "FTDIBUS\\", "{4d36e978-e325-11ce-bfc1-08002be10318}" },     // ports (COM)
            new[] { "USBSTOR\\", "{4d36e967-e325-11ce-bfc1-08002be10318}" },     // disk drives
            new[] { "SCSI\\", "{4d36e967-e325-11ce-bfc1-08002be10318}" },
            new[] { "DISPLAY\\", "{4d36e96e-e325-11ce-bfc1-08002be10318}" },     // monitors
            new[] { "SWC\\", "{5c4c3332-344d-483c-8739-259e934c9cc8}" },         // software components
            new[] { "SWD\\", "{62f9c741-b25a-46ce-b54c-9bccce08b6f2}" },         // software devices
            new[] { "UEFI\\", "{f2e7dd72-6468-4e36-b6f1-6488f42c1b52}" },        // firmware
            new[] { "PCI\\", "{4d36e97d-e325-11ce-bfc1-08002be10318}" },         // system devices (bridges, SMBus, ...)
            new[] { "ACPI\\", "{4d36e97d-e325-11ce-bfc1-08002be10318}" },
        };

        // shortcut: a fixed prefix table, wrong for odd devices; only for lists collected before ClassGuid was saved.
        static string GuessClassGuid(DeviceInfo d)
        {
            var ids = d.HardwareIds.Concat(d.CompatibleIds).Concat(new[] { d.DeviceId ?? "" }).Select(i => i.ToUpperInvariant()).ToList();
            return ClassByIdPrefix.Where(r => ids.Any(i => i.StartsWith(r[0], StringComparison.Ordinal))).Select(r => r[1]).FirstOrDefault();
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
        // info (by INF path, optional) adds each INF's version, class and device to the pack's record (drvpack.txt);
        // pcs (optional) keeps the PC lists the INFs were picked with in the pack, for a rebuild to pick again.
        // split/set (optional): the pack is one of a set split by class (1) or source pack (2), named <set>_<key>.
        // False: an unchanged pack was left as it was (SameAsMade). threads: the compressor's, 0 = all.
        // level: .7z -mx (-1 = 7, as SDIO's), .wim wimlib's compression (-1 = 2 LZX; 0 none, 1 XPRESS, 3 LZMS).
        // changed (optional): the INFs are checked against their catalogs, and those changed after signing go in it (CheckFiles).
        public static bool BuildDriverPack(string source, IEnumerable<string> infList, string outFile, Action<string> log,
                                           IDictionary<string, InfSummary> info = null, PackPcs pcs = null, int split = 0, string set = null, int threads = 0, int level = -1,
                                           ICollection<string> changed = null)
        {
            CheckPackFormat(outFile);
            var infs = infList.ToList();
            string packExt = Path.GetExtension(outFile).ToLowerInvariant();
            Func<string> recordNow = () => RecordOf(source, infs, info, pcs, split, set, packExt, level);
            Func<string> oldRecord = () => { try { return File.Exists(outFile) ? ManifestTextOf(outFile) : null; } catch (Exception) { return null; } };   // unreadable: make it again
            if (SameAsMade(oldRecord, recordNow(), infs, pcs))
            {
                log(Lang.T("바뀌지 않아 건너뜀"));
                return false;
            }
            bool folder = Directory.Exists(source);
            string stage = NewTempDir("drvinst_pack_");
            var gate = new object();
            int put = 0;   // files put in stage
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
                            int left;
                            lock (gate)
                            {
                                int before = CountFiles(stage);
                                left = CopyDirs(Path.GetFullPath(source).TrimEnd('\\'), dirs, stage);
                                put += CountFiles(stage) - before;
                            }
                            if (left > 0) say(string.Format(Lang.T("소스 맨 위에 INF와 함께 있는 팩 파일 {0}개는 넣지 않았습니다. 드라이버에 필요하면 INF와 함께 하위 폴더로 옮기세요."), left));
                            say(string.Format(Lang.T("폴더의 INF {0}개"), g.Count()));
                            if (changed != null) CheckFiles(stage, g, pcs, changed, say);
                            return;
                        }
                        string archive = folder ? Path.Combine(source, g.Key.Replace('/', '\\')) : source;
                        string x = NewTempDir("drvinst_x_");
                        try
                        {
                            string root = ExtractDirs(archive, dirs, x);
                            int files = CountFiles(root);
                            if (changed != null) CheckFiles(root, g, pcs, changed, say);
                            lock (gate)
                            {
                                MoveInto(root, folder ? Path.Combine(stage, Path.ChangeExtension(g.Key, null).Replace('/', '\\')) : stage);
                                put += files;
                            }
                        }
                        finally
                        {
                            DeleteTree(x);
                        }
                        say(string.Format(CultureInfo.InvariantCulture, Lang.T("{0}: INF {1}개 ({2:0.0}초)"),
                                          g.Key.Length > 0 ? g.Key : Path.GetFileName(source), g.Count(), sw.Elapsed.TotalSeconds));
                    }
                    catch (Exception ex)
                    {
                        lock (gate) if (failed == null) failed = ex;
                    }
                });
                if (failed != null) throw new IOException((failed.Message), failed);
                // Built under another name and swapped in at the end: a failed rebuild keeps the old pack.
                string full = Path.GetFullPath(outFile), part = BuildingName(full);
                try
                {
                    string record = recordNow();
                    CheckStage(stage, put);
                    if (packExt == ".wim")
                    {
                        WriteManifestFiles(stage, record, pcs);   // a WIM gets it with the drivers: no second write
                        put = CountFiles(stage);
                    }
                    PackFolder(stage, part, say, threads, level);
                    CheckStage(stage, put);
                    if (packExt != ".wim") AddManifest(part, record, pcs, say);
                    SwapIn(part, full);
                }
                finally
                {
                    if (File.Exists(part)) File.Delete(part);
                }
                say(Lang.T("저장: ") + full);
            }
            finally
            {
                DeleteTree(stage);
            }
            return true;
        }

        public const string SdioUrl = "https://www.glenn.delahoy.com/snappy-driver-installer-origin/";
        public const string ReleasesUrl = "https://github.com/Zerojinny/PackLoom/releases/latest";

        // PackLoom's newest release: GitHub answers ReleasesUrl with a redirect to .../releases/tag/v0.9.11.
        public static Version LatestRelease()
        {
            // .NET 4's own default is TLS 1.0, which GitHub refuses.
            System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;   // Tls12
            var ask = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(ReleasesUrl);
            ask.Method = "HEAD";
            ask.AllowAutoRedirect = false;
            ask.UserAgent = "PackLoom";
            ask.Timeout = 15000;
            using (var answer = ask.GetResponse()) return ReleaseVersion(answer.Headers["Location"]);
        }

        static Version ReleaseVersion(string url)
        {
            var m = Regex.Match(url ?? "", @"/releases/tag/v(\d+\.\d+\.\d+)$");
            if (!m.Success) throw new InvalidDataException(Lang.T("GitHub의 답에서 버전을 찾지 못했습니다."));
            return new Version(m.Groups[1].Value);
        }

        // Setting "CheckFiles" in the ini: the pack window has BuildPacks look for drivers changed after signing.
        public static bool CheckChanged = true;

        // The INFs (paths as BuildDriverPack takes them) unpacked under root whose files their catalogs don't know go in changed.
        // Only the architectures of the PCs the pack is for count; without PCs, an INF one of whose architectures is whole is only logged.
        static void CheckFiles(string root, IEnumerable<string> infs, PackPcs pcs, ICollection<string> changed, Action<string> say)
        {
            var check = new CatalogCheck();
            var wanted = pcs == null ? new HashSet<string>() : new HashSet<string>(pcs.Pcs.Select(p => p.Os.Arch));
            var gate = new object();
            int launchers = 0, unread = 0;
            string why = "";
            System.Threading.Tasks.Parallel.ForEach(infs, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Workers }, path =>
            {
                try
                {
                    string inf = Path.Combine(root, path.Substring(path.IndexOf(PackSep) + 1).Replace('/', '\\'));
                    var found = check.Changed(inf);
                    if (found.Keys.Any(wanted.Contains)) found = found.Where(f => wanted.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value);
                    int bad = found.Count(f => f.Value.Count > 0);
                    if (bad == 0) return;
                    // SDIO's stand-in for NVIDIA's two setups: /auto lets it in and runs NVIDIA's own.
                    foreach (var f in found.Values) f.RemoveAll(n => SdioLauncher.Names.Contains(Path.GetFileNameWithoutExtension(n)) && SdioLauncher.Is(Path.Combine(Path.GetDirectoryName(inf), n)));
                    if (found.Values.All(f => f.Count == 0)) { lock (gate) launchers++; return; }
                    bool part = wanted.Count == 0 && bad < found.Count;
                    say((part ? Lang.T("일부 아키텍처만 서명 뒤 바뀜: ") : Lang.T("서명 뒤 바뀐 드라이버: ")) + path + " ("
                        + string.Join("; ", found.Where(f => f.Value.Count > 0).Select(f => f.Key + ": " + string.Join(", ", f.Value.Take(5)) + (f.Value.Count > 5 ? " +" + (f.Value.Count - 5) : ""))) + ")");
                    if (!part) lock (gate) changed.Add(path);
                }
                catch (Exception e)   // Windows 7 has no such function; an unreadable file. The pack is made all the same.
                {
                    lock (gate) { unread++; why = e is EntryPointNotFoundException ? Lang.T("Windows 8 이상이 필요합니다") : e.Message; }
                }
            });
            if (launchers > 0) say(string.Format(Lang.T("SDIO가 설치 파일을 바꾼 NVIDIA INF {0}개: /auto는 그대로 설치합니다."), launchers));
            if (unread > 0) say(string.Format(Lang.T("바뀐 파일을 검사하지 못한 INF {0}개: {1}"), unread, why));
        }

        static void CheckPackFormat(string outFile)
        {
            string ext = Path.GetExtension(outFile).ToLowerInvariant();
            if (ext != ".zip" && ext != ".7z" && ext != ".wim") throw new NotSupportedException("pack format must be .zip, .7z or .wim: " + outFile);
            if (ext != ".zip" && Find7z() == null) throw new NotSupportedException("making a " + ext + " needs 7-Zip (7z.exe)");
        }

        // Bytes each job's INFs unpack to (their folders, as BuildDriverPack takes them), by output file: making the
        // biggest packs first keeps a long one from starting last and running alone. One listing per archive (SDIO base,
        // 545k files: ~3.5 s); a pack folder walks only the folders taken. Unknown (unreadable, no 7-Zip): 0.
        // shortcut: an INF folder inside another taken one counts twice, fine for an order.
        // "sub/DP_LAN.7z|x/a.inf" -> "DP_LAN", in the SDIO base "DP_LAN_26111/x/a.inf" -> "DP_LAN_26111"; a loose INF -> the source's name.
        public static string SourcePackOf(string path, string source)
        {
            int sep = path.IndexOf(PackSep);
            int top = path.IndexOf('/');
            if (sep < 0 && top > 0 && IsBasePack(path.Substring(0, top))) return path.Substring(0, top);
            string pack = sep >= 0 ? path.Substring(0, sep) : Directory.Exists(source) ? source.TrimEnd('\\') : source;
            return Path.GetFileNameWithoutExtension(pack.Replace('/', '\\'));
        }

        // Makes the packs of jobs (output file -> INF paths) from source. Returns { failed, skipped (unchanged) }.
        // Await it from the UI thread: the counts are kept by its continuations. log is called from other threads too.
        // changed (optional): see BuildDriverPack. An unchanged pack is skipped, so not checked.
        public static async Task<int[]> BuildPacks(string source, Dictionary<string, List<string>> jobs, IDictionary<string, InfSummary> info, PackPcs pcs,
                                                   int split, string set, int level, Action<string> log, PackProgress progress = null,
                                                   System.Collections.Concurrent.ConcurrentBag<string> changed = null)
        {
            int failed = 0, skipped = 0;
            // 4 packs at a time: 7-Zip gives a thread only to each 512 MB of a pack, so one small pack leaves most cores idle
            // (measured: 4 at once 2.3x faster, same sizes).
            var slots = new System.Threading.SemaphoreSlim(4);
            // Each pack's 7-Zip gets its share of the cores (all of them take ~11 GB of RAM for a big pack); the last one to
            // start gets them all, so it doesn't finish alone on a share (with 3 others still going: ~20 GB).
            int share = Math.Max(2, Environment.ProcessorCount / Math.Min(4, Math.Max(1, jobs.Count))), started = 0;
            // Biggest first by what they unpack to, so a long one doesn't start last and run alone at the end (the semaphore
            // lets the waiting packs in in this order). Not by INF count: video packs have few INFs and are the biggest.
            var bytes = jobs.Count > 1 ? await Task.Run(() => UnpackedSizes(source, jobs)) : null;
            // Progress by unpacked size, not pack count: one video pack can be a third of the time. Unknown sizes count 1 each.
            bool sized = bytes != null && bytes.Values.Sum() > 0;
            Func<string, long> weight = f => sized ? bytes[f] : 1;
            if (progress != null) progress.Start(jobs.Count, jobs.Keys.Sum(weight));
            await Task.WhenAll(jobs.OrderByDescending(j => bytes == null ? 0 : bytes[j.Key]).Select(async job =>
            {
                await slots.WaitAsync();
                int threads = ++started < jobs.Count ? share : 0;
                string name = Path.GetFileName(job.Key);
                bool made = false;
                if (progress != null) progress.Begin(name);
                try
                {
                    log(string.Format(Lang.T("{0}: INF {1}개"), name, job.Value.Count));
                    var found = changed == null ? null : new List<string>();
                    if (!await Task.Run(() => BuildDriverPack(source, job.Value, job.Key, line => log("  " + name + ": " + line), info, pcs, split, set, threads, level, found)))
                        skipped++;
                    else made = true;
                    if (found != null) foreach (var inf in found) changed.Add(inf);
                }
                catch (Exception ex)
                {
                    failed++;
                    log(Lang.T("  실패: ") + name + ": " + ex.Message);
                }
                finally
                {
                    slots.Release();
                    if (progress != null) progress.End(name, weight(job.Key), made);
                }
            }));
            return new[] { failed, skipped };
        }

        // A progress weight for each pack: its file size, or 1 each when one is a folder (summing a folder's files can take
        // seconds: an unpacked SDIO pack has 500k).
        internal static Func<string, long> Weights(IList<string> packs)
        {
            int image;
            var files = packs.Select(p => SplitImageIndex(p, out image)).ToList();
            if (files.Any(f => !File.Exists(f))) return p => 1;
            return p => new FileInfo(SplitImageIndex(p, out image)).Length;
        }

        // What BuildPacks has done, read by a progress window on a timer (lock it to read). Weights are unpacked bytes, or 1 a pack.
        public sealed class PackProgress
        {
            public int Packs, Done;
            public long Total, DoneWeight, MadeWeight;   // MadeWeight: packs really made, the rate for the time left (skipped ones take no time)
            public readonly List<string> Running = new List<string>();
            public readonly System.Diagnostics.Stopwatch Clock = new System.Diagnostics.Stopwatch();
            public string Step = "";                      // the caller's part of a longer job ("2/5: DP_LAN"), shown above the bar
            public void Start(int packs, long total) { lock (this) { Packs = packs; Total = total; Done = 0; DoneWeight = MadeWeight = 0; Running.Clear(); _left = _stamp = TimeSpan.Zero; Clock.Restart(); } }
            internal void Begin(string name) { lock (this) Running.Add(name); }
            internal void End(string name, long weight, bool made)
            {
                lock (this)
                {
                    Running.Remove(name); Done++; DoneWeight += weight;
                    if (!made) return;
                    MadeWeight += weight;
                    // The time left is set when a pack is made and counts down until the next: recomputed every second
                    // it would climb while the big packs run.
                    _stamp = Clock.Elapsed;
                    _left = TimeSpan.FromSeconds(_stamp.TotalSeconds * (Total - DoneWeight) / MadeWeight);
                }
            }
            TimeSpan _stamp, _left;
            // Null until a pack is made (no rate yet).
            public TimeSpan? Left()
            {
                lock (this)
                {
                    if (MadeWeight <= 0) return null;
                    var left = _left - (Clock.Elapsed - _stamp);
                    return left > TimeSpan.Zero ? left : TimeSpan.Zero;
                }
            }
        }

        public static Dictionary<string, long> UnpackedSizes(string source, IDictionary<string, List<string>> jobs)
        {
            var sizes = jobs.Keys.ToDictionary(k => k, k => 0L, StringComparer.OrdinalIgnoreCase);
            bool folder = Directory.Exists(source);
            // archive (PackSep part, "" = the source itself) -> folder -> jobs that take it
            var want = new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in jobs)
                foreach (var p in job.Value)
                {
                    int s = p.IndexOf(PackSep);
                    string key = s >= 0 ? p.Substring(0, s) : "", dir = ZipDir(p.Substring(s + 1));
                    Dictionary<string, HashSet<string>> dirs;
                    if (!want.TryGetValue(key, out dirs)) want[key] = dirs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                    HashSet<string> js;
                    if (!dirs.TryGetValue(dir, out js)) dirs[dir] = js = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    js.Add(job.Key);
                }
            foreach (var a in want)
                try
                {
                    string archive = folder ? Path.Combine(source, a.Key.Replace('/', '\\')) : source;
                    if (Directory.Exists(archive))
                    {
                        foreach (var d in a.Value)
                        {
                            string full = Path.Combine(archive, d.Key.Replace('/', '\\'));
                            long n = Directory.Exists(full) ? new DirectoryInfo(full).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
                            foreach (var j in d.Value) sizes[j] += n;
                        }
                        continue;
                    }
                    foreach (var f in ArchiveFileSizes(archive))
                        for (int i = f.Key.LastIndexOf('/'); ; i = f.Key.LastIndexOf('/', i - 1))
                        {   // the file's folder and each one above it
                            HashSet<string> js;
                            if (a.Value.TryGetValue(i < 0 ? "" : f.Key.Substring(0, i + 1), out js)) foreach (var j in js) sizes[j] += f.Value;
                            if (i <= 0) break;
                        }
                }
                catch (Exception) { }   // an order only: a pack whose size can't be read goes after the others
            return sizes;
        }

        // Every file of an archive ('/' path in the archive or WIM image -> bytes).
        static IEnumerable<KeyValuePair<string, long>> ArchiveFileSizes(string archive)
        {
            int image;
            string file = SplitImageIndex(archive, out image);
            if (Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (var za = ZipFile.OpenRead(file))
                    return za.Entries.Where(e => e.Name.Length > 0).Select(e => new KeyValuePair<string, long>(e.FullName.Replace('\\', '/'), e.Length)).ToList();
            }
            string sevenZip = Find7z(), prefix = ImagePrefix(sevenZip, file, image), o;
            if (Run(sevenZip, string.Format("l -ba \"{0}\"", file), out o) != 0) throw new IOException(o.Trim());
            var list = new List<KeyValuePair<string, long>>();
            // -ba lines: "2026-11-10 09:48:14 ....A         1234          567  path\name"; the columns are fixed.
            foreach (var line in o.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                long size;
                if (line.Length <= 53 || line[20] == 'D' || !long.TryParse(line.Substring(26, 12).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out size)) continue;
                string name = line.Substring(53);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) list.Add(new KeyValuePair<string, long>(name.Substring(prefix.Length).Replace('\\', '/'), size));
            }
            return list;
        }

        static int CountFiles(string dir) { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count(); }

        // Files gone from the stage (a disk cleaner) would leave a pack that looks fine and lacks them: checked before and after packing.
        static void CheckStage(string stage, int files)
        {
            int gone = files - CountFiles(stage);
            if (gone > 0) throw new IOException(string.Format(Lang.T("풀어 둔 임시 파일 {0}개가 만드는 동안 지워졌습니다. 디스크 정리 프로그램이 지웠을 수 있으니 다시 만드세요."), gone));
        }

        // A staged folder into outFile, by its extension. threads: 7-Zip's, 0 = all. Several packs made at once share the
        // cores: a 7-Zip with all of them takes ~11 GB for a big pack (128 MB dictionary), so 4 at once ran past 32 GB of RAM.
        static void PackFolder(string stage, string outFile, Action<string> say, int threads = 0, int level = -1)
        {
            string ext = Path.GetExtension(outFile).ToLowerInvariant(), sevenZip = Find7z();
            {
                string full = Path.GetFullPath(outFile);
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                if (File.Exists(full)) File.Delete(full);
                var zipTime = System.Diagnostics.Stopwatch.StartNew();
                // .7z as SDIO packs its own: solid, 512 MB blocks (in 64 MB chunks, below), files sorted by type and name
                // (-mqs: the same file of each driver version sits side by side), BCJ2 for executables.
                // On SDIO's Synaptics touchpad set (8.4 GB): 7z defaults 3.4 GB, these 239 MB, zip 4.3 GB.
                // .zip is multithreaded too. .wim is written by wimlib: 7-Zip only stores a WIM, uncompressed.
                if (ext == ".wim")
                {
                    LoadWimlib();
                    Wimlib.Create(full, stage, level < 0 ? 2 : level, threads);
                    say(string.Format(CultureInfo.InvariantCulture, Lang.T("만듦: {0} ({1:N0} KB, 압축 {2:0.0}초)"), full, new FileInfo(full).Length / 1024, zipTime.Elapsed.TotalSeconds));
                    return;
                }
                string mmt = "-mmt=" + (threads > 0 ? threads.ToString(CultureInfo.InvariantCulture) : "on");
                // -ms=512m: solid blocks of at most 512 MB unpacked, as in SDIO's packs.
                // -m0=LZMA2:c=64m: 7-Zip compresses the 512 MB blocks one after another and gives a block one thread pair per
                // chunk, so whole-block chunks left a single pack on ~3 threads (10.3 GB of NVIDIA drivers: 18:47 on 16 threads).
                // 64 MB chunks: 2.6x faster, 5-8% bigger; 7-Zip then keeps the dictionary at 64 MB. 32-bit SDIO unpacks it.
                string options = ext == ".7z" ? "-mx=" + (level < 0 ? 7 : level) + " -md=128m -m0=LZMA2:c=64m -ms=512m -mqs=on -mf=BCJ2 " + mmt : mmt;
                string add = string.Format("a -t{0} {1} \"{2}\" ", ext.Substring(1), options, full), rest = "";
                if (ext == ".7z")
                {   // INF and CAT in a block of their own, as in SDIO's packs: reading them then doesn't unpack
                    // the whole pack into memory (32-bit SDIO can't do that for a big one). No BCJ2 there, as in SDIO's.
                    RunOrThrow(sevenZip, add.Replace("-mf=BCJ2", "-mf=off") + string.Format("-r \"{0}\\*.inf\" \"{0}\\*.cat\"", stage));
                    rest = " -xr!*.inf -xr!*.cat";
                }
                if (sevenZip != null)
                    RunOrThrow(sevenZip, add + string.Format("\"{0}\\*\"", stage) + rest);
                else   // not CreateFromDirectory: .NET Framework writes '\' into entry names
                    using (var za = ZipFile.Open(full, ZipArchiveMode.Create))
                        foreach (var f in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
                            za.CreateEntryFromFile(f, f.Substring(stage.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal);
                say(string.Format(CultureInfo.InvariantCulture, Lang.T("만듦: {0} ({1:N0} KB, 압축 {2:0.0}초)"), full, new FileInfo(full).Length / 1024, zipTime.Elapsed.TotalSeconds));
            }
        }

        // Several driver packs as one. Each is extracted whole and its driver folders (a folder with an
        // INF, subfolders included: the unit install and BuildDriverPack use) are taken once. A folder
        // whose path is taken already is skipped when its files are the same, else kept as "<path>~2"
        // so neither pack's driver gets the other's files. Other files are kept from the first pack.
        // A folder is taken as it is (copied, not extracted; pack and index files in it are left out).
        public static void MergePacks(IList<string> packs, string outFile, Action<string> log, PackProgress progress = null)
        {
            CheckPackFormat(outFile);
            string stage = NewTempDir("drvinst_merge_");
            int put = 0;   // files put in stage
            var weight = Weights(packs);
            if (progress != null) { progress.Start(packs.Count, packs.Sum(weight)); lock (progress) progress.Step = Lang.T("1/2단계: 팩 푸는 중"); }
            try
            {
                foreach (var pack in packs)
                {
                    if (progress != null) progress.Begin(Path.GetFileName(pack));
                    bool folder = Directory.Exists(pack);
                    string x = folder ? Path.GetFullPath(pack).TrimEnd('\\') : NewTempDir("drvinst_x_");
                    try
                    {
                        if (!folder) Extract(pack, x);
                        int added = 0, same = 0, renamed = 0, image;
                        string packName = folder ? Path.GetFileName(x) : Path.GetFileNameWithoutExtension(SplitImageIndex(pack, out image));   // INFs at the root go under this
                        var units = DriverFolders(x);
                        foreach (var unit in units)
                        {
                            string rel = unit.Length > x.Length ? unit.Substring(x.Length + 1) : packName;
                            string target = rel;
                            bool dup = false;
                            for (int n = 2; Directory.Exists(Path.Combine(stage, target)); n++)
                            {
                                if (SameTree(unit, Path.Combine(stage, target))) { dup = true; break; }
                                target = rel + "~" + n;
                            }
                            if (dup) { same++; continue; }
                            if (target != rel) renamed++; else added++;
                            string dest = Path.Combine(stage, target);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            put += CountFiles(unit);
                            if (folder) CopyTree(unit, dest); else Directory.Move(unit, dest);
                        }
                        var skip = new[] { ".zip", ".7z", ".wim", ".bin", IndexExt };
                        foreach (var f in units.Contains(x) ? new List<string>() : Directory.EnumerateFiles(x, "*", SearchOption.AllDirectories).ToList())
                        {   // files outside driver folders (none, and x itself may be moved, when an INF lies at its top)
                            if (units.Any(u => f.StartsWith(u + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                            if (string.Equals(f, Path.Combine(x, ManifestName), StringComparison.OrdinalIgnoreCase)
                                || f.StartsWith(Path.Combine(x, PcListsDir) + "\\", StringComparison.OrdinalIgnoreCase)) continue;   // a my-pack record: not true of the merged pack
                            if (folder && skip.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                            string dest = Path.Combine(stage, f.Substring(x.Length + 1));
                            if (File.Exists(dest)) continue;
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            if (folder) File.Copy(f, dest); else File.Move(f, dest);
                            put++;
                        }
                        log(string.Format(Lang.T("{0}: 드라이버 폴더 {1}개 중 새로 {2}개, 같아서 건너뜀 {3}개, 경로가 겹쳐 ~N으로 {4}개"),
                                          Path.GetFileName(pack), units.Count, added, same, renamed));
                    }
                    finally
                    {
                        if (!folder) DeleteTree(x);
                    }
                    if (progress != null) progress.End(Path.GetFileName(pack), weight(pack), true);
                }
                // Nothing to count while 7-Zip compresses: the bar slides.
                if (progress != null) { progress.Start(1, 0); lock (progress) progress.Step = Lang.T("2/2단계: 합친 팩 압축 중"); progress.Begin(Path.GetFileName(outFile)); }
                // Built under another name and swapped in: a failed merge keeps the file it would have replaced.
                string full = Path.GetFullPath(outFile), part = BuildingName(full);
                try
                {
                    CheckStage(stage, put);
                    PackFolder(stage, part, log);
                    CheckStage(stage, put);
                    SwapIn(part, full);
                }
                finally
                {
                    if (File.Exists(part)) File.Delete(part);
                }
            }
            finally
            {
                DeleteTree(stage);
            }
        }

        static void CopyTree(string from, string to)
        {
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(to, f.Substring(from.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(f, target);
            }
        }

        // The outermost folders holding an INF (a folder inside one belongs to it).
        static List<string> DriverFolders(string root)
        {
            var units = new List<string>();
            foreach (var d in Directory.EnumerateFiles(root, "*.inf", SearchOption.AllDirectories).Select(Path.GetDirectoryName)
                                       .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d.Length))
                if (!units.Any(u => d.Equals(u, StringComparison.OrdinalIgnoreCase) || d.StartsWith(u + "\\", StringComparison.OrdinalIgnoreCase)))
                    units.Add(d);
            return units;
        }

        // Same file names (case ignored) with the same bytes.
        static bool SameTree(string a, string b)
        {
            Func<string, List<string>> files = d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)
                .Select(f => f.Substring(d.Length + 1)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var fa = files(a);
            var fb = files(b);
            return fa.SequenceEqual(fb, StringComparer.OrdinalIgnoreCase) && fa.All(f => SameFile(Path.Combine(a, f), Path.Combine(b, f)));
        }

        static bool SameFile(string a, string b)
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            using (var sa = File.OpenRead(a))
            using (var sb = File.OpenRead(b))
            {
                var ba = new byte[1 << 16];
                var bb = new byte[1 << 16];
                for (int n; (n = sa.Read(ba, 0, ba.Length)) > 0; )
                {
                    int m = 0;
                    while (m < n) { int r = sb.Read(bb, m, n - m); if (r <= 0) return false; m += r; }
                    for (int i = 0; i < n; i++) if (ba[i] != bb[i]) return false;
                }
                return true;
            }
        }

        // Loose driver folders (with subfolders) from a folder source, whole: a driver's own .bin (firmware) and archives
        // too. Left out: our indexes, and SDIO's packs and their indexes, known by name (DP_..._26111.7z, .bin). An INF at the
        // source's top takes the whole source, where any archive is a pack of its own; returns how many of those were left out.
        static int CopyDirs(string root, HashSet<string> dirs, string dest)
        {
            var packs = new[] { ".zip", ".7z", ".wim" };
            int left = 0;
            foreach (var d in dirs)
                foreach (var f in Directory.EnumerateFiles(Path.Combine(root, d.Replace('/', '\\')), "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant(), rel = f.Substring(root.Length + 1);
                    bool pack = packs.Contains(ext);
                    if (ext == IndexExt || (pack || ext == ".bin") && PackFolderName.IsMatch(Path.GetFileNameWithoutExtension(f))) continue;
                    if (d.Length == 0 && rel.StartsWith("indexes\\", StringComparison.OrdinalIgnoreCase)) continue;
                    if (d.Length == 0 && pack) { left++; continue; }
                    string target = Path.Combine(dest, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(f, target, true);
                }
            return left;
        }

        static void MoveInto(string from, string to)
        {
            Directory.CreateDirectory(to);
            // A name taken already (folder Intel\net and Intel.zip's net, or X.7z beside X.zip) gets ~2, ~3, as in a merge,
            // so neither driver gets the other's files.
            Func<string, string> free = name =>
            {
                string t = Path.Combine(to, name);
                for (int n = 2; Directory.Exists(t) || File.Exists(t); n++)
                    t = Path.Combine(to, Path.GetFileNameWithoutExtension(name) + "~" + n + Path.GetExtension(name));
                return t;
            };
            foreach (var d in Directory.GetDirectories(from)) Directory.Move(d, free(Path.GetFileName(d)));
            foreach (var f in Directory.GetFiles(from)) File.Move(f, free(Path.GetFileName(f)));
        }

        // Names beside a pack no other file has, with this process in them so DeleteLeftovers knows whose they are.
        static string OwnTag() { return "-" + System.Diagnostics.Process.GetCurrentProcess().Id + "-" + Guid.NewGuid().ToString("N").Substring(0, 8); }

        static string BuildingName(string full)
        {
            return Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full) + ".building" + OwnTag() + Path.GetExtension(full));
        }

        // What runs that are gone (killed, or their old file was locked) left beside this pack. Only our own names.
        static void DeleteLeftovers(string full)
        {
            var ours = new Regex("^(?:" + Regex.Escape(Path.GetFileNameWithoutExtension(full)) + @"\.building-(?<pid>\d{1,9})-[0-9a-f]{8}" + Regex.Escape(Path.GetExtension(full))
                                 + "|" + Regex.Escape(Path.GetFileName(full)) + @"\.replacing-(?<pid>\d{1,9})-[0-9a-f]{8})$", RegexOptions.IgnoreCase);
            try
            {
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(full)))
                {
                    var m = ours.Match(Path.GetFileName(f));
                    if (!m.Success) continue;
                    try { using (System.Diagnostics.Process.GetProcessById(int.Parse(m.Groups["pid"].Value, CultureInfo.InvariantCulture))) { } }
                    catch (ArgumentException) { File.Delete(f); }   // no such process
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // Puts part in place of full. The old file is only moved aside until then, so a failure leaves it as it was.
        static void SwapIn(string part, string full)
        {
            string old = full + ".replacing" + OwnTag();
            if (File.Exists(full))
            {
                // Moving a read-only file works but deleting it doesn't: refuse it here, as deleting it would.
                if ((File.GetAttributes(full) & FileAttributes.ReadOnly) != 0) throw new UnauthorizedAccessException(full);
                File.Move(full, old);
            }
            try { File.Move(part, full); }
            catch
            {
                if (File.Exists(old)) File.Move(old, full);
                throw;
            }
            // The new file is in place: a locked old one is only a leftover, removed by a later run's swap.
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            DeleteLeftovers(full);
        }

        static string TestSwapIn(string root)
        {
            string full = Path.Combine(root, "swap.zip"), part = Path.Combine(root, "swap.building.zip");
            File.WriteAllText(full, "old");
            File.WriteAllText(part, "new");
            bool threw = false;
            using (File.Open(part, FileMode.Open, FileAccess.Read, FileShare.None))   // locked, as by a virus scanner
                try { SwapIn(part, full); } catch (IOException) { threw = true; }
            if (!threw || File.ReadAllText(full) != "old" || !File.Exists(part)) return "failed swap lost the old pack";
            File.SetAttributes(full, FileAttributes.ReadOnly);
            threw = false;
            try { SwapIn(part, full); } catch (UnauthorizedAccessException) { threw = true; }
            File.SetAttributes(full, FileAttributes.Normal);
            if (!threw || File.ReadAllText(full) != "old") return "read-only pack replaced";
            // Files that only look like ours stay; what a run that is gone left goes (no process has an ID that isn't a multiple of 4).
            string[] stay = { full + ".replacing", Path.Combine(root, "swap.building-1-mine.zip"), Path.Combine(root, "other.building-999999999-0123abcd.zip") };
            string[] go = { Path.Combine(root, "swap.building-999999999-0123abcd.zip"), full + ".replacing-999999999-0123abcd" };
            foreach (var f in stay.Concat(go)) File.WriteAllText(f, "x");
            SwapIn(part, full);
            if (File.ReadAllText(full) != "new" || File.Exists(part) || !stay.All(File.Exists) || go.Any(File.Exists)
                || Directory.GetFiles(root, "swap.zip.replacing*").Length != 1) return "swap: " + string.Join(", ", Directory.GetFiles(root).Select(Path.GetFileName));
            return null;
        }

        // A driver as signed, then with a file changed; and what must not count: a file no CopyFiles names, another architecture's.
        static string TestCheckFiles(string root)
        {
            string src = Path.Combine(root, "chk"), dir = Path.Combine(src, "d"), outFile = Path.Combine(root, "chk.zip");
            Directory.CreateDirectory(Path.Combine(dir, "x64"));
            File.WriteAllText(Path.Combine(dir, "a.inf"), "[Version]\r\nCatalogFile=a.cat\r\n[Manufacturer]\r\n%M%=Dev,NTamd64,NTx86\r\n[Dev.NTamd64]\r\n%D%=I, PCI\\VEN_1\r\n[Dev.NTx86]\r\n%D%=I, PCI\\VEN_1\r\n"
                + "[I]\r\nCopyFiles=Sys, @b.dll\r\n[Sys]\r\nnew.sys,a.sys\r\n[SourceDisksNames]\r\n1=D,,,\r\n[SourceDisksNames.amd64]\r\n1=%D%,,,\\x64\r\n[SourceDisksFiles]\r\na.sys=1\r\nb.dll=1\r\nlisted.dll=1\r\n");
            foreach (var f in new[] { "a.sys", "b.dll", "listed.dll", "x64\\a.sys", "x64\\b.dll" }) File.WriteAllText(Path.Combine(dir, f), f);
            var cat = new List<byte>();
            using (var sha = System.Security.Cryptography.SHA256.Create())
                foreach (var f in new[] { "a.inf", "a.sys", "b.dll", "x64\\a.sys", "x64\\b.dll" })
                { cat.Add(4); cat.Add(32); cat.AddRange(sha.ComputeHash(File.ReadAllBytes(Path.Combine(dir, f)))); }
            File.WriteAllBytes(Path.Combine(dir, "a.cat"), cat.ToArray());
            var got = new List<string>();
            var log = new List<string>();
            Func<PackPcs, string> run = pcs =>
            {
                var changed = new List<string>();
                log.Clear();
                File.Delete(outFile);
                BuildDriverPack(src, new[] { "d/a.inf" }, outFile, log.Add, null, pcs, 0, null, 0, -1, changed);
                return changed.Count + (log.Any(l => l.Contains("a.sys") || l.Contains("b.dll")) ? " told" : "");
            };
            Func<string, PackPcs> pc = arch => new PackPcs { Pcs = new List<PcDevices> { new PcDevices { Computer = "PC", Os = new TargetOs(arch, 10, 0, 19045, 1), Profile = "0123456789abcdef" } }, Mode = PickMode.Best, Paths = new HashSet<string>() };
            got.Add(run(null));
            File.WriteAllText(Path.Combine(dir, "x64", "a.sys"), "changed");
            got.Add(run(null)); got.Add(run(pc("amd64"))); got.Add(run(pc("x86")));
            File.WriteAllText(Path.Combine(dir, "b.dll"), "changed");
            got.Add(run(null));
            return string.Join(",", got) == "0,0 told,1 told,0,1 told" ? null : "changed files: " + string.Join(",", got) + "; " + string.Join("; ", log);
        }

        // The work folder is out of %TEMP%'s cleanup, and a file that goes from it while a pack is made fails the pack.
        static string TestLostFile(string root)
        {
            if (TempRoot(@"C:\U\Local\Temp\", @"C:\U\Local") != @"C:\U\Local" || TempRoot(@"C:\U\Local\Temp\2\", @"c:\u\local\") != @"c:\u\local\"
                || TempRoot(@"D:\Temp\", @"C:\U\Local") != @"D:\Temp\" || TempRoot(@"C:\U\Local2\", @"C:\U\Local") != @"C:\U\Local2\" || TempRoot(@"D:\Temp\", null) != @"D:\Temp\") return "temp root";
            string src = Path.Combine(root, "lost"), outFile = Path.Combine(root, "lost.zip"), merged = Path.Combine(root, "lostm.zip");
            Directory.CreateDirectory(Path.Combine(src, "d"));
            File.WriteAllText(Path.Combine(src, "d", "a.inf"), "[Version]\r\n");
            File.WriteAllText(Path.Combine(src, "d", "a.sys"), "x");
            Action<string> clean = line =>   // logged once the files are in the stage
            { foreach (var f in Directory.GetFiles(RunTempDir(), "a.sys", SearchOption.AllDirectories)) File.Delete(f); };
            string told = Lang.T("풀어 둔 임시 파일 {0}개가 만드는 동안 지워졌습니다. 디스크 정리 프로그램이 지웠을 수 있으니 다시 만드세요.").Replace("{0}", "1");
            try { BuildDriverPack(src, new[] { "d/a.inf" }, outFile, clean); return "pack made without a lost file"; } catch (IOException e) { if (e.Message != told) return "lost file: " + e.Message; }
            try { MergePacks(new[] { src }, merged, clean); return "merge made without a lost file"; } catch (IOException e) { if (e.Message != told) return "lost file, merge: " + e.Message; }
            return File.Exists(outFile) || File.Exists(merged) ? "incomplete pack left" : null;
        }

        // Summaries (class/provider/OS/arch) and pack building, from a zip and from a folder of packs.
        static string TestDriverPack(string root, string zip, string packs)
        {
            if (ReleaseVersion("https://github.com/Zerojinny/PackLoom/releases/tag/v0.10.0") <= new Version("0.9.11")) return "release version";
            try { ReleaseVersion("https://github.com/login"); return "release version of another page"; } catch (InvalidDataException) { }
            string swapFail = TestSwapIn(root);
            if (swapFail != null) return swapFail;
            string checkFail = TestCheckFiles(root);
            if (checkFail != null) return checkFail;
            string lostFail = TestLostFile(root);
            if (lostFail != null) return lostFail;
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

            // A PC's device list: saved and read back, then its drivers picked three ways.
            var pc = new PcDevices { Computer = "PC1", Os = new TargetOs("amd64", 10, 0, 19045, 1), Profile = "0123456789abcdef" };
            pc.Devices.Add(TestDevice("PCI\\VEN_1234&DEV_5678", "1/1/2020", "1.0"));
            pc.Devices[0].ClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
            string listFile = Path.Combine(root, "pc1" + DeviceListExt);
            SaveDeviceList(listFile, pc);
            var back = LoadDeviceList(listFile);
            var bd = back.Devices.Count == 1 ? back.Devices[0] : null;
            if (back.Computer != "PC1" || back.Os.Build != 19045 || back.Profile != pc.Profile || bd == null || bd.HardwareIds.Length != 2 || bd.CompatibleIds.Length != 2
                || bd.DriverVersion != new Version(1, 0) || bd.MatchingId != "PCI\\VEN_1234&DEV_5678" || bd.ClassGuid != pc.Devices[0].ClassGuid)
                return "device list round trip";
            // Device classes: saved ones kept, none = 기타 장치, older lists (no class field) guessed from the IDs.
            const string display = "{4d36e968-e325-11ce-bfc1-08002be10318}";
            string oldList = Path.Combine(root, "old" + DeviceListExt);
            File.WriteAllText(oldList, "drvlist\t1\tOLD\tamd64\t10\t0\t19045\t1\n"
                + "dev\tGPU\tPCI\\X\t0\t\t\t\t\nhw\tPCI\\VEN_1&DEV_2\ncc\tPCI\\CC_030000\n"
                + "dev\tSSD\tPCI\\Y\t0\t\t\t\t\nhw\tPCI\\VEN_1&DEV_3\ncc\tPCI\\CC_010802\n"
                + "dev\tApp\tSWC\\Z\t0\t\t\t\t\nhw\tSWC\\VEN_1\n"
                + "dev\tOdd\tFOO\\Z\t0\t\t\t\t\nhw\tFOO\\BAR\n"
                + "dev\tDVD\tSCSI\\CDROM&VEN_X\t0\t\t\t\t\nhw\tSCSI\\CdRomATAPI_DVD\ncc\tGenCdRom\n");
            var old = LoadDeviceList(oldList).Devices;
            string guesses = string.Join(",", old.Select(x => x.ClassGuid == null ? GuessClassGuid(x) ?? "none" : "kept"));
            if (guesses != display + ",{4d36e97b-e325-11ce-bfc1-08002be10318},{5c4c3332-344d-483c-8739-259e934c9cc8},none,{4d36e965-e325-11ce-bfc1-08002be10318}")
                return "class guess: " + guesses;
            bool guessed, known;
            if (DeviceClass(old[0], out guessed) != ClassName(display, null, out known) || !guessed
                || DeviceClass(new DeviceInfo { ClassGuid = "" }, out guessed) != ClassName(OtherDevices, null, out known) || guessed
                || DeviceClass(old[3], out guessed) != ClassName(OtherDevices, null, out known))
                return "device class";
            Func<string, string, InfRecord> rec = (path, ver) => InfRecord.Parse(path, "[Version]\r\nDriverVer=01/01/2020," + ver
                + "\r\n[Manufacturer]\r\n%M%=Dev,NTamd64\r\n[Dev.NTamd64]\r\n%D%=I, PCI\\VEN_1234&DEV_5678\r\n");
            var recs = new List<InfRecord> { rec("old.inf", "1.0"), rec("new.inf", "2.0"),
                InfRecord.Parse("other.inf", "[Manufacturer]\r\n%M%=Dev,NTamd64\r\n[Dev.NTamd64]\r\n%D%=I, PCI\\VEN_9\r\n") };
            // Hardware profile: built-in PCI/HD Audio IDs only. Another PC of the model (other instance
            // path, revision, build, software components and USB devices) = same; another board = not.
            Func<string, string, string, DeviceInfo> dev = (inst, id, rev) =>
                new DeviceInfo { Name = "d", DeviceId = inst, HardwareIds = new[] { id + rev, id }, CompatibleIds = new string[0] };
            string m1 = HardwareProfile(back.Os, new[] { dev("PCI\\X\\3&1", "PCI\\VEN_1&DEV_2&SUBSYS_3", "&REV_01"), dev("SWC\\X\\1", "SWC\\SAM", ""),
                                                         dev("USB\\V\\1", "USB\\VID_1&PID_2", "&REV_1") });
            string m2 = HardwareProfile(new TargetOs("amd64", 10, 0, 22631, 1), new[] { dev("PCI\\X\\4&9", "PCI\\VEN_1&DEV_2&SUBSYS_3", "&REV_02") });
            string m3 = HardwareProfile(back.Os, new[] { dev("PCI\\X\\3&1", "PCI\\VEN_1&DEV_2&SUBSYS_4", "&REV_01") });
            if (m1 != m2 || m1 == m3 || m1.Length != 16) return "hardware profile";
            var lab = new PcDevices { Computer = "PC2", Os = back.Os, Profile = m1 };
            lab.Devices.AddRange(back.Devices);
            var twoLog = new List<string>();
            if (PickForPcs(recs, new[] { back, lab }, PickMode.Best, twoLog.Add).Count != 1 || !twoLog[0].Contains("PC 2대, 하드웨어 사양 2종")
                || !twoLog[1].Contains("서로 다른 장치 1개 중 1개"))
                return "two PCs: " + string.Join(" / ", twoLog);
            // Merging: PCs of one Windows + model -> one list, devices once, names kept; saved,
            // read back and merged again it stays the same, and picks the same drivers.
            var pc3 = new PcDevices { Computer = "PC3", Os = back.Os, Profile = back.Profile };
            pc3.Devices.AddRange(back.Devices);
            var merged = MergeDeviceLists(new[] { back, pc3, lab });
            var mm = merged.FirstOrDefault(x => x.Profile == back.Profile);
            if (merged.Count != 2 || mm == null || mm.Computer != "PC1,PC3" || mm.Devices.Count != 1) return "merge: " + string.Join(" / ", merged.Select(x => x.Computer + " " + x.Devices.Count));
            string mergedFile = Path.Combine(root, MergedListName(mm));
            SaveDeviceList(mergedFile, mm);
            var again = MergeDeviceLists(new[] { LoadDeviceList(mergedFile), back });
            var mergeLog = new List<string>();
            if (again.Count != 1 || again[0].Computer != "PC1,PC3" || again[0].Devices.Count != 1
                || PickForPcs(recs, again, PickMode.Best, mergeLog.Add).Count != 1 || !mergeLog[0].StartsWith("PC 2대"))
                return "merge again: " + string.Join(" / ", mergeLog);
            // To share: no PC name, serial number, address or name a person gave, and the same drivers picked.
            var mine = new PcDevices { Computer = "PC1,PC3", Os = back.Os, Profile = back.Profile };
            mine.Devices.AddRange(back.Devices);
            mine.Devices.Add(new DeviceInfo { Name = "Kim's phone", DeviceId = "BTHENUM\\DEV_F4B62D112233\\7&1", ClassGuid = "", MatchingId = "BTHENUM\\Dev_F4B62D112233",
                                              HardwareIds = new[] { "BTHENUM\\Dev_F4B62D112233", "BTHENUM\\{0000110b-0000-1000-8000-00805f9b34fb}" }, CompatibleIds = new string[0] });
            mine.Devices.Add(new DeviceInfo { Name = "Pad", DeviceId = "USB\\VID_1&PID_2\\SERIAL77", HardwareIds = new[] { "USB\\VID_1&PID_2" }, CompatibleIds = new string[0], ClassGuid = "" });
            string sharedFile = Path.Combine(root, "shared" + DeviceListExt);
            SaveDeviceList(sharedFile, ForSharing(mine));
            string sharedText = File.ReadAllText(sharedFile);
            var sharedPc = LoadDeviceList(sharedFile);
            if (new[] { "PC1", "PC3", "Kim", "F4B62D112233", "SERIAL77" }.Any(sharedText.Contains) || ComputersOf(sharedPc).Distinct().Count() != 2 || sharedPc.Devices.Count != 3
                || !sharedText.Contains("00805f9b34fb") || !PickForPcs(recs, new[] { sharedPc }, PickMode.Best, x => { }).SequenceEqual(PickForPcs(recs, new[] { mine }, PickMode.Best, x => { })))
                return "device list to share: " + sharedText;
            Func<PickMode, string> pick = m => string.Join(",", PickForPcs(recs, new[] { back }, m, x => { }).OrderBy(i => i));
            if (pick(PickMode.Best) != "1" || pick(PickMode.Installed) != "0" || pick(PickMode.All) != "0,1")
                return string.Format("pick for PC: best {0}, installed {1}, all {2}", pick(PickMode.Best), pick(PickMode.Installed), pick(PickMode.All));
            if (!PickForPcs(new[] { recs[0], new InfRecord { Path = "" } }, new[] { back }, PickMode.Best, x => { }).SetEquals(new[] { 0 })) return "pick among the ticked";
            // Signed only: an older signed driver is taken over the PC's own unsigned version; none signed = none picked, still reported.
            Func<string, InfRecord> cat = os =>
            {
                var signed = InfRecord.Parse(os + ".inf", "[Version]\r\nCatalogFile=a.cat\r\nDriverVer=01/01/2019,0.5\r\n[Manufacturer]\r\n%M%=Dev,NTamd64\r\n[Dev.NTamd64]\r\n%D%=I, PCI\\VEN_1234&DEV_5678\r\n");
                signed.Cats["a.cat"] = "2:" + os;
                return signed;
            };
            var signedRecs = new List<InfRecord> { recs[0], cat("10.0"), cat("6.1") };
            var unsignedReport = new List<DevicePick>();
            foreach (PickMode m in Enum.GetValues(typeof(PickMode)))
                if (!PickForPcs(signedRecs, new[] { back }, m, x => { }, null, true).SetEquals(new[] { 1 })) return "signed only: " + m;
            if (PickForPcs(new[] { recs[0], signedRecs[2] }, new[] { back }, PickMode.Best, x => { }, unsignedReport, true).Count != 0
                || unsignedReport[0].Chosen != -1 || unsignedReport[0].Candidates.Count != 2) return "signed only: none signed";
            // What a pick took unsigned: nothing while a signed one fits, else the one taken; "all" takes them with the signed one.
            Func<PickMode, InfRecord[], string> tookUnsigned = (m, of) =>
            {
                var took = new List<DevicePick>();
                PickForPcs(of, new[] { back }, m, x => { }, took);
                return string.Join(",", PickedUnsigned(took, m).OrderBy(i => i));
            };
            string unsignedPicks = tookUnsigned(PickMode.Best, signedRecs.ToArray()) + "|" + tookUnsigned(PickMode.Best, new[] { recs[0] }) + "|" + tookUnsigned(PickMode.All, signedRecs.ToArray());
            if (unsignedPicks != "|0|0,2") return "picked unsigned: " + unsignedPicks;
            if (Summarize(recs[0]).Signed || !Summarize(signedRecs[1]).Signed) return "summary signed flag";
            // The report ranks the same matches best first and points at what each mode took.
            var report = new List<DevicePick>();
            PickForPcs(recs, new[] { back }, PickMode.Installed, x => { }, report);
            if (report.Count != 1 || report[0].Candidates.Count != 2 || report[0].Candidates[0].Row != 1
                || report[0].Chosen != 1 || report[0].Candidates[report[0].Chosen].Row != 0 || report[0].Candidates[0].MatchedId == null)
                return "pick report: " + string.Join(" / ", report.Select(x => x.Chosen + ":" + string.Join(",", x.Candidates.Select(c => c.Row + "=" + c.MatchedId))));
            string[] ccIds = back.Devices[0].CompatibleIds;
            back.Devices[0].CompatibleIds = ccIds.Concat(new[] { "GenDisk" }).ToArray();
            report.Clear();
            bool diskPicked = pick(PickMode.Best) + pick(PickMode.All) != "" || PickForPcs(recs, new[] { back }, PickMode.Best, x => { }, report).Count != 0;
            back.Devices[0].CompatibleIds = ccIds;
            if (diskPicked || report[0].Chosen != -1 || report[0].Candidates.Count != 2) return "a disk drive got a driver by itself";

            var log = new List<string>();
            string out1 = Path.Combine(root, "made", "one.zip"), out2 = Path.Combine(root, "made", "two.zip");
            BuildDriverPack(zip, new[] { "good/g.inf" }, out1, log.Add);
            BuildDriverPack(packs, new[] { "sub/pack.zip|good/g.inf" }, out2, log.Add);
            Func<string, string> names = f =>
            {
                using (var za = ZipFile.OpenRead(f))
                    return string.Join(",", za.Entries.Where(e => e.Name.Length > 0).Select(e => e.FullName).OrderBy(n => n));   // files; 7-Zip also adds folder entries
            };
            if (names(out1) != "drvpack.txt,good/g.cat,good/g.inf") return "pack from zip holds " + names(out1);
            long goodBytes;
            using (var za = ZipFile.OpenRead(zip)) goodBytes = za.Entries.Where(e => e.FullName.Replace('\\', '/').StartsWith("good/")).Sum(e => e.Length);
            var sized = UnpackedSizes(zip, new Dictionary<string, List<string>> { { "a", new List<string> { "good/g.inf" } }, { "b", new List<string>() } });
            var sizedFolder = UnpackedSizes(packs, new Dictionary<string, List<string>> { { "a", new List<string> { "sub/pack.zip|good/g.inf" } } });
            if (goodBytes == 0 || sized["a"] != goodBytes || sized["b"] != 0 || sizedFolder["a"] != goodBytes)
                return "unpacked sizes: " + goodBytes + " / " + sized["a"] + "," + sized["b"] + "," + sizedFolder["a"];
            if (names(out2) != "drvpack.txt,sub/pack/good/g.cat,sub/pack/good/g.inf") return "pack from folder of packs holds " + names(out2);

            // A folder source's driver folder goes in whole, firmware and its own archives too; only SDIO's packs and indexes and
            // ours stay out. An INF at the source's top doesn't pull in the packs beside it. The user's files beside the pack stay.
            string loose = Path.Combine(root, "loose"), drv = Path.Combine(loose, "drv"), outLoose = Path.Combine(root, "made", "loose.zip");
            Directory.CreateDirectory(drv);
            Directory.CreateDirectory(Path.Combine(loose, "indexes"));
            foreach (var f in new[] { "drv\\a.inf", "drv\\DP_X_26111.7z", "drv\\DP_X_26111.bin", "drv\\x" + IndexExt, "drv\\extra.zip", "top.inf", "top.bin", "other.zip", "indexes\\my.bin" })
                File.WriteAllText(Path.Combine(loose, f), f);
            var fw = new byte[] { 0, 255, 13, 10, 26, 0, 1 };
            File.WriteAllBytes(Path.Combine(drv, "firmware.bin"), fw);
            string[] beside = { Path.Combine(root, "made", "loose.building.zip"), outLoose + ".replacing" };
            foreach (var f in beside) File.WriteAllText(f, "mine");
            BuildDriverPack(loose, new[] { "drv/a.inf" }, outLoose, log.Add);
            BuildDriverPack(loose, new[] { "drv/a.inf" }, outLoose, log.Add);   // over the first one
            if (names(outLoose) != "drv/a.inf,drv/extra.zip,drv/firmware.bin,drvpack.txt") return "pack from a driver folder holds " + names(outLoose);
            using (var za = ZipFile.OpenRead(outLoose))
            using (var s0 = za.GetEntry("drv/firmware.bin").Open())
            using (var ms = new MemoryStream()) { s0.CopyTo(ms); if (!ms.ToArray().SequenceEqual(fw)) return "firmware changed in the pack"; }
            log.Clear();
            string outTop = Path.Combine(root, "made", "top.zip");
            BuildDriverPack(loose, new[] { "top.inf" }, outTop, log.Add);
            if (names(outTop) != "drv/a.inf,drv/firmware.bin,drvpack.txt,top.bin,top.inf" || !log.Any(l => l.Contains("2"))) return "pack from the source's top holds " + names(outTop) + "; " + string.Join("; ", log);
            MergePacks(new[] { out1, outTop }, outLoose, log.Add);
            if (!beside.All(f => File.Exists(f) && File.ReadAllText(f) == "mine") || Directory.GetFiles(Path.Combine(root, "made"), "loose*").Length != 3)
                return "files beside the pack: " + string.Join(", ", Directory.GetFiles(Path.Combine(root, "made")).Select(Path.GetFileName));

            // Merging packs: the same driver folder once, a different one under the same path as "~2".
            Action<string, string[]> zipOf = (f, entries) =>
            {
                using (var za = ZipFile.Open(f, ZipArchiveMode.Create))
                    for (int i = 0; i < entries.Length; i += 2)
                        using (var w = new StreamWriter(za.CreateEntry(entries[i]).Open())) w.Write(entries[i + 1]);
            };
            string pa = Path.Combine(root, "made", "pa.zip"), pb = Path.Combine(root, "made", "pb.zip"), pm = Path.Combine(root, "made", "merged.zip");
            zipOf(pa, new[] { "drv/a.inf", "x", "drv/a.sys", "1", "same/s.inf", "s", "readme.txt", "a" });
            zipOf(pb, new[] { "drv/a.inf", "x", "drv/a.sys", "2", "same/s.inf", "s", "b/sub/b.inf", "b", "readme.txt", "b" });
            string fc = Path.Combine(root, "made", "fc");   // a folder: same "same", a new driver, a pack file left out
            Directory.CreateDirectory(Path.Combine(fc, "same"));
            Directory.CreateDirectory(Path.Combine(fc, "c"));
            File.WriteAllText(Path.Combine(fc, "same", "s.inf"), "s");
            File.WriteAllText(Path.Combine(fc, "c", "c.inf"), "c");
            File.Copy(pa, Path.Combine(fc, "inner.zip"));
            MergePacks(new[] { pa, pb, fc }, pm, log.Add);
            if (names(pm) != "b/sub/b.inf,c/c.inf,drv/a.inf,drv/a.sys,drv~2/a.inf,drv~2/a.sys,readme.txt,same/s.inf") return "merged packs hold " + names(pm);
            if (!File.Exists(Path.Combine(fc, "c", "c.inf"))) return "merging moved a folder source's files";
            if (Find7z() != null)
            {   // .7z: every file once, and the block with the INF and CAT files holds nothing else
                string p7 = Path.Combine(root, "made", "merged.7z"), list;
                MergePacks(new[] { pa, zip }, p7, log.Add);
                if (Run(Find7z(), "l -slt \"" + p7 + "\"", out list) != 0) return ".7z list: " + list;
                var files = System.Text.RegularExpressions.Regex.Matches(list, @"^Path = ([^\r\n]+\.(\w+))\r?\nSize = [\s\S]*?^Block = (\d+)", System.Text.RegularExpressions.RegexOptions.Multiline)
                    .Cast<System.Text.RegularExpressions.Match>().ToList();
                Func<bool, List<string>> blocks = info => files.Where(m => (m.Groups[2].Value == "inf" || m.Groups[2].Value == "cat") == info).Select(m => m.Groups[3].Value).Distinct().ToList();
                if (files.Count != files.Select(m => m.Groups[1].Value).Distinct().Count() || !files.Any(m => m.Groups[1].Value.EndsWith("a.sys"))
                    || blocks(true).Count != 1 || blocks(false).Intersect(blocks(true)).Any()) return ".7z blocks: " + list;
            }
            return null;
        }
    }
}
