// Installs and removes the program. Every location is a field so that the tests never touch the real system.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace MacWinDiskBridge.Setup
{
    /// <summary>The installed program is still running.</summary>
    public class InUseException : Exception
    {
        public InUseException() : base("Mac+Win Disk Bridge is running.") { }
    }

    public class Installer
    {
        public const string KeyName = "MacWinDiskBridge";
        public const string Url = "https://github.com/ruacoronal/mac-win-disk-bridge";

        // Program Files, not a user folder: the program always runs as administrator, so ordinary programs
        // must not be able to replace it.
        public string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), KeyName);
        public string StartMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        public string Desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        public RegistryKey Root = Registry.LocalMachine;
        public string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + KeyName;
        /// <summary>Puts back the WebClient limits if the program could not (crash while a drive was mounted).</summary>
        public WebClientSinir Limits = new WebClientSinir();
        /// <summary>The running setup file; it is copied next to the program as the uninstaller.</summary>
        public string Self = Assembly.GetExecutingAssembly().Location;

        public string Program { get { return Path.Combine(Folder, "MacWinDiskBridge.exe"); } }
        /// <summary>The command line tool.</summary>
        public string Cli { get { return Path.Combine(Folder, "mwdb.exe"); } }
        public string Uninstaller { get { return Path.Combine(Folder, "Uninstall.exe"); } }
        public string StartLink { get { return Path.Combine(StartMenu, Uygulama.Ad + ".lnk"); } }
        /// <summary>Where the program puts the setup file of an update.</summary>
        public string UpdateFolder { get { return Path.Combine(Folder, "update"); } }
        /// <summary>Opens the program after an update; the tests replace it.</summary>
        public Action<string> Open = file => Process.Start(file);
        public string DesktopLink { get { return Path.Combine(Desktop, Uygulama.Ad + ".lnk"); } }
        public bool RunsAsUninstaller { get { return Same(Self, Uninstaller); } }

        /// <summary>Version that is installed now, or null.</summary>
        public string Installed
        {
            get
            {
                using (var k = Root.OpenSubKey(UninstallKey))
                    return k == null || !File.Exists(Program) ? null : k.GetValue("DisplayVersion") as string;
            }
        }

        /// <summary>True if a newer version is installed: a disk written by it may need that version.</summary>
        public bool IsDowngrade
        {
            get
            {
                Version have, mine;
                return Version.TryParse(Installed, out have) && Version.TryParse(Uygulama.Surum, out mine) && have > mine;
            }
        }

        public void Install(bool desktopLink)
        {
            bool fresh = !File.Exists(Program);
            ThrowIfRunning();
            try
            {
                Directory.CreateDirectory(Folder);
                byte[] payload = Payload("app.exe"), cli = Payload("mwdb.exe");
                Put(Program, payload);
                Put(Cli, cli);
                if (!RunsAsUninstaller) Put(Uninstaller, File.ReadAllBytes(Self));
                Shortcut.Create(StartLink, Program, Folder, "Mac (HFS+, APFS)");
                if (desktopLink) Shortcut.Create(DesktopLink, Program, Folder, "Mac (HFS+, APFS)");
                else Delete(DesktopLink);
                using (var k = Root.CreateSubKey(UninstallKey))
                {
                    k.SetValue("DisplayName", Uygulama.Ad);
                    k.SetValue("DisplayVersion", Uygulama.Surum);
                    k.SetValue("Publisher", "Mac+Win Disk Bridge contributors");
                    k.SetValue("DisplayIcon", Program);
                    k.SetValue("InstallLocation", Folder);
                    k.SetValue("URLInfoAbout", Url);
                    k.SetValue("UninstallString", "\"" + Uninstaller + "\" /uninstall");
                    k.SetValue("QuietUninstallString", "\"" + Uninstaller + "\" /uninstall /quiet");
                    k.SetValue("EstimatedSize", (int)((payload.Length + cli.Length + new FileInfo(Uninstaller).Length) / 1024), RegistryValueKind.DWord);
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            }
            catch
            {
                if (fresh) try { Remove(); } catch (Exception) { }      // the first error is the one to report
                throw;
            }
        }

        /// <summary>
        /// Removes only what Install created. Settings and the records of interrupted disk writes in the user's
        /// profile stay, because a disk may still need them. Returns true if FinishRemoval must run at exit.
        /// </summary>
        public bool Uninstall()
        {
            ThrowIfRunning();
            return Remove();
        }

        bool Remove()
        {
            Delete(StartLink);
            Delete(DesktopLink);
            if (Directory.Exists(Folder))
            {
                Delete(Program);
                Delete(Program + ".new");
                Delete(Cli);
                Delete(Cli + ".new");
                Delete(Uninstaller + ".new");
                Delete(Path.Combine(UpdateFolder, "MacWinDiskBridge-Setup.exe"));
                if (Directory.Exists(UpdateFolder) && !Directory.EnumerateFileSystemEntries(UpdateFolder).Any()) Directory.Delete(UpdateFolder);
                if (!RunsAsUninstaller) Delete(Uninstaller);
            }
            Root.DeleteSubKeyTree(UninstallKey, false);
            try { Limits.GeriAl(Ayarlar.Al("webclient", "")); }
            catch (Exception) { }       // no reason to keep the program installed
            if (RunsAsUninstaller) return true;
            if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
            return false;
        }

        /// <summary>Like File.Delete, but a missing folder is not an error either, so a rollback never stops halfway.</summary>
        static void Delete(string path) { if (File.Exists(path)) File.Delete(path); }

        /// <summary>A running file cannot delete itself: a hidden command waits for this process, then does it.</summary>
        public Process FinishRemoval()
        {
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            Environment.CurrentDirectory = system;                      // do not keep the folder busy
            string ping = "\"" + Path.Combine(system, "ping.exe") + "\" -n 2 127.0.0.1 >nul";
            return Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(system, "cmd.exe"),
                Arguments = "/d /s /c \"(for /l %i in (1,1,30) do @if exist \"" + Uninstaller + "\" (del /f /q \"" + Uninstaller +
                    "\" 2>nul & " + ping + ")) & rmdir \"" + Folder + "\" 2>nul\"",
                WorkingDirectory = system, UseShellExecute = false, CreateNoWindow = true
            });
        }

        void ThrowIfRunning()
        {
            foreach (string file in new[] { Program, Cli }.Where(File.Exists))
                try { using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
                catch (IOException) { throw new InUseException(); }
        }

        static byte[] Payload(string name)
        {
            using (var s = typeof(Installer).Assembly.GetManifestResourceStream(name))
            using (var m = new MemoryStream())
            {
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        /// <summary>Writes beside the target, reads it back, then swaps, so an old version survives a failure.</summary>
        static void Put(string path, byte[] data)
        {
            string temp = path + ".new";
            using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                f.Write(data, 0, data.Length);
                f.Flush(true);
            }
            using (var h = SHA256.Create())
                if (!h.ComputeHash(File.ReadAllBytes(temp)).SequenceEqual(h.ComputeHash(data)))
                    throw new IOException(path);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        static bool Same(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
    }

    public static class Shortcut
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        public static void Create(string link, string target, string folder, string description)
        {
            var l = (IShellLinkW)new ShellLink();
            l.SetPath(target);
            l.SetWorkingDirectory(folder);
            l.SetDescription(description);
            l.SetIconLocation(target, 0);
            ((IPersistFile)l).Save(link, true);
        }

        public static string Target(string link)
        {
            var l = (IShellLinkW)new ShellLink();
            ((IPersistFile)l).Load(link, 0);
            var s = new StringBuilder(1024);
            l.GetPath(s, s.Capacity, IntPtr.Zero, 0);
            return s.ToString();
        }
    }
}
