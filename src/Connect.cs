using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

namespace OucAutoNet
{
    internal static class Connect
    {
        private static string lastMessage;

        internal static Access CheckAccess(Settings settings, IPAddress ip, Func<bool> online, Func<Uri, string> read, Portal portal)
        {
            if (online()) return Access.Online;
            if (!settings.HasCredentials)
            {
                if (settings.Ssid == Defaults.Auto) return Access.NeedsBinding;
                throw new InvalidDataException("OUC-WIFI 缺少校园网账号或密码，请重新配置。");
            }
            return portal.LoginIfNeeded(settings, ip, read);
        }

        private static void Report(string message)
        {
            if (message == lastMessage) return;
            File.WriteAllText(Defaults.StatusFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message);
            lastMessage = message;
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

        private static bool AdapterOnline(Guid adapter)
        {
            // 稳定在线时只从配置的网卡探测外网，不切 Wi-Fi、不访问认证门户。
            try
            {
                IPAddress ip = Wifi.Address(adapter);
                return ip != null && new WifiHttp(ip).Online();
            }
            catch (Win32Exception) { return false; }
        }

        private static bool TryNetwork(Settings settings, Portal portal)
        {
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
            Access access = CheckAccess(settings, ip, online, read, portal);
            if (access == Access.Online) return true;
            if (access == Access.NeedsBinding)
            {
                Report("已连上 OUC-AUTO，外网尚未恢复。请确认网卡绑定。若门户要求重新登录，可在配置中启用账号补登。");
                return false;
            }
            if (access == Access.DeviceLimit || access == Access.CoolingDown)
            {
                string reason = access == Access.DeviceLimit ? "校园网提示在线设备数已达上限。" : "刚尝试过校园网登录。";
                Report(reason + "仍会检查外网，两次自动登录至少间隔 " + Defaults.LoginCooldownSeconds + " 秒。");
                return false;
            }
            if (access == Access.Rejected)
            {
                const string rejected = "校园网未接受登录，已暂停提交账号。请核对账号、密码和余额，重新保存配置后再试。";
                if (!settings.Monitor) throw new InvalidDataException(rejected);
                Report(rejected);
                return false;
            }
            if (access == Access.Submitted)
            {
                Report("学校门户已接受登录，正在复查外网。");
                SleepSeconds(Defaults.LoginSettleSeconds);
                if (online()) return true;
                Report("学校门户已接受登录，外网探测尚未通过，将重试。");
                return false;
            }
            Report("学校门户显示在线，外网探测尚未通过，将重试。");
            return false;
        }

        private static void SleepSeconds(int seconds) { Thread.Sleep(TimeSpan.FromSeconds(seconds)); }

        internal static void RunLoop(Settings settings, Func<bool> recover, Func<bool> online, Action<int> wait, Action<string> report)
        {
            report("正在连接 " + settings.Ssid + "，等待无线网卡和 IPv4 地址。");
            while (true)
            {
                try
                {
                    if (recover())
                    {
                        string connected = "已通过 " + settings.Ssid + " 访问外网。";
                        report(connected + (settings.Monitor ? "正在后台监测。" : "此次开机联网已完成。"));
                        if (!settings.Monitor) return;

                        // 一次探测失败只触发复查。两次都失败才返回恢复流程，成功后继续监测。
                        while (true)
                        {
                            wait(Defaults.MonitorSeconds);
                            if (online()) continue;
                            wait(Defaults.ConfirmSeconds);
                            if (!online()) break;
                        }
                        report("所选无线网卡连续两次无法访问外网，正在恢复 " + settings.Ssid + "。");
                        continue;
                    }
                }
                catch (WebException error) { report("暂时无法访问校园认证服务（" + error.Status + "），将重试。"); }
                catch (Win32Exception error) { report("无线网卡或 WLAN 服务尚未就绪（" + error.NativeErrorCode + "），将重试。"); }
                catch (COMException error) { report("Windows 网络状态暂不可用（" + error.ErrorCode + "），将重试。"); }
                catch (InvalidDataException error)
                {
                    if (!settings.Monitor) throw;
                    report(error.Message + " 稍后复查。");
                }
                wait(Defaults.RetrySeconds);
            }
        }

        public static int Run()
        {
            try
            {
                Settings settings = new Startup().Read();
                if (settings == null) return 2;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                var clock = Stopwatch.StartNew();
                var portal = new Portal(() => clock.Elapsed);
                RunLoop(settings, () => TryNetwork(settings, portal), () => AdapterOnline(settings.Adapter), SleepSeconds, Report);
                return 0;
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
