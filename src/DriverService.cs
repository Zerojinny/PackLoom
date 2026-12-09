using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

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

    // The set of hardware/compatible IDs present on this PC, used to decide which
    // INFs in an archive are worth extracting. pnputil still does the authoritative
    // match at install time, so this only gates extraction (over-including is safe).
    public sealed class HwidSet
    {
        // INF model-section lines list hardware/compatible IDs like PCI\VEN_10DE&DEV_1C82.
        static readonly Regex InfId =
            new Regex(@"[A-Za-z0-9]{2,8}\\[A-Za-z0-9&_.\-]{3,}", RegexOptions.Compiled);

        readonly HashSet<string> _ids;
        HwidSet(HashSet<string> ids) { _ids = ids; }

        public static HwidSet FromIds(IEnumerable<string> ids)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
                if (!string.IsNullOrEmpty(id)) set.Add(id);
            return new HwidSet(set);
        }

        // True if any ID the INF text lists is present on this PC. A device enumerates
        // its less-specific IDs too, so an exact (case-insensitive) match covers the
        // same cases Windows' own match does. Coarse by design: it only picks what to
        // extract. shortcut: misses non-backslash IDs (e.g. *PNP0C0A); use /all to force.
        public bool InfMatches(string infText)
        {
            foreach (Match m in InfId.Matches(infText))
                if (_ids.Contains(m.Value)) return true;
            return false;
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

        // Self-check with no admin/hardware: (1) HWID matcher picks the right INF,
        // (2) zip selective extraction keeps the matching folder and drops the rest.
        public static bool SelfTest(out string msg)
        {
            var present = HwidSet.FromIds(new[] { "PCI\\VEN_1234&DEV_5678" });
            if (!present.InfMatches("[Models]\n%d%=Sec, PCI\\VEN_1234&DEV_5678\n"))
            { msg = "selftest FAIL: matcher missed a present ID"; return false; }
            if (present.InfMatches("[Models]\n%d%=Sec, PCI\\VEN_AAAA&DEV_BBBB\n"))
            { msg = "selftest FAIL: matcher matched an absent ID"; return false; }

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
                File.WriteAllText(Path.Combine(src, "good", "g.inf"), "x=PCI\\VEN_1234&DEV_5678");
                File.WriteAllText(Path.Combine(src, "other", "o.inf"), "x=PCI\\VEN_AAAA&DEV_BBBB");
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
