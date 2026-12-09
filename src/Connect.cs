using System;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

namespace OucAutoNet
{
    internal static class Connect
    {
        internal enum Access { Online, NeedsBinding, Submitted, PortalOnline }

        internal static Access CheckAccess(Settings settings, IPAddress ip, Func<bool> online, Func<Uri, string> read)
        {
            if (online()) return Access.Online;
            if (settings.Ssid == Defaults.Auto) return Access.NeedsBinding;
            return Portal.LoginIfNeeded(settings, ip, read) ? Access.Submitted : Access.PortalOnline;
        }

        private static void Report(string message)
        {
            File.WriteAllText(Defaults.StatusFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message);
        }

        internal static string LastStatus()
        {
            try
            {
                using (var file = new FileStream(Defaults.StatusFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file)) return reader.ReadToEnd();
            }
            catch (FileNotFoundException) { return ""; }
            catch (DirectoryNotFoundException) { return ""; }
        }

        private static bool TryNetwork(Settings settings)
        {
            Report("正在连接 " + settings.Ssid + "，等待无线网卡和 IPv4 地址。");
            IPAddress ip;
            using (var wifi = new Wifi()) { ip = wifi.Join(settings); }
            if (ip == null)
            {
                Report("等待 " + settings.Ssid + " 信号或 DHCP 分配地址，将重试。");
                return false;
            }

            var http = new WifiHttp(ip);
            Func<bool> online = () => http.Online() && Wifi.IsConnected(settings.Adapter, settings.Ssid);
            Func<Uri, string> read = uri => {
                if (!Wifi.IsConnected(settings.Adapter, settings.Ssid)) throw new WebException("所选 Wi-Fi 已断开。");
                return http.Read(uri);
            };
            Access access = CheckAccess(settings, ip, online, read);
            if (access == Access.Online) return true;
            if (access == Access.NeedsBinding)
            {
                Report("已连上 OUC-AUTO，外网探测未通过。请确认这块网卡已在学校认证网页完成首次绑定。");
                return false;
            }
            if (access == Access.Submitted)
            {
                Report("学校门户已接受登录，正在复查外网。");
                Thread.Sleep(2000);
                if (online()) return true;
            }
            Report("学校门户显示在线，外网探测尚未通过，将重试。");
            return false;
        }

        public static int Run()
        {
            try
            {
                Settings settings = new Startup().Read();
                if (settings == null) return 2;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                while (true)
                {
                    try
                    {
                        if (TryNetwork(settings))
                        {
                            Report("已通过 " + settings.Ssid + " 访问外网。此次开机联网已完成。");
                            return 0;
                        }
                    }
                    catch (WebException error) { Report("暂时无法访问校园认证服务（" + error.Status + "），将重试。"); }
                    catch (Win32Exception error) { Report("无线网卡或 WLAN 服务尚未就绪（" + error.NativeErrorCode + "），将重试。"); }
                    catch (COMException error) { Report("Windows 网络状态暂不可用（" + error.ErrorCode + "），将重试。"); }
                    Thread.Sleep(Defaults.RetrySeconds * 1000);
                }
            }
            catch (InvalidDataException error) { Report(error.Message); return 2; }
            catch (Exception error)
            {
                // 保留错误类型供定位，避免将携带登录参数的原始异常写入文件。
                Report("联网任务停止（" + error.GetType().Name + "）。请重新运行配置程序。");
                return 1;
            }
        }
    }
}
