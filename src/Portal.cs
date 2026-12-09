using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OucAutoNet
{
    internal sealed class WifiHttp
    {
        private readonly IPAddress localIp;
        public WifiHttp(IPAddress ip) { localIp = ip; }

        public string Read(Uri uri)
        {
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            request.KeepAlive = false;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Timeout = request.ReadWriteTimeout = Defaults.RequestSeconds * 1000;
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            request.UserAgent = "OUC-AutoNet/1.0";
            if (uri.Scheme == "https") request.Referer = "https://" + uri.Host + "/a79.htm";
            // 同时有网线或 VPN 时，外网探测与校园认证都使用目标无线网卡的 IPv4。
            request.ServicePoint.BindIPEndPointDelegate = delegate(ServicePoint point, IPEndPoint remote, int retry) {
                if (remote.AddressFamily != AddressFamily.InterNetwork || retry != 0)
                    throw new SocketException((int)SocketError.AddressNotAvailable);
                return new IPEndPoint(localIp, 0);
            };
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new WebException("HTTP " + (int)response.StatusCode);
                    string charset = Regex.Match(response.ContentType, @"\bcharset\s*=\s*['""]?([\w-]+)", RegexOptions.IgnoreCase).Groups[1].Value;
                    Encoding encoding = charset == "" ? Encoding.UTF8 : Encoding.GetEncoding(charset);
                    using (var reader = new StreamReader(response.GetResponseStream(), encoding))
                        return reader.ReadToEnd();
                }
            }
            catch (WebException error)
            {
                var response = error.Response as HttpWebResponse;
                if (response == null) throw;
                using (response) { throw new WebException("HTTP " + (int)response.StatusCode); }
            }
        }

        public bool Online()
        {
            try { return Read(new Uri(Defaults.Probe)).Trim() == "Microsoft Connect Test"; }
            catch (WebException) { return false; }
        }
    }

    internal static class Portal
    {
        private static string Field(string html, string name)
        {
            return Regex.Match(html, @"\b" + name + @"\s*=\s*['""]([^'""]*)['""]").Groups[1].Value.Trim();
        }

        private static string Value(Dictionary<string, object> data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : "";
        }

        private static Dictionary<string, object> Call(Func<Uri, string> read, Uri endpoint, Dictionary<string, string> fields)
        {
            fields.Add("callback", "dr1003");
            fields.Add("jsVersion", "4.1");
            fields.Add("lang", "zh-cn");
            fields.Add("v", (DateTime.UtcNow.Ticks % 10000).ToString(CultureInfo.InvariantCulture));
            string query = string.Join("&", fields.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
            string reply = read(new UriBuilder(endpoint) { Query = query }.Uri).Trim().TrimStart('\uFEFF');
            var jsonp = Regex.Match(reply, @"^dr1003\s*\((.*)\)\s*;?\s*$", RegexOptions.Singleline);
            string json = jsonp.Success ? jsonp.Groups[1].Value : reply;
            // 只解析数据，错误提示不回显可能包含账号或密码的门户原文。
            try
            {
                var data = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                if (data != null) return data;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            throw new InvalidDataException("学校门户返回的数据格式已变化。");
        }

        public static bool LoginIfNeeded(Settings settings, IPAddress localIp, Func<Uri, string> read)
        {
            if (settings.PortalHost != Defaults.ThreeCampuses && settings.PortalHost != Defaults.WestCoast)
                throw new InvalidDataException("请选择实验室所在校区。");
            var home = new Uri("https://" + settings.PortalHost + "/");
            string page = read(home);
            string pageId = Regex.Match(page, @"Dr\.COMWebLoginID_(\d+)\.htm", RegexOptions.IgnoreCase).Groups[1].Value;
            if (pageId == "1") return false;
            if (pageId != "0")
                throw new InvalidDataException("未识别出该校区的校园网上网登录页，请核对校区。");

            // 两个校区组的方案名不同，每次读取学校页面公布的端口和认证参数。
            string script = read(new Uri(home, "a41.js"));
            string program = Regex.Match(script, @"\bname\s*:\s*['""]([\w-]+)['""]").Groups[1].Value;
            int port;
            if (program == "" || !int.TryParse(Regex.Match(script, @"\benHTTPSPort\s*=\s*(\d+)").Groups[1].Value, out port)
                || port < 1 || port > 65535)
                throw new InvalidDataException("学校认证脚本未提供有效的 HTTPS 端口和方案名。");
            var api = new UriBuilder(home) { Port = port, Path = "/eportal/portal/" }.Uri;
            string ip = localIp.ToString();
            foreach (string name in new[] { "v46ip", "ss5", "v4ip" })
            {
                IPAddress observed;
                if (IPAddress.TryParse(Field(page, name), out observed) && observed.AddressFamily == AddressFamily.InterNetwork
                    && !observed.Equals(IPAddress.Any)) { ip = observed.ToString(); break; }
            }
            string vlan = Field(page, "vlanid");
            string mac = Field(page, "ss4").Replace(":", "").Replace("-", "");
            var config = Call(read, new Uri(api, "page/loadConfig"), new Dictionary<string, string> {
                { "program_index", program }, { "wlan_vlan_id", vlan == "" ? "1" : vlan },
                { "wlan_user_ip", ip }, { "wlan_user_ipv6", "" }, { "wlan_user_ssid", "" },
                { "wlan_user_areaid", "" }, { "wlan_ac_ip", "" }, { "wlan_ap_mac", "000000000000" },
                { "gw_id", "000000000000" }
            });
            object raw;
            var data = config.TryGetValue("data", out raw) ? raw as Dictionary<string, object> : null;
            if (data == null) throw new InvalidDataException("学校门户未返回认证配置。");
            string method = Value(data, "login_method");
            if (method != "1" && method != "9") throw new InvalidDataException("学校门户当前的认证方式需要更新程序。");
            string account = (Value(data, "account_prefix") == "1" ? ",0," : "") + settings.Account + Value(data, "account_suffix");
            var answer = Call(read, new Uri(api, "login"), new Dictionary<string, string> {
                { "login_method", method }, { "user_account", account }, { "user_password", settings.Password },
                { "wlan_user_ip", ip }, { "wlan_user_ipv6", "" },
                { "wlan_user_mac", Regex.IsMatch(mac, "^[0-9A-Fa-f]{12}$") ? mac : "000000000000" },
                { "wlan_ac_ip", "" }, { "wlan_ac_name", "" }, { "terminal_type", "1" }
            });
            string result = Value(answer, "result");
            if (result == "1" || result == "ok") return true;
            if (Value(answer, "ret_code") == "2" && Value(answer, "msg").Contains("已经在线")) return false;
            throw new InvalidDataException("校园网未接受登录。请在学校网页核对账号、密码、余额及设备数，然后重新配置。");
        }
    }
}
