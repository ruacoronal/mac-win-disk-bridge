// Installs, updates and removes in a temporary folder and a registry in a file; the real system is not touched.
// The setup window is never shown: its page is laid out and drawn in memory.
// Usage: SetupTests.exe <MacWinDiskBridge.exe> <MacWinDiskBridge-Setup.exe> <work folder>
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacWinDiskBridge.Setup;
using Microsoft.Win32;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

static class SetupTests
{
    static int failed;

    static void T(string name, bool ok)
    {
        if (!ok) failed++;
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name);
    }

    static bool SameFile(string a, string b) { return File.Exists(b) && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b)); }

    static string Text(FrameworkElement page, string name) { return ((TextBlock)page.FindName(name)).Text; }

    static void Click(FrameworkElement page, string name)
    {
        ((Button)page.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    static void Draw(FrameworkElement page, string file)
    {
        page.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        page.Arrange(new Rect(page.DesiredSize));
        page.UpdateLayout();
        var r = new RenderTargetBitmap((int)page.ActualWidth, (int)page.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        r.Render(page);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(r));
        using (var s = File.Create(file)) e.Save(s);
    }

    [STAThread]
    static int Main(string[] a)
    {
        string app = Path.GetFullPath(a[0]), setup = Path.GetFullPath(a[1]), work = Path.GetFullPath(a[2]);
        string key = @"Software\MwdbTest-" + Guid.NewGuid().ToString("N");
        var hive = PrivateHive.Open(Path.Combine(work, "registry.hiv"));
        foreach (var d in new[] { "Start ğ", "Desktop" }) Directory.CreateDirectory(Path.Combine(work, d));
        var i = new Installer
        {
            Folder = Path.Combine(work, "Program Files", "MacWinDiskBridge"), StartMenu = Path.Combine(work, "Start ğ"),
            Desktop = Path.Combine(work, "Desktop"), Root = hive, UninstallKey = key, Self = setup,
            Limits = new MacWinDiskBridge.WebClientSinir
            {
                Kok = hive, Hizmet = key + "-dav", Program = key + "-program", Isaret = @"Local\MwdbTest-limits"
            }
        };
        MacWinDiskBridge.Ayarlar.Klasor = Path.Combine(work, "settings");
        try
        {
            var real = new Installer();
            T("default folder is Program Files", real.Folder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
            T("nothing installed at first", i.Installed == null);

            i.Install(true);
            T("program is copied", SameFile(app, i.Program));
            T("command line tool is copied", SameFile(Path.Combine(Path.GetDirectoryName(app), "mwdb.exe"), i.Cli));
            T("uninstaller is copied", SameFile(setup, i.Uninstaller));
            T("shortcuts point to the program", Shortcut.Target(i.StartLink) == i.Program && Shortcut.Target(i.DesktopLink) == i.Program);
            using (var k = hive.OpenSubKey(key))
                T("listed in Windows Settings", (string)k.GetValue("UninstallString") == "\"" + i.Uninstaller + "\" /uninstall" &&
                    (string)k.GetValue("DisplayName") == MacWinDiskBridge.Uygulama.Ad && (int)k.GetValue("EstimatedSize") > 100);
            T("installed version is known", i.Installed == MacWinDiskBridge.Uygulama.Surum);

            T("same version is not older", !i.IsDowngrade);
            using (var k = hive.OpenSubKey(key, true)) k.SetValue("DisplayVersion", "0.10.0");
            T("an older setup is recognized", i.IsDowngrade);
            var warn = (FrameworkElement)new SetupWindow(i, false, false).Content;
            T("the window warns about it", Text(warn, "Body").Contains("older version") && (string)((Button)warn.FindName("Go")).Content == "Install older");
            Draw(warn, Path.Combine(work, "older-en.png"));

            File.WriteAllText(i.Program, "old version");
            i.Install(false);
            T("update replaces the program", SameFile(app, i.Program));
            T("desktop shortcut is optional", !File.Exists(i.DesktopLink) && File.Exists(i.StartLink));
            T("no leftover files", Directory.GetFiles(i.Folder).Length == 3);

            // An update started by the program
            string opened = null;
            i.Open = f => opened = f;
            Directory.CreateDirectory(i.UpdateFolder);
            i.Self = Path.Combine(i.UpdateFolder, "MacWinDiskBridge-Setup.exe");
            File.Copy(setup, i.Self);
            File.WriteAllText(i.Program, "old version");
            var closing = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 3 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            bool updated = new SetupWindow(i, false, false).Update(closing.Id);
            T("update waits for the program, replaces it and opens it", updated && closing.HasExited && opened == i.Program && SameFile(app, i.Program) && SameFile(setup, i.Uninstaller));
            T("update does not add a desktop shortcut", !File.Exists(i.DesktopLink));
            opened = null;
            SetupWindow stuck;
            using (File.Open(i.Program, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                stuck = new SetupWindow(i, false, false);
                T("update: a program still in use is explained, not replaced", !stuck.Update(closing.Id) && opened == null && Text((FrameworkElement)stuck.Content, "Heading") == "The program is open");
            }
            Click((FrameworkElement)stuck.Content, "Go");
            T("update: trying again completes it", opened == i.Program);
            using (var k = hive.OpenSubKey(key, true)) k.SetValue("DisplayVersion", "99.0.0");
            opened = null;
            T("update never installs an older version by itself", !new SetupWindow(i, false, false).Update(closing.Id) && opened == null);
            i.Uninstall();
            T("removal also deletes a downloaded update", !Directory.Exists(i.Folder));
            i.Self = setup;
            i.Install(false);

            // A harmless Windows program stands in for the running one.
            File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), i.Program, true);
            var p = Process.Start(new ProcessStartInfo(i.Program, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            Thread.Sleep(500);
            bool a1 = false, a2 = false;
            try { i.Install(true); } catch (InUseException) { a1 = true; }
            try { i.Uninstall(); } catch (InUseException) { a2 = true; }
            T("running program is not replaced or removed", a1 && a2 && File.Exists(i.Program) && File.Exists(i.StartLink));
            p.Kill();
            p.WaitForExit();
            Thread.Sleep(300);

            // The same for the command line tool: a script may be using it.
            File.Copy(app, i.Program, true);
            using (File.Open(i.Cli, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                a1 = false;
                try { i.Install(true); } catch (InUseException) { a1 = true; }
                T("command line tool in use: nothing is changed", a1);
            }

            using (var k = hive.CreateSubKey(key + "-dav")) k.SetValue("FileSizeLimitInBytes", 50000000, RegistryValueKind.DWord);
            i.Limits.Genislet();
            string foreign = Path.Combine(i.Folder, "someone else's file.txt");
            File.WriteAllText(foreign, "x");
            T("removal finishes at once from outside", !i.Uninstall());
            using (var k = hive.OpenSubKey(key + "-dav"))
                T("removal restores the WebClient limits", (int)k.GetValue("FileSizeLimitInBytes") == 50000000 && k.ValueCount == 1);
            T("only our files are removed", File.Exists(foreign) && Directory.GetFiles(i.Folder).Length == 1);
            T("shortcuts and registry entry are gone", !File.Exists(i.StartLink) && hive.OpenSubKey(key) == null);
            File.Delete(foreign);

            i.Install(true);
            i.Self = i.Uninstaller;
            T("uninstaller removes itself later", i.Uninstall() && File.Exists(i.Uninstaller));
            Process c;
            using (File.Open(i.Uninstaller, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                c = i.FinishRemoval();
                Thread.Sleep(1500);
                T("it waits while the file is busy", File.Exists(i.Uninstaller));
            }
            T("folder is gone after exit", c.WaitForExit(20000) && !Directory.Exists(i.Folder));
            i.Self = setup;

            string startMenu = i.StartMenu;
            i.StartMenu = Path.Combine(work, "missing");
            bool threw = false;
            try { i.Install(true); } catch (Exception) { threw = true; }
            T("failed first install leaves nothing", threw && !Directory.Exists(i.Folder) && i.Installed == null);
            i.StartMenu = startMenu;

            foreach (bool tr in new[] { true, false })
            {
                string l = tr ? "tr" : "en";
                var page = (FrameworkElement)new SetupWindow(i, false, tr).Content;
                Draw(page, Path.Combine(work, "install-" + l + ".png"));
                Click(page, "Go");
                T("window installs (" + l + ")", Text(page, "Heading") == (tr ? "Kuruldu" : "Installed") && SameFile(app, i.Program) && File.Exists(i.DesktopLink));
                Draw(page, Path.Combine(work, "done-" + l + ".png"));
                page = (FrameworkElement)new SetupWindow(i, true, tr).Content;
                Draw(page, Path.Combine(work, "remove-" + l + ".png"));
                Click(page, "Go");
                T("window removes (" + l + ")", Text(page, "Heading") == (tr ? "Kaldırıldı" : "Removed") && !Directory.Exists(i.Folder));
            }
        }
        catch (Exception e) { failed++; Console.WriteLine(e); }
        finally { hive.Dispose(); }
        Console.WriteLine(failed + " failures");
        return failed == 0 ? 0 : 1;
    }
}
