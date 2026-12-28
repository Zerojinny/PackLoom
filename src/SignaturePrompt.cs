using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DrvInstaller
{
    // /auto only: answers Windows' "Would you like to install this device software?" (a driver signed by its maker, not by
    // Microsoft), which nobody is there to answer. As SDIO's autoclicker, but it goes by the window's process and by the texts of
    // the pnpui.dll that shows it (so in any language), not by its size. Windows' red window ("can't verify the publisher") looks
    // the same for a driver with no signature and for one changed after signing, so there the driver's own files decide (Judge).
    sealed class SignaturePrompt : IDisposable
    {
        internal enum Red { Unsigned, SdioLauncher, Refuse }

        // String and button IDs in pnpui.dll, the same since Windows 7.
        const uint TitleText = 200, InstallButton = 216, InstallAnyway = 240, DontInstallAnyway = 241;
        const int YesId = 1, NoId = 2;
        const int BmClick = 0xF5, TdmClickButton = 0x400 + 102, TdmClickVerification = 0x400 + 113;

        readonly string _title, _install, _anyway, _dont;
        readonly Red _red;
        readonly Dictionary<IntPtr, int> _looks = new Dictionary<IntPtr, int>();
        readonly HashSet<IntPtr> _answered = new HashSet<IntPtr>();
        bool _sawRed;
        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        readonly Thread _thread;

        public SignaturePrompt(string inf)
        {
            _red = Judge(inf);
            IntPtr dll = LoadLibraryExW(Path.Combine(Environment.SystemDirectory, "pnpui.dll"), IntPtr.Zero, 0x22);   // as data
            if (dll == IntPtr.Zero) return;
            _title = Load(dll, TitleText);
            _install = Load(dll, InstallButton);
            _anyway = Load(dll, InstallAnyway);
            _dont = Load(dll, DontInstallAnyway);
            FreeLibrary(dll);
            if (_title.Length == 0 || _install.Length == 0) return;
            _thread = new Thread(() => { while (!_stop.WaitOne(500)) EnumWindows(Look, IntPtr.Zero); }) { IsBackground = true };
            _thread.Start();
        }

        public void Dispose()
        {
            _stop.Set();
            if (_thread != null) _thread.Join();
            _stop.Dispose();
        }

        bool Look(IntPtr window, IntPtr _)
        {
            if (!IsWindowVisible(window) || Text(window) != _title || !FromRundll32(window)) return true;
            IntPtr install = IntPtr.Zero, anyway = IntPtr.Zero, dont = IntPtr.Zero;
            EnumChildWindows(window, (child, __) =>
            {
                string text = Text(child);
                if (text.Length == 0) return true;
                if (text == _install) install = child;
                else if (SameLine(text, _anyway)) anyway = child;
                else if (SameLine(text, _dont)) dont = child;
                return true;
            }, IntPtr.Zero);
            bool red = anyway != IntPtr.Zero, yes = !red || _red != Red.Refuse;
            IntPtr button = !yes ? dont : red ? anyway : install;
            if (button == IntPtr.Zero) return true;   // not all there yet: next time
            int looks;
            _looks.TryGetValue(window, out looks);
            _looks[window] = looks + 1;
            if (looks == 0) return true;              // just opened: answered on the next look
            // "Always trust software from ..." is ticked at first, and would trust that maker on this PC for good. The red window has no such box.
            if (!red) PostMessageW(window, TdmClickVerification, IntPtr.Zero, IntPtr.Zero);
            // The dialog's own "press this button"; clicks on the button itself did nothing in the red window, so only in turn with it.
            if (looks % 2 == 1) PostMessageW(window, TdmClickButton, (IntPtr)(yes ? YesId : NoId), IntPtr.Zero);
            else PostMessageW(button, BmClick, IntPtr.Zero, IntPtr.Zero);
            _answered.Add(window);
            _sawRed |= red;
            return true;
        }

        // For the log, after Dispose; "" when no window came up.
        public string Note
        {
            get
            {
                if (_answered.Count == 0) return "";
                if (!_sawRed) return "Windows asked about this driver's publisher (not signed by Microsoft): 'Install' was clicked automatically";
                if (_red == Red.Unsigned) return "Windows warned that this driver has no signature: 'Install' was clicked automatically";
                if (_red == Red.SdioLauncher) return "Windows warned that this driver was changed after it was signed (SDIO's launcher in place of NVIDIA's setup program, a known file): 'Install' was clicked automatically";
                return "Windows warned about this driver, which has a signature file (changed after it was signed, or a signature Windows doesn't trust): 'Don't install' was clicked automatically";
            }
        }

        // What to answer in the red window. shortcut: other files changed beside the launcher go unnoticed; hash all of them against the .cat if that matters.
        internal static Red Judge(string inf)
        {
            try
            {
                string dir = Path.GetDirectoryName(inf);
                bool signed = false;
                using (var r = new StreamReader(inf, Encoding.Default, true))
                    foreach (var cat in InfRecord.Parse(inf, r.ReadToEnd()).CatalogFiles) signed |= File.Exists(Path.Combine(dir, cat));
                if (!signed) return Red.Unsigned;
                foreach (var name in SdioLauncher.Names)
                    if (SdioLauncher.Is(Path.Combine(dir, name + ".exe"))) return Red.SdioLauncher;
            }
            catch (Exception) { }   // can't tell: not let in
            return Red.Refuse;
        }

        // A command link's window text may be its first line or both.
        static bool SameLine(string text, string resource)
        {
            return resource.Length > 0 && text.Split('\n')[0].Trim() == resource.Split('\n')[0].Trim();
        }

        // Windows shows it from System32's rundll32 (pnpui.dll,InstallSecurityPromptRunDllW).
        static bool FromRundll32(IntPtr window)
        {
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            IntPtr process = OpenProcess(0x1000 /* query limited information */, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                return QueryFullProcessImageNameW(process, 0, path, ref size)
                    && string.Equals(path.ToString(), Path.Combine(Environment.SystemDirectory, "rundll32.exe"), StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseHandle(process); }
        }

        static string Text(IntPtr window) { var b = new StringBuilder(2048); GetWindowTextW(window, b, b.Capacity); return b.ToString(); }
        static string Load(IntPtr dll, uint id) { var b = new StringBuilder(2048); LoadStringW(dll, id, b, b.Capacity); return b.ToString(); }

        delegate bool WindowCallback(IntPtr window, IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, WindowCallback callback, IntPtr param);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr window, StringBuilder text, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int LoadStringW(IntPtr dll, uint id, StringBuilder text, int size);
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr dll);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    }

    // SDIO's packs hold this small program in place of NVIDIA's NvContainerSetup.exe and NvCplSetupInt.exe (the display container
    // service and the control panel); it starts <its own name>\setup.exe, where their contents lie unpacked. The signature file
    // doesn't know it, so Windows takes the driver for a tampered one. And Windows copies only the files the INF names to its driver
    // store, where NVIDIA's driver starts the program: without that folder, so neither gets installed. They are started from here instead.
    static class SdioLauncher
    {
        public static readonly string[] Names = { "NvContainerSetup", "NvCplSetupInt" };
        const int Size = 130048;
        const string Sha256 = "058A96F88D3ADAC3EB85EADEA3F9081C86104A5E7BD2C356B5BD536E4B339BB0";

        public static bool Is(string file)
        {
            var f = new FileInfo(file);
            if (!f.Exists || f.Length != Size) return false;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var s = f.OpenRead())
                return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "") == Sha256;
        }

        // The setups to start for a driver folder, in order.
        public static List<string> Setups(string dir)
        {
            var setups = new List<string>();
            foreach (var name in Names)
            {
                string setup = Path.Combine(dir, name, "setup.exe");
                if (File.Exists(setup) && Is(Path.Combine(dir, name + ".exe"))) setups.Add(setup);
            }
            return setups;
        }

        // As NVIDIA's own driver starts them: silent, no restart, allowed outside NVIDIA's main setup.
        public const string Arguments = "-s -n -ignoreConstraints:PNP,INSTALL";

        // Signed, unchanged since, and by NVIDIA.
        public static bool IsNvidias(string file)
        {
            IntPtr path = Marshal.StringToHGlobalUni(file), info = Marshal.AllocHGlobal(IntPtr.Size * 4);
            try
            {
                Marshal.WriteIntPtr(info, 0, (IntPtr)(IntPtr.Size * 4));   // WINTRUST_FILE_INFO: size (and padding), path, no handle, no subject
                Marshal.WriteIntPtr(info, IntPtr.Size, path);
                Marshal.WriteIntPtr(info, IntPtr.Size * 2, IntPtr.Zero);
                Marshal.WriteIntPtr(info, IntPtr.Size * 3, IntPtr.Zero);
                var data = new WinTrustData { Size = (uint)Marshal.SizeOf(typeof(WinTrustData)), UiChoice = 2 /* none */, UnionChoice = 1 /* file */, File = info };
                var verify = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");   // WINTRUST_ACTION_GENERIC_VERIFY_V2
                if (WinVerifyTrust(new IntPtr(-1), ref verify, ref data) != 0) return false;
                string subject = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file).Subject;
                return subject.StartsWith("CN=NVIDIA Corporation,", StringComparison.Ordinal);
            }
            catch (System.Security.Cryptography.CryptographicException) { return false; }
            finally { Marshal.FreeHGlobal(info); Marshal.FreeHGlobal(path); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WinTrustData
        {
            public uint Size; IntPtr policyData, sipData; public uint UiChoice, RevocationChecks, UnionChoice; public IntPtr File;
            uint stateAction; IntPtr stateData, urlReference; uint providerFlags, uiContext; IntPtr signatureSettings;
        }
        [DllImport("wintrust.dll")] static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WinTrustData data);
    }
}
