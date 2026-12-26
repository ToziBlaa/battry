using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace BatterieWidget
{
    /// <summary>État d'un périphérique affiché dans le widget.</summary>
    public class DeviceStatus
    {
        public string Name;
        public int Percent;          // -1 = inconnu
        public bool Charging;
        public string Connection;    // "Bluetooth" ou "USB"
    }

    /// <summary>Lit la batterie des manettes DualSense et DualSense Edge en HID.</summary>
    public static class DualSense
    {
        const ushort SONY = 0x054C;

        public static List<DeviceStatus> Read()
        {
            var found = new List<DeviceStatus>();
            foreach (string path in HidPaths())
            {
                // Filtre sur le chemin : on n'ouvre que les périphériques Sony DualSense.
                string p = path.ToLowerInvariant();
                if (p.IndexOf("054c") < 0 || (p.IndexOf("0ce6") < 0 && p.IndexOf("0df2") < 0)) continue;
                try
                {
                    DeviceStatus status = ReadOne(path);
                    if (status != null) found.Add(status);
                }
                catch (Exception) { /* manette éteinte pendant la lecture */ }
            }
            return found;
        }

        static DeviceStatus ReadOne(string path)
        {
            SafeFileHandle handle = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (handle.IsInvalid) return null;

            using (handle)
            {
                var attr = new HIDD_ATTRIBUTES();
                attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                if (!HidD_GetAttributes(handle, ref attr) || attr.VendorID != SONY) return null;
                if (attr.ProductID != 0x0CE6 && attr.ProductID != 0x0DF2) return null;

                IntPtr preparsed;
                if (!HidD_GetPreparsedData(handle, out preparsed)) return null;
                var caps = new HIDP_CAPS();
                HidP_GetCaps(preparsed, ref caps);
                HidD_FreePreparsedData(preparsed);
                if (caps.InputReportByteLength < 64) return null;

                bool bluetooth = caps.InputReportByteLength > 64;
                using (var stream = new FileStream(handle, FileAccess.Read, caps.InputReportByteLength, true))
                {
                    var report = new byte[caps.InputReportByteLength];
                    bool askedFullReport = false;

                    for (int attempt = 0; attempt < 40; attempt++)
                    {
                        Task<int> read = stream.ReadAsync(report, 0, report.Length);
                        if (!read.Wait(1000)) return null;

                        if (!bluetooth && report[0] == 0x01) return Decode(report[53], "USB");
                        if (bluetooth && report[0] == 0x31) return Decode(report[54], "Bluetooth");

                        // En Bluetooth la manette envoie d'abord un rapport réduit sans batterie.
                        // Lire le rapport de calibration la fait passer en rapport complet.
                        if (bluetooth && !askedFullReport)
                        {
                            var feature = new byte[Math.Max((int)caps.FeatureReportByteLength, 41)];
                            feature[0] = 0x05;
                            HidD_GetFeature(handle, feature, feature.Length);
                            askedFullReport = true;
                        }
                    }
                }
            }
            return null;
        }

        static DeviceStatus Decode(byte raw, string connection)
        {
            int level = raw & 0x0F;   // 0 à 10
            int state = raw >> 4;     // 0 décharge, 1 charge, 2 pleine, le reste = erreur

            var status = new DeviceStatus();
            status.Name = "DualSense";
            status.Connection = connection;
            status.Charging = state == 1;
            if (state == 0 || state == 1) status.Percent = Math.Min(level * 10 + 5, 100);
            else if (state == 2) status.Percent = 100;
            else status.Percent = -1;
            return status;
        }

        static List<string> HidPaths()
        {
            var paths = new List<string>();
            Guid hid;
            HidD_GetHidGuid(out hid);
            IntPtr set = SetupDiGetClassDevs(ref hid, IntPtr.Zero, IntPtr.Zero, 0x12); // présents + interfaces
            if (set == new IntPtr(-1)) return paths;
            try
            {
                var iface = new SP_DEVICE_INTERFACE_DATA();
                iface.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref iface); i++)
                {
                    int needed;
                    SetupDiGetDeviceInterfaceDetail(set, ref iface, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                    IntPtr detail = Marshal.AllocHGlobal(needed);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref iface, detail, needed, out needed, IntPtr.Zero))
                            paths.Add(Marshal.PtrToStringUni(IntPtr.Add(detail, 4)));
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)]
            public ushort[] Rest;
        }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, ref HIDP_CAPS caps);
        [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buffer, int length);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, uint index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    }
}
