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
        HwidSet(HashSet<string> ids, TargetOs os) { _ids = ids; Os = os; }

        public static HwidSet FromIds(IEnumerable<string> ids)
        {
            return FromIds(ids, TargetOs.Current());
        }

        public static HwidSet FromIds(IEnumerable<string> ids, TargetOs os)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
                if (!string.IsNullOrEmpty(id)) set.Add(id);
            return new HwidSet(set, os);
        }

        // True if a models section that applies to this OS lists an ID present on this PC.
        // Like Windows: each [Manufacturer] entry uses only its best decoration for this
        // OS (NTx86 and too-new sections are skipped), and IDs are fields 2+ of the model
        // lines. A device enumerates its less-specific IDs too, so exact matching covers
        // Windows' own match.
        public bool InfMatches(string infText)
        {
            var sections = Inf.ReadSections(infText);
            List<string> manufacturers;
            if (!sections.TryGetValue("Manufacturer", out manufacturers)) return false;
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
                    for (int i = 1; i < ids.Length; i++)
                        if (_ids.Contains(ids[i])) return true;
                }
            }
            return false;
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
            return list;
        }

        public static HwidSet PresentHardwareIds()
        {
            return HwidSet.FromIds(Scan().SelectMany(d => d.HardwareIds.Concat(d.CompatibleIds)));
        }

        // Install from a folder OR an archive (.zip/.7z/.wim). A folder goes straight to
        // pnputil. An archive is extracted to a temp folder, installed, then removed; by
        // default only the drivers matching this PC's hardware are extracted (all=true
        // extracts everything and lets pnputil filter). Returns the pnputil exit code.
        public static int InstallFrom(string path, bool all, out string output)
        {
            if (Directory.Exists(path))
                return Install(path, out output);
            if (!SourceExists(path))
                throw new FileNotFoundException("path not found: " + path);

            string temp = NewTempDir("drvinst_");
            try
            {
                ExtractForInstall(path, temp, all);
                if (!Directory.EnumerateFiles(temp, "*.inf", SearchOption.AllDirectories).Any())
                {
                    output = all ? "No .inf found in this source."
                                 : "No driver in this source matches this PC's hardware (try /all).";
                    return 0;
                }
                return Install(temp, out output);
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { /* temp cleanup is best-effort */ }
            }
        }

        // Install drivers from a folder tree. pnputil installs only those matching
        // present hardware, so a plain folder costs little. Returns pnputil exit code.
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

        // Extract only what's needed to install. all=true, or .7z/.wim without 7z.exe,
        // fall back to full extraction (pnputil still filters at install).
        static void ExtractForInstall(string archive, string dest, bool all)
        {
            int image;
            string file = SplitImageIndex(archive, out image);
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (all) { Extract(archive, dest); return; }
            if (ext == ".zip") { ExtractZipMatching(file, dest, PresentHardwareIds()); return; }
            if ((ext == ".7z" || ext == ".wim") && Find7z() != null)
            { Extract7zMatching(file, image, dest, PresentHardwareIds()); return; }
            Extract(archive, dest); // no 7z.exe: tar.exe/dism can't filter cheaply -> full
        }

        // INFs in a source (folder, .zip, or .7z/.wim with 7z.exe) that match this PC, as
        // paths relative to the source (or WIM image) root with '/' separators. anyInf
        // tells "no INF at all" (e.g. nested archives) apart from "none match".
        public static List<string> ListMatchingInfs(string path, HwidSet present, out bool anyInf)
        {
            var hits = new List<string>();
            anyInf = false;
            if (Directory.Exists(path))
            {
                string root = Path.GetFullPath(path).TrimEnd('\\');
                foreach (var inf in Directory.EnumerateFiles(root, "*.inf", SearchOption.AllDirectories))
                {
                    if (!inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) continue; // *.inf also hits .info
                    anyInf = true;
                    if (present.InfMatches(File.ReadAllText(inf)))
                        hits.Add(inf.Substring(root.Length + 1).Replace('\\', '/'));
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
                            if (present.InfMatches(text))
                                hits.Add(e.FullName.Replace('\\', '/')); // .NET Framework may write '\'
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
        static List<string> ListMatchingInfs7z(string sevenZip, string archive, string prefix,
                                               HwidSet present, out bool anyInf)
        {
            string tmp = NewTempDir("drvinst_inf_");
            try
            {
                RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -r \"*.inf\" -y", archive, tmp));
                string root = Path.Combine(tmp, prefix);
                if (!Directory.Exists(root)) { anyInf = false; return new List<string>(); }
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

        // Keep the directories whose INF matches this PC, then extract only entries
        // under those directories. No external tools.
        static void ExtractZipMatching(string archive, string dest, HwidSet present)
        {
            bool anyInf;
            var dirs = MatchDirs(ListMatchingInfs(archive, present, out anyInf));
            using (var za = ZipFile.OpenRead(archive))
            {
                if (!anyInf || dirs.Contains("")) { ExtractAllEntries(za, dest, _ => true); return; }
                if (dirs.Count == 0) return; // nothing matches -> install nothing
                ExtractAllEntries(za, dest,
                    name => dirs.Any(d => name.StartsWith(d, StringComparison.OrdinalIgnoreCase)));
            }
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

        // .7z / .wim via 7z.exe: extract just the .inf files, find the matching driver
        // folders, then extract only those folders (of the chosen WIM image).
        static void Extract7zMatching(string archive, int image, string dest, HwidSet present)
        {
            string sevenZip = Find7z();
            string prefix = ImagePrefix(sevenZip, archive, image);
            bool anyInf;
            var dirs = MatchDirs(ListMatchingInfs7z(sevenZip, archive, prefix, present, out anyInf));
            if (anyInf && dirs.Count == 0) return; // nothing matches -> install nothing
            if (!anyInf || dirs.Contains("")) dirs = new HashSet<string> { "" }; // whole archive/image
            Extract7zDirs(sevenZip, archive, prefix, dirs, dest);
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

        // Self-check with no admin/hardware: (1) HWID matcher and INF decorations,
        // (2) zip/wim selective extraction keeps the matching folder and drops the rest.
        public static bool SelfTest(out string msg)
        {
            const string Id = "PCI\\VEN_1234&DEV_5678";
            var os = new TargetOs("amd64", 10, 0, 19045, 1);   // fixed, so the result doesn't depend on this PC
            var present = HwidSet.FromIds(new[] { Id, "*PNP0C0A" }, os);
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
                    if (!anyInf || hits.Count != 1 || hits[0] != "good/g.inf")
                    { msg = "selftest FAIL: preview listed [" + string.Join(", ", hits) + "] for " + source; return false; }
                }
                Directory.CreateDirectory(dest);
                ExtractZipMatching(zip, dest, present);
                if (!File.Exists(Path.Combine(dest, "good", "g.inf")) || Directory.Exists(Path.Combine(dest, "other")))
                { msg = "selftest FAIL: zip selective extract took wrong folders"; return false; }

                // Same check for a WIM through 7-Zip, when it is installed.
                string sevenZip = Find7z(), wimNote = " (7-Zip not found: wim skipped)";
                if (sevenZip != null)
                {
                    string wim = Path.Combine(root, "pack.wim"), wdest = Path.Combine(root, "wout");
                    RunOrThrow(sevenZip, string.Format("a -twim \"{0}\" \"{1}\\*\"", wim, src));
                    Directory.CreateDirectory(wdest);
                    Extract7zMatching(wim, 1, wdest, present);
                    if (!File.Exists(Path.Combine(wdest, "good", "g.inf")) || Directory.Exists(Path.Combine(wdest, "other")))
                    { msg = "selftest FAIL: wim selective extract took wrong folders"; return false; }
                    wimNote = " + wim selective extract";
                }
                msg = "selftest OK: matcher + wim:N parse + preview (folder, zip) + zip selective extract" + wimNote;
                return true;
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }
    }
}
