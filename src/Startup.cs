using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Threading;

namespace OucAutoNet
{
    internal sealed class Startup
    {
        private readonly dynamic service;
        private readonly dynamic folder;
        private const int ServiceAccount = 5;
        private const string SystemSid = "S-1-5-18";
        private const string TaskAccess = "D:P(A;;FA;;;SY)(A;;FA;;;BA)";

        public Startup()
        {
            service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            service.Connect();
            folder = service.GetFolder(@"\");
        }

        private dynamic Find()
        {
            try { return folder.GetTask(Defaults.TaskName); }
            catch (Exception error)
            {
                if (error.HResult != unchecked((int)0x80070002)) throw;
                return null;
            }
        }

        public Settings Read()
        {
            dynamic task = Find();
            return task == null ? null : Settings.Unpack((string)task.Definition.Data);
        }

        internal static dynamic Definition(dynamic scheduler, Settings settings)
        {
            dynamic task = scheduler.NewTask(0);
            task.RegistrationInfo.Description = settings.Monitor
                ? "开机连接所选海大校园网，持续检测并在掉线后恢复连接。"
                : "在 Windows 登录前连接所选海大校园网，联网后退出。";
            task.Principal.UserId = SystemSid;
            task.Principal.LogonType = ServiceAccount;
            task.Triggers.Create(8); // TASK_TRIGGER_BOOT，在系统启动时执行。
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.RunOnlyIfNetworkAvailable = false;
            task.Settings.ExecutionTimeLimit = "PT0S";
            task.Settings.MultipleInstances = 2; // IgnoreNew
            dynamic action = task.Actions.Create(0);
            action.Path = Defaults.Worker;
            action.Arguments = "--boot";
            task.Data = settings.Pack();
            return task;
        }

        private static void Stop(dynamic task)
        {
            if (task == null || ((int)task.State != 4 && (int)task.State != 2)) return;
            task.Stop(0);
            Stopwatch clock = Stopwatch.StartNew();
            while ((int)task.State == 4 || (int)task.State == 2)
            {
                if (clock.Elapsed.TotalSeconds >= Defaults.StopTimeoutSeconds)
                    throw new IOException("上次联网任务尚未停止，请稍后重试。");
                Thread.Sleep(Defaults.StopPollMilliseconds);
            }
        }

        private static FileStream OpenStoppedImage(string path)
        {
            // 任务变为“就绪”时进程可能仍在退出。Windows 会拒绝打开仍被执行的 EXE 的写句柄。
            // 保持句柄直到改名或删除完成，避免检查与文件操作之间又启动旧程序。
            var clock = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.Open, FileSystemRights.WriteData | FileSystemRights.Delete,
                        FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None);
                }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (IOException error)
                {
                    const int sharingViolation = unchecked((int)0x80070020);
                    if (error.HResult != sharingViolation) throw;
                    if (clock.Elapsed.TotalSeconds >= Defaults.StopTimeoutSeconds)
                        throw new IOException("等待文件解除占用超时：" + path, error);
                    Thread.Sleep(Defaults.StopPollMilliseconds);
                }
            }
        }

        private static void DeleteStoppedImage(string path)
        {
            using (var image = OpenStoppedImage(path))
                if (image != null) File.Delete(path);
        }

        private static Mutex EditLock()
        {
            bool created;
            var mutex = new Mutex(false, Defaults.EditMutexName, out created);
            if (created) return mutex;
            mutex.Dispose();
            throw new InvalidOperationException("另一个窗口正在修改开机联网设置。");
        }

        public void Install(Settings settings)
        {
            using (EditLock())
            {
                dynamic definition = Definition(service, settings);
                dynamic oldTask = Find();
                Directory.CreateDirectory(Defaults.Directory);
                string source = Assembly.GetExecutingAssembly().Location;
                string stage = Defaults.Worker + ".new";
                string backup = Defaults.Worker + ".old";
                bool copy = !string.Equals(source, Defaults.Worker, StringComparison.OrdinalIgnoreCase);
                bool replace = File.Exists(Defaults.Worker);
                try
                {
                    if (copy) File.Copy(source, stage, true);
                    Stop(oldTask);
                    if (copy)
                    {
                        if (replace)
                        {
                            using (OpenStoppedImage(Defaults.Worker))
                            {
                                // 旧版本可能留下仍被占用的 .old。先释放旧备份，再创建本次的回滚副本。
                                DeleteStoppedImage(backup);
                                File.Replace(stage, Defaults.Worker, backup);
                            }
                        }
                        else File.Move(stage, Defaults.Worker);
                    }
                    try
                    {
                        // 一次注册同时提交账号、网卡和开机触发器。任务仅对管理员和 SYSTEM 可读。
                        folder.RegisterTaskDefinition(Defaults.TaskName, definition, 6, SystemSid, null, ServiceAccount, TaskAccess);
                    }
                    catch
                    {
                        if (copy && replace) File.Replace(backup, Defaults.Worker, null);
                        if (copy && !replace) File.Delete(Defaults.Worker);
                        throw;
                    }
                    DeleteStoppedImage(backup);
                    File.Delete(Defaults.StatusFile);
                }
                finally { File.Delete(stage); }
            }
        }

        public void StartNow()
        {
            using (EditLock()) { folder.GetTask(Defaults.TaskName).Run(null); }
        }

        public void Remove()
        {
            using (EditLock())
            {
                dynamic task = Find();
                Stop(task);
                using (OpenStoppedImage(Defaults.Worker))
                using (OpenStoppedImage(Defaults.Worker + ".old"))
                {
                    if (task != null) folder.DeleteTask(Defaults.TaskName, 0);
                    if (!Directory.Exists(Defaults.Directory)) return;
                    foreach (string path in new[] { Defaults.Worker, Defaults.Worker + ".new", Defaults.Worker + ".old", Defaults.StatusFile })
                        File.Delete(path);
                }
                if (Directory.GetFileSystemEntries(Defaults.Directory).Length == 0)
                    Directory.Delete(Defaults.Directory);
            }
        }
    }
}
