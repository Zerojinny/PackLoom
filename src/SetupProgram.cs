using System;

namespace DrvInstaller
{
    // drvsetup.exe: the install window of driverpack_creator.exe alone (source, scan, preview, install),
    // without the tools menu (indexes, driver packs, device lists, SDIO settings).
    static class SetupProgram
    {
        [STAThread]
        static void Main(string[] args) { GuiProgram.Start(args, true); }
    }
}
