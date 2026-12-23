// The setup window and entry point.
// Switches: /uninstall, /quiet (no window; exit code 0 = done, 1 = error), /nodesktop,
// /update <process id>: started by the program itself; waits for it to close, installs and opens it again
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle(MacWinDiskBridge.Uygulama.Ad + " Setup")]
[assembly: AssemblyProduct(MacWinDiskBridge.Uygulama.Ad)]
[assembly: AssemblyInformationalVersion(MacWinDiskBridge.Uygulama.Surum)]
[assembly: AssemblyVersion("0.9.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace MacWinDiskBridge.Setup
{
    public class SetupWindow : Window
    {
        readonly Installer installer;
        readonly bool uninstall, turkish;
        readonly FrameworkElement page;
        Action next;
        bool finishRemoval;

        public SetupWindow(Installer installer, bool uninstall, bool turkish)
        {
            this.installer = installer;
            this.uninstall = uninstall;
            this.turkish = turkish;
            var a = typeof(SetupWindow).Assembly;
            using (var s = a.GetManifestResourceStream("SetupWindow.xaml")) page = (FrameworkElement)XamlReader.Load(s);
            using (var s = a.GetManifestResourceStream("app.ico"))
            {
                var d = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Get<Image>("Logo").Source = d.Frames.OrderByDescending(x => x.PixelWidth).First();
                Icon = d.Frames[0];
            }
            RenderOptions.SetBitmapScalingMode(Get<Image>("Logo"), BitmapScalingMode.HighQuality);
            Content = page;
            Title = Uygulama.Ad;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Get<Button>("Go").Click += (s, e) => next();
            Get<Button>("Cancel").Click += (s, e) => Close();
            Closed += (s, e) => { if (finishRemoval) installer.FinishRemoval(); };
            if (uninstall) AskRemove(); else AskInstall();
        }

        T Get<T>(string name) where T : class { return (T)page.FindName(name); }
        string L(string tr, string en) { return turkish ? tr : en; }

        void Show(string heading, string body, string cancel, string go, Action action, bool option = false)
        {
            Get<TextBlock>("Heading").Text = heading;
            Get<TextBlock>("Body").Text = body;
            Get<CheckBox>("DesktopBox").Visibility = option ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Cancel").Content = cancel;
            Get<Button>("Go").Content = go;
            Get<Button>("Go").Visibility = go == null ? Visibility.Collapsed : Visibility.Visible;
            next = action;
        }

        void AskInstall()
        {
            string old = installer.Installed;
            bool older = installer.IsDowngrade;
            Get<CheckBox>("DesktopBox").Content = L("Masaüstüne kısayol koy", "Add a desktop shortcut");
            Show(Uygulama.Ad + " " + Uygulama.Surum,
                L("Mac disklerini (HFS+ ve APFS) Windows'ta açar. Beta sürümüdür: önemli dosyaların yedeği yoksa diske yazmayı açmayın.",
                  "Opens Mac disks (HFS+ and APFS) on Windows. This is a beta: do not enable writing to a disk without a backup.")
                + (old == null ? "" : "\n" + L("Kurulu sürüm: ", "Installed version: ") + old)
                + (!older ? "" : "\n\n" + L("Bu kurulum daha eski bir sürüm. Yarım kalmış bir disk yazmasını tamamlamak için yeni sürüm gerekebilir.",
                    "This setup is an older version. Completing an interrupted disk write may need the newer one.")),
                L("Vazgeç", "Cancel"), old == null ? L("Kur", "Install") : older ? L("Eskisini kur", "Install older") : L("Yenisini kur", "Replace"),
                () => Try(() =>
                {
                    installer.Install(Get<CheckBox>("DesktopBox").IsChecked == true);
                    Show(L("Kuruldu", "Installed"),
                        L("Programı Başlat menüsünde \"Mac+Win Disk Bridge\" adıyla bulabilirsiniz. Kaldırmak için Windows Ayarlar > Uygulamalar'ı açın.",
                          "Find the program in the Start menu as \"Mac+Win Disk Bridge\". To remove it, open Windows Settings > Apps."),
                        L("Kapat", "Close"), L("Programı aç", "Open"),
                        () => { Process.Start(installer.Program); Close(); });
                }, AskInstall), true);
        }

        void AskRemove()
        {
            Show(L("Program kaldırılsın mı?", "Remove the program?"),
                L("Disklerinizdeki dosyalara dokunulmaz. Ayarlarınız ve yarım kalmış disk yazmalarını tamamlayan kurtarma kayıtları bilgisayarda kalır.",
                  "Files on your disks are not touched. Your settings and the recovery records of interrupted disk writes stay on this PC."),
                L("Vazgeç", "Cancel"), L("Kaldır", "Remove"),
                () => Try(() =>
                {
                    finishRemoval = installer.Uninstall();
                    Show(L("Kaldırıldı", "Removed"), L("Program bu bilgisayardan kaldırıldı.", "The program was removed from this PC."),
                        L("Kapat", "Close"), null, null);
                }, AskRemove));
        }

        /// <summary>Installs without a question, because the user already chose it in the program. False: the window must
        /// be shown, it explains what went wrong. The old version is then still installed.</summary>
        public bool Update(int process)
        {
            try { using (var p = Process.GetProcessById(process)) p.WaitForExit(60000); }
            catch (ArgumentException) { }           // it has closed already
            bool done = false;
            if (installer.IsDowngrade) return false;
            Try(() =>
            {
                installer.Install(File.Exists(installer.DesktopLink));
                done = true;
                installer.Open(installer.Program);
                Close();
            }, AskInstall);
            return done;
        }

        void Try(Action work, Action again)
        {
            try { work(); }
            catch (InUseException)
            {
                Show(L("Program açık", "The program is open"),
                    L("Mac+Win Disk Bridge'i kapatıp yeniden deneyin. Bağlı bir sürücü varsa önce ayırın.",
                      "Close Mac+Win Disk Bridge and try again. If a drive is mounted, unmount it first."),
                    L("Vazgeç", "Cancel"), L("Yeniden dene", "Try again"), () => Try(work, again));
            }
            catch (Exception e)
            {
                Show(uninstall ? L("Kaldırılamadı", "Could not remove") : L("Kurulamadı", "Could not install"), e.Message,
                    L("Kapat", "Close"), L("Geri", "Back"), again);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            var installer = new Installer();
            Func<string, bool> has = x => args.Contains(x, StringComparer.OrdinalIgnoreCase);
            bool uninstall = has("/uninstall") || installer.RunsAsUninstaller;
            if (has("/quiet"))
            {
                try
                {
                    if (!uninstall && installer.IsDowngrade && !has("/downgrade")) return 2;
                    if (!uninstall) installer.Install(!has("/nodesktop"));
                    else if (installer.Uninstall()) installer.FinishRemoval();
                    return 0;
                }
                catch (Exception) { return 1; }
            }
            bool tr = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
            var application = new Application();
            var window = new SetupWindow(installer, uninstall, tr);
            int at = Array.FindIndex(args, x => x.Equals("/update", StringComparison.OrdinalIgnoreCase)), process;
            if (!uninstall && at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out process) && window.Update(process)) return 0;
            application.Run(window);
            return 0;
        }
    }
}
