// A registry of its own in a file (an "application hive"): tests that need registry keys use it,
// so nothing is ever written to the registry of Windows or of the user.
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

static class PrivateHive
{
    [DllImport("advapi32", CharSet = CharSet.Unicode)]
    static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle key, int access, int options, int reserved);

    /// <summary>Windows unloads it when the last key is closed.</summary>
    public static RegistryKey Open(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        SafeRegistryHandle h;
        int e = RegLoadAppKeyW(file, out h, 0xF003F, 0, 0);
        if (e != 0) throw new System.ComponentModel.Win32Exception(e);
        return RegistryKey.FromHandle(h);
    }
}
