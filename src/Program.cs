using System;
using System.Linq;

namespace DrvInstaller
{
    static class Program
    {
        static int Main(string[] args)
        {
            Func<string, bool> isIndexOpt = x => x.StartsWith("/index:", StringComparison.OrdinalIgnoreCase);
            DriverService.IndexDirs.AddRange(args.Where(isIndexOpt).Select(x => x.Substring(7)));
            args = args.Where(x => !isIndexOpt(x)).ToArray();
            // selftest runs on defaults, whatever drvinst.ini says.
            if (args.Length == 0 || !args[0].Equals("selftest", StringComparison.OrdinalIgnoreCase))
                DriverService.LoadSettings(DriverService.SettingsFile);
            // No arguments with AutoInstall=1 in the ini: install from its Source, as "drvinst install <Source>".
            if (args.Length == 0 && DriverService.AutoInstall && DriverService.LastSource.Length > 0)
                args = new[] { "install", DriverService.LastSource };
            if (args.Length == 0) { Usage(); return 1; }
            try
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "index":    return CmdIndex(args.Skip(1).ToArray());
                    case "scan":     return CmdScan(args.Skip(1).ToArray());
                    case "collect":  return CmdCollect(args.Skip(1).ToArray());
                    case "list":     return CmdList(args.Skip(1).ToArray());
                    case "inventory": return CmdInventory(args.Skip(1).ToArray());
                    case "mergepacks": return CmdMergePacks(args.Skip(1).ToArray());
                    case "install":  return CmdInstall(args.Skip(1).ToArray());
                    case "selftest": { string m; bool ok = DriverService.SelfTest(out m); string bad = ok ? DriverService.TestBase() : null; Console.WriteLine(bad != null ? "selftest FAIL: SDIO base: " + bad : m + (ok ? " + SDIO base" : "")); return ok && bad == null ? 0 : 1; }
                    default:         Usage(); return 1;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: " + ex.Message);
                return 2;
            }
        }

        static void Usage()
        {
            Console.WriteLine("drvinst (PackLoom) - basic driver installer");
            Console.WriteLine("Copyright (C) 2026 Zerojinny. Free software under the GNU GPL 3 or later, without any warranty.");
            Console.WriteLine("  drvinst scan [/problem]     list PnP devices + hardware IDs");
            Console.WriteLine("  drvinst collect [<file|folder>]   save this PC's devices with an oem*.inf driver or none");
            Console.WriteLine("      (default <COMPUTERNAME>.drvlist here); the driver pack window (driverpack_creator.exe, PC menu) picks their drivers");
            Console.WriteLine("  drvinst list <folder|.zip|.7z|.wim[:N]>   show the driver chosen for each device (no install)");
            Console.WriteLine("  drvinst inventory <folder|.zip|.7z|.wim[:N]> [/csv <file>]   list every driver in the source, grouped by class");
            Console.WriteLine("  drvinst mergepacks <out.7z|.zip|.wim> <pack|folder> <pack|folder>...   merge driver packs or folders: same driver folders once, clashing ones as <folder>~2");
            Console.WriteLine("  drvinst install [/all] [/reboot:N] <folder|.zip|.7z|.wim[:N]>   install matching drivers (admin)");
            Console.WriteLine("      /reboot:N = restart Windows N seconds after a driver was installed (shutdown /a cancels)");
            Console.WriteLine("      default: the best INF per device, only if better than its current driver");
            Console.WriteLine("      /all = add every INF in the source (whole archive) and let Windows pick");
            Console.WriteLine("      .wim:N = use WIM image N (default 1); 7-Zip is built in (an installed one is used first)");
            Console.WriteLine("  a folder also takes every .zip/.7z/.wim inside it (subfolders too, WIM image 1)");
            Console.WriteLine("  drvinst index <folder|.zip|.7z|.wim> [<outdir>]   save an INF index per pack (default <source>\\indexes)");
            Console.WriteLine("      only missing or outdated indexes are rebuilt; SDIO's indexes\\*.bin are reused");
            Console.WriteLine("  /index:<dir> (list/install) = also look for indexes there; indexes\\ beside or above a pack is found anyway");
            Console.WriteLine("  drvinst.ini (or drvsetup.ini) beside the exe (driverpack_creator.exe keeps its own driverpack_creator.ini): SdioIndex=Auto|Same|Folder|Off, SdioIndexFolder=<dir>");
            Console.WriteLine("      ExtractFolder=<dir> where packs are extracted to install (default C:\\drivers), DeleteExtracted=0|1");
            Console.WriteLine("      AutoInstall=1 + Source=<folder|pack>: drvinst with no arguments installs from Source");
            Console.WriteLine("      AutoInstallDelay=N (drvsetup.exe, default 10): seconds to cancel its automatic install before it starts; 0 = at once");
            Console.WriteLine("      RebootAfter=N: as /reboot:N for every install (-1 = never)");
            Console.WriteLine("      RebootSilent=1 (drvsetup.exe /rebootsilent): drvsetup.exe closes without its OK/Cancel box once a restart is scheduled");
            Console.WriteLine("  drvsetup.exe /auto [/reboot:N] <folder|pack>: install without questions, then always close (done or failed); log in logs\\ beside the exe, else %TEMP%");
            Console.WriteLine("      where SDIO's indexes\\<pack>.bin is looked for: Auto = pack folder, then its parent; Same = pack folder only");
        }

