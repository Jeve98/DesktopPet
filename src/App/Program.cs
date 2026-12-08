using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("DesktopPet")]
[assembly: AssemblyDescription("바탕화면을 돌아다니는 펫")]
[assembly: AssemblyProduct("DesktopPet")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: ComVisible(false)]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace DesktopPet
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (Mutex mutex = new Mutex(true, @"Local\DesktopPet.SingleInstance", out created))
            {
                if (!created) return;   // 이미 실행 중
                try { System.IO.Directory.CreateDirectory(DevState.Dir); } catch (Exception) { }
                Log.Init(DevState.Dir);   // exe 폴더를 더럽히지 않도록 로그는 %APPDATA%\DesktopPet 에
                Native.EnableDpiAwareness();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Error("UI", e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Log.Error("치명적 오류", e.ExceptionObject as Exception);
                };
                try
                {
                    Application.Run(new PetApp());
                }
                catch (Exception ex)
                {
                    Log.Error("시작", ex);
                    MessageBox.Show("실행 중 오류가 났어요. 같은 폴더의 log.txt 를 확인해 주세요.\n\n" + ex.Message,
                        "데스크톱 펫", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}
