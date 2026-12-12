using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace DrvInstaller
{
    // drvcollect: list this PC's devices with a third-party driver or none and upload the list
    // (no driver files). Made to be pushed to many lab PCs and run unattended. The file is
    // named by the hardware profile, so PCs of one model leave one file; an existing one is kept.
    static class CollectProgram
    {
        static int Main(string[] args)
        {
            if (args.Any(a => a == "/?" || a == "-h" || a == "--help")) { Usage(); return 0; }
            var cfg = ReadConfig(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drvcollect.ini"));
            string target = args.FirstOrDefault(a => !a.StartsWith("/")) ?? Get(cfg, "Target");
            string user = Opt(args, "/user:") ?? Get(cfg, "User"), password = Opt(args, "/password:") ?? Get(cfg, "Password");
            bool byName = args.Contains("/byname", StringComparer.OrdinalIgnoreCase) || Get(cfg, "Name") == "Computer";
            if (string.IsNullOrEmpty(target)) { Usage(); return 1; }
            try
            {
                var pc = DriverService.CollectDevices();
                string name = (byName ? pc.Computer : DriverService.ProfileKey(pc)) + DriverService.DeviceListExt;
                string local = Path.Combine(Path.GetTempPath(), "drvcollect_" + Guid.NewGuid().ToString("N") + DriverService.DeviceListExt);
                DriverService.SaveDeviceList(local, pc);
                try
                {
                    string result = Retry(() => target.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
                        ? UploadFtp(local, target, name, pc.Computer, user, password, byName)
                        : CopyToFolder(local, target, name, byName));
                    Console.WriteLine(string.Format("{0}: {1}, devices {2}, {3} {4}", pc.Computer, pc.Os, pc.Devices.Count, name, result));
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
            Console.WriteLine("drvcollect - save this PC's device list (devices with an oem*.inf driver or none) for drvinst's driver pack builder");
            Console.WriteLine("  drvcollect <ftp://host/dir/ | folder | \\\\server\\share\\dir> [/user:<u>] [/password:<p>] [/byname]");
            Console.WriteLine("  or drvcollect.ini beside the exe: Target=..., User=..., Password=..., Name=Profile|Computer");
            Console.WriteLine("  file name: <hardware profile>.drvlist (same model + Windows = same file, kept if already there);");
            Console.WriteLine("             /byname or Name=Computer: <COMPUTERNAME>.drvlist, replaced every run");
            Console.WriteLine("  exit code: 0 saved or already there, 1 usage, 2 failed (after 3 tries)");
        }

        // An existing profile file is kept (another PC of the model got there first). Written
        // under a temporary name, then renamed, so a reader never sees half a file.
        static string UploadFtp(string local, string dir, string name, string computer, string user, string password, bool replace)
        {
            if (!dir.EndsWith("/")) dir += "/";
            var cred = string.IsNullOrEmpty(user) ? null : new NetworkCredential(user, password ?? "");
            if (!replace && FtpExists(dir + name, cred)) return "already there";
            string tmp = name + "." + computer + ".tmp";
            var put = Ftp(dir + tmp, WebRequestMethods.Ftp.UploadFile, cred);
            byte[] data = File.ReadAllBytes(local);
            using (var s = put.GetRequestStream()) s.Write(data, 0, data.Length);
            using (put.GetResponse()) { }
            if (replace) try { using (Ftp(dir + name, WebRequestMethods.Ftp.DeleteFile, cred).GetResponse()) { } } catch (WebException) { }
            var ren = Ftp(dir + tmp, WebRequestMethods.Ftp.Rename, cred);
            ren.RenameTo = name;
            try { using (ren.GetResponse()) { } }
            catch (WebException)
            {
                if (FtpExists(dir + name, cred))
                {   // the same profile arrived meanwhile: keep that one
                    try { using (Ftp(dir + tmp, WebRequestMethods.Ftp.DeleteFile, cred).GetResponse()) { } } catch (WebException) { }
                    return "already there";
                }
                return "uploaded as " + tmp + " (the server refused to rename it)";   // the list is there; not lost
            }
            return "uploaded to " + dir;
        }

        // MDTM, not SIZE: some servers refuse SIZE before a binary TYPE, which FtpWebRequest
        // doesn't send for it.
        static bool FtpExists(string url, NetworkCredential cred)
        {
            try { using (Ftp(url, WebRequestMethods.Ftp.GetDateTimestamp, cred).GetResponse()) return true; }
            catch (WebException ex)
            {
                var r = ex.Response as FtpWebResponse;
                if (r != null && r.StatusCode == FtpStatusCode.ActionNotTakenFileUnavailable) return false;
                throw;
            }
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

        static string CopyToFolder(string local, string dir, string name, bool replace)
        {
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, name);
            if (!replace && File.Exists(dest)) return "already there";
            string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.Copy(local, tmp);
            try
            {
                if (replace && File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
            }
            catch (IOException)
            {
                File.Delete(tmp);
                if (File.Exists(dest)) return "already there";
                throw;
            }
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
