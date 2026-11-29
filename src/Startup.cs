using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace PhotoFrame
{
    // "Start with Windows" = a per-user scheduled task that runs at sign-in.
    // (The classic HKCU\...\Run entry turned out to be skipped silently on some Windows 11 builds.)
    public static class Startup
    {
        const string TaskName = "DesktopWidgets";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string LegacyName = "PhotoFrameWidget";

        static string ExePath { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }

        public static bool IsEnabled()
        {
            string output;
            return SchTasks("/Query /TN \"" + TaskName + "\"", out output) == 0;
        }

        public static void Set(bool on)
        {
            RemoveLegacyRunEntry();
            if (on) CreateTask();
            else { string o; SchTasks("/Delete /TN \"" + TaskName + "\" /F", out o); }
        }

        // At launch: move an old Run-key setup to the task, and keep the task pointing at this exe.
        public static void Repair()
        {
            try
            {
                bool legacy = false, legacyDisabled = false;
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    legacy = k != null && k.GetValue(LegacyName) != null;
                using (var a = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                {
                    var v = a == null ? null : a.GetValue(LegacyName) as byte[];
                    legacyDisabled = v != null && v.Length > 0 && (v[0] & 1) == 1;
                }

                if (legacy)
                {
                    RemoveLegacyRunEntry();
                    if (!legacyDisabled) CreateTask();      // respect "Disabled" set in Task Manager
                    return;
                }
                if (IsEnabled()) CreateTask();              // refresh the path (the exe may have moved)
            }
            catch { }
        }

        static void RemoveLegacyRunEntry()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(LegacyName, false);
                using (var a = Registry.CurrentUser.OpenSubKey(ApprovedKey, true)) if (a != null) a.DeleteValue(LegacyName, false);
            }
            catch { }
        }

        static void CreateTask()
        {
            string user = Environment.UserDomainName + "\\" + Environment.UserName;
            string exe = ExePath;
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Description>Starts Desktop Widgets when you sign in.</Description></RegistrationInfo>\r\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + SecurityElement.Escape(user) + "</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + SecurityElement.Escape(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                "    <Enabled>true</Enabled>\r\n" +
                "    <Priority>5</Priority>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(exe) + "</Command>" +
                "<WorkingDirectory>" + SecurityElement.Escape(Path.GetDirectoryName(exe)) + "</WorkingDirectory></Exec></Actions>\r\n" +
                "</Task>\r\n";
            string tmp = Path.Combine(Path.GetTempPath(), "DesktopWidgets.task.xml");
            try
            {
                File.WriteAllText(tmp, xml, Encoding.Unicode);
                string o;
                SchTasks("/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F", out o);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        static int SchTasks(string args, out string output)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit(15000);
                    return p.HasExited ? p.ExitCode : -1;
                }
            }
            catch { return -1; }
        }
    }
}
