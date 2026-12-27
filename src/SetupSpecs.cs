using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DrvInstaller
{
    sealed partial class MainForm
    {
        readonly Label[] _specValues = new Label[5];
        Label _driveCaption;

        Control SetupWithSpecs(Func<int,int> px)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1 };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, px(60)));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var strip = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 5,
                Padding = new Padding(px(16), px(6), px(8), px(6)) };
            strip.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            strip.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            string[] names = { "CPU", "RAM", "GPU", "C:", "OS" };
            int[] widths = { 26, 9, 25, 20, 20 };
            for (int i = 0; i < names.Length; i++)
            {
                strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, widths[i]));
                var caption = new Label { Text = names[i], ForeColor = Dark.Muted, Font = Wb.Ui(this, 12, FontStyle.Bold),
                    Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
                if (i == 3) _driveCaption = caption;
                var value = _specValues[i] = new Label { Text = "—", AutoEllipsis = true, UseMnemonic = false,
                    Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(px(3), 0, px(10), 0) };
                strip.Controls.Add(caption, i, 0);
                strip.Controls.Add(value, i, 1);
            }
            Wb.Edges(strip, AnchorStyles.Bottom);
            panel.Controls.Add(strip, 0, 0);
            panel.Controls.Add(_setupHost, 0, 1);
            return panel;
        }

        // A failed hardware query must not prevent scanning or installing.
        static string ReadSpec(Func<string> read)
        {
            try { return read(); }
            catch (Exception) { return null; }
        }

        void SetSpec(int index, string value, string detail = null)
        {
            var label = _specValues[index];
            label.Text = string.IsNullOrWhiteSpace(value) ? T("확인 불가") : value;
            _tips.SetToolTip(label, detail ?? label.Text);
        }

        async void RefreshSpecs()
        {
            string cpu = null, ram = null, drive = null, media = null, os = null, build = null;
            await Task.Run(() =>
            {
                cpu = ReadSpec(() => Convert.ToString(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "")).Trim());
                ram = ReadSpec(() =>
                {
                    ulong kb;
                    return GetPhysicallyInstalledSystemMemory(out kb) && kb > 0 ? string.Format("{0:0.#} GB", kb / 1048576.0) : null;
                });
                drive = ReadSpec(() =>
                {
                    var disk = new DriveInfo("C");
                    if (!disk.IsReady || disk.DriveType != DriveType.Fixed) return null;
                    return string.Format("{0:0.#} / {1:0.#} GB", disk.AvailableFreeSpace / 1073741824.0, disk.TotalSize / 1073741824.0);
                });
                if (drive != null) media = ReadSpec(DriveMedia);
                os = ReadSpec(() =>
                {
                    var target = TargetOs.Current();
                    const string path = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
                    string name = Convert.ToString(Registry.GetValue(path, "ProductName", "Windows"));
                    if (target.ProductType == 1 && target.Build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                    string release = Convert.ToString(Registry.GetValue(path, "DisplayVersion", null) ?? Registry.GetValue(path, "ReleaseId", ""));
                    string arch = target.Arch == "amd64" ? "x64" : target.Arch;
                    string text = name + " " + (release.Length > 0 ? release : target.Build.ToString()) + " " + arch;
                    build = text + "  (" + target.Major + "." + target.Minor + "." + target.Build + ")";
                    if (target.ProductType == 1 && target.Major == 10)
                        return (target.Build >= 22000 ? "Windows 11 " : "Windows 10 ") + (release.Length > 0 ? release : target.Build.ToString()) + " " + arch;
                    return text;
                });
            });
            if (IsDisposed || Disposing) return;
            SetSpec(0, cpu);
            SetSpec(1, ram);
            _driveCaption.Text = "C: " + (media ?? T("확인 불가")) + " · " + T("여유 / 전체");
            SetSpec(3, drive, _driveCaption.Text + "  " + drive);
            SetSpec(4, os, build);
        }

        void ShowGraphics()
        {
            var adapters = _scan.Where(d => string.Equals(d.ClassGuid, "{4d36e968-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase))
                             .Where(d => !string.IsNullOrWhiteSpace(d.Name)).ToList();
            var hardware = adapters.Where(d => d.DeviceId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)).ToList();
            SetSpec(2, string.Join(" + ", (hardware.Count == 0 ? adapters : hardware).Select(d => d.Name.Trim())),
                    adapters.Count == 0 ? null : string.Join(Environment.NewLine, adapters.Select(d => d.Name.Trim())));
        }

        [DllImport("kernel32.dll")]
        static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll")]
        static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input, int inputLength,
                                          [Out] byte[] output, int length, out int returned, IntPtr overlapped);

        // Query the disk backing C:, not necessarily PhysicalDrive0. No data access requested.
        static string DriveMedia()
        {
            var data = new byte[12];
            int bytes;
            using (var volume = CreateFile(@"\\.\C:", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                if (volume.IsInvalid || !DeviceIoControl(volume, 0x2D1080, null, 0, data, data.Length, out bytes, IntPtr.Zero)
                    || bytes < 12 || BitConverter.ToUInt32(data, 0) != 7) return null; // IOCTL_STORAGE_GET_DEVICE_NUMBER
            using (var disk = CreateFile(@"\\.\PhysicalDrive" + BitConverter.ToUInt32(data, 4), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                var query = new byte[12];
                query[0] = 7; // StorageDeviceSeekPenaltyProperty, PropertyStandardQuery
                if (disk.IsInvalid || !DeviceIoControl(disk, 0x2D1400, query, query.Length, data, data.Length, out bytes, IntPtr.Zero)
                    || bytes < 9 || BitConverter.ToUInt32(data, 4) < 9) return null;
                return data[8] == 0 ? "SSD" : "HDD";
            }
        }
    }
}