        static int CmdIndex(string[] a)
        {
            if (a.Length == 0) { Console.WriteLine("usage: drvinst index <folder|.zip|.7z|.wim> [<outdir>]"); return 1; }
            string src = a[0].TrimEnd('\\');
            string outDir = a.Length > 1 ? a[1]
                : System.IO.Path.Combine(System.IO.Directory.Exists(src) ? src : System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(src)), "indexes");
            return DriverService.BuildIndexes(src, outDir, Console.WriteLine) == 0 ? 0 : 1;
        }

        static int CmdScan(string[] a)
        {
            bool onlyProblem = a.Any(x => x.Equals("/problem", StringComparison.OrdinalIgnoreCase));
            var devs = DriverService.Scan();
            int shown = 0;
            foreach (var d in devs)
            {
                if (onlyProblem && !d.HasProblem) continue;
                shown++;
                string flag = d.HasProblem ? string.Format(" [PROBLEM cm={0}]", d.ErrorCode) : "";
                Console.WriteLine(d.Name + flag);
                Console.WriteLine("    " + (d.HardwareIds.Length > 0 ? d.HardwareIds[0] : d.DeviceId));
            }
            Console.WriteLine(string.Format("--- shown {0}{1}; total scanned {2} ---",
                shown, onlyProblem ? " (problems only)" : "", devs.Count));
            return 0;
        }

        static int CmdCollect(string[] a)
        {
            string target = a.FirstOrDefault() ?? ".";
            if (System.IO.Directory.Exists(target)) target = System.IO.Path.Combine(target, Environment.MachineName + DriverService.DeviceListExt);
            var pc = DriverService.CollectDevices();
            DriverService.SaveDeviceList(target, pc);
            Console.WriteLine(string.Format("{0}: {1}, devices with an oem*.inf driver or none: {2} -> {3}", pc.Computer, pc.Os, pc.Devices.Count,
                                            System.IO.Path.GetFullPath(target)));
            return 0;
        }

        static int CmdList(string[] a)
        {
            string src = a.FirstOrDefault(x => !x.StartsWith("/"));
            if (src == null) { Console.WriteLine("usage: drvinst list <folder|.zip|.7z|.wim[:N]>"); return 1; }
            bool anyInf;
            var present = DriverService.PresentHardwareIds();
            var errors = new System.Collections.Generic.List<string>();
            var hits = DriverService.ListMatchingInfs(src, present, out anyInf, errors);
            foreach (var e in errors) Console.WriteLine("skipped: " + e);
            var choices = DriverService.ChooseDrivers(present.Devices, hits);
            // "+" = would be installed, "-" = best in the source but not better than the current driver.
            foreach (var c in choices.OrderBy(c => !c.Install).ThenBy(c => c.Inf.Path))
                Console.WriteLine(string.Format("{0} {1}\r\n      for {2}: {3}",
                    c.Install ? "+" : "-", c.Inf, c.Device.Name.Trim(), c.Reason));
            int install = choices.Where(c => c.Install).Select(c => c.Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            Console.WriteLine(string.Format(
                "--- install {0} INF(s) for {1} device(s); {2} device(s) keep their driver; {3} matching INF(s) in source; target {4}{5} ---",
                install, choices.Count(c => c.Install), choices.Count(c => !c.Install), hits.Count, present.Os,
                anyInf ? "" : "; no .inf in source"));
            return 0;
        }

        static int CmdInstall(string[] a)
        {
            bool auto = false;
            int rebootAfter = DriverService.RebootAfter;
            a = DriverService.TakeAutoArgs(a, ref auto, ref rebootAfter);
            bool all = a.Any(x => x.Equals("/all", StringComparison.OrdinalIgnoreCase));
            string src = a.FirstOrDefault(x => !x.StartsWith("/"));
            if (src == null) { Console.WriteLine("usage: drvinst install [/all] <folder|.zip|.7z|.wim[:N]>"); return 1; }
            if (!DriverService.IsAdmin())
            {
                Console.WriteLine("ERROR: driver install requires Administrator. Re-run elevated.");
                return 2;
            }
            Console.WriteLine("Installing matching drivers from: " + src + (all ? " (/all)" : ""));
            string output;
            DriverService.InstalledInfs = 0;
            int rc = DriverService.InstallFrom(src, all, out output);
            Console.WriteLine(output);
            Console.WriteLine("--- exit code " + rc + " ---");
            if (rebootAfter >= 0 && DriverService.InstalledInfs > 0)
            {
                string o;
                int r = DriverService.Reboot(rebootAfter, out o);
                Console.WriteLine(r == 0 ? string.Format("--- restarting in {0} s (shutdown /a cancels) ---", rebootAfter) : "reboot failed: " + o.Trim());
            }
            return rc;
        }

        static int CmdMergePacks(string[] a)
        {
            if (a.Length < 3) { Console.WriteLine("usage: drvinst mergepacks <out.7z|.zip|.wim> <pack> <pack>..."); return 1; }
            DriverService.MergePacks(a.Skip(1).ToList(), a[0], Console.WriteLine);
            return 0;
        }

        // Plain inventory of a source: every INF, grouped by device class. No hardware match, no install.
        static int CmdInventory(string[] a)
        {
            string src = a.FirstOrDefault(x => !x.StartsWith("/"));
            if (src == null) { Console.WriteLine("usage: drvinst inventory <folder|.zip|.7z|.wim[:N]> [/csv <file>]"); return 1; }
            string csv = null;
            int ci = Array.FindIndex(a, x => x.Equals("/csv", StringComparison.OrdinalIgnoreCase));
            if (ci >= 0 && ci + 1 < a.Length) csv = a[ci + 1];

            var errors = new System.Collections.Generic.List<string>();
            var sums = DriverService.ListRecords(src, errors).Select(DriverService.Summarize).ToList();
            foreach (var e in errors) Console.WriteLine("skipped: " + e);

            foreach (var g in sums.GroupBy(s => s.Class, StringComparer.OrdinalIgnoreCase)
                                  .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine();
                Console.WriteLine(string.Format("[{0}] ({1})", g.Key, g.Count()));
                foreach (var s in g.OrderBy(s => s.Device, StringComparer.OrdinalIgnoreCase))
                    Console.WriteLine(string.Format("  {0}  |  {1} {2}  |  {3} / {4}  |  {5}",
                        s.Device, s.Provider, s.DriverVer,
                        string.Join(",", s.Os), string.Join(",", s.Arch), s.Record.Path));
            }
            Console.WriteLine(string.Format("\r\n--- {0} INF(s) in {1} class(es); target source {2} ---",
                sums.Count, sums.Select(s => s.Class).Distinct(StringComparer.OrdinalIgnoreCase).Count(), src));

            if (csv != null)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("Device,Class,Provider,DriverVer,OS,Arch,Inf\r\n");
                foreach (var s in sums)
                    sb.Append(string.Join(",", new[] {
                        Csv(s.Device), Csv(s.Class), Csv(s.Provider), Csv(s.DriverVer),
                        Csv(string.Join(";", s.Os)), Csv(string.Join(";", s.Arch)), Csv(s.Record.Path) })).Append("\r\n");
                System.IO.File.WriteAllText(csv, sb.ToString(), new System.Text.UTF8Encoding(true));
                Console.WriteLine("csv -> " + System.IO.Path.GetFullPath(csv));
            }
            return 0;
        }

        static string Csv(string s)
        {
            s = s ?? "";
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0) s = "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
