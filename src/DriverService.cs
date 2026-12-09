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
        public bool HasProblem { get { return ErrorCode != 0; } }

        // The driver installed now (registry), or nulls/MinValue when there is none or it
        // can't be read. MatchingId is the device ID that driver matched on.
        public string MatchingId, DriverInf;
        public DateTime DriverDate = DateTime.MinValue;
        public Version DriverVersion;
    }

    // One INF in a source that lists an ID present on this PC, parsed for ranking.
    public sealed class InfCandidate
    {
        public string Path;                 // relative to the source (or WIM image) root, '/' separators
        public DateTime Date = DateTime.MinValue;   // [Version] DriverVer
        public Version Version = new Version(0, 0);
        public readonly List<string[]> Models = new List<string[]>(); // applicable model lines: install section, hardware ID, compatible IDs...

        public override string ToString()
        {
            return string.Format("{0} ({1:yyyy-MM-dd}, {2})", Path, Date, Version);
        }
    }

    // The best INF in a source for one device, and whether it beats the device's current driver.
    public sealed class DriverChoice
    {
        public DeviceInfo Device;
        public InfCandidate Inf;
        public int Score;          // Windows-style identifier score, lower = more specific (see DriverService.Score)
        public bool Install;
        public string Reason;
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
            var sections = Inf.ReadSections(infText);
            List<string> manufacturers;
            if (!sections.TryGetValue("Manufacturer", out manufacturers)) return null;
            var c = new InfCandidate { Path = path };
            bool hit = false;
            foreach (var entry in manufacturers)
            {
                string[] f = Inf.Fields(Inf.Value(entry));
                if (f.Length == 0 || f[0].Length == 0) continue;
                string decoration = Os.BestDecoration(f.Skip(1));
                string models = decoration != null ? f[0] + "." + decoration
                              : Os.Arch == "x86" ? f[0] : null;   // undecorated = x86 only
                List<string> lines;
                if (models == null || !sections.TryGetValue(models, out lines)) continue;
                foreach (var line in lines)
                {
                    if (line.IndexOf('=') < 0) continue;
                    string[] ids = Inf.Fields(Inf.Value(line));  // install-section, hw-id, compatible-ids...
                    bool present = false;
                    for (int i = 1; i < ids.Length && !present; i++) present = _ids.Contains(ids[i]);
                    if (!present) continue;
                    c.Models.Add(ids);
                    hit = true;
                }
            }
            if (!hit) return null;
            List<string> version;
            if (sections.TryGetValue("Version", out version))
                foreach (var line in version)
                    if (line.StartsWith("DriverVer", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') > 0)
                    {
                        string[] dv = Inf.Fields(Inf.Value(line));   // "mm/dd/yyyy, w.x.y.z"
                        c.Date = Inf.ParseDate(dv[0]);
                        if (dv.Length > 1) c.Version = Inf.ParseVersion(dv[1]) ?? c.Version;
                    }
            return c;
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
    public static class DriverService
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
                "SELECT Name, DeviceID, HardwareID, CompatibleID, ConfigManagerErrorCode FROM Win32_PnPEntity"))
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
                        ErrorCode = err == null ? 0u : Convert.ToUInt32(err)
                    });
                }
            }
            foreach (var d in list) ReadCurrentDriver(d);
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
                bool archive = !Directory.Exists(path);
                if (archive && (all || !CanPickFiles(path)))
                {   // whole archive: /all, or a .7z/.wim with no 7-Zip to pick files with
                    temp = NewTempDir("drvinst_");
                    Extract(path, temp);
                    folder = temp;
                    archive = false;
                }
                if (all) return Install(folder, out output);

                var present = PresentHardwareIds();
                bool anyInf;
                var choices = ChooseDrivers(present.Devices, ListMatchingInfs(folder, present, out anyInf));
                var infs = choices.Where(c => c.Install).Select(c => c.Inf.Path)
                                  .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (infs.Count == 0)
                {
                    output = !anyInf ? "No .inf found in this source."
                           : choices.Count == 0 ? "No driver in this source matches this PC's hardware."
                           : "Nothing to install: this PC already has the same or better drivers (try /all).";
                    return 0;
                }
                if (archive)
                {
                    temp = NewTempDir("drvinst_");
                    folder = ExtractDirs(path, MatchDirs(infs), temp);
                }
                return InstallInfs(folder, infs, out output);
            }
            finally
            {
                if (temp != null)
                    try { Directory.Delete(temp, true); } catch { /* temp cleanup is best-effort */ }
            }
        }

        // pnputil /add-driver per chosen INF: only those packages enter the driver store.
        static int InstallInfs(string root, List<string> infs, out string output)
        {
            var sb = new StringBuilder();
            int worst = 0;
            foreach (var rel in infs)
            {
                string o;
                int rc = Run("pnputil.exe", string.Format("/add-driver \"{0}\" /install",
                             Path.Combine(root, rel.Replace('/', '\\'))), out o);
                sb.AppendLine(string.Format("== {0} (exit {1})", rel, rc)).AppendLine(o.TrimEnd());
                if (rc == 3010) { if (worst == 0) worst = rc; }                 // reboot needed
                else if (rc != 0 && (worst == 0 || worst == 3010)) worst = rc;  // first real failure wins
            }
            output = sb.ToString();
            return worst;
        }

        // ---- choosing one driver per device ----

        // Windows-style identifier score, lower = better (int.MaxValue = no match):
        // device hardware ID = INF hardware ID 0x0000+i, = INF compatible ID 0x1000+i,
        // device compatible ID = INF hardware ID 0x2000+j, = INF compatible ID 0x3000+j,
        // where i/j is the device ID's position (earlier = more specific).
        public static int Score(DeviceInfo d, InfCandidate c)
        {
            int best = int.MaxValue;
            foreach (var f in c.Models)
                for (int k = 1; k < f.Length; k++)
                {
                    int i = IdIndex(d.HardwareIds, f[k]);
                    if (i >= 0) best = Math.Min(best, (k == 1 ? 0x0000 : 0x1000) + i);
                    int j = IdIndex(d.CompatibleIds, f[k]);
                    if (j >= 0) best = Math.Min(best, (k == 1 ? 0x2000 : 0x3000) + j);
                }
            return best;
        }

        // shortcut: a fixed list of vendor-less ID forms; extend it when a pack shows another.
        static bool IsGenericId(string id)
        {
            string u = id.ToUpperInvariant();
            return u.StartsWith("*") || u.StartsWith("HID_DEVICE") || u.Contains("\\CC_") || u.Contains("\\CLASS_");
        }

        // The device ID a Score refers to.
        static string MatchedId(DeviceInfo d, int score)
        {
            return (score >= 0x2000 ? d.CompatibleIds : d.HardwareIds)[score & 0xFFF];
        }

        static int IdIndex(string[] ids, string id)
        {
            for (int i = 0; i < ids.Length; i++)
                if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // Per device: the best candidate (score, then newer date, then higher version), and
        // whether to install it.
        public static List<DriverChoice> ChooseDrivers(IEnumerable<DeviceInfo> devices, IEnumerable<InfCandidate> candidates)
        {
            var list = candidates.ToList();
            var result = new List<DriverChoice>();
            foreach (var d in devices)
            {
                DriverChoice best = null;
                foreach (var c in list)
                {
                    int s = Score(d, c);
                    if (s == int.MaxValue) continue;
                    if (best == null || s < best.Score
                        || (s == best.Score && (c.Date > best.Inf.Date
                            || (c.Date == best.Inf.Date && c.Version > best.Inf.Version))))
                        best = new DriverChoice { Device = d, Inf = c, Score = s };
                }
                if (best == null) continue;
                best.Install = ShouldInstall(d, best, out best.Reason);
                best.Reason += string.Format(" [matched {0}; current {1}]", MatchedId(d, best.Score), d.MatchingId ?? "none");
                result.Add(best);
            }
            return result;
        }

        // Compare with the driver the device has now. Only the device side of the current
        // match is known (its hardware vs compatible ID list and position), since its INF
        // isn't parsed: a more specific match wins, then the newer date, then the version.
        // A working device is never offered a driver that matches only one of its compatible
        // IDs: those are generic (e.g. PCI\CC_0604, every PCI bridge) and Windows' inbox
        // drivers carry the date 2006-06-21, so "newer" would win for the wrong reason.
        static bool ShouldInstall(DeviceInfo d, DriverChoice ch, out string reason)
        {
            if (d.HasProblem) { reason = "device has a problem (code " + d.ErrorCode + ")"; return true; }
            if (d.MatchingId == null) { reason = "no driver installed"; return true; }
            int cand = ch.Score >= 0x2000 ? 0x1000 + (ch.Score & 0xFFF) : (ch.Score & 0xFFF);
            if (cand >= 0x1000) { reason = "generic match only (device compatible ID)"; return false; }
            int i = IdIndex(d.HardwareIds, d.MatchingId), j = IdIndex(d.CompatibleIds, d.MatchingId);
            int cur = i >= 0 ? i : j >= 0 ? 0x1000 + j : -1;
            if (cur >= 0 && cand != cur)
            {
                reason = cand < cur ? "more specific match than current driver" : "current driver matches more specifically";
                return cand < cur;
            }
            // A vendor-less ID (*PNP0A08, HID_DEVICE_UP:FF00_U:0001) is claimed by unrelated
            // vendors' INFs, and inbox drivers carry the date 2006-06-21, so "newer" proves nothing.
            if (IsGenericId(MatchedId(d, ch.Score)))
            { reason = "generic ID: current driver kept (only a more specific match replaces it)"; return false; }
            if (ch.Inf.Date != d.DriverDate)
            {
                reason = ch.Inf.Date > d.DriverDate ? "newer than current driver" : "current driver is newer";
                return ch.Inf.Date > d.DriverDate;
            }
            int v = ch.Inf.Version.CompareTo(d.DriverVersion ?? new Version(0, 0));
            reason = v > 0 ? "newer version than current driver" : v == 0 ? "same version installed" : "current driver is newer";
            return v > 0;
        }

        // Install every INF in a folder tree (the /all path): pnputil adds each package to
        // the driver store and installs it where it is the best match.
        public static int Install(string folder, out string output)
        {
            if (!Directory.Exists(folder))
                throw new DirectoryNotFoundException("folder not found: " + folder);
            return Run("pnputil.exe",
                string.Format("/add-driver \"{0}\\*.inf\" /subdirs /install", folder.TrimEnd('\\')),
                out output);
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
            var hits = new List<InfCandidate>();
            anyInf = false;
            if (Directory.Exists(path))
            {
                string root = Path.GetFullPath(path).TrimEnd('\\');
                foreach (var inf in Directory.EnumerateFiles(root, "*.inf", SearchOption.AllDirectories))
                {
                    if (!inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) continue; // *.inf also hits .info
                    anyInf = true;
                    var c = present.Match(inf.Substring(root.Length + 1).Replace('\\', '/'), File.ReadAllText(inf));
                    if (c != null) hits.Add(c);
                }
                return hits;
            }
            int image;
            string file = SplitImageIndex(path, out image);
            if (!File.Exists(file))
                throw new FileNotFoundException("path not found: " + path);
            string ext = Path.GetExtension(file).ToLowerInvariant();
            switch (ext)
            {
                case ".zip":
                    using (var za = ZipFile.OpenRead(path))
                        foreach (var e in za.Entries)
                        {
                            if (!e.FullName.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) continue;
                            anyInf = true;
                            string text;
                            using (var r = new StreamReader(e.Open())) text = r.ReadToEnd();
                            var c = present.Match(e.FullName.Replace('\\', '/'), text); // .NET Framework may write '\'
                            if (c != null) hits.Add(c);
                        }
                    return hits;
                case ".7z":
                case ".wim":
                    string sevenZip = Find7z();
                    if (sevenZip == null)
                        throw new NotSupportedException("listing a " + ext + " needs 7-Zip (7z.exe); install with /all instead");
                    return ListMatchingInfs7z(sevenZip, file, ImagePrefix(sevenZip, file, image), present, out anyInf);
                default:
                    throw new NotSupportedException("unsupported source type: " + ext);
            }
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

        // Extract just the .inf files (small), then match those under the image prefix.
        static List<InfCandidate> ListMatchingInfs7z(string sevenZip, string archive, string prefix,
                                                     HwidSet present, out bool anyInf)
        {
            string tmp = NewTempDir("drvinst_inf_");
            try
            {
                RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -r \"*.inf\" -y", archive, tmp));
                string root = Path.Combine(tmp, prefix);
                if (!Directory.Exists(root)) { anyInf = false; return new List<InfCandidate>(); }
                return ListMatchingInfs(root, present, out anyInf);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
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
                               .Select(p => string.Format("-ir!\"{0}\\*\"", p));
            RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y {2}", archive, dest, string.Join(" ", includes)));
        }

        static string NewTempDir(string prefix)
        {
            string d = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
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
            return null;
        }

        static int Run(string exe, string args, out string output)
        {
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
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync(); // read both at once: a full stderr pipe would block
                output = p.StandardOutput.ReadToEnd() + err.Result;
                p.WaitForExit();
                return p.ExitCode;
            }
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

            // Candidates: A = less specific hardware ID (2020, 1.0), B = most specific
            // hardware ID but older (2019), C = same as A but newer (2021, 2.0), G = generic
            // class code only (2024).
            Func<string, string, string, InfCandidate> cand = (name, id, driverVer) =>
                present.Match(name, TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, " + id, "[Version]", "DriverVer=" + driverVer));
            var A = cand("A", Id, "01/01/2020,1.0");
            var B = cand("B", Id + "&SUBSYS_1", "01/01/2019,1.0");
            var C = cand("C", Id, "01/01/2021,2.0");
            var G = cand("G", "PCI\\CC_0604", "01/01/2024,9.0");
            Func<DeviceInfo, InfCandidate[], DriverChoice> pick = (d, cs) => ChooseDrivers(new[] { d }, cs).Single();
            // A root bridge whose hardware IDs are generic: newer must not win, more specific must.
            Func<string, DeviceInfo> bridge = m => {
                var d = TestDevice(m, "6-21-2006", "10.0"); d.HardwareIds = new[] { "ACPI\\PNP0A08", "*PNP0A08" }; return d; };
            var bridgeIds = HwidSet.FromDevices(new List<DeviceInfo> { bridge(null) }, os);
            var P = bridgeIds.Match("P", TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, *PNP0A08", "[Version]", "DriverVer=01/01/2012,1.0"));
            var Q = bridgeIds.Match("Q", TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, ACPI\\PNP0A08", "[Version]", "DriverVer=01/01/2025,1.0"));
            var picks = new[]
            {
                Tuple.Create("newer wins at the same score", pick(TestDevice(null, null, null), new[] { A, C }), C, true),
                Tuple.Create("more specific beats newer", pick(TestDevice(null, null, null), new[] { A, B, C }), B, true),
                Tuple.Create("newer than current driver", pick(TestDevice(Id, "6-1-2020", "1.5"), new[] { C }), C, true),
                Tuple.Create("older than current driver", pick(TestDevice(Id, "6-1-2020", "1.5"), new[] { A }), A, false),
                Tuple.Create("same version installed", pick(TestDevice(Id, "1-1-2020", "1.0"), new[] { A }), A, false),
                Tuple.Create("more specific than current, though older", pick(TestDevice(Id, "6-1-2020", "1.5"), new[] { B }), B, true),
                Tuple.Create("newer on the same generic ID", pick(bridge("*PNP0A08"), new[] { P }), P, false),
                Tuple.Create("more specific than a generic ID", pick(bridge("*PNP0A08"), new[] { Q }), Q, true),
                Tuple.Create("generic match on a working device", pick(TestDevice("PCI\\CC_0604", "6-21-2006", "10.0"), new[] { G }), G, false),
                Tuple.Create("generic match on a device without driver", pick(TestDevice(null, null, null, 28), new[] { G }), G, true),
            };
            foreach (var p in picks)
                if (p.Item2.Inf != p.Item3 || p.Item2.Install != p.Item4)
                {
                    msg = string.Format("selftest FAIL: choice case '{0}' got {1} install={2} ({3})",
                                        p.Item1, p.Item2.Inf.Path, p.Item2.Install, p.Item2.Reason);
                    return false;
                }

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
            try
            {
                Directory.CreateDirectory(Path.Combine(src, "good"));
                Directory.CreateDirectory(Path.Combine(src, "other"));
                File.WriteAllText(Path.Combine(src, "good", "g.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, " + Id));
                File.WriteAllText(Path.Combine(src, "other", "o.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB"));
                ZipFile.CreateFromDirectory(src, zip);
                bool anyInf;
                foreach (var source in new[] { src, zip })
                {
                    var hits = ListMatchingInfs(source, present, out anyInf);
                    if (!anyInf || hits.Count != 1 || hits[0].Path != "good/g.inf")
                    { msg = "selftest FAIL: preview listed [" + string.Join(", ", hits) + "] for " + source; return false; }
                }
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
                }
                msg = "selftest OK: matcher + one driver per device + wim:N parse + preview (folder, zip) + zip selective extract" + wimNote;
                return true;
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }
    }
}
