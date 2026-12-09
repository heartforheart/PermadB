using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PermadB.Uninstaller;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        bool silent = args.Length > 0 && (args[0].Equals("/S", StringComparison.OrdinalIgnoreCase) || args[0].Equals("--silent", StringComparison.OrdinalIgnoreCase));

        if (!silent)
        {
            var result = MessageBox.Show(
                "Are you sure you want to completely uninstall PermadB from your computer?",
                "PermadB Uninstall",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            );

            if (result != DialogResult.Yes)
            {
                return;
            }
        }

        try
        {
            // 1. Terminate running PermadB processes
            foreach (var proc in Process.GetProcessesByName("PermadB"))
            {
                try
                {
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
                catch { }
            }

            // 2. Remove Windows Startup Registry Key
            try
            {
                using var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                runKey?.DeleteValue("PermadB", false);
            }
            catch { }

            // 3. Remove Windows Add/Remove Programs Registry Key
            try
            {
                using var uninstallKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", true);
                uninstallKey?.DeleteSubKeyTree("PermadB", false);
            }
            catch { }

            // 4. Remove Shortcuts
            var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var desktopLnk = Path.Combine(desktopDir, "PermadB.lnk");
            if (File.Exists(desktopLnk))
            {
                try { File.Delete(desktopLnk); } catch { }
            }

            var startMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            var startMenuLnk = Path.Combine(startMenuDir, "PermadB.lnk");
            if (File.Exists(startMenuLnk))
            {
                try { File.Delete(startMenuLnk); } catch { }
            }

            var commonStartMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            var commonStartMenuLnk = Path.Combine(commonStartMenuDir, "PermadB.lnk");
            if (File.Exists(commonStartMenuLnk))
            {
                try { File.Delete(commonStartMenuLnk); } catch { }
            }

            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\PermadB.exe", false);
            }
            catch { }

            // 4b. Remove User AppData Configuration (ensures clean reinstall)
            try
            {
                var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PermadB");
                if (Directory.Exists(appDataDir))
                {
                    Directory.Delete(appDataDir, true);
                }
            }
            catch { }

            // 5. Unregister and remove PermadB Limiter APO
            var appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            UninstallApo(appDir);

            // 6. Self-cleanup: launch cmd to delete directory after this process exits
            var cmdArgs = $"/C ping 127.0.0.1 -n 2 > nul & rmdir /s /q \"{appDir}\"";
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = cmdArgs,
                CreateNoWindow = true,
                UseShellExecute = false
            });

            if (!silent)
            {
                MessageBox.Show(
                    "PermadB was successfully uninstalled from your computer.",
                    "Uninstall Complete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
            }
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                MessageBox.Show($"Error during uninstall: {ex.Message}", "Uninstall Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private static void UninstallApo(string appDir)
    {
        const string clsid = "{968ff234-1895-49f1-8b97-9d9075eb25b6}";
        const string pkeyEfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},7";
        const string pkeyCompositeEfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},15";

        // 1. Remove APO associations from all render endpoints
        try
        {
            using var renderKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
            if (renderKey != null)
            {
                var subKeyNames = renderKey.GetSubKeyNames();
                foreach (var deviceId in subKeyNames)
                {
                    try
                    {
                        var fxSubPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{deviceId}\FxProperties";
                        RegistryKey? fxKey = null;
                        try
                        {
                            fxKey = Registry.LocalMachine.OpenSubKey(
                                fxSubPath,
                                RegistryKeyPermissionCheck.ReadWriteSubTree,
                                System.Security.AccessControl.RegistryRights.SetValue | System.Security.AccessControl.RegistryRights.QueryValues);
                        }
                        catch { }

                        if (fxKey != null)
                        {
                            using (fxKey)
                            {
                                const string pkeyLfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},1";
                                const string pkeyGfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},2";
                                const string pkeySfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5";
                                const string pkeyMfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},6";
                                const string pkeyCompositeSfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},13";
                                const string pkeyCompositeMfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},14";
                                const string pkeyMfxModes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},6";
                                const string pkeyEfxModes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},7";

                                // 0. Restore DTS SFX if backed up
                                var backupSfx = fxKey.GetValue("PermadB_Backup_SFX_DTS");
                                if (backupSfx != null)
                                {
                                    if (backupSfx is string[] multi)
                                    {
                                        fxKey.SetValue(pkeyCompositeSfx, multi, RegistryValueKind.MultiString);
                                    }
                                    else if (backupSfx is string s && !string.IsNullOrEmpty(s))
                                    {
                                        fxKey.SetValue(pkeySfx, s, RegistryValueKind.String);
                                    }
                                    fxKey.DeleteValue("PermadB_Backup_SFX_DTS", false);
                                }
                                var backupCompSfx = fxKey.GetValue("PermadB_Backup_CompositeSFX_DTS") as string[];
                                if (backupCompSfx != null && backupCompSfx.Length > 0)
                                {
                                    fxKey.SetValue(pkeyCompositeSfx, backupCompSfx, RegistryValueKind.MultiString);
                                    fxKey.DeleteValue("PermadB_Backup_CompositeSFX_DTS", false);
                                }

                                // 0b. Restore Legacy GFX (,2)
                                var currentGfx = fxKey.GetValue(pkeyGfx) as string;
                                if (string.Equals(currentGfx, clsid, StringComparison.OrdinalIgnoreCase))
                                {
                                    var backupGfx = fxKey.GetValue("PermadB_Backup_GFX") as string;
                                    if (!string.IsNullOrEmpty(backupGfx))
                                    {
                                        fxKey.SetValue(pkeyGfx, backupGfx, RegistryValueKind.String);
                                        fxKey.DeleteValue("PermadB_Backup_GFX", false);
                                    }
                                    else
                                    {
                                        fxKey.DeleteValue(pkeyGfx, false);
                                    }
                                }

                                // 1. Restore PKEY_FX_EndpointEffectClsid (,7)
                                var currentEfx = fxKey.GetValue(pkeyEfx) as string;
                                if (string.Equals(currentEfx, clsid, StringComparison.OrdinalIgnoreCase))
                                {
                                    var backupEfx = fxKey.GetValue("PermadB_Backup_EFX") as string;
                                    if (!string.IsNullOrEmpty(backupEfx))
                                    {
                                        fxKey.SetValue(pkeyEfx, backupEfx, RegistryValueKind.String);
                                        fxKey.DeleteValue("PermadB_Backup_EFX", false);
                                    }
                                    else
                                    {
                                        fxKey.DeleteValue(pkeyEfx, false);
                                    }
                                }

                                // 2. Restore PKEY_CompositeFX_EndpointEffectClsid (,15)
                                var currentComp = fxKey.GetValue(pkeyCompositeEfx) as string[];
                                if (currentComp != null && currentComp.Any(s => string.Equals(s, clsid, StringComparison.OrdinalIgnoreCase)))
                                {
                                    var backupComp = fxKey.GetValue("PermadB_Backup_CompositeEFX") as string[];
                                    if (backupComp != null && backupComp.Length > 0)
                                    {
                                        fxKey.SetValue(pkeyCompositeEfx, backupComp, RegistryValueKind.MultiString);
                                        fxKey.DeleteValue("PermadB_Backup_CompositeEFX", false);
                                    }
                                    else
                                    {
                                        var remainingComp = currentComp.Where(s => !string.Equals(s, clsid, StringComparison.OrdinalIgnoreCase)).ToArray();
                                        if (remainingComp.Length > 0)
                                        {
                                            fxKey.SetValue(pkeyCompositeEfx, remainingComp, RegistryValueKind.MultiString);
                                        }
                                        else
                                        {
                                            fxKey.DeleteValue(pkeyCompositeEfx, false);
                                        }
                                    }
                                }
                                fxKey.DeleteValue("PermadB_Created_CompositeEFX", false);

                                // 3. Restore PKEY_EFX_ProcessingModes_Supported_For_Streaming (,7)
                                var backupEfxModes = fxKey.GetValue("PermadB_Backup_EFXModes") as string[];
                                if (backupEfxModes != null && backupEfxModes.Length > 0)
                                {
                                    fxKey.SetValue(pkeyEfxModes, backupEfxModes, RegistryValueKind.MultiString);
                                    fxKey.DeleteValue("PermadB_Backup_EFXModes", false);
                                }
                                else if (fxKey.GetValue("PermadB_Created_EFXModes") != null)
                                {
                                    fxKey.DeleteValue(pkeyEfxModes, false);
                                    fxKey.DeleteValue("PermadB_Created_EFXModes", false);
                                }

                                // 4. Restore SFX (Pre-Mix Stream Effect)
                                const string clsidSfx = "{b41e8c71-2947-4e3a-965a-06385d8204d1}";
                                const string pkeySfxModes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},5";

                                // 4a. Restore Legacy LFX (,1)
                                var currentLfx = fxKey.GetValue(pkeyLfx) as string;
                                if (string.Equals(currentLfx, clsidSfx, StringComparison.OrdinalIgnoreCase))
                                {
                                    var backupLfxVal = fxKey.GetValue("PermadB_Backup_LFX") as string;
                                    if (!string.IsNullOrEmpty(backupLfxVal))
                                    {
                                        fxKey.SetValue(pkeyLfx, backupLfxVal, RegistryValueKind.String);
                                        fxKey.DeleteValue("PermadB_Backup_LFX", false);
                                    }
                                    else
                                    {
                                        fxKey.DeleteValue(pkeyLfx, false);
                                    }
                                }

                                var currentSfx = fxKey.GetValue(pkeySfx) as string;
                                if (string.Equals(currentSfx, clsidSfx, StringComparison.OrdinalIgnoreCase))
                                {
                                    var backupSfxVal = fxKey.GetValue("PermadB_Backup_SFX") as string;
                                    if (!string.IsNullOrEmpty(backupSfxVal))
                                    {
                                        fxKey.SetValue(pkeySfx, backupSfxVal, RegistryValueKind.String);
                                        fxKey.DeleteValue("PermadB_Backup_SFX", false);
                                    }
                                    else
                                    {
                                        fxKey.DeleteValue(pkeySfx, false);
                                    }
                                }

                                var currentCompSfx = fxKey.GetValue(pkeyCompositeSfx) as string[];
                                if (currentCompSfx != null && currentCompSfx.Any(s => string.Equals(s, clsidSfx, StringComparison.OrdinalIgnoreCase)))
                                {
                                    var backupCompSfxVal = fxKey.GetValue("PermadB_Backup_CompositeSFX") as string[];
                                    if (backupCompSfxVal != null && backupCompSfxVal.Length > 0)
                                    {
                                        fxKey.SetValue(pkeyCompositeSfx, backupCompSfxVal, RegistryValueKind.MultiString);
                                        fxKey.DeleteValue("PermadB_Backup_CompositeSFX", false);
                                    }
                                    else
                                    {
                                        var remSfx = currentCompSfx.Where(s => !string.Equals(s, clsidSfx, StringComparison.OrdinalIgnoreCase)).ToArray();
                                        if (remSfx.Length > 0)
                                        {
                                            fxKey.SetValue(pkeyCompositeSfx, remSfx, RegistryValueKind.MultiString);
                                        }
                                        else
                                        {
                                            fxKey.DeleteValue(pkeyCompositeSfx, false);
                                        }
                                    }
                                }
                                fxKey.DeleteValue("PermadB_Created_CompositeSFX", false);

                                var backupSfxModes = fxKey.GetValue("PermadB_Backup_SFXModes") as string[];
                                if (backupSfxModes != null && backupSfxModes.Length > 0)
                                {
                                    fxKey.SetValue(pkeySfxModes, backupSfxModes, RegistryValueKind.MultiString);
                                    fxKey.DeleteValue("PermadB_Backup_SFXModes", false);
                                }
                                else if (fxKey.GetValue("PermadB_Created_SFXModes") != null)
                                {
                                    fxKey.DeleteValue(pkeySfxModes, false);
                                    fxKey.DeleteValue("PermadB_Created_SFXModes", false);
                                }

                                // 4b. Restore MFX (Pre-Mix Mode Effect)
                                var currentMfx = fxKey.GetValue(pkeyMfx) as string;
                                if (string.Equals(currentMfx, clsidSfx, StringComparison.OrdinalIgnoreCase))
                                {
                                    var backupMfxVal = fxKey.GetValue("PermadB_Backup_MFX") as string;
                                    if (!string.IsNullOrEmpty(backupMfxVal))
                                    {
                                        fxKey.SetValue(pkeyMfx, backupMfxVal, RegistryValueKind.String);
                                        fxKey.DeleteValue("PermadB_Backup_MFX", false);
                                    }
                                    else
                                    {
                                        fxKey.DeleteValue(pkeyMfx, false);
                                    }
                                }

                                var currentCompMfx = fxKey.GetValue(pkeyCompositeMfx) as string[];
                                if (currentCompMfx != null && currentCompMfx.Any(s => string.Equals(s, clsidSfx, StringComparison.OrdinalIgnoreCase)))
                                {
                                    var backupCompMfxVal = fxKey.GetValue("PermadB_Backup_CompositeMFX") as string[];
                                    if (backupCompMfxVal != null && backupCompMfxVal.Length > 0)
                                    {
                                        fxKey.SetValue(pkeyCompositeMfx, backupCompMfxVal, RegistryValueKind.MultiString);
                                        fxKey.DeleteValue("PermadB_Backup_CompositeMFX", false);
                                    }
                                    else
                                    {
                                        var remMfx = currentCompMfx.Where(s => !string.Equals(s, clsidSfx, StringComparison.OrdinalIgnoreCase)).ToArray();
                                        if (remMfx.Length > 0)
                                        {
                                            fxKey.SetValue(pkeyCompositeMfx, remMfx, RegistryValueKind.MultiString);
                                        }
                                        else
                                        {
                                            fxKey.DeleteValue(pkeyCompositeMfx, false);
                                        }
                                    }
                                }
                                fxKey.DeleteValue("PermadB_Created_CompositeMFX", false);

                                var backupMfxModes = fxKey.GetValue("PermadB_Backup_MFXModes") as string[];
                                if (backupMfxModes != null && backupMfxModes.Length > 0)
                                {
                                    fxKey.SetValue(pkeyMfxModes, backupMfxModes, RegistryValueKind.MultiString);
                                    fxKey.DeleteValue("PermadB_Backup_MFXModes", false);
                                }
                                else if (fxKey.GetValue("PermadB_Created_MFXModes") != null)
                                {
                                    fxKey.DeleteValue(pkeyMfxModes, false);
                                    fxKey.DeleteValue("PermadB_Created_MFXModes", false);
                                }

                                fxKey.DeleteValue("PermadB_Installed_DeviceId", false);
                            }
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        // 2. Unregister COM DLL
        try
        {
            var apoDllPath = Path.Combine(appDir, "PermadBApo.dll");
            if (File.Exists(apoDllPath))
            {
                var psi = new ProcessStartInfo("regsvr32.exe", $"/u /s \"{apoDllPath}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                var proc = Process.Start(psi);
                proc?.WaitForExit(5000);
            }
        }
        catch { }

        // 3. Remove AudioEngine AudioProcessingObjects & CLSID registry entries (EFX & SFX)
        try
        {
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\{968ff234-1895-49f1-8b97-9d9075eb25b6}", false);
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Classes\CLSID\{968ff234-1895-49f1-8b97-9d9075eb25b6}", false);
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\{b41e8c71-2947-4e3a-965a-06385d8204d1}", false);
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Classes\CLSID\{b41e8c71-2947-4e3a-965a-06385d8204d1}", false);
        }
        catch { }

        // 4. Restart Windows Audio Service to release DLL and guarantee audio restoration
        try
        {
            foreach (var p in Process.GetProcessesByName("audiodg"))
            {
                try { p.Kill(); p.WaitForExit(2000); } catch { }
            }

            var recoveryCmd = "Restart-Service -Name AudioEndpointBuilder -Force -ErrorAction SilentlyContinue; Restart-Service -Name audiosrv -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 2; $s = Get-Service audiosrv -ErrorAction SilentlyContinue; if ($s -and $s.Status -ne 'Running') { $p = (Get-CimInstance Win32_Service -Filter \\\"Name='audiosrv'\\\").ProcessId; if ($p) { Stop-Process -Id $p -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 500 }; Start-Service audiosrv -ErrorAction SilentlyContinue }";

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{recoveryCmd}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            };
            var proc = Process.Start(psi);
            proc?.WaitForExit(15000);
        }
        catch { }

        // 5. Clean up public telemetry file and logs
        try
        {
            const string telemPath = @"C:\Users\Public\permadb_apo_telemetry.dat";
            if (File.Exists(telemPath)) File.Delete(telemPath);
        }
        catch { }

        try
        {
            const string logPath = @"C:\Users\Public\permadb_apo.log";
            if (File.Exists(logPath)) File.Delete(logPath);
        }
        catch { }

        // 6. Delete staged driver package from DriverStore via pnputil
        try
        {
            string? oemInf = null;
            try
            {
                using var permadbKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\PermadB");
                oemInf = permadbKey?.GetValue("DriverOemInf") as string;
            }
            catch { }

            if (string.IsNullOrEmpty(oemInf))
            {
                try
                {
                    var psiEnum = new ProcessStartInfo("pnputil.exe", "/enum-drivers")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        RedirectStandardOutput = true
                    };
                    var procEnum = Process.Start(psiEnum);
                    if (procEnum != null)
                    {
                        var text = procEnum.StandardOutput.ReadToEnd();
                        procEnum.WaitForExit(5000);

                        var matches = Regex.Matches(
                            text,
                            @"Published Name\s*:\s*(oem\d+\.inf)[\s\S]*?Original Name\s*:\s*PermadBApo\.inf",
                            RegexOptions.IgnoreCase
                        );
                        if (matches.Count > 0)
                        {
                            oemInf = matches[0].Groups[1].Value.Trim();
                        }
                    }
                }
                catch { }
            }

            if (!string.IsNullOrEmpty(oemInf))
            {
                var psiDel = new ProcessStartInfo("pnputil.exe", $"/delete-driver {oemInf} /uninstall /force")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                var procDel = Process.Start(psiDel);
                procDel?.WaitForExit(10000);
            }

            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\PermadB", false);
            }
            catch { }
        }
        catch { }
    }
}
