using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Networking.Connectivity;

namespace OucAutoNet
{
    internal sealed class Radio
    {
        public Guid Id;
        public string Name;
        public override string ToString() { return Name; }
    }

    internal sealed class Wifi : IDisposable
    {
        private readonly IntPtr handle;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InterfaceInfo
        {
            public Guid Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Connection
        {
            public int Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid, Bssids;
            public int BssType, Flags;
        }

        [DllImport("wlanapi.dll")]
        private static extern int WlanOpenHandle(int version, IntPtr reserved, out int negotiated, out IntPtr client);
        [DllImport("wlanapi.dll")]
        private static extern int WlanCloseHandle(IntPtr client, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        private static extern int WlanEnumInterfaces(IntPtr client, IntPtr reserved, out IntPtr interfaces);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int WlanGetProfile(IntPtr client, ref Guid id, string name, IntPtr reserved,
            out IntPtr xml, ref int flags, out int access);
        [DllImport("wlanapi.dll")]
        private static extern int WlanConnect(IntPtr client, ref Guid id, ref Connection parameters, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr memory);

        private static void Check(int code)
        {
            if (code != 0) throw new Win32Exception(code);
        }

        public Wifi()
        {
            int negotiated;
            Check(WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle));
        }

        public void Dispose() { WlanCloseHandle(handle, IntPtr.Zero); }

        public List<Radio> Radios()
        {
            IntPtr list;
            Check(WlanEnumInterfaces(handle, IntPtr.Zero, out list));
            try
            {
                var radios = new List<Radio>();
                int count = Marshal.ReadInt32(list);
                int size = Marshal.SizeOf(typeof(InterfaceInfo));
                for (int i = 0; i < count; i++)
                {
                    var info = (InterfaceInfo)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * size), typeof(InterfaceInfo));
                    radios.Add(new Radio { Id = info.Id, Name = info.Description });
                }
                return radios;
            }
            finally { WlanFreeMemory(list); }
        }

        internal static string TemporaryProfile(string ssid)
        {
            // 首次连接使用临时的开放网络配置。固定网卡地址便于 OUC-AUTO 识别已绑定设备。
            return "<WLANProfile xmlns='http://www.microsoft.com/networking/WLAN/profile/v1'>" +
                "<name>" + ssid + "</name><SSIDConfig><SSID><name>" + ssid + "</name></SSID></SSIDConfig>" +
                "<connectionType>ESS</connectionType><connectionMode>manual</connectionMode>" +
                "<MSM><security><authEncryption><authentication>open</authentication><encryption>none</encryption>" +
                "<useOneX>false</useOneX></authEncryption></security></MSM>" +
                "<MacRandomization xmlns='http://www.microsoft.com/networking/WLAN/profile/v3'>" +
                "<enableRandomization>false</enableRandomization></MacRandomization></WLANProfile>";
        }

        private void Request(Guid adapter, string ssid)
        {
            int flags = 0, access;
            IntPtr xml;
            int code = WlanGetProfile(handle, ref adapter, ssid, IntPtr.Zero, out xml, ref flags, out access);
            if (code == 0) WlanFreeMemory(xml);
            else if (code != 1168) Check(code); // ERROR_NOT_FOUND 表示此网络尚无已保存配置。
            bool savedForMachine = code == 0 && (flags & 2) == 0;
            var parameters = new Connection {
                Mode = savedForMachine ? 0 : 1,
                Profile = savedForMachine ? ssid : TemporaryProfile(ssid),
                BssType = 1
            };
            Check(WlanConnect(handle, ref adapter, ref parameters, IntPtr.Zero));
        }

        internal static bool IsConnected(Guid adapter, string ssid)
        {
            // Wi-Fi 名称取自指定网卡的活动连接，不依赖 Windows 的显示语言或定位权限。
            return NetworkInformation.GetConnectionProfiles().Any(p =>
                p.IsWlanConnectionProfile && p.NetworkAdapter != null && p.NetworkAdapter.NetworkAdapterId == adapter &&
                p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None &&
                string.Equals(p.WlanConnectionProfileDetails.GetConnectedSsid(), ssid, StringComparison.Ordinal));
        }

        internal static IPAddress Address(Guid id)
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                string.Equals(n.Id, id.ToString("B"), StringComparison.OrdinalIgnoreCase));
            if (nic == null || nic.OperationalStatus != OperationalStatus.Up) return null;
            return nic.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork &&
                    a.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
                .Select(a => a.Address).FirstOrDefault(a => !a.ToString().StartsWith("169.254.", StringComparison.Ordinal));
        }

        public IPAddress Join(Settings settings)
        {
            if (!IsConnected(settings.Adapter, settings.Ssid)) Request(settings.Adapter, settings.Ssid);
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < Defaults.JoinSeconds)
            {
                if (IsConnected(settings.Adapter, settings.Ssid))
                {
                    IPAddress ip = Address(settings.Adapter);
                    if (ip != null) return ip;
                }
                Thread.Sleep(1000);
            }
            return null;
        }
    }
}
