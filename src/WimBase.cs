using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DrvInstaller
{
    // SDIO base: every SDIO pack unpacked into one .wim, a folder per pack (DP_LAN_Intel_26111\...), so a
    // driver comes out of it at once instead of after unpacking a solid .7z. After an SDIO update only the new
    // and changed packs are unpacked and put in, with wimlib and without mounting (no administrator rights).
    // The WIM's index (indexes\<name>.drvidx beside it) is put together from one per pack folder, so an update
    // reads only the INFs of the packs it put in; every program here that reads a .wim finds it there.

    // libwim-15.dll of third_party\wimlib, embedded by build.cmd (driverpack_creator.exe, drvinst.exe).
    // Constants and structure offsets: wimlib.h 1.14, x64.
    static class Wimlib
    {
        const string Dll = "libwim-15.dll";
        const int OpenWriteAccess = 4, AddNoAcls = 0x20, DeleteRecursive = 2, IterateChildren = 2, WriteRebuild = 0x40, AllImages = -1, Xpress = 1;
        const int MsgWriteStreams = 12;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ProgressFunc(int msg, IntPtr info, IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DirFunc(IntPtr entry, IntPtr ctx);

        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct Command   // wimlib_update_command: op, then add { source, target, config, flags } or delete { path, flags }
        {
            [FieldOffset(0)] public int Op;        // 0 add, 1 delete
            [FieldOffset(8)] public IntPtr Path;
            [FieldOffset(16)] public IntPtr Target;   // delete: the flags (as a number)
            [FieldOffset(32)] public int AddFlags;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int wimlib_global_init(int flags);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int wimlib_create_new_wim(int compression, out IntPtr wim);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] static extern int wimlib_add_empty_image(IntPtr wim, string name, out int index);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] static extern int wimlib_open_wim(string file, int flags, out IntPtr wim);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void wimlib_register_progress_function(IntPtr wim, ProgressFunc f, IntPtr ctx);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] static extern int wimlib_iterate_dir_tree(IntPtr wim, int image, string path, int flags, DirFunc f, IntPtr ctx);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int wimlib_update_image(IntPtr wim, int image, [In] Command[] cmds, UIntPtr count, int flags);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] static extern int wimlib_write(IntPtr wim, string path, int image, int flags, uint threads);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int wimlib_overwrite(IntPtr wim, int flags, uint threads);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int wimlib_get_wim_info(IntPtr wim, byte[] info);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr wimlib_get_error_string(int code);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void wimlib_free(IntPtr wim);

        static readonly object Gate = new object();
        static bool _loaded;

        // newDir: a new folder in the run's temp folder; deleteDir removes one.
        internal static void Load(Func<string> newDir, Action<string> deleteDir)
        {
            lock (Gate)
            {
                if (_loaded) return;
                string dir = newDir();
                using (var s = typeof(Wimlib).Assembly.GetManifestResourceStream(Dll))
                {
                    if (s == null) throw new NotSupportedException("this program has no " + Dll);
                    using (var f = File.Create(Path.Combine(dir, Dll))) s.CopyTo(f);
                }
                IntPtr module = LoadLibraryW(Path.Combine(dir, Dll));   // the imports above then find it by name
                if (module == IntPtr.Zero) throw new IOException(Dll + ": error " + Marshal.GetLastWin32Error());
                // Windows keeps a loaded DLL's file: let go of it, then delete what the run's own cleanup had to leave.
                AppDomain.CurrentDomain.ProcessExit += delegate
                {
                    while (FreeLibrary(module)) { }
                    deleteDir(Path.GetDirectoryName(dir));
                };
                Check(wimlib_global_init(2 /* don't acquire privileges */), Dll);
                _loaded = true;
            }
        }

        static void Check(int rc, string what)
        {
            if (rc != 0) throw new IOException(string.Format("{0}: wimlib error {1}: {2}", what, rc, Marshal.PtrToStringUni(wimlib_get_error_string(rc))));
        }

        // Opens (or, when file isn't there, creates with one empty image) a WIM and runs work on it.
        static T With<T>(string file, int flags, Func<IntPtr, T> work)
        {
            IntPtr wim;
            if (File.Exists(file)) Check(wimlib_open_wim(file, flags, out wim), file);
            else
            {
                int image;
                Check(wimlib_create_new_wim(Xpress, out wim), file);
                Check(wimlib_add_empty_image(wim, "SDIO", out image), file);
            }
            try
            {
                var info = new byte[256];
                Check(wimlib_get_wim_info(wim, info), file);
                if (BitConverter.ToInt32(info, 16) != 1) throw new NotSupportedException(Path.GetFileName(file) + Lang.T(": 이미지가 하나인 WIM만 쓸 수 있습니다."));
                return work(wim);
            }
            finally { wimlib_free(wim); }
        }

        // The folders at the top of the image.
        internal static List<string> Folders(string file)
        {
            return With(file, 0, wim =>
            {
                var names = new List<string>();
                DirFunc f = (entry, ctx) =>
                {
                    if ((Marshal.ReadInt32(entry, 48) & 0x10) != 0) names.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(entry, 16)).Trim('\\'));
                    return 0;
                };
                Check(wimlib_iterate_dir_tree(wim, 1, "\\", IterateChildren, f, IntPtr.Zero), file);
                GC.KeepAlive(f);
                return names;
            });
        }

        // Deletes folders at the top and adds folders from the disk under their own names, in one write: new data goes
        // to the end and the header is changed last, so an interrupted write leaves the WIM as it was.
        internal static void Update(string file, IList<string> delete, IList<string> add, Action<int> percent)
        {
            var strings = new List<IntPtr>();
            Func<string, IntPtr> str = s => { var p = Marshal.StringToHGlobalUni(s); strings.Add(p); return p; };
            try
            {
                var cmds = delete.Select(d => new Command { Op = 1, Path = str("\\" + d), Target = (IntPtr)DeleteRecursive })
                    .Concat(add.Select(a => new Command { Op = 0, Path = str(a), Target = str("\\" + Path.GetFileName(a)), AddFlags = AddNoAcls })).ToArray();
                With(file, OpenWriteAccess, wim =>
                {
                    Check(wimlib_update_image(wim, 1, cmds, (UIntPtr)cmds.Length, 0), file);
                    Write(wim, file, 0, percent);
                    return 0;
                });
            }
            finally { strings.ForEach(Marshal.FreeHGlobal); }
        }

        // The whole file written again without the data nothing uses any more (beside it, then swapped in by wimlib).
        internal static void Rebuild(string file, Action<int> percent)
        {
            With(file, OpenWriteAccess, wim => { Write(wim, file, WriteRebuild, percent); return 0; });
        }

        static void Write(IntPtr wim, string file, int flags, Action<int> percent)
        {
            int last = -1;
            ProgressFunc f = (msg, info, ctx) =>
            {
                if (msg != MsgWriteStreams) return 0;
                long total = Marshal.ReadInt64(info, 0), done = Marshal.ReadInt64(info, 16);
                int pct = total > 0 ? (int)(done * 100 / total) : 0;
                if (pct != last) percent(last = pct);
                return 0;
            };
            wimlib_register_progress_function(wim, f, IntPtr.Zero);
            if (File.Exists(file)) Check(wimlib_overwrite(wim, flags, 0), file);
            else
            {
                string tmp = file + ".tmp";
                Check(wimlib_write(wim, tmp, AllImages, flags, 0), tmp);
                File.Move(tmp, file);
            }
            GC.KeepAlive(f);
        }
    }

    // What an update of the base would do.
    public sealed class BasePlan
    {
        public string Wim;
        public readonly List<string> New = new List<string>(), Changed = new List<string>();   // .7z files or unpacked folders to put in
        public readonly List<string> Old = new List<string>();    // folders in the WIM that a pack of the source replaces
        public readonly List<string> Gone = new List<string>();   // folders whose pack the source doesn't have in any version
        public int Same;
        public bool IndexStale;
        public bool Nothing { get { return New.Count + Changed.Count == 0 && !IndexStale; } }
    }

    public static partial class DriverService
    {
        // "DP_LAN_Intel_26111": a pack's name without its version, and the version (year, month, week).
        static readonly Regex BasePack = new Regex(@"^(.+)_(\d{5})$", RegexOptions.CultureInvariant);
        public static bool IsBasePack(string name) { return BasePack.IsMatch(name); }
        static string FamilyOf(string name) { return BasePack.Match(name).Groups[1].Value; }
        static int VersionOf(string name) { return int.Parse(BasePack.Match(name).Groups[2].Value, CultureInfo.InvariantCulture); }

        static string PackName(string pack) { return pack.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(pack) : Path.GetFileName(pack); }

        // The packs of an SDIO folder (its drivers folder, or that folder itself), .7z or already unpacked into a folder
        // of the pack's name: the newest of each name, and of the same version the folder, which needs no unpacking.
        static List<string> SdioPacks(string sdio)
        {
            string drivers = Path.Combine(sdio, "drivers");
            if (!Directory.Exists(drivers)) drivers = sdio;
            return Directory.GetDirectories(drivers).Where(d => BasePack.IsMatch(Path.GetFileName(d)))
                .Concat(Directory.GetFiles(drivers, "*.7z").Where(f => BasePack.IsMatch(PackName(f))))
                .GroupBy(f => FamilyOf(PackName(f)), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(f => VersionOf(PackName(f))).First())   // keeps folders first
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static void LoadWimlib() { Wimlib.Load(() => NewTempDir("wimlib_"), DeleteTree); }

        public static BasePlan PlanBase(string sdio, string wim)
        {
            LoadWimlib();
            var plan = new BasePlan { Wim = Path.GetFullPath(wim) };
            var packs = SdioPacks(sdio);
            if (packs.Count == 0) throw new IOException(Lang.T("이 폴더에 SDIO 팩(이름_26111.7z 같은 파일이나 이름_26111 같은 폴더)이 없습니다."));
            bool exists = File.Exists(plan.Wim);
            var all = exists ? Wimlib.Folders(plan.Wim) : new List<string>();
            var folders = all.Where(f => BasePack.IsMatch(f)).ToList();
            if (all.Count > 0 && folders.Count == 0) throw new IOException(Lang.T("이 WIM의 맨 위에 SDIO 팩 폴더(DP_..._26111)가 없습니다. 다른 파일 이름을 고르세요."));
            var byFamily = folders.GroupBy(FamilyOf, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            foreach (var pack in packs)
            {
                string name = PackName(pack);
                List<string> have;
                if (!byFamily.TryGetValue(FamilyOf(name), out have)) { plan.New.Add(pack); continue; }
                byFamily.Remove(FamilyOf(name));
                if (have.Max(f => VersionOf(f)) >= VersionOf(name)) { plan.Same++; continue; }
                plan.Changed.Add(pack);
                plan.Old.AddRange(have);
            }
            plan.Gone.AddRange(byFamily.Values.SelectMany(v => v).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            plan.IndexStale = exists && !IndexFits(BaseIndexFile(plan.Wim), new FileInfo(plan.Wim));
            return plan;
        }

        static string BaseIndexFile(string wim) { return Path.Combine(Path.GetDirectoryName(wim), "indexes", Path.GetFileNameWithoutExtension(wim) + IndexExt); }
        static string BasePartFile(string wim, string folder) { return Path.Combine(Path.GetDirectoryName(wim), "indexes", Path.GetFileNameWithoutExtension(wim) + ".parts", folder + IndexExt); }

        // Unpacked packs are put in together once they come to this much: each write stores the list of all files
        // (about half a million for SDIO) again.
        internal static long BaseBatch = 10L << 30;

        // Puts the plan's packs in (with dropGone also takes out those the source no longer has). Stops between packs
        // when stop says so, keeping what is done: the next run goes on from there. A pack that can't be unpacked is
        // logged and left as it was. Returns how many failed. at: what is being done, percent (-1 unknown).
        public static int UpdateBase(BasePlan plan, bool dropGone, Func<bool> stop, Action<string, int> at, Action<string> log)
        {
            LoadWimlib();
            string sevenZip = Find7z();
            if (sevenZip == null) throw new NotSupportedException("needs 7-Zip (7z.exe)");
            Directory.CreateDirectory(Path.GetDirectoryName(plan.Wim));
            var jobs = plan.New.Concat(plan.Changed).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            // Short names: files lie up to 181 characters deep in SDIO's packs, and Windows ends at 260.
            string temp = Path.Combine(RunTempDir(), "b"), beside = Path.Combine(Path.GetDirectoryName(plan.Wim), "~packloom");
            DeleteTree(beside);   // of a run that was killed
            var ready = new List<string>();
            var indexes = new List<Action>();   // saved once their packs are in: the .parts must match the WIM
            long readyBytes = 0;
            bool writing = false;
            int failed = 0, done = 0;
            Action write = () =>
            {
                if (ready.Count == 0) return;
                var families = new HashSet<string>(ready.Select(d => FamilyOf(Path.GetFileName(d))), StringComparer.OrdinalIgnoreCase);
                string what = string.Format(Lang.T("WIM에 넣는 중: 팩 {0}개"), ready.Count);
                at(what, 0);
                writing = true;
                Wimlib.Update(plan.Wim, plan.Old.Where(f => families.Contains(FamilyOf(f))).ToList(), ready, p => at(what, p));
                foreach (var d in ready) { log(string.Format(Lang.T("넣음: {0}"), Path.GetFileName(d))); if (!jobs.Contains(d)) DeleteTree(d); }   // the user's own unpacked folders stay
                foreach (var save in indexes) save();
                indexes.Clear();
                writing = false;
                ready.Clear();
                readyBytes = 0;
            };
            try
            {
                foreach (var pack in jobs)
                {
                    if (stop()) break;
                    string name = PackName(pack);
                    bool unpacked = Directory.Exists(pack);
                    string doing = string.Format(unpacked ? Lang.T("폴더 읽는 중 ({0}/{1}): {2}") : Lang.T("압축 푸는 중 ({0}/{1}): {2}"), ++done, jobs.Count, name);
                    at(doing, -1);
                    string dir = null;   // only what is unpacked here: it gets deleted
                    try
                    {
                        long size = unpacked ? new DirectoryInfo(pack).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : UnpackedSize(sevenZip, pack);
                        if (readyBytes > 0 && readyBytes + size > BaseBatch) { write(); at(doing, -1); }
                        if (unpacked)
                        {
                            var infs = RecordsFromFolder(pack);
                            if (infs.Count == 0) throw new IOException(Lang.T("폴더에 INF가 없습니다."));   // e.g. unpacking was cut off
                            indexes.Add(() => SaveBasePart(plan.Wim, name, new FileInfo(plan.Wim), infs));
                            ready.Add(pack);
                            readyBytes += size;
                            continue;
                        }
                        string root = FreeBytes(temp) > size + (2L << 30) ? temp : FreeBytes(beside) > 2 * size ? beside : null;
                        if (root == null) throw new IOException(string.Format(Lang.T("압축을 풀 빈 공간이 모자랍니다({0:0.0} GB 필요)."), size / 1e9 + 2));
                        dir = Path.Combine(root, name);
                        Directory.CreateDirectory(dir);
                        RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y", pack, dir));
                        var records = RecordsFromFolder(dir);
                        indexes.Add(() => SaveBasePart(plan.Wim, name, new FileInfo(pack), records));
                        ready.Add(dir);
                        readyBytes += size;
                    }
                    catch (Exception ex)
                    {
                        if (writing) throw;   // the WIM itself, not this pack
                        if (dir != null && !ready.Contains(dir)) DeleteTree(dir);
                        failed++;
                        log(string.Format(Lang.T("넣지 못함: {0}: {1}"), name, ex.Message));
                    }
                }
                write();
                if (dropGone && plan.Gone.Count > 0 && !stop())
                {
                    string what = string.Format(Lang.T("소스에 없는 팩 {0}개를 빼는 중"), plan.Gone.Count);
                    at(what, -1);
                    Wimlib.Update(plan.Wim, plan.Gone, new string[0], p => at(what, p));
                    foreach (var g in plan.Gone) log(string.Format(Lang.T("뺌: {0}"), g));
                }
            }
            finally
            {
                DeleteTree(temp);
                DeleteTree(beside);
            }
            if (File.Exists(plan.Wim)) WriteBaseIndex(plan.Wim, at);
            return failed;
        }

        // The WIM written again without what replaced packs left in it.
        public static void CompactBase(string wim, Action<string, int> at)
        {
            LoadWimlib();
            wim = Path.GetFullPath(wim);
            long size = new FileInfo(wim).Length;
            if (FreeBytes(Path.GetDirectoryName(wim)) < size + (64L << 20))
                throw new IOException(string.Format(Lang.T("WIM을 새로 쓸 빈 공간이 모자랍니다({0:0.0} GB 필요)."), size / 1e9));
            string what = Lang.T("WIM을 정리하는 중");
            at(what, 0);
            Wimlib.Rebuild(wim, p => at(what, p));
            WriteBaseIndex(wim, at);
        }

        static long FreeBytes(string path) { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }

        static long UnpackedSize(string sevenZip, string pack)
        {
            string o;
            int rc = Run(sevenZip, string.Format("l \"{0}\"", pack), out o);
            var m = Regex.Match(o, @"(\d+)\s+\d+\s+\d+ files", RegexOptions.RightToLeft);   // the sums under the list
            if (rc != 0 || !m.Success) throw new IOException(o.Trim());
            return long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        static void SaveBasePart(string wim, string folder, FileInfo pack, List<InfRecord> records)
        {
            string file = BasePartFile(wim, folder);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            SaveIndex(file, pack, records);
        }

        // The WIM's index from its folders' own ones; those of folders without one (a WIM made elsewhere) are read from it.
        static void WriteBaseIndex(string wim, Action<string, int> at)
        {
            string what = Lang.T("색인 만드는 중...");
            at(what, -1);
            var fi = new FileInfo(wim);
            var folders = Wimlib.Folders(wim).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var parts = new List<InfRecord>[folders.Count];
            System.Threading.Tasks.Parallel.For(0, folders.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Workers },
                i => { if (File.Exists(BasePartFile(wim, folders[i]))) parts[i] = LoadIndex(BasePartFile(wim, folders[i]), null); });
            if (parts.Contains(null))
            {
                string sevenZip = Find7z(), tmp = NewTempDir("i");
                try
                {
                    RunOrThrow(sevenZip, string.Format("x \"{0}\" -o\"{1}\" -y {2}", wim, tmp, string.Join(" ",
                        folders.Where((f, i) => parts[i] == null).Select(f => string.Format("-ir!\"{0}\\*.inf\" -ir!\"{0}\\*.cat\"", f)))));
                    for (int i = 0; i < folders.Count; i++)
                    {
                        if (parts[i] != null) continue;
                        string dir = Path.Combine(tmp, folders[i]);
                        parts[i] = Directory.Exists(dir) ? RecordsFromFolder(dir) : new List<InfRecord>();
                        SaveBasePart(wim, folders[i], fi, parts[i]);
                    }
                }
                finally { DeleteTree(tmp); }
            }
            for (int i = 0; i < folders.Count; i++) foreach (var r in parts[i]) r.Path = folders[i] + "/" + r.Path;
            SaveIndex(BaseIndexFile(wim), fi, parts.SelectMany(p => p).ToList());
            string partDir = Path.GetDirectoryName(BasePartFile(wim, "x"));
            if (Directory.Exists(partDir))
                foreach (var f in Directory.GetFiles(partDir, "*" + IndexExt))
                    if (!folders.Contains(Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase)) File.Delete(f);
        }

        // Self-check (drvinst selftest): makes a base from small packs, updates and tidies it. Null = fine.
        public static string TestBase()
        {
            string root = NewTempDir("base_"), drivers = Path.Combine(root, "sdio", "drivers"), wim = Path.Combine(root, "out", "b.wim");
            string cache = IndexCacheDir;
            IndexCacheDir = "";
            long batch = BaseBatch;
            try
            {
                Directory.CreateDirectory(drivers);
                var junk = new byte[300000];
                new Random(1).NextBytes(junk);
                Action<string, string> pack = (name, id) =>
                {
                    string d = Path.Combine(root, "src", name, "a b");
                    Directory.CreateDirectory(d);
                    File.WriteAllText(Path.Combine(d, "x.inf"), TestInf(",NTamd64", "[Dev.NTamd64]", "%D%=Inst, PCI\\" + id));
                    File.WriteAllBytes(Path.Combine(d, id + ".sys"), junk.Concat(System.Text.Encoding.ASCII.GetBytes(id)).ToArray());
                    RunOrThrow(Find7z(), string.Format("a \"{0}\" \"{1}\\*\"", Path.Combine(drivers, name + ".7z"), Path.Combine(root, "src", name)));
                };
                var log = new List<string>();
                Func<bool, Func<bool>, int> update = (drop, stop) => UpdateBase(PlanBase(Path.Combine(root, "sdio"), wim), drop, stop, (s, p) => { }, log.Add);
                // Every INF path and ID as any reader of the .wim gets them, and whether they came from the index beside it.
                Func<string> list = () =>
                {
                    string how;
                    var recs = PackRecords(wim, true, out how);
                    return string.Join(",", recs.Select(r => r.Path + "=" + r.Manufacturers[0].Sections.Values.First()[0].Fields.Last().Substring(4))) + (how.StartsWith("index ") ? "" : " (" + how + ")");
                };
                pack("DP_A_26101", "A1"); pack("DP_B_26101", "B1"); pack("DP_C_26101", "C1");
                File.WriteAllText(Path.Combine(drivers, "DP_Bad_26101.7z"), "not a pack");
                int calls = 0;
                BaseBatch = 1;   // each pack its own write
                if (update(false, () => ++calls > 1) != 0 || list() != "DP_A_26101/a b/x.inf=A1") return "stopped after one pack: " + list();
                if (update(false, () => false) != 1 || list() != "DP_A_26101/a b/x.inf=A1,DP_B_26101/a b/x.inf=B1,DP_C_26101/a b/x.inf=C1") return "made: " + list() + "; " + string.Join("; ", log);
                File.Delete(Path.Combine(drivers, "DP_Bad_26101.7z"));
                BaseBatch = batch;
                // B in a new version (the old pack still there, as SDIO leaves it), C gone, D new.
                pack("DP_B_26112", "B2"); pack("DP_D_26112", "D1");
                File.Delete(Path.Combine(drivers, "DP_C_26101.7z"));
                var plan = PlanBase(Path.Combine(root, "sdio"), wim);
                if (plan.New.Count != 1 || plan.Changed.Count != 1 || plan.Same != 1 || plan.Old.Single() != "DP_B_26101" || plan.Gone.Single() != "DP_C_26101") return "the plan";
                if (update(false, () => false) != 0 || list() != "DP_A_26101/a b/x.inf=A1,DP_B_26112/a b/x.inf=B2,DP_C_26101/a b/x.inf=C1,DP_D_26112/a b/x.inf=D1") return "updated: " + list() + "; " + string.Join("; ", log);
                if (!PlanBase(Path.Combine(root, "sdio"), wim).Nothing) return "an up-to-date base is not seen as one";
                if (update(true, () => false) != 0 || list().Contains("DP_C")) return "gone pack kept: " + list();
                long before = new FileInfo(wim).Length;
                CompactBase(wim, (s, p) => { });
                if (new FileInfo(wim).Length >= before || list() != "DP_A_26101/a b/x.inf=A1,DP_B_26112/a b/x.inf=B2,DP_D_26112/a b/x.inf=D1") return "tidied: " + list();
                // A WIM whose index is lost gets it back from its own INFs.
                Directory.Delete(Path.Combine(root, "out", "indexes"), true);
                if (!PlanBase(Path.Combine(root, "sdio"), wim).IndexStale || update(false, () => false) != 0 || list() != "DP_A_26101/a b/x.inf=A1,DP_B_26112/a b/x.inf=B2,DP_D_26112/a b/x.inf=D1") return "index from the WIM: " + list();
                // Packs already unpacked into folders, beside .7z ones: a newer .7z wins, else the folder, and the
                // folders are left alone; one without an INF is not put in.
                Func<string, string> unpack = name => { string to = Path.Combine(drivers, name); Directory.Move(Path.Combine(root, "src", name), to); return to; };
                pack("DP_E_26101", "E1"); pack("DP_F_26101", "F1"); pack("DP_F_26112", "F2"); pack("DP_A_26112", "A2");
                string[] own = { unpack("DP_E_26101"), unpack("DP_F_26101"), unpack("DP_A_26112") };
                File.Delete(Path.Combine(drivers, "DP_A_26112.7z"));
                File.WriteAllText(Path.Combine(drivers, "DP_E_26101.7z"), "not a pack");
                Directory.CreateDirectory(Path.Combine(drivers, "DP_G_26101"));
                if (update(false, () => false) != 1 || list() != "DP_A_26112/a b/x.inf=A2,DP_B_26112/a b/x.inf=B2,DP_D_26112/a b/x.inf=D1,DP_E_26101/a b/x.inf=E1,DP_F_26112/a b/x.inf=F2") return "from folders: " + list() + "; " + string.Join("; ", log);
                if (own.Any(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length != 2)) return "the source's unpacked folders were changed";
                string got = Path.Combine(root, "got");
                ExtractDirs(wim, new HashSet<string> { "DP_B_26112/a b/" }, got);
                if (string.Join(",", Directory.GetFiles(got, "*", SearchOption.AllDirectories).Select(Path.GetFileName)) != "B2.sys,x.inf") return "taken out of the WIM";
                // Driver lists made on the packs fit the base, and the other way round.
                var ofPacks = new[] { "drivers/DP_A_26101.7z|a b/x.inf" };
                var ofBase = new[] { "DP_A_26101/a b/x.inf" };
                if (!ofBase.SequenceEqual(Rebase(ofPacks, new HashSet<string>(ofBase)) ?? new List<string>())
                    || !ofPacks.SequenceEqual(Rebase(ofBase, new HashSet<string>(ofPacks)) ?? new List<string>())) return "lists between packs and base";
                return null;
            }
            finally { BaseBatch = batch; IndexCacheDir = cache; DeleteTree(root); }
        }
    }
}
