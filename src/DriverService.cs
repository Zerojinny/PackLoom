using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Security.Principal;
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
            if (!File.Exists(path))
                throw new FileNotFoundException("path not found: " + path);

            string temp = Path.Combine(Path.GetTempPath(), "drvinst_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                ExtractForInstall(path, temp, all);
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

        // Extract only what's needed to install. all=true, .wim, or .7z without 7z.exe
        // fall back to full extraction (pnputil still filters at install).
        static void ExtractForInstall(string archive, string dest, bool all)
        {
            if (all) { Extract(archive, dest); return; }
            switch (Path.GetExtension(archive).ToLowerInvariant())
            {
                case ".zip":
                    ExtractZipMatching(archive, dest, PresentHardwareIds());
                    break;
                case ".7z":
                    if (Find7z() != null) Extract7zMatching(archive, dest, PresentHardwareIds());
                    else Extract(archive, dest); // tar.exe can't filter cheaply -> full
                    break;
                default: // .wim (selective needs a mount) and anything else -> full
                    Extract(archive, dest);
                    break;
            }
        }

        // Read each .inf entry in the zip, keep the directories whose INF matches this
        // PC, then extract only entries under those directories. No external tools.
        static void ExtractZipMatching(string archive, string dest, HwidSet present)
        {
            using (var za = ZipFile.OpenRead(archive))
            {
                var keepDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool anyInf = false, rootMatched = false;
                foreach (var e in za.Entries)
                {
                    if (!e.FullName.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) continue;
                    anyInf = true;
                    string text;
                    using (var r = new StreamReader(e.Open())) text = r.ReadToEnd();
                    if (!present.InfMatches(text)) continue;
                    string dir = ZipDir(e.FullName.Replace('\\', '/'));
                    if (dir.Length == 0) rootMatched = true; else keepDirs.Add(dir);
                }
                if (!anyInf) { ExtractAllEntries(za, dest, _ => true); return; }
                if (rootMatched) { ExtractAllEntries(za, dest, _ => true); return; }
                if (keepDirs.Count == 0) return; // nothing matches -> install nothing
                ExtractAllEntries(za, dest,
                    name => keepDirs.Any(d => name.StartsWith(d, StringComparison.OrdinalIgnoreCase)));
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

        // 7z can't stream single entries from here, so: extract just the .inf files,
        // find the matching driver folders, then extract only those folders.
        static void Extract7zMatching(string archive, string dest, HwidSet present)
        {
            string sevenZip = Find7z();
            string infTmp = Path.Combine(dest, "__inf__");
            Directory.CreateDirectory(infTmp);
            RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -r \"*.inf\" -y", archive, infTmp));

            var keepDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool anyInf = false, rootMatched = false;
            foreach (var inf in Directory.GetFiles(infTmp, "*.inf", SearchOption.AllDirectories))
            {
                anyInf = true;
                if (!present.InfMatches(File.ReadAllText(inf))) continue;
                string dir = Path.GetDirectoryName(inf.Substring(infTmp.Length).TrimStart('\\'));
                if (string.IsNullOrEmpty(dir)) rootMatched = true; else keepDirs.Add(dir);
            }
            Directory.Delete(infTmp, true);

            if (!anyInf || rootMatched) { Extract(archive, dest); return; }
            if (keepDirs.Count == 0) return; // nothing matches -> install nothing

            var includes = string.Join(" ", keepDirs.Select(d => string.Format("-ir!\"{0}\\*\"", d)));
            RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y {2}", archive, dest, includes));
        }

        // Directory part of a zip entry path (forward slashes), "" for a root entry.
        static string ZipDir(string full)
        {
            int i = full.LastIndexOf('/');
            return i < 0 ? "" : full.Substring(0, i + 1);
        }

        // Extract an archive into dest (which must exist and be empty). Dispatches by
        // extension. Public so the GUI can reuse it.
        public static void Extract(string archive, string dest)
        {
            switch (Path.GetExtension(archive).ToLowerInvariant())
            {
                case ".zip":
                    ZipFile.ExtractToDirectory(archive, dest);
                    break;
                case ".wim":
                    // shortcut: applies image index 1 only; upgrade when a pack ships multiple indexes.
                    RunOrThrow("dism.exe", string.Format(
                        "/apply-image /imagefile:\"{0}\" /index:1 /applydir:\"{1}\"", archive, dest));
                    break;
                case ".7z":
                    Extract7z(archive, dest);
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
            using (var p = Process.Start(psi))
            {
                output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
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
                Directory.CreateDirectory(dest);
                ExtractZipMatching(zip, dest, present);
                bool ok = File.Exists(Path.Combine(dest, "good", "g.inf"))
                       && !Directory.Exists(Path.Combine(dest, "other"));
                msg = ok ? "selftest OK: matcher + zip selective extract"
                         : "selftest FAIL: wrong folders extracted";
                return ok;
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }
    }
}
