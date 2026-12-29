using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace DrvInstaller
{
    // Drivers changed after they were signed: a file the INF copies whose hash is not in the driver's catalog (.cat). Windows
    // refuses those, and so does /auto. Hashed by Windows' own function, as it does when it adds the driver.
    // One per pack folder: INFs beside each other share files and catalogs. Safe to call from several threads.
    sealed class CatalogCheck
    {
        readonly ConcurrentDictionary<string, Lazy<HashSet<string>>> _cats = new ConcurrentDictionary<string, Lazy<HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string, Lazy<string>> _hashes = new ConcurrentDictionary<string, Lazy<string>>(StringComparer.OrdinalIgnoreCase);

        // Architecture ("x86", "amd64", "arm64") -> the files (relative to the INF's folder) that the architecture's catalog doesn't
        // know, for each one the INF has drivers and a catalog for. None: unsigned, which is told elsewhere.
        // shortcut: files missing beside the INF are not reported; add them if incomplete packs become a problem.
        public Dictionary<string, List<string>> Changed(string inf)
        {
            inf = Path.GetFullPath(inf);
            string dir = Path.GetDirectoryName(inf), text;
            using (var r = new StreamReader(inf, Encoding.Default, true)) text = r.ReadToEnd();
            var record = InfRecord.Parse(inf, text);
            var sections = Inf.ReadSections(text);
            var archs = record.Manufacturers.SelectMany(m => m.Sections.Where(s => s.Value.Count > 0).Select(s => s.Key).Select(k => k == 0 ? "" : m.Decorations[k - 1].ToLowerInvariant()))
                              .Select(d => d.StartsWith("ntamd64") ? "amd64" : d.StartsWith("ntarm64") ? "arm64" : d.StartsWith("ntia64") || d.StartsWith("ntarm") ? null : "x86")
                              .Where(a => a != null).Distinct();
            var found = new Dictionary<string, List<string>>();
            foreach (var arch in archs)
            {
                string cat = record.VersionValue("CatalogFile.NT" + arch) ?? record.VersionValue("CatalogFile.NT") ?? record.VersionValue("CatalogFile");
                if (cat == null || !File.Exists(cat = Path.Combine(dir, cat))) continue;
                var known = _cats.GetOrAdd(cat, k => new Lazy<HashSet<string>>(() => Digests(File.ReadAllBytes(k)))).Value;
                found[arch] = Files(dir, sections, arch).Concat(new[] { inf }).Distinct(StringComparer.OrdinalIgnoreCase)
                                                        .Where(f => !Known(f, known)).Select(f => f.Substring(dir.Length + 1)).ToList();
            }
            return found;
        }

        bool Known(string file, HashSet<string> cat)
        {
            return new[] { "SHA256", "SHA1" }.Any(alg => cat.Any(d => d.Length == (alg == "SHA1" ? 40 : 64))
                && cat.Contains(_hashes.GetOrAdd(alg + "|" + file, k => new Lazy<string>(() => Hash(file, alg))).Value));
        }

        // The files a CopyFiles names, where [SourceDisksFiles] (the architecture's own first) puts them, that are there.
        static IEnumerable<string> Files(string dir, Dictionary<string, List<string>> sections, string arch)
        {
            var strings = InfRecord.Strings(sections);
            Func<string, string[]> fields = v => Inf.Fields(v).Select(f => InfRecord.Resolve(strings, f)).ToArray();
            Func<string, List<string>> lines = name => { List<string> l; return sections.TryGetValue(name, out l) ? l : new List<string>(); };
            // "key = a, b" lines of [name.arch] and [name], as { key, a, b }; the first of a key counts.
            Func<string, Dictionary<string, string[]>> entries = name =>
                lines(name + "." + arch).Concat(lines(name)).Where(l => l.IndexOf('=') > 0)
                    .Select(l => fields(l.Substring(0, l.IndexOf('='))).Take(1).Concat(fields(Inf.Value(l))).ToArray())
                    .GroupBy(e => e[0], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var disks = entries("SourceDisksNames");
            var places = entries("SourceDisksFiles");
            var copied = sections.Values.SelectMany(s => s).Where(l => l.StartsWith("CopyFiles", StringComparison.OrdinalIgnoreCase) && l.IndexOf('=') > 0)
                                 .SelectMany(l => fields(Inf.Value(l))).Distinct(StringComparer.OrdinalIgnoreCase)
                                 .SelectMany(c => c.StartsWith("@") ? new[] { c.Substring(1) }   // one file; else a section of "to[, from]"
                                                : lines(c).Select(fields).Select(f => f.Length > 1 && f[1].Length > 0 ? f[1] : f[0]));
            foreach (var name in copied.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string[] place, disk;
                if (!places.TryGetValue(name, out place)) continue;
                string file, folder = disks.TryGetValue(place[1], out disk) && disk.Length > 4 ? disk[4] : "";
                try { file = Path.GetFullPath(Path.Combine(dir, folder.Trim('\\', '/'), place.Length > 2 ? place[2].Trim('\\', '/') : "", name)); }
                catch (Exception) { continue; }   // not a path
                if (file.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(file)) yield return file;
            }
        }

        // Every SHA-1 and SHA-256 sized OCTET STRING of the .cat, in hex: its files' hashes are among them.
        static HashSet<string> Digests(byte[] cat)
        {
            var found = new HashSet<string>();
            for (int i = 0; i + 2 < cat.Length; i++)
                if (cat[i] == 4 && (cat[i + 1] == 20 || cat[i + 1] == 32) && i + 2 + cat[i + 1] <= cat.Length)
                    found.Add(BitConverter.ToString(cat, i + 2, cat[i + 1]).Replace("-", ""));
            return found;
        }

        // "" = Windows can't hash it (a damaged program), which it takes for a changed file too.
        static string Hash(string file, string alg)
        {
            IntPtr admin;
            if (!CryptCATAdminAcquireContext2(out admin, IntPtr.Zero, alg, IntPtr.Zero, 0)) throw new System.ComponentModel.Win32Exception();
            try
            {
                using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var hash = new byte[64];
                    int size = hash.Length;
                    return CryptCATAdminCalcHashFromFileHandle2(admin, f.SafeFileHandle, ref size, hash, 0) ? BitConverter.ToString(hash, 0, size).Replace("-", "") : "";
                }
            }
            finally { CryptCATAdminReleaseContext(admin, 0); }
        }

        // Windows 8 and later.
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CryptCATAdminAcquireContext2(out IntPtr admin, IntPtr subsystem, string algorithm, IntPtr policy, uint flags);
        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin, Microsoft.Win32.SafeHandles.SafeFileHandle file, ref int size, byte[] hash, uint flags);
        [DllImport("wintrust.dll")] static extern bool CryptCATAdminReleaseContext(IntPtr admin, uint flags);
    }
}
