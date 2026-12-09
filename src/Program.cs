using System;
using System.Linq;

namespace DrvInstaller
{
    static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length == 0) { Usage(); return 1; }
            switch (args[0].ToLowerInvariant())
            {
                case "scan":     return CmdScan(args.Skip(1).ToArray());
                case "install":  return CmdInstall(args.Skip(1).ToArray());
                case "selftest": { string m; bool ok = DriverService.SelfTest(out m); Console.WriteLine(m); return ok ? 0 : 1; }
                default:         Usage(); return 1;
            }
        }

        static void Usage()
        {
            Console.WriteLine("drvinst - basic driver installer");
            Console.WriteLine("  drvinst scan [/problem]     list PnP devices + hardware IDs");
            Console.WriteLine("  drvinst install <folder|.zip|.7z|.wim>   install matching drivers (admin)");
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

        static int CmdInstall(string[] a)
        {
            if (a.Length < 1) { Console.WriteLine("usage: drvinst install <folder|.zip|.7z|.wim>"); return 1; }
            if (!DriverService.IsAdmin())
            {
                Console.WriteLine("ERROR: driver install requires Administrator. Re-run elevated.");
                return 2;
            }
            string src = a[0];
            Console.WriteLine("Installing matching drivers from: " + src);
            string output;
            int rc = DriverService.InstallFrom(src, out output);
            Console.WriteLine(output);
            Console.WriteLine("--- pnputil exit code " + rc + " ---");
            return rc;
        }
    }
}
