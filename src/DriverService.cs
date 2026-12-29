using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace DrvInstaller
{
    // One present PnP device.
    public class DeviceInfo
    {
        public string Name;
        public string DeviceId;
        public string[] HardwareIds;
        public string[] CompatibleIds;
        public uint ErrorCode;   // Win32_PnPEntity.ConfigManagerErrorCode; 0=ok, 28=no driver
        public string ClassGuid; // Device Manager's class; "" = none, null = not collected (older device lists)
        public bool HasProblem { get { return ErrorCode != 0; } }

        // The driver installed now (registry), or nulls/MinValue when there is none or it
        // can't be read. MatchingId is the device ID that driver matched on.
        public string MatchingId, DriverInf;
        public DateTime DriverDate = DateTime.MinValue;
        public Version DriverVersion;
        public long CurrentRank = long.MaxValue;   // SDIO-style score of the current driver (DriverService.Score), MaxValue = unknown
    }

    // One INF in a source that lists an ID present on this PC, parsed for ranking.
    public sealed class InfCandidate
    {
        public string Path;                 // relative to the source (or WIM image) root, '/' separators
        public DateTime Date = DateTime.MinValue;   // [Version] DriverVer
        public Version Version = new Version(0, 0);
        public readonly List<string[]> Models = new List<string[]>(); // applicable model lines: install section, hardware ID, compatible IDs...
        public readonly List<string> Names = new List<string>();      // per model line: its device description
        public readonly List<long> ModelRanks = new List<long>();     // per model line: (signature + FeatureScore) << 16, as SDIO's calc_score
        public string Catalog;     // [Version] CatalogFile picked for this arch (SDIO pickcat), null = none
        public string CatOsAttr;   // OSAttr of that .cat ("2:6.1,2:10.0"), null = not found
        public bool CatalogOk;     // CatOsAttr lists this Windows version: the only drivers SDIO offers a working device

        public override string ToString()
        {
            return string.Format("{0} ({1:yyyy-MM-dd}, {2})", Path, Date, Version);
        }
    }

    // What an INF says, independent of any PC: what an index stores and HwidSet.Match ranks.
    public sealed class InfModel
    {
        public string[] Fields;        // install section, hardware ID, compatible IDs... ("" = gap)
        public string Picked;          // install section actually used: see PickInstall
        public int Feature = 0xFF;     // FeatureScore of that section
        public string Desc = "";       // device description, [Strings] resolved ("AMD PCI")
    }

    public sealed class InfManufacturer
    {
        public string[] Decorations;   // [Manufacturer] entry fields after the section name
        public readonly Dictionary<int, List<InfModel>> Sections = new Dictionary<int, List<InfModel>>(); // 0 = undecorated, k = Decorations[k-1]
    }

    public sealed class InfRecord
    {
        public string Path;            // as InfCandidate.Path
        public readonly Dictionary<string, string> Ver = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // VersionKeys only
        public readonly Dictionary<string, string> Cats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);  // catalog file -> OSAttr ("" = none)
        public readonly List<InfManufacturer> Manufacturers = new List<InfManufacturer>();

        public static readonly string[] VersionKeys =
            { "CatalogFile", "CatalogFile.NT", "CatalogFile.NTx86", "CatalogFile.NTia64", "CatalogFile.NTamd64", "CatalogFile.NTarm64", "DriverVer",
              "Class", "ClassGuid", "Provider" };

        public string VersionValue(string key)
        {
            string v;
            return Ver.TryGetValue(key, out v) && v.Length > 0 ? v : null;
        }

        public IEnumerable<string> CatalogFiles
        {
            get { return VersionKeys.Take(6).Select(VersionValue).Where(v => v != null).Distinct(StringComparer.OrdinalIgnoreCase); }
        }

        // Every [Manufacturer] entry with every models section it names (each decoration),
        // so the record serves any OS. Catalog OSAttrs are the caller's to fill in (Cats).
        public static InfRecord Parse(string path, string text)
        {
            var sections = Inf.ReadSections(text);
            var strings = Strings(sections);
            var r = new InfRecord { Path = path };
            List<string> lines;
            if (sections.TryGetValue("Version", out lines))
                foreach (var line in lines)
                {
                    int eq = line.IndexOf('=');
                    string key = eq > 0 ? line.Substring(0, eq).Trim() : "";
                    if (VersionKeys.Contains(key, StringComparer.OrdinalIgnoreCase)) r.Ver[key] = Resolve(strings, Inf.Value(line).Trim().Trim('"'));
                }
            if (!sections.TryGetValue("Manufacturer", out lines)) return r;
            foreach (var entry in lines)
            {
                string[] f = Inf.Fields(Inf.Value(entry));
                if (f.Length == 0 || f[0].Length == 0) continue;
                var man = new InfManufacturer { Decorations = f.Skip(1).ToArray() };
                for (int pos = 0; pos <= man.Decorations.Length; pos++)
                {
                    List<string> models;
                    if (!sections.TryGetValue(pos == 0 ? f[0] : f[0] + "." + man.Decorations[pos - 1], out models)) continue;
                    var list = new List<InfModel>();
                    foreach (var line in models)
                    {
                        int eq = line.IndexOf('=');
                        if (eq < 0) continue;
                        string[] ids = Inf.Fields(Inf.Value(line));   // install-section, hw-id, compatible-ids...
                        string picked = PickInstall(sections, ids[0], pos == 0 ? "" : man.Decorations[pos - 1]);
                        list.Add(new InfModel { Fields = ids, Picked = picked, Feature = FeatureScore(sections, picked),
                                                Desc = Resolve(strings, line.Substring(0, eq).Trim().Trim('"')) });
                    }
                    man.Sections[pos] = list;
                }
                r.Manufacturers.Add(man);
            }
            return r;
        }

        // "%token%" -> its value in [Strings] (then any localized [Strings.xxxx]); other values as is.
        internal static string Resolve(Dictionary<string, string> strings, string value)
        {
            string v;
            if (value.Length < 3 || value[0] != '%' || value[value.Length - 1] != '%') return value;
            return strings.TryGetValue(value.Substring(1, value.Length - 2), out v) ? v : value;
        }

        // Token -> value; the first one wins, [Strings] before the localized ones (once per INF:
        // models sections can have thousands of entries).
        internal static Dictionary<string, string> Strings(Dictionary<string, List<string>> sections)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in new[] { "Strings" }.Concat(sections.Keys.Where(k => k.StartsWith("Strings.", StringComparison.OrdinalIgnoreCase))))
            {
                List<string> lines;
                if (!sections.TryGetValue(name, out lines)) continue;
                foreach (var line in lines)
                {
                    int eq = line.IndexOf('=');
                    string key = eq > 0 ? line.Substring(0, eq).Trim() : "";
                    if (key.Length > 0 && !d.ContainsKey(key)) d[key] = Inf.Value(line).Trim().Trim('"');
                }
            }
            return d;
        }

        // The install section Windows uses for a model line: "<install>.NTamd64" (the models section's
        // architecture; undecorated or plain NT = x86), then "<install>.NT", then "<install>".
        static string PickInstall(Dictionary<string, List<string>> sections, string install, string decoration)
        {
            string arch = decoration.Split('.')[0].Trim();
            if (arch.Length == 0 || arch.Equals("NT", StringComparison.OrdinalIgnoreCase)) arch = "NTx86";
            foreach (var s in new[] { install + "." + arch, install + ".nt" })
                if (sections.ContainsKey(s)) return s;
            return install;
        }

        static int FeatureScore(Dictionary<string, List<string>> sections, string install)
        {
            List<string> lines;
            int feature = 0xFF, n;
            if (sections.TryGetValue(install, out lines))
                foreach (var line in lines)
                {
                    int eq = line.IndexOf('=');
                    string v = Inf.Value(line).Trim();
                    if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) v = v.Substring(2);
                    if (eq > 0 && line.Substring(0, eq).Trim().Equals("FeatureScore", StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n))
                        feature = n;
                }
            return feature;
        }
    }

    // The best INF in a source for one device, and whether it beats the device's current driver.
    public sealed class DriverChoice
    {
        public DeviceInfo Device;
        public InfCandidate Inf;
        public long Score;         // SDIO-style score, lower = better (see DriverService.Score)
        public string MatchedId;   // the device ID the score came from
        public bool Install;
        public string Reason;
        public string Name;        // the device's name in the lists: see DriverService.NameFor
    }

    public enum InstallStep { Waiting, Extracting, Extracted, Installing, Done, Failed }

    // Where one chosen INF (InfCandidate.Path) is in an install; Code = pnputil's exit code once Done or Failed.
    public sealed class InstallProgress
    {
        public string Inf;
        public InstallStep Step;
        public int Code;
    }

    // The Windows an INF is matched against: decides which [Manufacturer] decoration
    // (NTamd64.10.0...19041 etc.) applies, the same way Windows picks one.
    public sealed class TargetOs
    {
        public readonly string Arch;      // "amd64", "arm64", "x86" (INF decoration spelling)
        public readonly int Major, Minor, Build, ProductType; // ProductType 1=workstation, 2=DC, 3=server

        public TargetOs(string arch, int major, int minor, int build, int productType)
        {
            Arch = arch; Major = major; Minor = minor; Build = build; ProductType = productType;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OsVersionInfoEx
        {
            public int Size, Major, Minor, Build, PlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string CsdVersion;
            public ushort SpMajor, SpMinor, SuiteMask;
            public byte ProductType, Reserved;
        }

        [DllImport("ntdll.dll")]
        static extern int RtlGetVersion(ref OsVersionInfoEx v);

        // RtlGetVersion, because Environment.OSVersion reports Windows 10/11 as 6.2 to an
        // unmanifested .NET Framework app. The registry holds the *native* architecture
        // (an x64 build runs emulated on ARM64, where the process itself would say AMD64).
        public static TargetOs Current()
        {
            var v = new OsVersionInfoEx { Size = Marshal.SizeOf(typeof(OsVersionInfoEx)) };
            RtlGetVersion(ref v);
            string native = (Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment",
                "PROCESSOR_ARCHITECTURE", "AMD64") as string ?? "AMD64").ToLowerInvariant();
            return new TargetOs(native, v.Major, v.Minor, v.Build, v.ProductType);
        }

        public override string ToString()
        {
            return string.Format("{0} {1}.{2}.{3} {4}", Arch, Major, Minor, Build,
                                 ProductType == 1 ? "workstation" : "server");
        }

        // The decoration Windows would use for one [Manufacturer] entry, or null if none
        // applies. Format: nt[arch][.major[.minor[.productType[.suiteMask[.build]]]]].
        public string BestDecoration(IEnumerable<string> decorations)
        {
            string best = null;
            long bestKey = -1;
            foreach (var d in decorations)
            {
                long key = Rank(d);
                if (key > bestKey) { best = d; bestKey = key; }
            }
            return best;
        }

        // -1 if the decoration doesn't apply; otherwise higher = Windows prefers it
        // (highest OS version, then build, then the more specific one).
        long Rank(string decoration)
        {
            string[] p = decoration.Split('.');
            string head = p[0].Trim().ToLowerInvariant();
            if (!head.StartsWith("nt")) return -1;
            string arch = head.Substring(2);
            // Since Windows Server 2003 SP1 a non-x86 system needs the architecture spelled out.
            if (arch.Length == 0 ? Arch != "x86" : arch != Arch) return -1;
            int major = Field(p, 1), minor = Field(p, 2), productType = Field(p, 3), build = Field(p, 5);
            if (major > Major || (major == Major && minor > Minor)) return -1;
            if (build > Build) return -1;
            if (productType != 0 && productType != ProductType) return -1;
            return ((long)major << 44) | ((long)minor << 36) | ((long)build << 4)
                 | (arch.Length > 0 ? 2L : 0) | (productType != 0 ? 1L : 0);
        }

        // A numeric decoration field (decimal or 0x hex); 0 when absent.
        static int Field(string[] p, int i)
        {
            if (p.Length <= i) return 0;
            string s = p[i].Trim();
            int n;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) ? n : 0;
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
        }
    }

    // The set of hardware/compatible IDs present on this PC, used to decide which
    // INFs in an archive are worth extracting. pnputil still does the authoritative
    // match at install time, so this only gates extraction (over-including is safe).
    public sealed class HwidSet
    {
        readonly HashSet<string> _ids;
        public readonly TargetOs Os;
        public readonly List<DeviceInfo> Devices;
        HwidSet(List<DeviceInfo> devices, TargetOs os)
        {
            Devices = devices;
            Os = os;
            _ids = new HashSet<string>(devices.SelectMany(d => d.HardwareIds.Concat(d.CompatibleIds))
                                              .Where(id => !string.IsNullOrEmpty(id)), StringComparer.OrdinalIgnoreCase);
        }

        public static HwidSet FromDevices(List<DeviceInfo> devices)
        {
            return new HwidSet(devices, TargetOs.Current());
        }

        public static HwidSet FromDevices(List<DeviceInfo> devices, TargetOs os)
        {
            return new HwidSet(devices, os);
        }

        // The parsed INF if a models section that applies to this OS lists an ID present on
        // this PC, else null. Like Windows: each [Manufacturer] entry uses only its best
        // decoration for this OS (NTx86 and too-new sections are skipped), and IDs are
        // fields 2+ of the model lines. A device enumerates its less-specific IDs too, so
        // exact matching covers Windows' own match.
        public InfCandidate Match(string path, string infText)
        {
            return Match(InfRecord.Parse(path, infText));
        }

        // The candidate for this PC, or null if no models section that applies to this OS lists
        // a present ID. Like Windows: each [Manufacturer] entry uses only its best decoration
        // for this OS (NTx86 and too-new sections are skipped; undecorated = x86 only). A device
        // enumerates its less-specific IDs too, so exact matching covers Windows' own match.
        public InfCandidate Match(InfRecord r, bool inBox = false)
        {
            var c = new InfCandidate { Path = r.Path };
            bool signed;
            c.Catalog = PickCatalog(r.VersionValue, out signed);
            signed |= inBox;
            foreach (var man in r.Manufacturers)
            {
                string decoration = Os.BestDecoration(man.Decorations);
                int pos = decoration != null ? 1 + Array.IndexOf(man.Decorations, decoration) : Os.Arch == "x86" ? 0 : -1;
                List<InfModel> models;
                if (pos < 0 || !man.Sections.TryGetValue(pos, out models)) continue;
                foreach (var m in models)
                {
                    bool present = false;
                    for (int i = 1; i < m.Fields.Length && !present; i++) present = _ids.Contains(m.Fields[i]);
                    if (!present) continue;
                    c.Models.Add(m.Fields);
                    c.Names.Add(m.Desc);
                    c.ModelRanks.Add(RankOf(signed, m.Picked, m.Feature));
                }
            }
            if (c.Models.Count == 0) return null;
            string osAttr;
            if (c.Catalog != null && r.Cats.TryGetValue(c.Catalog, out osAttr)) SetOsAttr(c, osAttr);
            string driverVer = r.VersionValue("DriverVer");
            if (driverVer != null)
            {
                string[] dv = Inf.Fields(driverVer);   // "mm/dd/yyyy, w.x.y.z"
                c.Date = Inf.ParseDate(dv[0]);
                if (dv.Length > 1) c.Version = Inf.ParseVersion(dv[1]) ?? c.Version;
            }
            return c;
        }

        // SDIO calc_score's upper part: the signature (0 signed, 0x8000 unsigned .nt,
        // 0xC000 unsigned) plus the install section's FeatureScore, above the identifier score.
        internal static long RankOf(bool signed, string installPicked, int feature)
        {
            int sig = signed ? 0 : installPicked.IndexOf(".nt", StringComparison.OrdinalIgnoreCase) >= 0 ? 0x8000 : 0xC000;
            return (long)(sig + feature) << 16;
        }

        // Whether an INF in %windir%\INF came with Windows (an added one is oem<N>.inf). Windows
        // signs those through its system catalogs, so most name no CatalogFile of their own.
        internal static bool IsInBox(string installedInf)
        {
            return !Regex.IsMatch(installedInf, @"^oem\d+\.inf$", RegexOptions.IgnoreCase);
        }

        // SDIO calc_signature/pickcat over the [Version] CatalogFile entries (cat(key) = value
        // or null): whether a catalog is named for this arch, and the one to read.
        // arm64 isn't in SDIO; it gets the same treatment by analogy.
        internal string PickCatalog(Func<string, string> cat, out bool signed)
        {
            string own = Os.Arch == "amd64" ? "CatalogFile.NTamd64" : Os.Arch == "arm64" ? "CatalogFile.NTarm64" : "CatalogFile.NTx86";
            signed = cat("CatalogFile") != null || cat("CatalogFile.NT") != null || cat(own) != null
                     || (Os.Arch == "amd64" && cat("CatalogFile.NTia64") != null);
            return cat(own) ?? (Os.Arch == "amd64" ? cat("CatalogFile.NTx86") : null) ?? cat("CatalogFile.NT") ?? cat("CatalogFile");
        }

        public bool Has(string id)
        {
            return _ids.Contains(id);
        }

        static readonly byte[] OsAtt = Encoding.Unicode.GetBytes("OSAtt");

        // A .cat's OSAttr ("" = none), as SDIO's findosattr reads it: the longest "2:x.y,..."
        // after "OSAtt". The name is a big-endian BMPString, so its bytes match little-endian
        // "OSAtt" one byte in, and the value may sit at either byte parity after it.
        public static string OsAttrOf(byte[] catBytes)
        {
            string best = "";
            for (int p = 0; p + OsAtt.Length <= catBytes.Length; p++)
            {
                int k = 0;
                while (k < OsAtt.Length && catBytes[p + k] == OsAtt[k]) k++;
                if (k < OsAtt.Length) continue;
                foreach (int off in new[] { 0, 1 })
                {
                    int len = Math.Min(800, catBytes.Length - p - off) & ~1;
                    if (len <= 0) continue;
                    var m = Regex.Match(Encoding.Unicode.GetString(catBytes, p + off, len), @"\d:\d+\.\d+(,\d:\d+\.\d+)*");
                    if (m.Success && m.Value.Length > best.Length) best = m.Value;
                }
            }
            return best;
        }

        internal void SetOsAttr(InfCandidate c, string osAttr)
        {
            c.CatOsAttr = string.IsNullOrEmpty(osAttr) ? null : osAttr;
            // SDIO: "for the purposes of matching with the inf file then 11 = 10"
            c.CatalogOk = c.CatOsAttr != null
                && c.CatOsAttr.Contains(string.Format("2:{0}.{1}", Os.Major == 11 ? 10 : Os.Major, Os.Minor));
        }

        public bool InfMatches(string infText)
        {
            return Match("", infText) != null;
        }
    }

    // Just enough INF syntax for the matcher: sections, ';' comments, '\' continuations.
    static class Inf
    {
        // Section name (case-insensitive) -> its lines; repeated sections are merged, as Windows does.
        public static Dictionary<string, List<string>> ReadSections(string text)
        {
            var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            List<string> current = null;
            string pending = "";
            foreach (var raw in text.Split('\n'))
            {
                string line = (pending + StripComment(raw)).Trim();
                pending = "";
                if (line.EndsWith("\\")) { pending = line.Substring(0, line.Length - 1); continue; }
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    int end = line.IndexOf(']');
                    string name = (end > 0 ? line.Substring(1, end - 1) : line.Substring(1)).Trim();
                    if (!sections.TryGetValue(name, out current)) sections[name] = current = new List<string>();
                    continue;
                }
                if (current != null) current.Add(line);
            }
            return sections;
        }

        // Right side of "key = value", or the whole line when there is no '='.
        public static string Value(string line)
        {
            int eq = line.IndexOf('=');
            return eq < 0 ? line : line.Substring(eq + 1);
        }

        public static string[] Fields(string value)
        {
            return value.Split(',').Select(s => s.Trim().Trim('"').Trim()).ToArray();
        }

        // DriverVer dates are mm/dd/yyyy; the registry's DriverDate is m-d-yyyy.
        public static DateTime ParseDate(string s)
        {
            DateTime d;
            return DateTime.TryParseExact((s ?? "").Trim(), new[] { "M/d/yyyy", "M-d-yyyy" },
                       CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.MinValue;
        }

        public static Version ParseVersion(string s)
        {
            Version v;
            return Version.TryParse((s ?? "").Trim(), out v) ? v : null;
        }

        static string StripComment(string s)
        {
            bool quoted = false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '"') quoted = !quoted;
                else if (s[i] == ';' && !quoted) return s.Substring(0, i);
            }
            return s;
        }
    }

    // Core engine shared by CLI now and the WinForms GUI later. No UI here.
    public static partial class DriverService
    {
        public static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        // Enumerate present devices with their hardware IDs and problem status.
        public static List<DeviceInfo> Scan()
        {
            var list = new List<DeviceInfo>();
            using (var searcher = new ManagementObjectSearcher(
                "SELECT Name, DeviceID, HardwareID, CompatibleID, ConfigManagerErrorCode, ClassGuid FROM Win32_PnPEntity"))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    object err = mo["ConfigManagerErrorCode"];
                    list.Add(new DeviceInfo
                    {
                        Name = (mo["Name"] as string) ?? "(unknown)",
                        DeviceId = (mo["DeviceID"] as string) ?? "",
                        HardwareIds = (mo["HardwareID"] as string[]) ?? new string[0],
                        CompatibleIds = (mo["CompatibleID"] as string[]) ?? new string[0],
                        ErrorCode = err == null ? 0u : Convert.ToUInt32(err),
                        ClassGuid = (mo["ClassGuid"] as string) ?? "",
                    });
                }
            }
            var os = TargetOs.Current();
            var infTexts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in list) { ReadCurrentDriver(d); RankCurrentDriver(d, os, infTexts); }
            return list;
        }

        // Enum\<device>\Driver points at the driver's Class key, which records the ID it
        // matched on and its date/version. (Win32_PnPSignedDriver.HardWareID is just the
        // device's first hardware ID, not the matching one.) Unreadable = treated as unknown.
        static void ReadCurrentDriver(DeviceInfo d)
        {
            try
            {
                using (var e = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + d.DeviceId))
                {
                    string driver = e == null ? null : e.GetValue("Driver") as string;
                    if (driver == null) return;
                    using (var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + driver))
                    {
                        if (c == null) return;
                        d.MatchingId = c.GetValue("MatchingDeviceId") as string;
                        d.DriverInf = c.GetValue("InfPath") as string;
                        d.DriverDate = Inf.ParseDate(c.GetValue("DriverDate") as string);
                        d.DriverVersion = Inf.ParseVersion(c.GetValue("DriverVersion") as string);
                    }
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
        }

        // SDIO's Driver::calc_score_h: score the current driver's own INF (%windir%\INF\<InfPath>)
        // on its MatchingDeviceId, so it compares with the candidates on equal terms. When the
        // INF can't be read, the ID position alone, taken as signed with FeatureScore 0xFF.
        static void RankCurrentDriver(DeviceInfo d, TargetOs os, Dictionary<string, string> infTexts)
        {
            if (d.MatchingId == null) return;
            if (d.DriverInf != null)
            {
                string text;
                if (!infTexts.TryGetValue(d.DriverInf, out text))
                {
                    string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", d.DriverInf);
                    try { text = File.Exists(p) ? File.ReadAllText(p) : null; } catch (IOException) { text = null; } catch (UnauthorizedAccessException) { text = null; }
                    infTexts[d.DriverInf] = text;
                }
                var cur = text == null ? null : HwidSet.FromDevices(new List<DeviceInfo> { d }, os).Match(InfRecord.Parse(d.DriverInf, text), HwidSet.IsInBox(d.DriverInf));
                string matched;
                if (cur != null) d.CurrentRank = Score(d, cur, d.MatchingId, out matched);
                if (d.CurrentRank != long.MaxValue) return;
            }
            int i = IdIndex(d.HardwareIds, d.MatchingId), j = IdIndex(d.CompatibleIds, d.MatchingId);
            if (i >= 0 || j >= 0) d.CurrentRank = (0xFFL << 16) + (i >= 0 ? i : 0x2000 + j);
        }

        public static HwidSet PresentHardwareIds()
        {
            return HwidSet.FromDevices(Scan());
        }

        // Install from a folder OR an archive (.zip/.7z/.wim[:N]). By default only the best
        // INF per device is installed, and only when it beats the device's current driver;
        // from an archive only those INFs' folders are extracted. all=true installs every
        // INF in the source (pnputil /subdirs). Returns the pnputil exit code (worst one).
        public static int InstallFrom(string path, bool all, out string output)
        {
            if (!SourceExists(path))
                throw new FileNotFoundException("path not found: " + path);
            string temp = null;
            try
            {
                string folder = path;
                if (!Directory.Exists(path) && (all || !CanPickFiles(path)))
                {   // whole archive: /all, or a .7z/.wim with no 7-Zip to pick files with
                    temp = NewInstallDir(PackLabel(path));
                    Extract(path, temp);
                    folder = temp;
                }
                if (all) return InstallAll(folder, out output);

                var present = PresentHardwareIds();
                bool anyInf;
                var errors = new List<string>();
                var choices = ChooseDrivers(present.Devices, ListMatchingInfs(folder, present, out anyInf, errors));
                var chosen = choices.Where(c => c.Install).ToList();
                string skipped = string.Concat(errors.Select(e => "skipped: " + e + Environment.NewLine));
                if (chosen.Count == 0)
                {
                    output = skipped + (!anyInf ? "No .inf found in this source."
                           : choices.Count == 0 ? "No driver in this source matches this PC's hardware."
                           : "Nothing to install: this PC already has the same or better drivers (try /all).");
                    return 0;
                }
                int rc = InstallSelected(folder, chosen, out output);
                output = skipped + output;
                return rc;
            }
            finally
            {
                if (temp != null)
                    DoneWith(temp);
            }
        }

        // /all from a folder: its loose INFs (pnputil /subdirs) and every pack file in it, each
        // extracted whole. Returns the worst exit code.
        static int InstallAll(string folder, out string output)
        {
            var sb = new StringBuilder();
            int worst = 0;
            string o;
            if (Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Any())
            {
                worst = Worse(worst, Install(folder, out o));
                sb.AppendLine(o.TrimEnd());
            }
            foreach (var pack in PacksOf(SourceFiles(folder, null), null))
            {
                string temp = NewInstallDir(PackLabel(pack));
                try
                {
                    Extract(pack, temp);
                    sb.AppendLine("== " + pack);
                    worst = Worse(worst, Install(temp, out o));
                    sb.AppendLine(o.TrimEnd());
                }
                catch (Exception ex) { sb.AppendLine("skipped: " + pack + ": " + ex.Message); }
                finally { DoneWith(temp); }
            }
            output = sb.Length > 0 ? sb.ToString() : "No .inf found in this source.";
            return worst;
        }

        // One pack's part in an install: its INFs, and where they were extracted to. Path null = a folder source's loose INFs.
        sealed class PackJob
        {
            public string Path, Name, Label, Temp, Root;
            public List<string> Infs;
            public Exception Error;
            public Task Unpacked;
            public string Prefix { get { return Name.Length == 0 ? "" : Name + PackSep; } }   // + an INF here = its InfCandidate.Path, which progress goes by
        }

        // Install just the chosen INFs, e.g. those of the devices the user ticked in the GUI. From an archive only their folders are extracted; from a
        // folder, "pack.7z|dir/x.inf" entries are installed out of that pack file. Packs are extracted one after another in the
        // background while the ones that are ready get installed (installs run one at a time).
        public static int InstallSelected(string path, List<DriverChoice> chosen, out string output, IProgress<InstallProgress> progress = null)
        {
            if (!SourceExists(path))
                throw new FileNotFoundException("path not found: " + path);
            bool folder = Directory.Exists(path), stop = false;
            var jobs = chosen.GroupBy(c => !folder || c.Inf.Path.IndexOf(PackSep) < 0 ? "" : c.Inf.Path.Substring(0, c.Inf.Path.IndexOf(PackSep)),
                                      StringComparer.OrdinalIgnoreCase)
                .Select(g => new PackJob
                {
                    Path = !folder ? path : g.Key.Length == 0 ? null : Path.Combine(path, g.Key.Replace('/', '\\')),
                    Name = g.Key,
                    Label = DeviceLabel(g.Select(c => c.Name)),
                    Infs = g.Select(c => c.Inf.Path.Substring(g.Key.Length == 0 ? 0 : g.Key.Length + 1)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                }).ToList();
            Task unpacking = Task.FromResult(0);
            foreach (var j in jobs.Where(j => j.Path != null))
            {
                var job = j;
                unpacking = job.Unpacked = unpacking.ContinueWith(t => { if (!stop) Unpack(job, progress); }, TaskScheduler.Default);
            }
            var sb = new StringBuilder();
            int worst = 0, timeouts = 0;
            try
            {
                if (!OnFixedDrive(path)) unpacking.Wait();
                foreach (var job in jobs)
                {
                    if (timeouts >= MaxTimeouts) break;
                    if (job.Path != null)
                    {
                        job.Unpacked.Wait();
                        // Once more: an install may have cut the source off for a moment (USB, chipset), or made room on the disk.
                        if (job.Error != null && job != jobs[0]) Unpack(job, progress);
                        if (job.Name.Length > 0) sb.AppendLine("== pack " + job.Name);
                        if (job.Error != null)
                        {
                            DeleteTree(job.Temp);
                            job.Temp = null;
                            if (jobs.Count == 1) throw new IOException(job.Error.Message, job.Error);
                            sb.AppendLine("skipped: " + job.Error.Message);
                            foreach (var inf in job.Infs) Report(progress, job.Prefix + inf, InstallStep.Failed, 2);
                            worst = Worse(worst, 2);   // ERROR_FILE_NOT_FOUND, as drvsetupxp
                            continue;
                        }
                    }
                    string o;
                    worst = Worse(worst, InstallInfs(job.Root ?? path, job.Infs, job.Prefix, progress, ref timeouts, out o));
                    sb.Append(o);
                    if (job.Temp != null) DoneWith(job.Temp);
                    job.Temp = null;
                }
            }
            finally
            {
                stop = true;
                unpacking.Wait();
                foreach (var job in jobs.Where(j => j.Temp != null)) DoneWith(job.Temp);
            }
            if (timeouts >= MaxTimeouts) sb.AppendLine("timed out " + timeouts + " times: Windows' installer seems stuck, so any drivers after this are left out; restart the PC and install again");
            output = sb.ToString();
            return worst;
        }

        // Extract what a job needs; a failure is left in Error.
        static void Unpack(PackJob job, IProgress<InstallProgress> progress)
        {
            job.Error = null;
            foreach (var inf in job.Infs) Report(progress, job.Prefix + inf, InstallStep.Extracting);
            try
            {
                if (!SourceExists(job.Path)) throw new FileNotFoundException("path not found: " + job.Path);
                if (job.Temp == null) job.Temp = NewInstallDir(job.Label);
                job.Root = job.Temp;
                if (CanPickFiles(job.Path)) job.Root = ExtractDirs(job.Path, MatchDirs(job.Infs), job.Temp);
                else Extract(job.Path, job.Temp);
            }
            catch (Exception ex) { job.Error = ex; }
            foreach (var inf in job.Infs) Report(progress, job.Prefix + inf, job.Error == null ? InstallStep.Extracted : InstallStep.Waiting);
        }

        // False for a network share, a USB stick or a CD: installing a network or USB driver can cut those off, so
        // everything is extracted before the first install.
        static bool OnFixedDrive(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).DriveType == DriveType.Fixed; }
            catch (Exception) { return false; }   // \\server\share
        }

        static void Report(IProgress<InstallProgress> progress, string inf, InstallStep step, int code = 0)
        {
            if (progress != null) progress.Report(new InstallProgress { Inf = inf, Step = step, Code = code });
        }

        // pnputil /add-driver per chosen INF: only those packages enter the driver store.
        static int InstallInfs(string root, List<string> infs, string prefix, IProgress<InstallProgress> progress, ref int timeouts, out string output)
        {
            var sb = new StringBuilder();
            int worst = 0;
            var setupsDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rel in infs)
            {
                if (timeouts >= MaxTimeouts) break;
                string o, inf = Path.Combine(root, rel.Replace('/', '\\'));
                long logFrom = SetupLogLength();
                Report(progress, prefix + rel, InstallStep.Installing);
                int rc;
                var prompt = AutoExit ? new SignaturePrompt(inf) : null;   // /auto: nobody is there to answer Windows' question
                try { rc = Run("pnputil.exe", string.Format("/add-driver \"{0}\" /install", inf), out o, AutoExit ? AutoExitInfMs : NoLimit); }
                finally { if (prompt != null) prompt.Dispose(); }
                sb.AppendLine(string.Format("== {0} (exit {1})", rel, rc)).AppendLine(o.TrimEnd());
                if (prompt != null && prompt.Note != "") sb.AppendLine("   " + prompt.Note);
                if (rc != 0 && rc != 3010) sb.Append(SetupLogErrors(logFrom, Path.GetFileName(inf)));
                if (rc == 0 || rc == 3010) System.Threading.Interlocked.Increment(ref InstalledInfs);
                if (rc == 0 || rc == 3010) sb.Append(RunNvidiaSetups(Path.GetDirectoryName(inf), setupsDone));
                if (rc == 3010) RebootNeeded = true;
                if (rc == TimedOut) timeouts++;
                Report(progress, prefix + rel, rc == 0 || rc == 3010 ? InstallStep.Done : InstallStep.Failed, rc);
                worst = Worse(worst, rc);
            }
            output = sb.ToString();
            return worst;
        }

        // NVIDIA's container service and control panel, which a driver of SDIO's leaves out (see SdioLauncher). The driver itself
        // is in by now, so a failure here is only written down. Several INFs can share the folder: once per folder.
        static string RunNvidiaSetups(string dir, HashSet<string> done)
        {
            var sb = new StringBuilder();
            foreach (var setup in SdioLauncher.Setups(dir))
            {
                if (!done.Add(setup)) continue;
                string o, what = "   NVIDIA " + (setup.IndexOf("Container", StringComparison.OrdinalIgnoreCase) > dir.Length ? "display container service" : "control panel") + ": ";
                if (!SdioLauncher.IsNvidias(setup)) { sb.AppendLine(what + "NOT installed, its setup.exe has no valid NVIDIA signature: " + setup); continue; }
                try
                {
                    int rc = Run(setup, SdioLauncher.Arguments, out o, AutoExitInfMs);
                    sb.AppendLine(what + (rc == 0 ? "installed" : "setup ended with exit code " + rc + ", it may be missing: " + setup));
                }
                catch (System.ComponentModel.Win32Exception ex) { sb.AppendLine(what + "NOT installed, " + ex.Message + ": " + setup); }
            }
            return sb.ToString();
        }

        // Why an install failed, from what Windows wrote to setupapi.dev.log after byte 'from' (installs
        // run one at a time, so that part is ours). As pedrv does: each ">>>  [... - <path>\x.inf]"
        // section up to "<<<  [Exit status: ...]", keeping the failed ones (its FAILURE code and "!!!" lines).
        static string SetupLogPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", "setupapi.dev.log"); } }

        static long SetupLogLength()
        {
            try { return new FileInfo(SetupLogPath).Length; } catch (Exception) { return 0; }
        }

        static string SetupLogErrors(long from, string infName)
        {
            try
            {
                using (var f = new FileStream(SetupLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (from > f.Length) from = 0;                          // the log was replaced
                    from = Math.Max(from, f.Length - (8 << 20));            // a runaway log: its last 8 MB
                    f.Position = from;
                    using (var r = new StreamReader(f, Encoding.Default))   // setupapi writes the ANSI code page
                        return SetupLogErrors(r.ReadToEnd(), infName);
                }
            }
            catch (Exception) { return ""; }   // no log, or no access: pnputil's own output stays
        }

        // infName null = every failed section (the /all path, one pnputil for many INFs).
        internal static string SetupLogErrors(string text, string infName)
        {
            var sb = new StringBuilder();
            string header = null, failure = null;
            var errors = new List<string>();
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r', ' ');
                if (line.StartsWith(">>>  [", StringComparison.Ordinal))
                {
                    header = line.Substring(6).TrimEnd(']');
                    failure = null;
                    errors.Clear();
                }
                else if (header == null) continue;
                else if (line.StartsWith("!!!", StringComparison.Ordinal))
                    errors.Add(Regex.Replace(line.Substring(3).Trim(), @"\s+", " "));
                else if (line.StartsWith("<<<  [Exit status: ", StringComparison.Ordinal))
                {
                    bool ours = infName == null
                        ? header.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)
                        : header.EndsWith("\\" + infName, StringComparison.OrdinalIgnoreCase);
                    var m = Regex.Match(line, @"FAILURE\(0x([0-9A-Fa-f]{8})\)");
                    if (m.Success) failure = string.Format("0x{0} {1}", m.Groups[1].Value,
                        new System.ComponentModel.Win32Exception(unchecked((int)uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber))).Message);
                    // A section that ended in SUCCESS may still hold "!!!" lines: shown only when this INF's pnputil failed.
                    if (ours && (failure != null || (infName != null && errors.Count > 0)))
                    {
                        sb.AppendLine("   setupapi: " + (infName == null ? Path.GetFileName(header.Substring(header.LastIndexOf(" - ", StringComparison.Ordinal) + 3)) + " " : "")
                                      + (failure ?? "errors logged"));
                        foreach (var e in errors.Take(6)) sb.AppendLine("     " + e);
                    }
                    header = null;
                }
            }
            return sb.ToString();
        }

        // The exit code to report: 3010 (reboot needed) over 0, the first real failure over both.
        internal static int Worse(int worst, int rc)
        {
            if (rc == 3010) return worst == 0 ? rc : worst;
            return rc != 0 && (worst == 0 || worst == 3010) ? rc : worst;
        }

        // Separates a pack file from the INF inside it in a folder source's paths
        // ("DP_Chipset.7z|AMD/x.inf"): '|' can't occur in a Windows file name.
        public const char PackSep = '|';

        // An SDIO pack unpacked into a folder of its name ("DP_LAN_Intel_26111"): read and indexed as one pack, like its
        // .7z (so a .zip some driver carries inside is not a pack of its own). Its name holds the version.
        static readonly Regex PackFolderName = new Regex(@"^DP_[^.]+_\d{5}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static bool HasExt(string file, params string[] exts) { return exts.Contains(Path.GetExtension(file).ToLowerInvariant()); }

        // What counts in a folder source: INFs, catalogs and pack files, in one walk. Pack folders go to packFolders
        // without looking into them (SDIO: half a million files); null: they are folders like any other.
        // A folder that can't be read (System Volume Information at a drive's root) is skipped and named in errors.
        static List<FileInfo> SourceFiles(string folder, List<string> packFolders, List<string> errors = null)
        {
            var found = new List<FileInfo>();
            Action<DirectoryInfo> walk = null;
            walk = dir =>
            {
                var subs = new List<DirectoryInfo>();
                try
                {
                    foreach (var e in dir.EnumerateFileSystemInfos())
                    {
                        var f = e as FileInfo;
                        if (f != null) { if (HasExt(f.Name, ".inf", ".cat", ".zip", ".7z", ".wim")) found.Add(f); }
                        else if (packFolders != null && PackFolderName.IsMatch(e.Name)) packFolders.Add(e.FullName);
                        else subs.Add((DirectoryInfo)e);
                    }
                }
                catch (UnauthorizedAccessException ex) { if (errors != null) errors.Add(ex.Message); }   // the message names the folder
                catch (IOException ex) { if (errors != null) errors.Add(dir.FullName + ": " + ex.Message); }
                subs.ForEach(walk);
            };
            walk(new DirectoryInfo(Path.GetFullPath(folder).TrimEnd('\\') + "\\"));
            return found;
        }

        // Driver packs in a folder and its subfolders: files, then (unless packFolders is null) pack folders.
        static List<string> PacksOf(List<FileInfo> files, List<string> packFolders)
        {
            return files.Select(f => f.FullName).Where(f => HasExt(f, ".zip", ".7z", ".wim")).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Concat((packFolders ?? new List<string>()).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        // ---- choosing one driver per device ----

        // SDIO's score (calc_score + calc_identifierscore), lower = better, long.MaxValue = no
        // match: the model line's (signature + FeatureScore) << 16, plus where the IDs meet:
        // device hardware ID = INF hardware ID 0x0000+i, = INF compatible ID 0x1000+i+0x100*p,
        // device compatible ID = INF hardware ID 0x2000+j, = INF compatible ID 0x3000+j+0x100*p
        // (i/j = position in the device's list, p = position among the INF's compatible IDs, from 1).
        // onlyId restricts it to one device ID (the current driver's MatchingDeviceId).
        public static long Score(DeviceInfo d, InfCandidate c, string onlyId, out string matched)
        {
            int model;
            return Score(d, c, onlyId, out matched, out model);
        }

        static long Score(DeviceInfo d, InfCandidate c, string onlyId, out string matched, out int model)   // model = the line it came from
        {
            long best = long.MaxValue;
            matched = null;
            model = -1;
            for (int m = 0; m < c.Models.Count; m++)
            {
                string[] f = c.Models[m];
                for (int k = 1; k < f.Length; k++)
                {
                    if (onlyId != null && !string.Equals(f[k], onlyId, StringComparison.OrdinalIgnoreCase)) continue;
                    int i = IdIndex(d.HardwareIds, f[k]), j = IdIndex(d.CompatibleIds, f[k]);
                    long s = i >= 0 ? (k == 1 ? i : 0x1000 + i + 0x100 * (k - 1))
                           : j >= 0 ? (k == 1 ? 0x2000 + j : 0x3000 + j + 0x100 * (k - 1)) : -1;
                    if (s < 0) continue;
                    s += c.ModelRanks[m];
                    if (s < best) { best = s; matched = f[k]; model = m; }
                }
            }
            return best;
        }

        static int IdIndex(string[] ids, string id)
        {
            for (int i = 0; i < ids.Length; i++)
                if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // Per device, SDIO's order (Hwidmatch::cmp): catalog signed for this Windows first,
        // then lower score, then newer date (then higher version, our tie-break); and
        // whether to install it.
        public static List<DriverChoice> ChooseDrivers(IEnumerable<DeviceInfo> devices, IEnumerable<InfCandidate> candidates)
        {
            var list = candidates.ToList();
            var result = new List<DriverChoice>();
            foreach (var d in devices)
            {
                DriverChoice best = null;
                string desc = null;
                foreach (var c in list)
                {
                    string matched;
                    int model;
                    long s = Score(d, c, null, out matched, out model);
                    if (s == long.MaxValue) continue;
                    if (best != null && !Better(c, s, best.Inf, best.Score)) continue;
                    best = new DriverChoice { Device = d, Inf = c, Score = s, MatchedId = matched };
                    desc = c.Names[model];
                }
                if (best == null) continue;
                best.Install = ShouldInstall(d, best, out best.Reason);
                best.Reason += string.Format(" [matched {0}; current {1}]", best.MatchedId, d.MatchingId ?? "none");
                best.Name = NameFor(d, best.Install, desc);
                result.Add(best);
            }
            return result;
        }

        // A device to install that has no driver, or only one of Windows' own, is called something like "Microsoft Basic
        // Display Adapter": the new driver's name for it says what it is. A maker's driver already gave it a good name.
        static string NameFor(DeviceInfo d, bool install, string desc)
        {
            return install && !string.IsNullOrWhiteSpace(desc) && desc[0] != '%' && (d.DriverInf == null || HwidSet.IsInBox(d.DriverInf)) ? desc.Trim() : d.Name.Trim();
        }

        static bool Better(InfCandidate a, long sa, InfCandidate b, long sb)
        {
            if (a.CatalogOk != b.CatalogOk) return a.CatalogOk;
            if (sa != sb) return sa < sb;
            if (a.Date != b.Date) return a.Date > b.Date;
            return a.Version > b.Version;
        }

        // Every disk drive has the ID "GenDisk", and Windows' own disk.inf runs them all: a disk INF in a pack is a filter
        // (CRU's write blocker matches GenDisk, so every disk; Windows might not start after it). Only a person may pick one.
        internal static bool IsDisk(DeviceInfo d) { return IdIndex(d.HardwareIds, "GenDisk") >= 0 || IdIndex(d.CompatibleIds, "GenDisk") >= 0; }

        static readonly string[] StorageClasses = { "{4d36e97b-e325-11ce-bfc1-08002be10318}", "{4d36e96a-e325-11ce-bfc1-08002be10318}" };   // SCSIAdapter, HDC

        // Never ticked by the program: disks, and a storage controller that works. Windows may run from it, and packs hold drivers
        // that fit any maker's one (Enmotus' virtual AHCI: every Intel SATA controller): the PC can freeze or not start again.
        internal static bool OnlyByHand(DeviceInfo d)
        {
            return IsDisk(d) || (!d.HasProblem || d.ErrorCode == 22) && d.MatchingId != null && StorageClasses.Contains(d.ClassGuid, StringComparer.OrdinalIgnoreCase);
        }

        // Windows calls it fine, yet no driver runs it (a Bluetooth service nothing handles). Without a hardware ID no INF
        // could match it (a driver's own child devices), so it doesn't count.
        internal static bool HasNoDriver(DeviceInfo d) { return !d.HasProblem && d.MatchingId == null && d.DriverInf == null && d.HardwareIds.Length > 0; }

        // SDIO's default filter (missing + better, one per device): a device that is missing
        // its driver takes the best match; a working one only a better-ranked driver whose
        // catalog is signed for this Windows. "Newer date" alone is off by default in SDIO.
        static bool ShouldInstall(DeviceInfo d, DriverChoice ch, out string reason)
        {
            if (IsDisk(d)) { reason = "disk drive: never picked automatically"; return false; }
            if (OnlyByHand(d)) { reason = "storage controller works: never switched automatically"; return false; }
            // SDIO isMissing: any problem but "disabled" (22), or the basic display driver.
            if (d.HasProblem && d.ErrorCode != 22) { reason = "device has a problem (code " + d.ErrorCode + ")"; return true; }
            if (d.MatchingId == null) { reason = "no driver installed"; return true; }
            if (string.Equals(d.MatchingId, "PCI\\CC_0300", StringComparison.OrdinalIgnoreCase))
            { reason = "basic display driver only"; return true; }
            if (d.CurrentRank == long.MaxValue) { reason = "current driver's rank unknown"; return false; }
            if (ch.Score >= d.CurrentRank)
            {
                reason = string.Format("current driver ranks same or better ({0:X8} vs {1:X8})", d.CurrentRank, ch.Score);
                return false;
            }
            if (!ch.Inf.CatalogOk)
            {
                reason = "better rank, but catalog not signed for this Windows (OSAttr " + (ch.Inf.CatOsAttr ?? "none") + ")";
                return false;
            }
            reason = string.Format("better rank than current driver ({0:X8} < {1:X8})", ch.Score, d.CurrentRank);
            return true;
        }

        // Install every INF in a folder tree (the /all path): pnputil adds each package to
        // the driver store and installs it where it is the best match.
        public static int Install(string folder, out string output)
        {
            if (!Directory.Exists(folder))
                throw new DirectoryNotFoundException("folder not found: " + folder);
            long logFrom = SetupLogLength();
            int rc = Run("pnputil.exe",
                string.Format("/add-driver \"{0}\\*.inf\" /subdirs /install", folder.TrimEnd('\\')),
                out output, NoLimit);
            if (rc == 0 || rc == 3010) System.Threading.Interlocked.Increment(ref InstalledInfs);
            if (rc == 3010) RebootNeeded = true;
            if (rc != 0 && rc != 3010) output += Environment.NewLine + SetupLogErrors(logFrom, null);
            return rc;
        }

        // "pack.wim:2" picks WIM image 2 (default 1), as pedrv does. Returns the file part.
        public static string SplitImageIndex(string path, out int image)
        {
            image = 1;
            int c = path.LastIndexOf(':');
            int n;
            if (c > 1 && path.Substring(0, c).EndsWith(".wim", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(path.Substring(c + 1), NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 1)
            {
                image = n;
                return path.Substring(0, c);
            }
            return path;
        }

        // A folder, or an archive file (a .wim may carry an ":N" image suffix).
        public static bool SourceExists(string path)
        {
            int image;
            return Directory.Exists(path) || File.Exists(SplitImageIndex(path, out image));
        }

        // Can single folders be taken out of this archive? (.zip always; .7z/.wim need 7-Zip.)
        static bool CanPickFiles(string archive)
        {
            int image;
            string ext = Path.GetExtension(SplitImageIndex(archive, out image)).ToLowerInvariant();
            return ext == ".zip" || ((ext == ".7z" || ext == ".wim") && Find7z() != null);
        }

        // Extract only the given folders ('/' separated, "" = everything) of an archive into
        // dest. Returns the folder that corresponds to the archive (or WIM image) root.
        static string ExtractDirs(string archive, HashSet<string> dirs, string dest)
        {
            int image;
            string file = SplitImageIndex(archive, out image);
            if (Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (var za = ZipFile.OpenRead(file))
                    ExtractAllEntries(za, dest, name => dirs.Contains("")
                        || dirs.Any(d => name.StartsWith(d, StringComparison.OrdinalIgnoreCase)));
                return dest;
            }
            string sevenZip = Find7z();
            string prefix = ImagePrefix(sevenZip, file, image);
            Extract7zDirs(sevenZip, file, prefix, dirs.Contains("") ? new HashSet<string> { "" } : dirs, dest);
            return Path.Combine(dest, prefix);
        }

        // INFs in a source (folder, .zip, or .7z/.wim with 7z.exe) that list an ID present on
        // this PC, parsed, with paths relative to the source (or WIM image) root and '/'
        // separators. anyInf tells "no INF at all" (e.g. nested archives) apart from "none match".
        public static List<InfCandidate> ListMatchingInfs(string path, HwidSet present, out bool anyInf)
        {
            return ListMatchingInfs(path, present, out anyInf, null);
        }

        // A folder source also takes every pack file (.zip/.7z/.wim, image 1) in it: their INFs
        // come back as "pack.7z|dir/x.inf". A pack that can't be read goes to errors (when
        // given) instead of failing the whole folder.
        public static List<InfCandidate> ListMatchingInfs(string path, HwidSet present, out bool anyInf, List<string> errors)
        {
            var records = ListRecords(path, errors);
            anyInf = records.Count > 0;
            return records.Select(r => present.Match(r)).Where(c => c != null).ToList();
        }

        // Every INF in a source, PC-independent, paths as ListMatchingInfs gives them.
        public static List<InfRecord> ListRecords(string path, List<string> errors, PackProgress progress = null)
        {
            string how;
            if (!Directory.Exists(path)) { if (progress != null) progress.Start(1, 0); return PackRecords(path, true, out how); }
            string root = Path.GetFullPath(path).TrimEnd('\\');
            var folders = new List<string>();
            var files = SourceFiles(root, folders, errors);
            var records = RecordsOf(root, files.Select(f => f.FullName), errors);
            // Packs are read side by side (7-Zip runs, index parsing); results keep pack order.
            var packs = PacksOf(files, folders);
            var parts = new List<InfRecord>[packs.Count];
            var fails = new Exception[packs.Count];
            var weight = Weights(packs);
            if (progress != null) progress.Start(packs.Count, packs.Sum(weight));
            System.Threading.Tasks.Parallel.For(0, packs.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Workers }, i =>
            {
                string name = Path.GetFileName(packs[i]);
                if (progress != null) progress.Begin(name);
                try { string h; parts[i] = PackRecords(packs[i], true, out h); }
                catch (Exception ex) { fails[i] = ex; }
                if (progress != null) progress.End(name, weight(packs[i]), true);
            });
            for (int i = 0; i < packs.Count; i++)
            {
                string rel = packs[i].Substring(root.Length + 1).Replace('\\', '/');
                if (fails[i] != null)
                {
                    if (errors == null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fails[i]).Throw();
                    errors.Add(rel + ": " + fails[i].Message);
                    continue;
                }
                foreach (var r in parts[i])
                {
                    r.Path = rel + (folders.Contains(packs[i]) ? '/' : PackSep) + r.Path;
                    records.Add(r);
                }
            }
            return records;
        }

        // How many packs to read or extract at once: 7-Zip mostly uses one core per solid block.
        static int Workers { get { return Math.Max(1, Math.Min(Environment.ProcessorCount / 2, 8)); } }

        // Every INF of a pack file (.zip/.7z/.wim[:N]) or pack folder as records. With useIndex, our own
        // fresh index (.drvidx) is used first, then SDIO's (.bin, topped up from the pack for
        // the INFs it couldn't parse); otherwise, and failing those, the INFs and .cat files
        // are read from the pack. how says which.
        static List<InfRecord> PackRecords(string path, bool useIndex, out string how)
        {
            int image;
            string file = SplitImageIndex(path, out image);
            bool folder = Directory.Exists(file);
            if (!folder && !File.Exists(file))
                throw new FileNotFoundException("path not found: " + path);
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (!folder && ext != ".zip" && ext != ".7z" && ext != ".wim")
                throw new NotSupportedException("unsupported source type: " + ext);
            var fi = new FileInfo(file);
            if (useIndex && image == 1)
                foreach (var own in IndexCandidates(file))
                {
                    var records = IndexFits(own, fi) ? LoadIndexParts(own.Substring(0, own.Length - IndexExt.Length) + ".parts", null) ?? LoadIndex(own, fi) : null;
                    if (records != null) { how = "index " + own; return records; }
                }
            if (useIndex && image == 1 && ext == ".wim")
            {
                var inside = IndexInWim(file);
                if (inside != null) { how = "index in " + file; return inside; }
            }
            how = "folder";
            var read = folder ? RecordsFromFolder(file) : ReadPack(file, ext, image, out how);
            if (useIndex && image == 1 && IndexCacheDir.Length > 0)
                try { Directory.CreateDirectory(IndexCacheDir); SaveIndex(CacheIndexFile(file), fi, read); }
                catch (Exception) { }   // only a cache: the pack is read again next time
            return read;
        }

        // A pack's INFs without our index: SDIO's .bin (topped up from the pack), else the pack itself.
        static List<InfRecord> ReadPack(string file, string ext, int image, out string how)
        {
            string sevenZip = Find7z();
            string bin = ext == ".7z" ? FindSdioIndex(file) : null;
            if (bin != null)
            {
                List<string> unparsed;
                var records = ReadSdioIndex(bin, out unparsed);
                if (records != null)
                {
                    if (unparsed.Count > 0 && sevenZip != null) records.AddRange(PickedRecords(sevenZip, file, unparsed));
                    how = string.Format("SDIO index {0} ({1} INF(s) it couldn't parse read from the pack)", bin, unparsed.Count);
                    return records;
                }
            }
            how = "pack";
            if (ext == ".zip")
                using (var za = ZipFile.OpenRead(file))
                {
                    var records = new List<InfRecord>();
                    var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (var e in za.Entries) byName[e.FullName.Replace('\\', '/')] = e;   // .NET Framework may write '\'
                    foreach (var e in za.Entries)
                    {
                        if (!e.FullName.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) continue;
                        string text;
                        using (var r = new StreamReader(e.Open())) text = r.ReadToEnd();
                        var rec = InfRecord.Parse(e.FullName.Replace('\\', '/'), text);
                        foreach (var cat in rec.CatalogFiles)
                        {
                            ZipArchiveEntry ce;
                            if (!byName.TryGetValue(ZipDir(rec.Path) + cat, out ce)) continue;
                            using (var s = ce.Open())
                            using (var ms = new MemoryStream()) { s.CopyTo(ms); rec.Cats[cat] = HwidSet.OsAttrOf(ms.ToArray()); }
                        }
                        records.Add(rec);
                    }
                    return records;
                }
            if (sevenZip == null && ext != ".7z")
                throw new NotSupportedException("reading a " + ext + " needs 7-Zip (7z.exe); install with /all instead");
            string tmp = NewTempDir("drvinst_inf_");
            try
            {   // just the .inf and .cat files (small), under the image's folder
                if (sevenZip == null)   // in-box tar.exe (libarchive) reads .7z, as Extract7z does; its patterns are case-sensitive
                    RunOrThrow("tar.exe", string.Format("-xf \"{0}\" -C \"{1}\" \"*.[iI][nN][fF]\" \"*.[cC][aA][tT]\"", file, tmp));
                else
                    RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -r \"*.inf\" \"*.cat\" -y", file, tmp));
                string root = sevenZip == null ? tmp : Path.Combine(tmp, ImagePrefix(sevenZip, file, image));
                return Directory.Exists(root) ? RecordsFromFolder(root) : new List<InfRecord>();
            }
            finally
            {
                DeleteTree(tmp);
            }
        }

        // Every loose INF under a folder (not inside pack files), with its catalogs' OSAttr.
        static List<InfRecord> RecordsFromFolder(string folder)
        {
            string root = Path.GetFullPath(folder).TrimEnd('\\');
            return RecordsOf(root, Directory.EnumerateFiles(root, "*.inf", SearchOption.AllDirectories));
        }

        // An INF that can't be read is left out and named in errors (null: not reported).
        static List<InfRecord> RecordsOf(string root, IEnumerable<string> files, List<string> errors = null)
        {
            var records = new List<InfRecord>();
            foreach (var inf in files)
            {
                if (!inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) continue; // *.inf also hits .info
                string text;
                try { text = File.ReadAllText(inf); }
                catch (UnauthorizedAccessException ex) { if (errors != null) errors.Add(ex.Message); continue; }
                catch (IOException ex) { if (errors != null) errors.Add(inf + ": " + ex.Message); continue; }
                var rec = InfRecord.Parse(inf.Substring(root.Length + 1).Replace('\\', '/'), text);
                foreach (var cat in rec.CatalogFiles)
                {
                    string p;
                    try { p = Path.Combine(Path.GetDirectoryName(inf), cat); }
                    catch (ArgumentException) { continue; }   // a name with | or similar: no catalog of its own, as SDIO sees it
                    if (File.Exists(p)) rec.Cats[cat] = HwidSet.OsAttrOf(File.ReadAllBytes(p));
                }
                records.Add(rec);
            }
            return records;
        }

        // 7-Zip shows a multi-image WIM's images as top folders "1\", "2\", ...; a single
        // image (and any .7z) sits at the root. Returns the folder prefix for one image.
        static string ImagePrefix(string sevenZip, string archive, int image)
        {
            if (!archive.EndsWith(".wim", StringComparison.OrdinalIgnoreCase)) return "";
            string o;
            // -x!* excludes every entry, so only the archive header (with "Images = N") prints.
            if (Run(sevenZip, string.Format("l -slt \"{0}\" \"-x!*\"", archive), out o) != 0)
                throw new IOException("7-Zip can't read " + archive + ": " + o.Trim());
            var m = Regex.Match(o, @"^Images = (\d+)", RegexOptions.Multiline);
            int images = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
            if (image > images)
                throw new ArgumentException(string.Format("{0} has {1} image(s); there is no image {2}",
                                                          Path.GetFileName(archive), images, image));
            return images > 1 ? image + "\\" : "";
        }

        // ---- pack indexes: ours (.drvidx) and SDIO's (.bin) ----

        public const string IndexExt = ".drvidx";

        // Folders searched for a pack's index before "indexes" in the pack's folder and each one
        // above it (SDIO keeps drivers\ and indexes\ side by side; ours default to <source>\indexes).
        // Indexes are found by pack name.
        public static readonly List<string> IndexDirs = new List<string>();

        // Where SDIO's indexes\<pack>.bin is looked for (setting "SdioIndex"):
        // Auto = <pack folder>\indexes, then <pack folder>\..\indexes (SDIO keeps drivers\ and indexes\ side by side);
        // Same = only <pack folder>\indexes; Folder = only SdioIndexFolder; Off = never.
        public enum SdioIndexPlace { Auto, Same, Folder, Off }
        public static SdioIndexPlace SdioPlace = SdioIndexPlace.Auto;
        public static string SdioIndexFolder = "";

        static string FindSdioIndex(string pack)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(pack));
            var dirs = SdioPlace == SdioIndexPlace.Auto ? new[] { Path.Combine(dir, "indexes"), Path.Combine(dir, "..", "indexes") }
                     : SdioPlace == SdioIndexPlace.Same ? new[] { Path.Combine(dir, "indexes") }
                     : SdioPlace == SdioIndexPlace.Folder && SdioIndexFolder.Length > 0 ? new[] { SdioIndexFolder }
                     : new string[0];
            string name = Path.GetFileNameWithoutExtension(pack) + ".bin";
            return dirs.Select(d => Path.Combine(d, name)).Where(File.Exists).Select(Path.GetFullPath).FirstOrDefault();
        }

        // Settings (key=value) beside the exe: drvinst.ini or drvsetup.ini, whichever exists; drvsetup.exe
        // looks at drvsetup.ini first, drvinst.exe at drvinst.ini. Neither = its own, made on first save.
        // driverpack_creator.exe keeps its own driverpack_creator.ini, apart from the others.
        public static readonly string SettingsFile = FindSettingsFile();

        static string FindSettingsFile()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string exe = Path.GetFileNameWithoutExtension(Environment.GetCommandLineArgs()[0]);
            if (exe.Equals("driverpack_creator", StringComparison.OrdinalIgnoreCase)) return Path.Combine(dir, "driverpack_creator.ini");
            bool setup = exe.Equals("drvsetup", StringComparison.OrdinalIgnoreCase);
            var names = setup ? new[] { "drvsetup.ini", "drvinst.ini" } : new[] { "drvinst.ini", "drvsetup.ini" };
            return names.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists) ?? Path.Combine(dir, names[0]);
        }

        // Folder and source paths in the ini may be relative to the ini's folder (the exe's), not to the
        // current folder (System32 under a scheduled task). What the ini said is kept and written back
        // while the path is unchanged, so a relative path stays relative (a USB stick's drive letter changes).
        static readonly Dictionary<string, string> IniPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static string FromIni(string key, string value, string dir)
        {
            IniPaths[key] = value;
            return ResolveIni(value, dir);
        }

        static string ToIni(string key, string value, string dir)
        {
            string raw;
            return IniPaths.TryGetValue(key, out raw) && raw.Length > 0 && string.Equals(ResolveIni(raw, dir), value, StringComparison.OrdinalIgnoreCase) ? raw : value;
        }

        static string ResolveIni(string path, string dir)
        {
            if (path.Length == 0 || Path.IsPathRooted(path)) return path;
            int image;
            string p = Path.Combine(dir, path), file = SplitImageIndex(p, out image);   // GetFullPath refuses "pack.wim:2"
            try { return Path.GetFullPath(file) + p.Substring(file.Length); } catch (Exception) { return p; }
        }

        public static string Language = "auto";   // see Lang: auto = as Windows, or ko, en, any lang\<code>.txt beside the exe

        public static string SdioFolder = "", BaseWim = "";   // the SDIO base window's fields

        public static void LoadSettings(string file)
        {
            if (!File.Exists(file)) return;
            string dir = Path.GetDirectoryName(Path.GetFullPath(file));
            foreach (var line in File.ReadAllLines(file))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                SdioIndexPlace place;
                if (key.Equals("SdioIndex", StringComparison.OrdinalIgnoreCase) && Enum.TryParse(value, true, out place)) SdioPlace = place;
                if (key.Equals("SdioIndexFolder", StringComparison.OrdinalIgnoreCase)) SdioIndexFolder = FromIni("SdioIndexFolder", value, dir);
                if (key.Equals("LastSource", StringComparison.OrdinalIgnoreCase) || key.Equals("Source", StringComparison.OrdinalIgnoreCase)) LastSource = FromIni("LastSource", value, dir);
                if (key.Equals("AutoInstall", StringComparison.OrdinalIgnoreCase)) AutoInstall = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                int sec;
                if (key.Equals("RebootAfter", StringComparison.OrdinalIgnoreCase)) RebootAfter = int.TryParse(value, out sec) ? sec : -1;
                if (key.Equals("AutoInstallDelay", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out sec)) AutoInstallDelay = Math.Max(0, sec);
                if (key.Equals("RebootSilent", StringComparison.OrdinalIgnoreCase)) RebootSilent = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                if (key.Equals("LastListFolder", StringComparison.OrdinalIgnoreCase)) LastListFolder = FromIni("LastListFolder", value, dir);
                if (key.Equals("MyPackFolder", StringComparison.OrdinalIgnoreCase)) MyPackFolder = FromIni("MyPackFolder", value, dir);
                if (key.Equals("SdioFolder", StringComparison.OrdinalIgnoreCase)) SdioFolder = FromIni("SdioFolder", value, dir);
                if (key.Equals("BaseWim", StringComparison.OrdinalIgnoreCase)) BaseWim = FromIni("BaseWim", value, dir);
                if (key.Equals("ExtractFolder", StringComparison.OrdinalIgnoreCase)) ExtractFolder = FromIni("ExtractFolder", value, dir);
                if (key.Equals("DeleteExtracted", StringComparison.OrdinalIgnoreCase)) DeleteExtracted = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                if (key.Equals("CheckFiles", StringComparison.OrdinalIgnoreCase)) CheckChanged = value != "0" && !value.Equals("false", StringComparison.OrdinalIgnoreCase);
                if (key.Equals("Language", StringComparison.OrdinalIgnoreCase) && value.Length > 0) Language = value;
                if (key.Equals("Theme", StringComparison.OrdinalIgnoreCase)) LightTheme = value.Equals("light", StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void SaveSettings(string file)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(file));
            File.WriteAllLines(file, new[] { "SdioIndex=" + SdioPlace, "SdioIndexFolder=" + ToIni("SdioIndexFolder", SdioIndexFolder, dir),
                                       "LastSource=" + ToIni("LastSource", LastSource, dir), "LastListFolder=" + ToIni("LastListFolder", LastListFolder, dir),
                                       "MyPackFolder=" + ToIni("MyPackFolder", MyPackFolder, dir),
                                       "SdioFolder=" + ToIni("SdioFolder", SdioFolder, dir), "BaseWim=" + ToIni("BaseWim", BaseWim, dir),
                                       "ExtractFolder=" + ToIni("ExtractFolder", ExtractFolder, dir), "DeleteExtracted=" + (DeleteExtracted ? "1" : "0"),
                                       "AutoInstall=" + (AutoInstall ? "1" : "0"), "AutoInstallDelay=" + AutoInstallDelay, "RebootAfter=" + RebootAfter, "RebootSilent=" + (RebootSilent ? "1" : "0"),
                                       "CheckFiles=" + (CheckChanged ? "1" : "0"),
                                       "Theme=" + (LightTheme ? "light" : "dark"), "Language=" + Language },
                               new UTF8Encoding(false));
        }

        // Where packs are extracted to install their drivers: setting "ExtractFolder" in the ini wins;
        // missing or empty = DefaultExtractFolder. Each extraction gets its own <devices>_<time> folder there, kept after the
        // install (listed in KeptDirs) unless DeleteExtracted (setting "DeleteExtracted").
        public const string DefaultExtractFolder = @"C:\drivers";
        public static string ExtractFolder = "";
        public static bool DeleteExtracted;
        public static readonly List<string> KeptDirs = new List<string>();

        // The devices a pack's drivers are for, as a folder name: "NVIDIA GeForce RTX 3060 Ti", "Realtek Audio, Intel LAN +3".
        // At most 40 characters of names: the longest path in SDIO's packs is 160, and Windows stops at 260.
        static string DeviceLabel(IEnumerable<string> names)
        {
            const int Max = 40;
            var list = names.Select(n => Regex.Replace(n, "[\\s\\x00-\\x1f<>:\"/\\\\|?*]+", " ").Trim())
                            .Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0) return "drvinst";
            string s = list[0].Length > Max ? list[0].Substring(0, Max).TrimEnd() : list[0];
            int used = 1;
            while (used < list.Count && s.Length + 2 + list[used].Length <= Max) s += ", " + list[used++];
            return used < list.Count ? s + " +" + (list.Count - used) : s;
        }

        // For a pack extracted whole: its file name.
        static string PackLabel(string path)
        {
            int image;
            return DeviceLabel(new[] { Path.GetFileNameWithoutExtension(SplitImageIndex(path, out image)) });
        }

        static string NewInstallDir(string label)
        {
            string root = ExtractFolder.Length > 0 ? ExtractFolder : DefaultExtractFolder;
            string name = label + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), d = Path.Combine(root, name);
            for (int n = 2; Directory.Exists(d); n++) d = Path.Combine(root, name + "_" + n);   // several packs in one second (/all)
            Directory.CreateDirectory(d);
            return d;
        }

        static void DoneWith(string dir)
        {
            if (!DeleteExtracted) { lock (KeptDirs) KeptDirs.Add(dir); return; }
            DeleteTree(dir);
        }

        // drvinst.exe and drvsetup.exe only: install without questions on start (setting "AutoInstall"),
        // and restart Windows RebootAfter seconds after an install that added a driver; -1 = never.
        public static bool AutoInstall;
        public static int AutoInstallDelay = 10;   // drvsetup.exe: seconds to cancel an automatic install before it starts; 0 = at once
        public static int RebootAfter = -1;
        public static bool RebootSilent;   // drvsetup.exe: when a restart is scheduled, close without the OK/Cancel box
        public static int InstalledInfs;   // pnputil adds that worked (exit 0 or 3010); callers reset it
        public static bool RebootNeeded;   // one of them said 3010 (an exit code over many INFs tells a failure instead); off again once a restart is under way

        // drvsetup.exe /auto: the automatic install always ends (done, failed or cancelled) by closing the window, with a log
        // file and an exit code. Not set by the ini's AutoInstall=1: someone started that by hand, so its window stays open.
        public static bool AutoExit;
        const int AutoExitInfMs = 15 * 60 * 1000;   // one INF: an unsigned driver's Windows prompt would wait for ever
        // /auto: one timeout can be a prompt that went away with its pnputil; a second means Windows' installer is stuck, and
        // every driver left would wait its 15 minutes too.
        const int MaxTimeouts = 2;
        const int NoLimit = int.MaxValue;           // Run: as long as the process takes, but not as long as something it left running holds its output
        public const int TimedOut = 1460, Cancelled = 1223;   // ERROR_TIMEOUT, ERROR_CANCELLED

        // "/auto" (sets AutoExit too), "/reboot:N" and "/rebootsilent" (sets RebootSilent) out of the arguments (they beat the ini); the rest is returned.
        public static string[] TakeAutoArgs(string[] args, ref bool auto, ref int rebootAfter)
        {
            var rest = new List<string>();
            int n;
            foreach (var a in args)
                if (a.Equals("/auto", StringComparison.OrdinalIgnoreCase)) auto = AutoExit = true;
                else if (a.StartsWith("/reboot:", StringComparison.OrdinalIgnoreCase) && int.TryParse(a.Substring(8), out n)) rebootAfter = n;
                else if (a.Equals("/rebootsilent", StringComparison.OrdinalIgnoreCase)) RebootSilent = true;
                else rest.Add(a);
            return rest.ToArray();
        }

        // Windows' own restart countdown: it warns the signed-in user, and "shutdown /a" cancels it.
        public static int Reboot(int seconds, out string output)
        {
            return Run("shutdown.exe", string.Format("/r /t {0} /d p:2:3 /c \"{1}\"", Math.Max(0, seconds), Lang.T("PackLoom: 드라이버 설치 후 재부팅").Replace('"', '\'')), out output);
        }

        public static int CancelReboot() { string o; return Run("shutdown.exe", "/a", out o); }

        // The driver source (folder or pack) the GUI used last; it opens with it next time.
        public static string LastSource = "";

        // drvsetup.exe with no source set: the drivers folder beside the exe, "" when there is none. Not saved to the
        // ini (an empty LastSource stays empty), so it is still found when a USB stick gets another drive letter.
        public static string DefaultSource()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drivers");
            return Directory.Exists(dir) ? dir : "";
        }
        public static bool LightTheme;   // ini Theme=light|dark (GUI colors; default dark)

        public static void RememberSource(string source)
        {
            if (string.Equals(LastSource, source, StringComparison.OrdinalIgnoreCase)) return;
            LastSource = source;
            try { SaveSettings(SettingsFile); } catch (Exception) { }   // read-only exe folder: remembered for this run only
        }

        // The folder of device lists (.drvlist) opened or saved last; every device list dialog starts there.
        public static string LastListFolder = "";

        public static void RememberListFolder(string path)
        {
            string dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || string.Equals(LastListFolder, dir, StringComparison.OrdinalIgnoreCase)) return;
            LastListFolder = dir;
            try { SaveSettings(SettingsFile); } catch (Exception) { }
        }

        // Where a browse dialog starts: the source itself if it is a folder, else its folder.
        public static string BrowseStart(string source)
        {
            int image;
            string s = SplitImageIndex((source ?? "").Trim().Trim('"'), out image);
            try
            {
                if (Directory.Exists(s)) return Path.GetFullPath(s);
                string dir = s.Length > 0 ? Path.GetDirectoryName(Path.GetFullPath(s)) : null;
                return dir != null && Directory.Exists(dir) ? dir : "";
            }
            catch (Exception) { return ""; }
        }

        // Our indexes for a pack, in the order they are tried: IndexDirs, indexes\ beside or
        // above the pack, then the automatic cache. Stale ones are skipped by LoadIndex. In each folder the name with the
        // pack's folder first: the plain one may be another pack's of the same name and size.
        static IEnumerable<string> IndexCandidates(string pack)
        {
            string name = Path.GetFileNameWithoutExtension(pack) + IndexExt;
            var dirs = new List<string>(IndexDirs);
            for (var d = new FileInfo(pack).Directory; d != null; d = d.Parent) dirs.Add(Path.Combine(d.FullName, "indexes"));
            string other = SameNameIndex(pack);
            foreach (var f in dirs.SelectMany(d => new[] { Path.Combine(d, other), Path.Combine(d, name) }).Concat(IndexCacheDir.Length > 0 ? new[] { CacheIndexFile(pack) } : new string[0]))
                if (File.Exists(f)) yield return Path.GetFullPath(f);
        }

        // The index name of a pack whose name another pack in the source has already: <its folder>_<pack>.drvidx.
        static string SameNameIndex(string pack)
        {
            return Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(pack))) + "_" + Path.GetFileNameWithoutExtension(pack) + IndexExt;
        }

        // Every pack read without a fresh index of ours is indexed here, so listing it again is
        // fast without "make index" (SDIO 109 packs: ~60 s -> ~9 s). "" = off.
        public static string IndexCacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "drvinst", "indexes");

        // <pack name>_<hash of its full path>.drvidx: packs with the same name in different folders don't collide.
        static string CacheIndexFile(string pack)
        {
            uint h = 2166136261;   // FNV-1a, stable across runs (string.GetHashCode isn't guaranteed to be)
            foreach (char c in Path.GetFullPath(pack).ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return Path.Combine(IndexCacheDir, Path.GetFileNameWithoutExtension(pack) + "_" + h.ToString("x8") + IndexExt);
        }


        // Write <outDir>\<pack name>.drvidx for a pack file, or for every pack and pack folder in a folder (other loose
        // INFs are read directly, fast enough). A fresh index is kept; a missing, stale or broken
        // one is rebuilt, from SDIO's index when there is one (reading only the INFs it couldn't
        // parse), else from every INF in the pack. Returns how many packs failed.
        public static int BuildIndexes(string source, string outDir, Action<string> log, PackProgress progress = null)
        {
            int image;
            string file = SplitImageIndex(source, out image);
            if (image != 1) throw new ArgumentException("an index covers WIM image 1 only");
            var folders = new List<string>();
            List<string> packs = Directory.Exists(source) ? PacksOf(SourceFiles(source, folders), folders) : new List<string> { Path.GetFullPath(file) };
            Directory.CreateDirectory(outDir);
            int failed = 0, built = 0;
            var weight = Weights(packs);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (progress != null) progress.Start(packs.Count, packs.Sum(weight));
            foreach (var pack in packs)
            {
                // Two packs of one name (sub1\DP_LAN.7z, sub2\DP_LAN.7z): the later one's index gets its folder's name in front
                // (IndexCandidates looks for both), so neither overwrites the other.
                string name = Path.GetFileNameWithoutExtension(pack) + IndexExt;
                if (!names.Add(name)) names.Add(name = SameNameIndex(pack));
                string target = Path.Combine(outDir, name);
                int before = built;
                if (progress != null) progress.Begin(Path.GetFileName(pack));
                try
                {
                    var fi = new FileInfo(pack);
                    if (File.Exists(target) && LoadIndex(target, fi) != null) { log("up to date: " + target); continue; }
                    var sw = Stopwatch.StartNew();
                    string how;
                    var records = PackRecords(pack, false, out how);
                    SaveIndex(target, fi, records);
                    built++;
                    log(string.Format(CultureInfo.InvariantCulture, "{0}: {1} INF(s) from {2}, {3:0.0}s -> {4}",
                                      Path.GetFileName(pack), records.Count, how, sw.Elapsed.TotalSeconds, target));
                }
                catch (Exception ex)
                {
                    failed++;
                    log(Path.GetFileName(pack) + ": " + ex.Message);
                }
                finally
                {   // finally: an up-to-date index leaves by continue. Kept as it was, it takes no time: not in the rate.
                    if (progress != null) progress.End(Path.GetFileName(pack), weight(pack), built > before);
                }
            }
            log(string.Format("{0} pack(s): {1} built, {2} up to date, {3} failed", packs.Count, built, packs.Count - built - failed, failed));
            return failed;
        }

        // A source read by the pack window is opened again on the next start while its packs,
        // INFs and catalogs keep their paths and sizes. Only that stamp is saved: the list itself comes
        // from the packs' cached indexes, which that reading just wrote. One file of the whole list was slower
        // on SDIO (52,758 INFs: 11 s to open, 8.5 s to save) than those indexes read side by side (8 s).
        static string SavedListFile(string source)
        {
            return Path.Combine(IndexCacheDir, "source_" + Fnv(source.Trim().TrimEnd('\\').ToLowerInvariant()).ToString("x16") + ".txt");
        }

        static long SourceStamp(string source)
        {
            int image;
            string file = SplitImageIndex(source, out image);
            if (!Directory.Exists(source)) return new FileInfo(file).Length;
            string root = Path.GetFullPath(source).TrimEnd('\\');
            var folders = new List<string>();
            var files = SourceFiles(root, folders).Concat(folders.Select(d => new FileInfo(d)))
                                 .OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                                 .Select(f => f.FullName.Substring(root.Length).ToLowerInvariant() + "|" + PackSize(f));
            return (long)Fnv(string.Join("\n", files));
        }

        // The same source at another path (another drive, a USB stick, a copied folder): driver lists hold
        // paths relative to the source, so a copy fits them as well. Folders: the same stamp (relative paths
        // and sizes of their packs, INFs and catalogs); pack files: the same name and size.
        public static bool SameSource(string a, string b)
        {
            a = (a ?? "").Trim().TrimEnd('\\'); b = (b ?? "").Trim().TrimEnd('\\');
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            if (!SourceExists(a) || !SourceExists(b) || Directory.Exists(a) != Directory.Exists(b)) return false;
            if (!Directory.Exists(a) && !string.Equals(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase)) return false;
            try { return SourceStamp(a) == SourceStamp(b); }
            catch (Exception) { return false; }   // unreadable: not known to be the same
        }

        // Paths of a list or a record made on a source one folder level apart from this one (F:\SDIO\drivers
        // and F:\SDIO, maybe copied elsewhere too): the same INFs with leading folders added or taken off
        // ("DP_X.7z|a/x.inf" <-> "drivers/DP_X.7z|a/x.inf"). The prefix is found from the paths themselves.
        // Returns them as here has them (in order; those that do not fit as they were), or null unless
        // that fits more of them than they fit as they are. The SDIO base holds packs as folders, so
        // "drivers/DP_X_26111.7z|a/x.inf" <-> "DP_X_26111/a/x.inf" too.
        public static List<string> Rebase(IList<string> paths, HashSet<string> here)
        {
            int asIs = paths.Count(here.Contains);
            if (paths.Count == 0 || asIs == paths.Count) return null;
            var adds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var strips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in paths.Where(p => !here.Contains(p)).Take(20))
            {
                for (int i = p.IndexOf('/'); i >= 0 && (p.IndexOf(PackSep) < 0 || i < p.IndexOf(PackSep)); i = p.IndexOf('/', i + 1))
                    if (here.Contains(p.Substring(i + 1))) strips.Add(p.Substring(0, i + 1));
                foreach (var h in here)
                    if (h.Length > p.Length && h[h.Length - p.Length - 1] == '/' && h.EndsWith(p, StringComparison.OrdinalIgnoreCase))
                        adds.Add(h.Substring(0, h.Length - p.Length));
            }
            List<string> best = null;
            int bestFit = asIs;
            foreach (var cand in adds.Select(x => (Func<string, string>)(p => x + p))
                         .Concat(strips.Select(x => (Func<string, string>)(p => p.StartsWith(x, StringComparison.OrdinalIgnoreCase) ? p.Substring(x.Length) : p)))
                         .Concat(new Func<string, string>[]
                         {
                             p => Regex.Replace(p, @"^(?:[^|]*/)?([^/|]+_\d{5})\.7z\|", "$1/", RegexOptions.IgnoreCase),
                             p => Regex.Replace(p, @"^([^/|]+_\d{5})/", "$1.7z|"),
                             p => Regex.Replace(p, @"^([^/|]+_\d{5})/", "drivers/$1.7z|"),
                         }))
            {
                var mapped = paths.Select(p => { string q = cand(p); return here.Contains(q) ? q : p; }).ToList();
                int fit = mapped.Count(here.Contains);
                if (fit > bestFit) { best = mapped; bestFit = fit; }
            }
            return best;
        }

        // Whether a list's paths (as Rebase fits them) can be ticked here without asking about the source it was made
        // from: some are here, and those that are not are gone from that source too (an SDIO update replaces packs),
        // so reading it would find no more.
        public static bool FitsHere(string source, IList<string> paths, HashSet<string> here)
        {
            var missing = paths.Where(p => !here.Contains(p)).ToList();
            if (missing.Count == paths.Count) return false;
            return !missing.Select(p => p.Split(PackSep)[0]).Distinct(StringComparer.OrdinalIgnoreCase)
                .Any(f => Directory.Exists(source) ? File.Exists(source.TrimEnd('\\') + "\\" + f.Replace('/', '\\')) : SourceExists(source));
        }

        static ulong Fnv(string s)
        {
            ulong h = 14695981039346656037;   // FNV-1a 64, stable across runs
            foreach (char c in s) { h ^= c; h *= 1099511628211; }
            return h;
        }

        public static void SaveSourceList(string source)
        {
            if (IndexCacheDir.Length == 0) return;
            Directory.CreateDirectory(IndexCacheDir);
            File.WriteAllText(SavedListFile(source), SourceStamp(source).ToString(CultureInfo.InvariantCulture));
        }

        // Null when the source was not read by the pack window, or changed since.
        public static List<InfRecord> LoadSourceList(string source, List<string> errors)
        {
            return SourceListSaved(source) ? ListRecords(source, errors) : null;
        }

        // Read by the pack window before and unchanged since: it opens from its indexes.
        public static bool SourceListSaved(string source)
        {
            if (IndexCacheDir.Length == 0) return false;
            string file = SavedListFile(source);
            return File.Exists(file) && File.ReadAllText(file) == SourceStamp(source).ToString(CultureInfo.InvariantCulture);
        }

        // Our index: gzip'd UTF-8 lines of tab-separated fields. The header holds the pack's size
        // (a changed size makes it stale) and write time. Per INF: "inf path", "v key value",
        // "c catalog osattr"; per manufacturer "m decorations..."; per models section "s pos";
        // per model "d picked feature desc fields..."; then "end" (a cut-off file is no index).
        // Format 3 added desc; an older index is stale and rebuilt.
        static void SaveIndex(string file, FileInfo pack, List<InfRecord> records)
        {
            string tmp = file + ".tmp";
            using (var w = new StreamWriter(new GZipStream(File.Create(tmp), CompressionLevel.Optimal), new UTF8Encoding(false)))
            {
                IndexLine(w, "drvidx", "4", PackSize(pack).ToString(CultureInfo.InvariantCulture),
                          pack.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
                WriteRecords(w, records);
            }
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
        }

        // Also the body of a shared driver list (SaveSharedSelection).
        static void WriteRecords(TextWriter w, IEnumerable<InfRecord> records)
        {
            foreach (var r in records)
            {
                IndexLine(w, "inf", r.Path);
                foreach (var kv in r.Ver) IndexLine(w, "v", kv.Key, kv.Value);
                foreach (var kv in r.Cats) IndexLine(w, "c", kv.Key, kv.Value);
                foreach (var man in r.Manufacturers)
                {
                    IndexLine(w, new[] { "m" }.Concat(man.Decorations).ToArray());
                    foreach (var sec in man.Sections)
                    {
                        IndexLine(w, "s", sec.Key.ToString(CultureInfo.InvariantCulture));
                        foreach (var m in sec.Value)
                            IndexLine(w, new[] { "d", m.Picked, m.Feature.ToString(CultureInfo.InvariantCulture), m.Desc }.Concat(m.Fields).ToArray());
                    }
                }
            }
            IndexLine(w, "end");
        }

        static void IndexLine(TextWriter w, params string[] fields)
        {
            w.Write(string.Join("\t", fields.Select(f => (f ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '))));
            w.Write('\n');
        }

        // What tells a changed pack: a file's size; for a pack folder a number from the names (and file sizes) right in it.
        // shortcut: a change deeper in a pack folder goes unseen (walking all of SDIO's takes many seconds); delete its
        // index to have it read again. As PackSize in native\src\engine.cpp.
        static long PackSize(FileInfo pack)
        {
            if (!Directory.Exists(pack.FullName)) return pack.Length;
            ulong sum = 0;
            foreach (var e in new DirectoryInfo(pack.FullName).EnumerateFileSystemInfos())
                sum += Fnv(e.Name.ToLowerInvariant() + (e is FileInfo ? "|" + ((FileInfo)e).Length : ""));
            return (long)(sum & long.MaxValue);
        }

        static bool HeaderFits(string header, FileInfo pack)
        {
            // Only the size decides freshness: copying packs to another PC or drive often changes
            // their write time (h[3], kept for reference), and a rebuilt pack almost never keeps its size.
            string[] h = (header ?? "").Split('\t');
            return h.Length == 4 && h[0] == "drvidx" && h[1] == "4" && (pack == null || h[2] == PackSize(pack).ToString(CultureInfo.InvariantCulture));
        }

        // Whether LoadIndex would take this file, by its first line.
        static bool IndexFits(string file, FileInfo pack)
        {
            try { using (var r = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress), Encoding.UTF8)) return HeaderFits(r.ReadLine(), pack); }
            catch (Exception) { return false; }   // missing or broken
        }

        // The SDIO base (WimBase.cs) holds its index in itself: indexes\<pack folder>.drvidx for each folder at its top.
        const string WimIndexDir = "indexes";

        // Null when a folder has none (another WIM, or one changed by another tool). As IndexInWim in native\src\engine.cpp.
        static List<InfRecord> IndexInWim(string wim)
        {
            string sevenZip = Find7z(), o;
            if (sevenZip == null || Run(sevenZip, string.Format("l -ba -slt \"{0}\" \"-x!*\\*\"", wim), out o) != 0) return null;
            var top = Regex.Matches(o, @"^Path = (.+?)\r?\nFolder = \+", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value)
                .Where(f => f != "[DELETED]").ToList();   // 7-Zip's name for what updates left behind
            if (top.RemoveAll(f => f.Equals(WimIndexDir, StringComparison.OrdinalIgnoreCase)) == 0 || top.Count == 0) return null;
            string tmp = NewTempDir("drvinst_inf_"), dir = Path.Combine(tmp, WimIndexDir);
            try
            {
                if (Run(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y \"{2}\\*{3}\"", wim, tmp, WimIndexDir, IndexExt), out o) != 0) return null;
                return top.All(f => File.Exists(Path.Combine(dir, f + IndexExt))) ? LoadIndexParts(dir, top) : null;
            }
            finally { DeleteTree(tmp); }
        }

        // Indexes of pack folders, <folder>.drvidx each (folders null: all there), read side by side: 52,741 INFs took
        // 10 s from one file. Null when there are none or one is broken.
        static List<InfRecord> LoadIndexParts(string dir, List<string> folders)
        {
            if (!Directory.Exists(dir)) return null;
            var parts = (folders == null ? Directory.GetFiles(dir, "*" + IndexExt) : folders.Select(f => Path.Combine(dir, f + IndexExt))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).AsParallel().AsOrdered().Select(f =>
            {
                var records = LoadIndex(f, null);
                if (records != null) foreach (var r in records) r.Path = Path.GetFileNameWithoutExtension(f) + "/" + r.Path;
                return records;
            }).ToList();
            return parts.Count == 0 || parts.Contains(null) ? null : parts.SelectMany(p => p).ToList();
        }

        // Null when the index is stale (pack changed; pack null: not looked at), from another format, or broken.
        static List<InfRecord> LoadIndex(string file, FileInfo pack)
        {
            try
            {
                using (var r = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress), Encoding.UTF8))
                {
                    return HeaderFits(r.ReadLine(), pack) ? ReadRecords(r) : null;
                }
            }
            catch (Exception)
            {   // bad gzip, missing field, a section before its manufacturer...: not an index we can use
                return null;
            }
        }

        // What WriteRecords wrote; null when cut off or with unknown lines, and a broken line throws.
        static List<InfRecord> ReadRecords(TextReader r)
        {
            var records = new List<InfRecord>();
            InfRecord rec = null;
            InfManufacturer man = null;
            List<InfModel> sec = null;
            string line;
            while ((line = r.ReadLine()) != null)
            {
                string[] f = line.Split('\t');
                switch (f[0])
                {
                    case "inf": records.Add(rec = new InfRecord { Path = f[1] }); man = null; sec = null; break;
                    case "v": rec.Ver[f[1]] = f[2]; break;
                    case "c": rec.Cats[f[1]] = f[2]; break;
                    case "m": rec.Manufacturers.Add(man = new InfManufacturer { Decorations = f.Skip(1).ToArray() }); sec = null; break;
                    case "s": man.Sections[int.Parse(f[1], CultureInfo.InvariantCulture)] = sec = new List<InfModel>(); break;
                    case "d": sec.Add(new InfModel { Picked = f[1], Feature = int.Parse(f[2], CultureInfo.InvariantCulture), Desc = f[3], Fields = f.Skip(4).ToArray() }); break;
                    case "end": return records;
                    default: return null;
                }
            }
            return null;
        }

        static readonly int[] SdioStructSize = { 132, 16, 24, 12, 1 };   // inffile, manufacturer, model, hardware ID, text

        // Every INF in SDIO's index of a pack, as records (seconds instead of minutes). Format
        // (SDIO indexing.cpp saveindex, VER_INDEX 0x205; 0x204 reads the same): "SDW", int
        // version, then an LZMA-alone stream holding arrays of raw structs, each "int bytes, int
        // count, data": inffiles, manufacturers, models, hardware IDs, the text pool (strings and
        // section lists by offset), and a hash table we don't need. unparsed = the INFs SDIO's
        // indexer couldn't read (many UTF-16 ones), left out: the caller reads them from the pack.
        // Null when the index can't be used.
        // shortcut: trusts the index to match the pack by name, as SDIO does.
        static List<InfRecord> ReadSdioIndex(string bin, out List<string> unparsed)
        {
            unparsed = null;
            byte[] raw = File.ReadAllBytes(bin);
            if (raw.Length < 20 || raw[0] != 'S' || raw[1] != 'D' || raw[2] != 'W') return null;
            int version = BitConverter.ToInt32(raw, 3);
            if (version != 0x205 && version != 0x204) return null;
            // SDIO writes the body as is when its LZMA option is off: try that first.
            var records = ParseSdioIndex(raw.Skip(7).ToArray(), out unparsed);
            string sevenZip = Find7z();
            if (records != null || sevenZip == null) return records;
            string tmp = NewTempDir("drvinst_idx_");
            try
            {
                string lz = Path.Combine(tmp, "i.lzma"), unpacked = Path.Combine(tmp, "i");
                using (var f = File.Create(lz)) f.Write(raw, 7, raw.Length - 7);
                string o;
                Run(sevenZip, string.Format("e \"{0}\" -o\"{1}\" -y", lz, tmp), out o);  // exit 1 is only a trailing-data warning
                return File.Exists(unpacked) ? ParseSdioIndex(File.ReadAllBytes(unpacked), out unparsed) : null;
            }
            finally
            {
                DeleteTree(tmp);
            }
        }

        // Null when the bytes aren't the expected arrays (wrong struct sizes = other format).
        static List<InfRecord> ParseSdioIndex(byte[] b, out List<string> unparsed)
        {
            unparsed = null;
            int[] start = new int[5], count = new int[5];
            for (int v = 0, p = 0; v < 5; v++)
            {
                if (p + 8 > b.Length) return null;
                int bytes = BitConverter.ToInt32(b, p), num = BitConverter.ToInt32(b, p + 4);
                count[v] = v == 4 ? bytes : num;
                if (bytes < 0 || p + 8 + bytes > b.Length || bytes != count[v] * SdioStructSize[v]) return null;
                start[v] = p + 8;
                p += 8 + bytes;
            }
            int text = start[4], textEnd = start[4] + count[4];
            var strings = new Dictionary<uint, string>();
            Func<int, uint> U = at => BitConverter.ToUInt32(b, at);
            Func<uint, string> S = off =>
            {
                string s;
                if (off == 0 || off >= count[4]) return null;
                if (strings.TryGetValue(off, out s)) return s;
                int e = text + (int)off;
                while (e < textEnd && b[e] != 0) e++;
                return strings[off] = Encoding.Default.GetString(b, text + (int)off, e - text - (int)off);
            };

            // inffile: infpath, inffilename, fields[11], cats[11], DriverVer date d,m,y and
            // version v1..v4, ... fields[]: ClassGuid, Class, Provider, CatalogFile, .nt, .ntx86,
            // .ntia64, .ntamd64, DriverVer, ...; cats[] hold the OSAttr of those catalogs.
            var recs = new InfRecord[count[0]];
            for (int i = 0; i < count[0]; i++)
            {
                int iat = start[0] + 132 * i;
                var rec = recs[i] = new InfRecord { Path = ((S(U(iat)) ?? "") + (S(U(iat + 4)) ?? "")).Replace('\\', '/') };
                for (int k = 0; k <= 2; k++)
                {
                    string v = S(U(iat + 8 + 4 * k));
                    if (v != null) rec.Ver[new[] { "ClassGuid", "Class", "Provider" }[k]] = v;
                }
                for (int k = 3; k <= 7; k++)
                {
                    string cat = S(U(iat + 8 + 4 * k));
                    if (cat == null) continue;
                    rec.Ver[InfRecord.VersionKeys[k - 3]] = cat;
                    rec.Cats[cat] = S(U(iat + 52 + 4 * k)) ?? "";
                }
                int d = (int)U(iat + 96), mo = (int)U(iat + 100), y = (int)U(iat + 104);
                int v1 = (int)U(iat + 108), v2 = (int)U(iat + 112), v3 = (int)U(iat + 116), v4 = (int)U(iat + 120);
                string date = y > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:D2}/{1:D2}/{2:D4}", mo, d, y) : "";
                if (v1 >= 0 && v2 >= 0 && v3 >= 0 && v4 >= 0)
                    rec.Ver["DriverVer"] = string.Format(CultureInfo.InvariantCulture, "{0},{1}.{2}.{3}.{4}", date, v1, v2, v3, v4);
                else if (date.Length > 0)
                    rec.Ver["DriverVer"] = date;
            }

            // manufacturer: inffile, name, sections (text offset of [base, decoration1, ...]), n
            var mans = new InfManufacturer[count[1]];
            var parsed = new HashSet<uint>();
            for (int m = 0; m < count[1]; m++)
            {
                int at = start[1] + 16 * m, n = (int)U(at + 12), list = text + (int)U(at + 8);
                uint inf = U(at);
                var decorations = new List<string>();
                for (int k = 1; k < n; k++) decorations.Add(S(U(list + 4 * k)) ?? "");
                mans[m] = new InfManufacturer { Decorations = decorations.ToArray() };
                if (inf < count[0]) { recs[inf].Manufacturers.Add(mans[m]); parsed.Add(inf); }
            }

            // model: man, sect_pos, desc, install, install_picked, feature; hardware ID: model, inf_pos, id
            var ids = new List<string>[count[2]];
            for (int h = 0; h < count[3]; h++)
            {
                int at = start[3] + 12 * h;
                uint model = U(at);
                if (model >= count[2]) continue;
                int pos = (int)U(at + 4) + 1;   // inf_pos 0 = hardware ID -> field 1
                var f = ids[model] ?? (ids[model] = new List<string> { null });
                while (f.Count <= pos) f.Add("");
                f[pos] = S(U(at + 8)) ?? "";
            }
            for (int model = 0; model < count[2]; model++)
            {
                int mat = start[2] + 24 * model;
                uint man = U(mat);
                if (man >= count[1]) continue;
                var f = ids[model] ?? new List<string> { null };
                f[0] = S(U(mat + 12)) ?? "";
                int pos = (int)U(mat + 4);
                List<InfModel> sec;
                if (!mans[man].Sections.TryGetValue(pos, out sec)) mans[man].Sections[pos] = sec = new List<InfModel>();
                sec.Add(new InfModel { Fields = f.ToArray(), Picked = S(U(mat + 16)) ?? "", Feature = (int)U(mat + 20), Desc = S(U(mat + 8)) ?? "" });
            }

            var result = new List<InfRecord>();
            unparsed = new List<string>();
            for (int i = 0; i < count[0]; i++)
            {
                int iat = start[0] + 132 * i;
                bool anyField = false;
                for (int k = 0; k < 11 && !anyField; k++) anyField = U(iat + 8 + 4 * k) != 0;
                if (!anyField && !parsed.Contains((uint)i)) unparsed.Add(recs[i].Path);
                else result.Add(recs[i]);
            }
            return result;
        }

        // The given INFs (and the .cat files beside them) from a .7z, as records.
        static List<InfRecord> PickedRecords(string sevenZip, string archive, List<string> infs)
        {
            string tmp = NewTempDir("drvinst_inf_");
            try
            {
                string list = Path.Combine(tmp, "files.txt"), root = Path.Combine(tmp, "x");
                File.WriteAllLines(list, infs.Select(i => i.Replace('/', '\\'))
                    .Concat(infs.Select(i => Path.Combine(Path.GetDirectoryName(i.Replace('/', '\\')), "*.cat"))).Distinct(),
                    new UTF8Encoding(false));
                RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y -scsUTF-8 \"@{2}\"", archive, root, list));
                return Directory.Exists(root) ? RecordsFromFolder(root) : new List<InfRecord>();
            }
            finally
            {
                DeleteTree(tmp);
            }
        }

        // Directories (with trailing '/', "" = root) that hold the given INF paths.
        static HashSet<string> MatchDirs(IEnumerable<string> infs)
        {
            return new HashSet<string>(infs.Select(ZipDir), StringComparer.OrdinalIgnoreCase);
        }

        static void ExtractAllEntries(ZipArchive za, string dest, Func<string, bool> keep)
        {
            string root = Path.GetFullPath(dest);
            foreach (var e in za.Entries)
            {
                if (e.Name.Length == 0) continue;          // directory entry
                string name = e.FullName.Replace('\\', '/'); // .NET Framework may write '\'
                if (!keep(name)) continue;
                string target = Path.GetFullPath(Path.Combine(dest, name.Replace('/', '\\')));
                if (!target.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("zip entry escapes target: " + e.FullName); // zip-slip guard
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                e.ExtractToFile(target, true);
            }
        }

        // Extract the given folders ('/' separated, "" = all) under an image prefix.
        // No prefix and "" means the whole archive.
        static void Extract7zDirs(string sevenZip, string archive, string prefix, IEnumerable<string> dirs, string dest)
        {
            var includes = dirs.Select(d => (prefix + d.Replace('/', '\\')).TrimEnd('\\'))
                               .Where(p => p.Length > 0)
                               .Select(p => p + "\\*");
            Run7zIncluding(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y", archive, dest), includes);
        }

        // 7-Zip run with these wildcards included (recursively), passed in a list file: 500 folders on its command
        // line (one pack of a whole SDIO selection) passed Windows' 32,767-character limit. None: no -i at all.
        static void Run7zIncluding(string sevenZip, string args, IEnumerable<string> wildcards)
        {
            var lines = wildcards.ToList();
            if (lines.Count == 0) { RunOrThrow(sevenZip, args); return; }
            string list = Path.Combine(RunTempDir(), "7z_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".list");
            try
            {
                File.WriteAllLines(list, lines, new UTF8Encoding(false));
                RunOrThrow(sevenZip, args + " -scsUTF-8 -ir@\"" + list + "\"");
            }
            finally { File.Delete(list); }
        }

        // Where the run folder goes: beside %TEMP%, in %LOCALAPPDATA%. Windows' own disk cleanup deletes files with old dates
        // from %TEMP%, and unpacked drivers keep theirs. A %TEMP% that is elsewhere (moved, or the SYSTEM account's) is used as it is.
        static string TempRoot(string temp, string local)
        {
            temp = Path.GetFullPath(temp);   // also turns a short (8.3) name into the long one
            return !string.IsNullOrEmpty(local) && temp.StartsWith(local.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? local : temp;
        }

        // Every temp folder of a run lives in one drvinst_run_* folder (in TempRoot) that the run deletes at exit. The run
        // keeps its "inuse" file open (no sharing, delete on close); Windows closes it even when the process is
        // killed, so a run folder without one belongs to a run that is gone, and the next run deletes it.
        static readonly object RunTempLock = new object();
        static string _runTemp;
        static FileStream _runTempInUse;
        static string RunTempDir()
        {
            lock (RunTempLock)
            {
                if (_runTemp != null) return _runTemp;
                string root = TempRoot(Path.GetTempPath(), Environment.GetEnvironmentVariable("LOCALAPPDATA"));
                DeleteStaleTempDirs(Path.GetTempPath());   // older versions' and drvsetupxp's
                DeleteStaleTempDirs(root);
                string d = Path.Combine(root, "drvinst_run_" + Guid.NewGuid().ToString("N").Substring(0, 8));   // short: packs' files lie deep
                Directory.CreateDirectory(d);
                _runTempInUse = new FileStream(Path.Combine(d, "inuse"), FileMode.CreateNew, FileAccess.Write,
                                               FileShare.None, 1, FileOptions.DeleteOnClose);
                AppDomain.CurrentDomain.ProcessExit += (o, e) =>
                {
                    _runTempInUse.Dispose();
                    DeleteTree(d);
                };
                return _runTemp = d;
            }
        }

        // Best-effort delete of a folder tree. Directory.Delete fails on read-only files and folders, which packs
        // carry and 7-Zip restores, so the read-only bit is cleared first (links are removed, not followed).
        static void DeleteTree(string dir)
        {
            try
            {
                var d = new DirectoryInfo(dir);
                if (!d.Exists) return;
                ClearReadOnly(d);
                d.Delete(true);
            }
            catch { }
        }

        static void ClearReadOnly(DirectoryInfo d)
        {
            if ((d.Attributes & FileAttributes.ReadOnly) != 0) d.Attributes &= ~FileAttributes.ReadOnly;
            foreach (var f in d.GetFiles())
                if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes &= ~FileAttributes.ReadOnly;
            foreach (var sub in d.GetDirectories())
                if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) ClearReadOnly(sub);
        }

        static string NewTempDir(string prefix)
        {
            string d = Path.Combine(RunTempDir(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        // Temp folders of runs that are gone: run (and drvinst_7z_*) folders without an inuse file, and the job
        // folders older versions put straight in %TEMP%, once a day old (an old version may still be running).
        // shortcut: a run started in the same instant can lose its brand-new folder before its inuse file exists;
        // its next temp folder then fails. Make the folder and the file in one step if that ever shows up.
        static void DeleteStaleTempDirs(string root)
        {
            try
            {
                foreach (var d in Directory.GetDirectories(root, "drvinst_*"))
                {
                    string kind = Path.GetFileName(d).Split('_')[1];
                    bool stale = kind == "run" || kind == "7z" ? !File.Exists(Path.Combine(d, "inuse"))
                               : new[] { "inf", "idx", "pack", "x", "merge" }.Contains(kind)
                                 && Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-1);
                    if (stale) DeleteTree(d);
                }
            }
            catch { }
        }

        // Directory part of a zip entry path (forward slashes), "" for a root entry.
        static string ZipDir(string full)
        {
            int i = full.LastIndexOf('/');
            return i < 0 ? "" : full.Substring(0, i + 1);
        }

        // Extract a whole archive into dest (which must exist and be empty). Dispatches by
        // extension; "pack.wim:N" extracts image N. Public so the GUI can reuse it.
        public static void Extract(string archive, string dest)
        {
            int image;
            string file = SplitImageIndex(archive, out image);
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".zip":
                    ZipFile.ExtractToDirectory(file, dest);
                    break;
                case ".wim":
                    string sevenZip = Find7z();
                    if (sevenZip != null)
                        Extract7zDirs(sevenZip, file, ImagePrefix(sevenZip, file, image), new[] { "" }, dest);
                    else // dism /apply-image needs admin; install needs it anyway
                        RunOrThrow("dism.exe", string.Format(
                            "/apply-image /imagefile:\"{0}\" /index:{1} /applydir:\"{2}\"", file, image, dest));
                    break;
                case ".7z":
                    Extract7z(file, dest);
                    break;
                default:
                    throw new NotSupportedException("unsupported archive type: " + archive);
            }
        }

        // 7-Zip has no in-box API on Windows. Prefer an installed 7z.exe; fall back to
        // the in-box tar.exe (libarchive), which reads .7z on current Windows 10/11.
        static void Extract7z(string archive, string dest)
        {
            string sevenZip = Find7z();
            if (sevenZip != null)
                RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y", archive, dest));
            else
                RunOrThrow("tar.exe", string.Format("-xf \"{0}\" -C \"{1}\"", archive, dest));
        }

        static string Find7z()
        {
            foreach (var p in new[] {
                @"C:\Program Files\7-Zip\7z.exe",
                @"C:\Program Files (x86)\7-Zip\7z.exe" })
                if (File.Exists(p)) return p;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { string c = Path.Combine(dir.Trim(), "7z.exe"); if (File.Exists(c)) return c; }
                catch { /* skip malformed PATH entry */ }
            }
            return Embedded7z();
        }

        // 7z.exe + 7z.dll (+ License.txt) that build.cmd embeds from third_party\7zip, written once per
        // run to a new temp folder (a fresh one, so a file left there earlier is never run) inside the
        // run's temp folder. Null when this exe has none (drvcollect) or the folder can't be written.
        static readonly object Embedded7zLock = new object();
        static string _embedded7z;
        static bool _embedded7zDone;
        static string Embedded7z()
        {
            lock (Embedded7zLock)
            {
                if (_embedded7zDone) return _embedded7z;
                _embedded7zDone = true;
                var asm = typeof(DriverService).Assembly;
                if (asm.GetManifestResourceInfo("7z.exe") == null) return null;
                string dir = null;
                try
                {
                    dir = NewTempDir("drvinst_7z_");
                    foreach (var name in new[] { "7z.exe", "7z.dll", "License.txt" })
                        using (var s = asm.GetManifestResourceStream(name))
                        using (var f = File.Create(Path.Combine(dir, name)))
                            s.CopyTo(f);
                    return _embedded7z = Path.Combine(dir, "7z.exe");
                }
                catch (Exception)
                {
                    if (dir != null) DeleteTree(dir);
                    return null;   // callers fall back to tar.exe or say 7-Zip is needed
                }
            }
        }

        // timeoutMs > 0: the process is killed after that long, and TimedOut returned.
        // wimlib opens a WIM (and wimlib_overwrite writes it) with handles a child process inherits: a 7-Zip started then
        // keeps the WIM open after wimlib lets go, and SDIO base's next write or compaction fails. So no child starts
        // while wimlib has one open (Wimlib.With reads this lock; a start writes it). Pack WIMs are written through a
        // handle of ours (Wimlib.Create) and need no lock, so packs still unpack while others are written.
        internal static readonly System.Threading.ReaderWriterLockSlim ChildStart = new System.Threading.ReaderWriterLockSlim();

        static int Run(string exe, string args, out string output, int timeoutMs = 0)
        {
            // A bare name (pnputil, shutdown, dism, tar) runs from System32: Windows looks in the exe's own folder first,
            // so a planted pnputil.exe beside this admin program would run instead.
            if (Path.GetFileName(exe) == exe) exe = Path.Combine(Environment.SystemDirectory, exe);
            var psi = new ProcessStartInfo(exe, args);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            // Console tools write in the OEM code page; without this a GUI host (no
            // console) decodes Korean output as mojibake.
            var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            psi.StandardOutputEncoding = oem;
            psi.StandardErrorEncoding = oem;
            Process started;
            ChildStart.EnterWriteLock();
            try { started = Process.Start(psi); }
            finally { ChildStart.ExitWriteLock(); }
            using (var p = started)
            {
                var text = new[] { p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync() };   // read both at once: a full stderr pipe would block
                if (timeoutMs <= 0)
                {
                    output = text[0].Result + text[1].Result;
                    p.WaitForExit();
                    return p.ExitCode;
                }
                bool ended = p.WaitForExit(timeoutMs);
                if (!ended) try { p.Kill(); } catch (Exception) { }
                // A program the driver started inherits the pipes and may hold them open for ever: go by the process, not by the pipes' end.
                Task.WaitAll(text, 5000);
                output = string.Concat(text.Where(t => t.IsCompleted).Select(t => t.Result));
                if (ended) return p.ExitCode;
                output += string.Format("\r\ntimed out after {0} s, stopped", timeoutMs / 1000);
                return TimedOut;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct StartupInfo { public int cb; IntPtr reserved, desktop, title; int x, y, width, height, cols, rows, fill; public int flags; public short show; short reserved2; IntPtr reserved3, input, output, error; }
        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInformation { public IntPtr process, thread; public int pid, tid; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref StartupInfo si, out ProcessInformation pi);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        // Runs a tool that inherits no handle, so it needs no ChildStart lock and starts while wimlib has a WIM open
        // (SDIO base: packs unpack while the last batch is written). Without pipes, only the exit code comes back.
        static void RunAloneOrThrow(string exe, string args)
        {
            var si = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)) };
            ProcessInformation pi;
            const uint NoWindow = 0x08000000;
            if (!CreateProcessW(exe, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, NoWindow, IntPtr.Zero, null, ref si, out pi))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), exe);
            int rc;
            try
            {
                WaitForSingleObject(pi.process, 0xFFFFFFFF);
                if (!GetExitCodeProcess(pi.process, out rc)) rc = -1;
            }
            finally { CloseHandle(pi.process); CloseHandle(pi.thread); }
            if (rc != 0) throw new Exception(string.Format("{0} failed (exit {1})", Path.GetFileName(exe), rc));
        }

        static void RunOrThrow(string exe, string args)
        {
            string output;
            int rc = Run(exe, args, out output);
            if (rc != 0)
                throw new Exception(string.Format("{0} failed (exit {1}): {2}", exe, rc, output));
        }

        // A minimal INF: one [Manufacturer] entry with the given decorations, plus models sections.
        static string TestInf(string decorations, params string[] sections)
        {
            return "[Version]\r\nSignature=\"$WINDOWS NT$\"\r\n[Manufacturer]\r\n%Mfg%=Dev" + decorations
                 + "\r\n" + string.Join("\r\n", sections) + "\r\n";
        }

        // An uncompressed SDIO index body: INF "good\g.inf" (CatalogFile g.cat signed
        // 2:6.1,2:10.0, 2024-03-02, 1.2.3.4) with sections [dev, ntamd64, ntx86]: model 0
        // lists id under ntamd64, model 1 under ntx86 (which must not count on amd64); and
        // "other\u.inf", left unparsed.
        static byte[] TestSdioIndexBody(string id)
        {
            var text = new List<byte> { 0 };
            Func<string, int> T = s => { int o = text.Count; text.AddRange(Encoding.ASCII.GetBytes(s)); text.Add(0); return o; };
            int path = T("good\\"), name = T("g.inf"), cat = T("g.cat"), attr = T("2:6.1,2:10.0"), mfg = T("Dev"),
                bas = T("dev"), dec64 = T("ntamd64"), dec86 = T("ntx86"), inst = T("Inst"), hw = T(id),
                upath = T("other\\"), uname = T("u.inf");
            int sects = text.Count;
            foreach (var o in new[] { bas, dec64, dec86 }) text.AddRange(BitConverter.GetBytes(o));
            var inf = new int[66];   // entry 1, "other\u.inf", is one the indexer couldn't parse: all fields empty
            inf[0] = path; inf[1] = name; inf[2 + 3] = cat; inf[13 + 3] = attr;
            new[] { 2, 3, 2024, 1, 2, 3, 4 }.CopyTo(inf, 24);
            inf[33] = upath; inf[34] = uname;
            var parts = new[]
            {
                inf,
                new[] { 0, mfg, sects, 3 },
                new[] { 0, 1, 0, inst, inst, 0xFF,   0, 2, 0, inst, inst, 0xFF },
                new[] { 0, 0, hw,   1, 0, hw },
            };
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            for (int v = 0; v < parts.Length; v++)
            {
                w.Write(parts[v].Length * 4);
                w.Write(parts[v].Length * 4 / SdioStructSize[v]);
                foreach (var x in parts[v]) w.Write(x);
            }
            w.Write(text.Count); w.Write(text.Count); w.Write(text.ToArray());
            w.Flush();
            return ms.ToArray();
        }

        // A test device; matchingId/date/version describe its current driver (null = none).
        static DeviceInfo TestDevice(string matchingId, string date, string version, uint error = 0)
        {
            return new DeviceInfo
            {
                Name = "test", DeviceId = "TEST\\1", ErrorCode = error,
                HardwareIds = new[] { "PCI\\VEN_1234&DEV_5678&SUBSYS_1", "PCI\\VEN_1234&DEV_5678" },
                CompatibleIds = new[] { "*PNP0C0A", "PCI\\CC_0604" },
                MatchingId = matchingId,
                DriverDate = date == null ? DateTime.MinValue : Inf.ParseDate(date),
                DriverVersion = version == null ? null : Inf.ParseVersion(version),
            };
        }

        // Self-check with no admin/hardware: (1) HWID matcher and INF decorations,
        // (2) one driver per device and the install decision, (3) zip/wim extraction of
        // just the chosen folders.
        public static bool SelfTest(out string msg)
        {
            Lang.Korean();   // it compares log lines and statuses
            const string Id = "PCI\\VEN_1234&DEV_5678";
            var os = new TargetOs("amd64", 10, 0, 19045, 1);   // fixed, so the result doesn't depend on this PC
            var present = HwidSet.FromDevices(new List<DeviceInfo> { TestDevice(null, null, null) }, os);
            var cases = new[]
            {
                Tuple.Create("present ID, NTamd64", TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, " + Id), true),
                Tuple.Create("absent ID", TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB"), false),
                Tuple.Create("ID without backslash", TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst,*PNP0C0A"), true),
                Tuple.Create("x86-only section", TestInf(",NTx86", "[Dev.NTx86]", "%D%=Inst, " + Id), false),
                Tuple.Create("undecorated section on amd64", TestInf("", "[Dev]", "%D%=Inst, " + Id), false),
                Tuple.Create("section for a newer build", TestInf(",NTamd64.10.0...99999", "[Dev.NTamd64.10.0...99999]", "%D%=Inst, " + Id), false),
                Tuple.Create("server-only section", TestInf(",NTamd64.10.0.3", "[Dev.NTamd64.10.0.3]", "%D%=Inst, " + Id), false),
                // Windows uses only the best decoration: 10.0 beats plain NTamd64, so the ID
                // listed only under plain NTamd64 must not count.
                Tuple.Create("best decoration only", TestInf(",NTamd64,NTamd64.10.0",
                    "[Dev.NTamd64]", "%D%=Inst, " + Id, "[Dev.NTamd64.10.0]", "%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB"), false),
                Tuple.Create("too-new decoration falls back", TestInf(",NTamd64,NTamd64.10.0...99999",
                    "[Dev.NTamd64]", "%D%=Inst, " + Id, "[Dev.NTamd64.10.0...99999]", "%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB"), true),
                Tuple.Create("comment and continuation", TestInf(",NTamd64 ; c", "[Dev.NTamd64]", "%D%=Inst, \\\r\n  " + Id + " ; c"), true),
            };
            foreach (var c in cases)
                if (present.InfMatches(c.Item2) != c.Item3)
                { msg = "selftest FAIL: matcher case '" + c.Item1 + "'"; return false; }

            // Candidates (catOk = .cat signed for this Windows): A = less specific hardware ID,
            // signed (2020); B = most specific, signed (2019); C = as A but newer (2021);
            // X = most specific, catalog for an older Windows only; U = most specific, no
            // CatalogFile (unsigned); F = as A but FeatureScore 0 (2018).
            Func<string, string, string, bool, bool, string, InfCandidate> cand = (name, id, date, signed, catOk, install) =>
            {
                var c = present.Match(name, TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, " + id, install,
                                      "[Version]", "DriverVer=" + date + ",1.0" + (signed ? "\r\nCatalogFile=x.cat" : "")));
                c.CatalogOk = catOk;
                return c;
            };
            const string Specific = Id + "&SUBSYS_1";
            var A = cand("A", Id, "01/01/2020", true, true, "");
            var B = cand("B", Specific, "01/01/2019", true, true, "");
            var C = cand("C", Id, "01/01/2021", true, true, "");
            var X = cand("X", Specific, "01/01/2025", true, false, "");
            var U = cand("U", Specific, "01/01/2025", false, true, "");
            var F = cand("F", Id, "01/01/2018", true, true, "[Inst]\r\nFeatureScore=0x00");
            var G = cand("G", Id, "01/01/2018", true, true, "[Inst]\r\n[Inst.NT]\r\nFeatureScore=0x20\r\n[Inst.NTx86]\r\nFeatureScore=0x10\r\n[Inst.NTAMD64]\r\nFeatureScore=0x00");
            if (G.ModelRanks[0] != 0) { msg = "selftest FAIL: FeatureScore of the .NTamd64 install section"; return false; }
            var nt = InfRecord.Parse("nt.inf", TestInf(",NT.6.1", "[Dev.NT.6.1]", "%D%=Inst, " + Id, "[Inst.NT]\r\n[Inst.NTx86]\r\nFeatureScore=0x10"));
            if (nt.Manufacturers[0].Sections[1][0].Feature != 0x10) { msg = "selftest FAIL: install section of an NT.6.1 models section"; return false; }
            Func<DeviceInfo, InfCandidate[], DriverChoice> pick = (d, cs) => ChooseDrivers(new[] { d }, cs).Single();
            // A device whose current driver is the given INF, matched on the given ID.
            Func<InfCandidate, string, uint, DeviceInfo> running = (cur, id, error) =>
            {
                var d = TestDevice(id, "1-1-2020", "1.0", error);
                string m;
                d.CurrentRank = Score(d, cur, id, out m);
                return d;
            };
            var unsignedCur = cand("u", Id, "01/01/2006", false, false, "");
            var inBoxCur = present.Match(InfRecord.Parse("tdibth.inf", TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, " + Id)), HwidSet.IsInBox("tdibth.inf"));
            if (HwidSet.IsInBox("OEM38.inf")) { msg = "selftest FAIL: an added INF taken for one of Windows"; return false; }
            var picks = new[]
            {
                Tuple.Create("more specific beats newer", pick(TestDevice(null, null, null), new[] { A, B, C }), B, true),
                Tuple.Create("newer wins at the same score", pick(TestDevice(null, null, null), new[] { A, C }), C, true),
                Tuple.Create("catalog for this Windows first", pick(TestDevice(null, null, null), new[] { X, A }), A, true),
                Tuple.Create("signed beats more specific unsigned", pick(TestDevice(null, null, null), new[] { U, A }), A, true),
                Tuple.Create("lower FeatureScore beats newer", pick(TestDevice(null, null, null), new[] { A, F }), F, true),
                Tuple.Create("newer alone is not enough", pick(running(A, Id, 0), new[] { C }), C, false),
                Tuple.Create("better rank, signed for this Windows", pick(running(A, Id, 0), new[] { B }), B, true),
                Tuple.Create("better rank, catalog for older Windows", pick(running(A, Id, 0), new[] { X }), X, false),
                Tuple.Create("signed replaces unsigned on the same ID", pick(running(unsignedCur, Id, 0), new[] { A }), A, true),
                Tuple.Create("Windows' own driver counts as signed", pick(running(inBoxCur, Id, 0), new[] { A }), A, false),
                Tuple.Create("missing driver takes any match", pick(TestDevice(null, null, null, 28), new[] { X }), X, true),
                Tuple.Create("disabled device is not missing", pick(running(A, Id, 22), new[] { C }), C, false),
            };
            if (NameFor(new DeviceInfo { Name = "Basic", DriverInf = "display.inf" }, true, "GeForce") != "GeForce"
                || NameFor(new DeviceInfo { Name = "Basic", DriverInf = "display.inf" }, false, "GeForce") != "Basic"
                || NameFor(new DeviceInfo { Name = "CH340 (COM3)", DriverInf = "oem3.inf" }, true, "CH340") != "CH340 (COM3)"
                || NameFor(new DeviceInfo { Name = "PCI" }, true, "%x%") != "PCI")
            { msg = "selftest FAIL: name of a device to install"; return false; }
            string label = DeviceLabel(new[] { "Realtek: Audio ", "realtek audio", "Intel LAN" }), many = DeviceLabel(new[] { new string('a', 50), "b" });
            if (label != "Realtek Audio, Intel LAN" || many != new string('a', 40) + " +1" || DeviceLabel(new[] { " " }) != "drvinst")
            { msg = "selftest FAIL: folder name of extracted drivers: " + label + " / " + many; return false; }
            Func<uint, DeviceInfo> disk = error => { var d = TestDevice(null, null, null, error); d.CompatibleIds = new[] { "gendisk" }; return d; };
            if (pick(disk(0), new[] { A }).Install || pick(disk(28), new[] { A }).Install) { msg = "selftest FAIL: a disk drive got a driver by itself"; return false; }
            Func<uint, DeviceInfo> sata = error => { var d = running(A, Id, error); d.ClassGuid = "{4D36E96A-E325-11CE-BFC1-08002BE10318}"; return d; };
            if (pick(sata(0), new[] { B }).Install || pick(sata(22), new[] { B }).Install || !pick(sata(28), new[] { B }).Install)
            { msg = "selftest FAIL: only a storage controller without a driver gets one by itself"; return false; }
            var bare = TestDevice(null, null, null);
            var noId = TestDevice(null, null, null);
            noId.HardwareIds = new string[0];
            if (!HasNoDriver(bare) || HasNoDriver(noId) || HasNoDriver(TestDevice(null, null, null, 28)) || HasNoDriver(TestDevice(Id, "1-1-2020", "1.0")))
            { msg = "selftest FAIL: devices without a driver"; return false; }
            foreach (var p in picks)
                if (p.Item2.Inf != p.Item3 || p.Item2.Install != p.Item4)
                {
                    msg = string.Format("selftest FAIL: choice case '{0}' got {1} install={2} ({3})",
                                        p.Item1, p.Item2.Inf.Path, p.Item2.Install, p.Item2.Reason);
                    return false;
                }

            string langFail = Lang.SelfTest();
            if (langFail != null) { msg = "selftest FAIL: " + langFail; return false; }

            int img;
            foreach (var c in new[] {
                Tuple.Create(@"D:\p\pack.wim:2", @"D:\p\pack.wim", 2),
                Tuple.Create(@"D:\p\pack.wim", @"D:\p\pack.wim", 1),
                Tuple.Create(@"D:\p\pack.zip:2", @"D:\p\pack.zip:2", 1),   // only .wim takes an image
                Tuple.Create(@"D:\p\pack.wim:x", @"D:\p\pack.wim:x", 1) })
                if (SplitImageIndex(c.Item1, out img) != c.Item2 || img != c.Item3)
                { msg = "selftest FAIL: image suffix parse of " + c.Item1; return false; }

            string root = Path.Combine(Path.GetTempPath(), "drvinst_selftest_" + Guid.NewGuid().ToString("N"));
            string src = Path.Combine(root, "src"), dest = Path.Combine(root, "out");
            string zip = Path.Combine(root, "pack.zip");
            string userCache = IndexCacheDir;
            IndexCacheDir = Path.Combine(root, "cache");   // keep test packs out of the user's index cache
            try
            {
                Directory.CreateDirectory(Path.Combine(src, "good"));
                Directory.CreateDirectory(Path.Combine(src, "other"));
                File.WriteAllText(Path.Combine(src, "good", "g.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, " + Id, "[Version]", "CatalogFile=g.cat"));
                // As in a real catalog: the name is big-endian UTF-16, the value little-endian at an odd offset.
                File.WriteAllBytes(Path.Combine(src, "good", "g.cat"), Encoding.BigEndianUnicode.GetBytes("\u0001OSAttr")
                    .Concat(new byte[] { 0x31, 0x1a }).Concat(Encoding.Unicode.GetBytes("2:6.1,2:10.0\u0000")).ToArray());
                File.WriteAllText(Path.Combine(src, "other", "o.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB"));
                ZipFile.CreateFromDirectory(src, zip);
                bool anyInf;
                foreach (var source in new[] { src, zip })
                {
                    var hits = ListMatchingInfs(source, present, out anyInf);
                    if (!anyInf || hits.Count != 1 || hits[0].Path != "good/g.inf")
                    { msg = "selftest FAIL: preview listed [" + string.Join(", ", hits) + "] for " + source; return false; }
                    if (!hits[0].CatalogOk || hits[0].CatOsAttr != "2:6.1,2:10.0")
                    { msg = "selftest FAIL: catalog OSAttr read as '" + hits[0].CatOsAttr + "' from " + source; return false; }
                }
                // Reading the zip cached its index: the next read comes from the cache, same result.
                string cacheHow;
                var cached = PackRecords(zip, true, out cacheHow);
                if (!cacheHow.StartsWith("index " + IndexCacheDir) || !cached.Any(r => r.Path == "good/g.inf"))
                { msg = "selftest FAIL: index cache: read via " + cacheHow; return false; }
                // A folder of packs: the zip's INF comes back as "sub/pack.zip|good/g.inf", and an
                // unreadable pack is reported, not fatal.
                string packs = Path.Combine(root, "packs");
                Directory.CreateDirectory(Path.Combine(packs, "sub"));
                File.Copy(zip, Path.Combine(packs, "sub", "pack.zip"));
                File.WriteAllText(Path.Combine(packs, "broken.7z"), "not an archive");
                var packErrors = new List<string>();
                var packHits = ListMatchingInfs(packs, present, out anyInf, packErrors);
                if (!anyInf || packHits.Count != 1 || packHits[0].Path != "sub/pack.zip|good/g.inf" || packErrors.Count != 1)
                {
                    msg = "selftest FAIL: folder of packs listed [" + string.Join(", ", packHits) + "], errors "
                        + string.Join("; ", packErrors);
                    return false;
                }

                string packFail = TestDriverPack(root, zip, packs);
                if (packFail != null) { msg = "selftest FAIL: driver pack: " + packFail; return false; }
                string myPackFail = TestMyPack(root);
                if (myPackFail != null) { msg = "selftest FAIL: my pack: " + myPackFail; return false; }
                string sel = Path.Combine(root, "sel", "a" + SelectionExt), selSrc;
                SaveSelection(sel, @"D:\x y", new[] { "sub/pack.zip|good/g.inf", "a/b.inf" });
                var selBack = LoadSelection(sel, out selSrc);
                if (selSrc != @"D:\x y" || !selBack.SequenceEqual(new[] { "sub/pack.zip|good/g.inf", "a/b.inf" }))
                { msg = "selftest FAIL: selection file read back " + selSrc + " [" + string.Join(", ", selBack) + "]"; return false; }
                bool auto = false;
                int reboot = -1;
                // setupapi.dev.log: a.inf failed (shown with its code and "!!!" lines), b.inf succeeded
                // with an error line (left out of the /all summary), the device delete isn't an INF.
                const string setupLog = ">>>  [Driver Install (DrvSetupInstallDriver) - C:\\d\\x\\a.inf]\r\n     sto: copy\r\n"
                    + "!!!  sig:      Catalog   is not valid.\r\n!!!  dvs:   Failed to import driver package.\r\n<<<  [Exit status: FAILURE(0x800B0100)]\r\n"
                    + ">>>  [Driver Install (DrvSetupInstallDriver) - C:\\d\\y\\b.inf]\r\n!!!  idb: Failed to open object. Error = 0x00000005\r\n<<<  [Exit status: SUCCESS]\r\n"
                    + ">>>  [Delete Device - SWD\\X]\r\n<<<  [Exit status: FAILURE(0x00000103)]\r\n";
                string oneInf = SetupLogErrors(setupLog, "A.inf"), allInfs = SetupLogErrors(setupLog, null);
                if (!oneInf.Contains("0x800B0100") || !oneInf.Contains("sig: Catalog is not valid.") || oneInf.Contains("idb:")
                    || !allInfs.Contains("a.inf 0x800B0100") || allInfs.Contains("b.inf") || allInfs.Contains("SWD")
                    || SetupLogErrors(setupLog, "b.inf").IndexOf("idb: Failed", StringComparison.Ordinal) < 0)
                { msg = "selftest FAIL: setupapi log [" + oneInf + "] [" + allInfs + "]"; return false; }
                // Windows' red signature window: no .cat beside the INF = no signature; a .cat and no known launcher = never let in.
                string redDir = Path.Combine(root, "red"), redInf = Path.Combine(redDir, "r.inf");
                Directory.CreateDirectory(redDir);
                File.WriteAllText(redInf, "[Version]\r\nSignature=\"$Windows NT$\"\r\nCatalogFile=r.cat\r\n");
                var redNoCat = SignaturePrompt.Judge(redInf);
                File.WriteAllText(Path.Combine(redDir, "r.cat"), "x");
                File.WriteAllBytes(Path.Combine(redDir, "NvCplSetupInt.exe"), new byte[130048]);   // the launcher's size, not its contents
                if (redNoCat != SignaturePrompt.Red.Unsigned || SignaturePrompt.Judge(redInf) != SignaturePrompt.Red.Refuse
                    || SignaturePrompt.Judge(Path.Combine(redDir, "none.inf")) != SignaturePrompt.Red.Refuse)
                { msg = "selftest FAIL: answer to Windows' red signature window"; return false; }
                Directory.CreateDirectory(Path.Combine(redDir, "NvCplSetupInt"));
                string redSetup = Path.Combine(redDir, "NvCplSetupInt", "setup.exe");
                File.WriteAllText(redSetup, "x");   // not beside the known launcher, and not NVIDIA's: never started
                if (SdioLauncher.Setups(redDir).Count != 0 || SdioLauncher.IsNvidias(redSetup) || SdioLauncher.IsNvidias(Path.Combine(Environment.SystemDirectory, "ntdll.dll")))
                { msg = "selftest FAIL: NVIDIA setups beside SDIO's launcher"; return false; }
                bool wasSilent = RebootSilent, wasExit = AutoExit;
                RebootSilent = AutoExit = false;
                var rest = TakeAutoArgs(new[] { "/AUTO", "D:\\src", "/reboot:30", "/reboot:x", "/RebootSilent", "/all" }, ref auto, ref reboot);
                bool silent = RebootSilent, exits = AutoExit;
                RebootSilent = wasSilent;
                AutoExit = wasExit;
                if (!auto || !exits || reboot != 30 || !silent || !rest.SequenceEqual(new[] { "D:\\src", "/reboot:x", "/all" }))
                { msg = "selftest FAIL: /auto /reboot:N args " + auto + " " + reboot + " [" + string.Join(", ", rest) + "]"; return false; }
                string slowOut;
                int slow = Run("ping.exe", "-n 20 127.0.0.1", out slowOut, 500);
                if (slow != TimedOut) { msg = "selftest FAIL: process timeout " + slow; return false; }
                var clock = Stopwatch.StartNew();   // its child keeps the output open for 19 s after it ends
                int left = Run("cmd.exe", "/c start /b ping -n 20 127.0.0.1 & exit 7", out slowOut, NoLimit);
                if (left != 7 || clock.Elapsed.TotalSeconds > 15) { msg = "selftest FAIL: a program left running held up the install: " + left + " after " + clock.Elapsed; return false; }
                string sel2 = Path.Combine(root, "sel", "b" + SelectionExt);
                SaveSelection(sel2, @"d:\X Y", new[] { "A/B.inf", "c/d.inf" });
                List<string> selSrcs;
                var selMerged = MergeSelections(new[] { sel, sel2 }, out selSrcs);
                if (selSrcs.Count != 1 || !selMerged.Select(r => r.Path).SequenceEqual(new[] { "sub/pack.zip|good/g.inf", "a/b.inf", "c/d.inf" }))
                { msg = "selftest FAIL: selection merge [" + string.Join(", ", selMerged.Select(r => r.Path)) + "] sources " + string.Join(" | ", selSrcs); return false; }

                // Our index: built for each pack (the broken one fails), then used instead of the
                // pack with the same result, kept while fresh, and stale once the pack changes.
                string idx = Path.Combine(root, "idx"), how;
                var log = new List<string>();
                IndexDirs.Add(idx);
                string packZip = Path.Combine(packs, "sub", "pack.zip");
                var built = BuildIndexes(packs, idx, log.Add);
                var fromIndex = ListMatchingInfs(packZip, present, out anyInf);
                string viaIndex = Summarize(PackRecords(packZip, true, out how)[0]).Device, direct = Summarize(PackRecords(packZip, false, out how)[0]).Device;
                PackRecords(packZip, true, out how);
                if (viaIndex != direct) { msg = "selftest FAIL: own index device name " + viaIndex + " vs " + direct; return false; }
                if (built != 1|| !how.StartsWith("index ") || fromIndex.Count != 1 || fromIndex[0].Path != "good/g.inf"
                    || !fromIndex[0].CatalogOk || fromIndex[0].ModelRanks[0] != packHits[0].ModelRanks[0])
                { msg = "selftest FAIL: own index (" + how + ") read as [" + string.Join(", ", fromIndex) + "]; " + string.Join("; ", log); return false; }
                log.Clear();
                BuildIndexes(packZip, idx, log.Add);
                File.SetLastWriteTimeUtc(packZip, DateTime.UtcNow.AddMinutes(-5));   // copied elsewhere: still fresh
                string grown = Path.Combine(root, "grown.zip");
                File.Copy(packZip, grown);
                File.AppendAllText(grown, "x");                                        // pack changed: stale
                if (!log[0].StartsWith("up to date") || LoadIndex(Path.Combine(idx, "pack" + IndexExt), new FileInfo(packZip)) == null
                    || LoadIndex(Path.Combine(idx, "pack" + IndexExt), new FileInfo(grown)) != null)
                { msg = "selftest FAIL: own index freshness: " + string.Join("; ", log); return false; }

                // SDIO packs unpacked into folders: each is one pack with an index, read from it until what lies right in the
                // folder changes; a .zip inside is not a pack.
                string sdioDirs = Path.Combine(root, "dirs"), packDir = Path.Combine(sdioDirs, "DP_X_26111"), dirIdx = Path.Combine(sdioDirs, "indexes");
                Directory.CreateDirectory(Path.Combine(packDir, "a"));
                File.WriteAllText(Path.Combine(packDir, "a", "x.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, PCI\\VEN_1"));
                File.Copy(packZip, Path.Combine(packDir, "a", "inner.zip"));
                File.WriteAllText(Path.Combine(sdioDirs, "loose.inf"), File.ReadAllText(Path.Combine(packDir, "a", "x.inf")));
                Func<string> dirList = () => string.Join(",", ListRecords(sdioDirs, null).Select(r => r.Path));
                BuildIndexes(sdioDirs, dirIdx, log.Add);
                PackRecords(packDir, true, out how);
                string dirFiles = string.Join(",", Directory.GetFiles(dirIdx).Select(Path.GetFileName));
                if (dirList() != "loose.inf,DP_X_26111/a/x.inf" || dirFiles != "DP_X_26111.drvidx" || how != "index " + Path.Combine(dirIdx, "DP_X_26111.drvidx"))
                { msg = "selftest FAIL: unpacked pack folder: " + dirList() + "; " + dirFiles + "; " + how; return false; }
                Directory.CreateDirectory(Path.Combine(packDir, "b"));
                File.Copy(Path.Combine(packDir, "a", "x.inf"), Path.Combine(packDir, "b", "y.inf"));
                if (dirList() != "loose.inf,DP_X_26111/a/x.inf,DP_X_26111/b/y.inf")
                { msg = "selftest FAIL: changed pack folder: " + dirList(); return false; }

                // A source's saved list: opened while the source is the same, not once a pack in it changes.
                string keepCache = IndexCacheDir;
                IndexCacheDir = Path.Combine(root, "cache");
                try
                {
                    var whole = ListRecords(packs, new List<string>());
                    SaveSourceList(packs);
                    var again = LoadSourceList(packs, new List<string>());
                    if (again == null || again.Count != whole.Count || again[0].Path != whole[0].Path)
                    { msg = "selftest FAIL: saved source list not opened"; return false; }
                    string extra = Path.Combine(packs, "extra.cat");
                    File.WriteAllText(extra, "x");
                    bool stale = LoadSourceList(packs, null) == null;
                    File.Delete(extra);
                    if (!stale || LoadSourceList(Path.Combine(root, "elsewhere"), null) != null)
                    { msg = "selftest FAIL: saved source list opened after the source changed"; return false; }
                }
                finally { IndexCacheDir = keepCache; }

                // The same source at another path: a folder copy and a renamed-folder pack file match, a changed copy doesn't.
                string srcA = Path.Combine(root, "srcA"), srcB = Path.Combine(root, "elsewhere", "srcB");
                foreach (var dir in new[] { srcA, srcB })
                {
                    Directory.CreateDirectory(Path.Combine(dir, "sub"));
                    File.WriteAllText(Path.Combine(dir, "sub", "p.zip"), "pack");
                    File.WriteAllText(Path.Combine(dir, "a.inf"), "[Version]");
                }
                string selA = Path.Combine(root, "a" + SelectionExt), selB = Path.Combine(root, "b" + SelectionExt);
                SaveSelection(selA, srcA, new[] { "sub/p.zip|x.inf" });
                SaveSelection(selB, srcB + "\\", new[] { "a.inf" });
                List<string> mergedSrcs;
                MergeSelections(new[] { selA, selB }, out mergedSrcs);
                bool sameCopy = SameSource(srcA, srcB) && SameSource(Path.Combine(srcA, "sub", "p.zip"), Path.Combine(srcB, "sub", "p.zip")) && mergedSrcs.Count == 1;
                File.WriteAllText(Path.Combine(srcB, "new.cat"), "x");
                if (!sameCopy || SameSource(srcA, srcB) || SameSource(srcA, Path.Combine(srcA, "sub", "p.zip")))
                { msg = "selftest FAIL: same source at another path (" + sameCopy + ", " + string.Join(" | ", mergedSrcs) + ")"; return false; }

                var dirs = MatchDirs(new[] { "good/g.inf" });
                Directory.CreateDirectory(dest);
                ExtractDirs(zip, dirs, dest);
                if (!File.Exists(Path.Combine(dest, "good", "g.inf")) || Directory.Exists(Path.Combine(dest, "other")))
                { msg = "selftest FAIL: zip selective extract took wrong folders"; return false; }

                // Same check for a WIM through 7-Zip, when it is installed.
                string sevenZip = Find7z(), wimNote = " (7-Zip not found: wim skipped)";
                if (sevenZip != null)
                {
                    string wim = Path.Combine(root, "pack.wim"), wdest = Path.Combine(root, "wout");
                    RunOrThrow(sevenZip, string.Format("a -twim \"{0}\" \"{1}\\*\"", wim, src));
                    Directory.CreateDirectory(wdest);
                    string wroot = ExtractDirs(wim, dirs, wdest);
                    if (!File.Exists(Path.Combine(wroot, "good", "g.inf")) || Directory.Exists(Path.Combine(wroot, "other")))
                    { msg = "selftest FAIL: wim selective extract took wrong folders"; return false; }
                    wimNote = " + wim selective extract";

                    // An SDIO index beside the packs is used instead of opening the pack.
                    // (Uncompressed body: 7-Zip can't write LZMA-alone; real indexes go through 7-Zip's reader.)
                    string sdio = Path.Combine(root, "sdio");
                    Directory.CreateDirectory(Path.Combine(sdio, "drivers"));
                    Directory.CreateDirectory(Path.Combine(sdio, "indexes"));
                    // The pack holds good/g.inf, which must come from the index only (its pack copy
                    // matches nothing), and other/u.inf, unparsed in the index, read from the pack.
                    string packSrc = Path.Combine(sdio, "src");
                    Directory.CreateDirectory(Path.Combine(packSrc, "good"));
                    Directory.CreateDirectory(Path.Combine(packSrc, "other"));
                    File.WriteAllText(Path.Combine(packSrc, "good", "g.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB"));
                    File.WriteAllText(Path.Combine(packSrc, "other", "u.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, " + Id), Encoding.Unicode);
                    RunOrThrow(sevenZip, string.Format("a \"{0}\" \"{1}\\*\"", Path.Combine(sdio, "drivers", "pack.7z"), packSrc));
                    File.WriteAllBytes(Path.Combine(sdio, "indexes", "pack.bin"),
                        Encoding.ASCII.GetBytes("SDW").Concat(BitConverter.GetBytes(0x205)).Concat(TestSdioIndexBody(Id)).ToArray());
                    var ix = ListMatchingInfs(Path.Combine(sdio, "drivers"), present, out anyInf, packErrors = new List<string>());
                    if (ix.Count != 2 || ix[1].Path != "pack.7z|other/u.inf"
                        || ix[0].Path != "pack.7z|good/g.inf" || ix[0].Models.Count != 1 || !ix[0].CatalogOk
                        || ix[0].Catalog != "g.cat" || ix[0].Date != new DateTime(2024, 3, 2) || ix[0].Version != new Version(1, 2, 3, 4)
                        || ix[0].ModelRanks[0] != 0xFFL << 16 || packErrors.Count != 0)
                    {
                        msg = "selftest FAIL: SDIO index read as [" + string.Join(", ", ix) + "] " + string.Join("; ", packErrors);
                        return false;
                    }
                    // Where SDIO's index is looked for follows the setting, and the setting survives a save/load.
                    string pack7z = Path.Combine(sdio, "drivers", "pack.7z"), ini = Path.Combine(root, "drvinst.ini");
                    SdioPlace = SdioIndexPlace.Same;
                    bool sameMiss = FindSdioIndex(pack7z) == null;
                    SdioIndexFolder = Path.Combine(sdio, "indexes");
                    SdioPlace = SdioIndexPlace.Folder;
                    SaveSettings(ini);
                    SdioPlace = SdioIndexPlace.Off; SdioIndexFolder = "";
                    LoadSettings(ini);
                    bool folderHit = SdioPlace == SdioIndexPlace.Folder && FindSdioIndex(pack7z) != null;
                    SdioPlace = SdioIndexPlace.Off;
                    bool offMiss = FindSdioIndex(pack7z) == null;
                    SdioPlace = SdioIndexPlace.Auto; SdioIndexFolder = "";
                    // Relative paths are read against the ini's folder and written back as they were.
                    File.WriteAllLines(ini, new[] { "ExtractFolder=x\\drv", "Source=..\\p.wim:2" });
                    LoadSettings(ini);
                    bool relRead = ExtractFolder == Path.Combine(root, "x", "drv") && LastSource == Path.Combine(Path.GetDirectoryName(root), "p.wim:2");
                    SaveSettings(ini);
                    bool relKept = File.ReadAllLines(ini).Contains("ExtractFolder=x\\drv") && File.ReadAllLines(ini).Contains("LastSource=..\\p.wim:2");
                    ExtractFolder = ""; LastSource = ""; IniPaths.Clear();
                    if (!relRead || !relKept)
                    { msg = "selftest FAIL: relative ini paths read=" + relRead + " kept=" + relKept; return false; }
                    if (!sameMiss || !folderHit || !offMiss || FindSdioIndex(pack7z) == null)
                    { msg = string.Format("selftest FAIL: SDIO index place same-miss={0} folder-hit={1} off-miss={2}", sameMiss, folderHit, offMiss); return false; }

                    // Our index built from SDIO's (plus the INF it couldn't parse) gives the same list.
                    log.Clear();
                    BuildIndexes(Path.Combine(sdio, "drivers"), idx, log.Add);
                    var ix2 = ListMatchingInfs(Path.Combine(sdio, "drivers"), present, out anyInf);
                    PackRecords(Path.Combine(sdio, "drivers", "pack.7z"), true, out how);
                    if (!how.StartsWith("index ") || string.Join(", ", ix2) != string.Join(", ", ix) || ix2[0].ModelRanks[0] != ix[0].ModelRanks[0] || !ix2[0].CatalogOk)
                    { msg = "selftest FAIL: own index from SDIO's read as [" + string.Join(", ", ix2) + "]; " + string.Join("; ", log); return false; }
                    wimNote += " + SDIO index";
                }
                // Temp cleanup survives read-only files and folders (packs carry them; 7-Zip restores the bit).
                string ro = Path.Combine(root, "ro"), roFile = Path.Combine(ro, "sub", "a.inf");
                Directory.CreateDirectory(Path.GetDirectoryName(roFile));
                File.WriteAllText(roFile, "x");
                File.SetAttributes(roFile, FileAttributes.ReadOnly);
                new DirectoryInfo(Path.GetDirectoryName(roFile)).Attributes |= FileAttributes.ReadOnly;
                DeleteTree(ro);
                if (Directory.Exists(ro)) { msg = "selftest FAIL: a folder with read-only files was not deleted"; return false; }
                // Two packs of one name and size: each reads its own index.
                string twins = Path.Combine(root, "twins"), twinIdx = Path.Combine(twins, "indexes");
                foreach (var t in new[] { "AMD|2", "Intel|1" })
                {
                    Directory.CreateDirectory(Path.Combine(twins, t.Split('|')[0]));
                    using (var za = ZipFile.Open(Path.Combine(twins, t.Split('|')[0], "Driver.zip"), ZipArchiveMode.Create))
                    using (var w = new StreamWriter(za.CreateEntry("n/a.inf", CompressionLevel.NoCompression).Open()))
                        w.Write(TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, PCI\\VEN_" + t.Split('|')[1]));
                }
                BuildIndexes(twins, twinIdx, log.Add);
                string twinGot = string.Join(" ", new[] { "AMD", "Intel" }.Select(t =>
                {
                    var rec = PackRecords(Path.Combine(twins, t, "Driver.zip"), true, out how)[0];
                    return how.Substring(0, 5) + rec.Manufacturers[0].Sections.Values.First()[0].Fields[1].Trim();
                }));
                if (Directory.GetFiles(twinIdx).Length != 2 || new FileInfo(Path.Combine(twins, "AMD", "Driver.zip")).Length != new FileInfo(Path.Combine(twins, "Intel", "Driver.zip")).Length
                    || twinGot != "indexPCI\\VEN_2 indexPCI\\VEN_1")
                { msg = "selftest FAIL: packs of one name: " + twinGot; return false; }
                msg = "selftest OK: matcher + one driver per device (SDIO rules) + wim:N parse + preview with catalog (folder, zip, folder of packs) + driver pack + my pack record and update check + own index + zip selective extract" + wimNote;
                return true;
            }
            finally
            {
                IndexDirs.Clear();
                SdioPlace = SdioIndexPlace.Auto; SdioIndexFolder = "";
                IndexCacheDir = userCache;
                DeleteTree(root);
            }
        }
    }
}
