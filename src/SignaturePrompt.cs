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
    // the pnpui.dll that shows it (so in any language), not by its size. Drivers with no signature at all never get a window:
    // Windows turns them down at once, unless its signature enforcement is off.
    sealed class SignaturePrompt : IDisposable
    {
        // String IDs in pnpui.dll, the same since Windows 7.
        const uint TitleText = 200, AlteredText = 211, InstallButton = 216, InstallAnyway = 240, DontInstallAnyway = 241;
        const int BmClick = 0xF5, TdmClickVerification = 0x400 + 113;

        readonly string _title, _altered, _install, _anyway, _dont;
        readonly HashSet<IntPtr> _answered = new HashSet<IntPtr>();
        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        readonly Thread _thread;
        public int Installed, Refused;   // read them after Dispose

        public SignaturePrompt()
        {
            IntPtr dll = LoadLibraryExW(Path.Combine(Environment.SystemDirectory, "pnpui.dll"), IntPtr.Zero, 0x22);   // as data
            if (dll == IntPtr.Zero) return;
            _title = Load(dll, TitleText);
            _altered = Load(dll, AlteredText);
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
            IntPtr install = IntPtr.Zero, dont = IntPtr.Zero;
            bool altered = false;
            EnumChildWindows(window, (child, __) =>
            {
                string text = Text(child);
                if (text.Length == 0) return true;
                if (text == _install || SameLine(text, _anyway)) install = child;
                else if (SameLine(text, _dont)) dont = child;
                else if (text == _altered) altered = true;
                return true;
            }, IntPtr.Zero);
            // Files changed after signing: damaged or tampered with, so never let in; "no" ends the wait.
            IntPtr button = altered ? dont : install;
            if (button == IntPtr.Zero) return true;   // not all there yet: next time
            // "Always trust software from ..." is ticked at first, and would trust that maker on this PC for good.
            PostMessageW(window, TdmClickVerification, IntPtr.Zero, IntPtr.Zero);
            PostMessageW(button, BmClick, IntPtr.Zero, IntPtr.Zero);
            if (_answered.Add(window)) { if (altered) Refused++; else Installed++; }
            return true;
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
}
