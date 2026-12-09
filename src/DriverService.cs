using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Security.Principal;

namespace DrvInstaller
{
    // One present PnP device.
    public class DeviceInfo
    {
        public string Name;
        public string DeviceId;
        public string[] HardwareIds;
        public uint ErrorCode;   // Win32_PnPEntity.ConfigManagerErrorCode; 0=ok, 28=no driver
        public bool HasProblem { get { return ErrorCode != 0; } }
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
                "SELECT Name, DeviceID, HardwareID, ConfigManagerErrorCode FROM Win32_PnPEntity"))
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
                        ErrorCode = err == null ? 0u : Convert.ToUInt32(err)
                    });
                }
            }
            return list;
        }

        // Install from a folder OR an archive (.zip/.7z/.wim). Archives are extracted
        // to a temp folder, installed, then the temp folder is removed. Returns the
        // pnputil exit code. This is the entry point for both CLI and the future GUI.
        public static int InstallFrom(string path, out string output)
        {
            if (Directory.Exists(path))
                return Install(path, out output);
            if (!File.Exists(path))
                throw new FileNotFoundException("path not found: " + path);

            string temp = Path.Combine(Path.GetTempPath(), "drvinst_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                Extract(path, temp);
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

        // Extract an archive into dest (which must exist and be empty). Dispatches by
        // extension. Public so the GUI can reuse it.
        public static void Extract(string archive, string dest)
        {
            switch (Path.GetExtension(archive).ToLowerInvariant())
            {
                case ".zip":
                    System.IO.Compression.ZipFile.ExtractToDirectory(archive, dest);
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

        // Self-check with no admin/hardware: zip a dummy .inf, extract via Extract(),
        // assert the file lands. Covers the archive dispatch + temp handling.
        public static bool SelfTest(out string msg)
        {
            string root = Path.Combine(Path.GetTempPath(), "drvinst_selftest_" + Guid.NewGuid().ToString("N"));
            string src = Path.Combine(root, "src"), dest = Path.Combine(root, "out");
            string zip = Path.Combine(root, "pack.zip");
            try
            {
                Directory.CreateDirectory(src);
                File.WriteAllText(Path.Combine(src, "driver.inf"), "; dummy");
                System.IO.Compression.ZipFile.CreateFromDirectory(src, zip);
                Directory.CreateDirectory(dest);
                Extract(zip, dest);
                bool ok = File.Exists(Path.Combine(dest, "driver.inf"));
                msg = ok ? "selftest OK: zip extract lands files" : "selftest FAIL: extracted file missing";
                return ok;
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }
    }
}
