using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace OucAutoNet
{
    internal static class Defaults
    {
        public const string Auto = "OUC-AUTO";
        public const string Wifi = "OUC-WIFI";
        public const string ThreeCampuses = "wxrz.ouc.edu.cn";
        public const string WestCoast = "xha.ouc.edu.cn";
        public const string Probe = "http://www.msftconnecttest.com/connecttest.txt";
        public const int RequestSeconds = 8;
        public const int JoinSeconds = 25;
        public const int RetrySeconds = 60;
        public const string TaskName = "OUC-AutoNet";
        public static readonly string Directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), TaskName);
        public static readonly string Worker = Path.Combine(Directory, "Connect.exe");
        public static readonly string StatusFile = Path.Combine(Directory, "last-run.txt");
    }

    internal sealed class Settings
    {
        public Guid Adapter { get; set; }
        public string Ssid { get; set; }
        public string PortalHost { get; set; }
        public string Account { get; set; }
        public string Password { get; set; }

        public string Pack()
        {
            // 开机时由 SYSTEM 解密，配置随计划任务共同创建、替换和删除。
            byte[] json = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
            return Convert.ToBase64String(ProtectedData.Protect(json, null, DataProtectionScope.LocalMachine));
        }

        public static Settings Unpack(string data)
        {
            byte[] json = ProtectedData.Unprotect(Convert.FromBase64String(data), null, DataProtectionScope.LocalMachine);
            return new JavaScriptSerializer().Deserialize<Settings>(Encoding.UTF8.GetString(json));
        }
    }
}
