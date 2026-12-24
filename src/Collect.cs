using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace DrvInstaller
{
    // drvcollect: list this PC's devices with a third-party driver or none and upload the list
    // (no driver files). Made to be pushed to many lab PCs and run unattended. One file per
    // computer (replaced on each run): PCs of one model differ in drivers and software, so a
    // list per model would lose what the others have; the builder merges them (PickForPcs).
    static class CollectProgram
    {
        static int Main(string[] args)
        {
            if (args.Any(a => a == "/?" || a == "-h" || a == "--help")) { Usage(); return 0; }
            var cfg = ReadConfig(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drvcollect.ini"));
            string target = args.FirstOrDefault(a => !a.StartsWith("/")) ?? Get(cfg, "Target");
            string user = Opt(args, "/user:") ?? Get(cfg, "User"), password = Opt(args, "/password:") ?? Get(cfg, "Password");
            if (string.IsNullOrEmpty(target)) { Usage(); return 1; }
            try
            {
                var pc = DriverService.CollectDevices();
                string name = pc.Computer + DriverService.DeviceListExt;
                string local = Path.Combine(Path.GetTempPath(), "drvcollect_" + Guid.NewGuid().ToString("N") + DriverService.DeviceListExt);
                DriverService.SaveDeviceList(local, pc);
                try
                {
                    string result = Retry(() => target.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
                        ? UploadFtp(local, target, name, user, password)
                        : CopyToFolder(local, target, name));
                    Console.WriteLine(string.Format("{0}: {1}, model {2}, devices {3}, {4} {5}", pc.Computer, pc.Os, pc.Profile, pc.Devices.Count, name, result));
                    return 0;
                }
                finally { try { File.Delete(local); } catch { } }
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: " + ex.Message);
                return 2;
            }
        }

        static void Usage()
        {
            Console.WriteLine("drvcollect - save this PC's device list (devices with an oem*.inf driver or none) for driverpack_creator");
            Console.WriteLine("Copyright (C) 2026 Zerojinny. Free software under the GNU GPL 3 or later, without any warranty.");
            Console.WriteLine("  drvcollect <ftp://host/dir/ | folder | \\\\server\\share\\dir> [/user:<u>] [/password:<p>]");
            Console.WriteLine("  or drvcollect.ini beside the exe: Target=..., User=..., Password=...");
            Console.WriteLine("  file: <COMPUTERNAME>.drvlist (replaced every run), with the PC's model key inside;");
            Console.WriteLine("        the pack builder merges PCs of one model and matches each distinct device once");
            Console.WriteLine("  exit code: 0 saved, 1 usage, 2 failed (after 3 tries)");
        }

        // Written under a temporary name, then renamed over the old list, so a reader never
        // sees half a file.
        static string UploadFtp(string local, string dir, string name, string user, string password)
        {
            if (!dir.EndsWith("/")) dir += "/";
            var cred = string.IsNullOrEmpty(user) ? null : new NetworkCredential(user, password ?? "");
            string tmp = name + ".tmp";
            var put = Ftp(dir + tmp, WebRequestMethods.Ftp.UploadFile, cred);
            byte[] data = File.ReadAllBytes(local);
            using (var s = put.GetRequestStream()) s.Write(data, 0, data.Length);
            using (put.GetResponse()) { }
            try { using (Ftp(dir + name, WebRequestMethods.Ftp.DeleteFile, cred).GetResponse()) { } } catch (WebException) { }   // first run: none
            var ren = Ftp(dir + tmp, WebRequestMethods.Ftp.Rename, cred);
            ren.RenameTo = name;
            try { using (ren.GetResponse()) { } }
            catch (WebException)
            {   // The old list is gone and nothing reads .tmp: written under its own name instead; failing that, the run fails.
                var direct = Ftp(dir + name, WebRequestMethods.Ftp.UploadFile, cred);
                using (var s = direct.GetRequestStream()) s.Write(data, 0, data.Length);
                using (direct.GetResponse()) { }
                try { using (Ftp(dir + tmp, WebRequestMethods.Ftp.DeleteFile, cred).GetResponse()) { } } catch (WebException) { }
                return "uploaded to " + dir + " (the server refused to rename, written directly)";
            }
            return "uploaded to " + dir;
        }

        static FtpWebRequest Ftp(string url, string method, NetworkCredential cred)
        {
            var r = (FtpWebRequest)WebRequest.Create(url);
            r.Method = method;
            r.UseBinary = true;
            r.UsePassive = true;
            r.Timeout = 30000;
            if (cred != null) r.Credentials = cred;
            return r;
        }

        static string CopyToFolder(string local, string dir, string name)
        {
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, name), tmp = dest + ".tmp";
            File.Copy(local, tmp, true);
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(tmp, dest);
            return "copied to " + dir;
        }

        // Many PCs start at once from the deploy tool: retry with a random wait.
        static string Retry(Func<string> act)
        {
            var rnd = new Random(Environment.MachineName.GetHashCode() ^ Environment.TickCount);
            for (int i = 1; ; i++)
            {
                try { return act(); }
                catch (Exception) { if (i >= 3) throw; }
                Thread.Sleep(rnd.Next(2000, 10000));
            }
        }

        static Dictionary<string, string> ReadConfig(string file)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(file)) return d;
            foreach (var line in File.ReadAllLines(file))
            {
                int eq = line.IndexOf('=');
                if (eq > 0 && !line.TrimStart().StartsWith(";")) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return d;
        }

        static string Get(Dictionary<string, string> d, string key)
        {
            string v;
            return d.TryGetValue(key, out v) && v.Length > 0 ? v : null;
        }

        static string Opt(string[] args, string prefix)
        {
            var a = args.FirstOrDefault(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            return a == null ? null : a.Substring(prefix.Length);
        }
    }
}
