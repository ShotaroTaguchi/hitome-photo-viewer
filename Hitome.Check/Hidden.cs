using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>確認の窓を、画面に出ない別のデスクトップで動かす。確認中もふだんどおりPCを使える。</summary>
static class Hidden
{
    const string Mark = "HITOME_CHECK_PARENT";

    /// <summary>裏のデスクトップで自分を動かし直し、その終了コードを返す。すでに裏にいるなら null。</summary>
    public static int? Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable(Mark) is { } parent)
        {
            // 呼び出し元が止められたら、裏に取り残されないよう一緒に終わる
            var p = Process.GetProcessById(int.Parse(parent));
            new Thread(() => { p.WaitForExit(); Environment.Exit(99); }) { IsBackground = true }.Start();
            return null;
        }
        Environment.SetEnvironmentVariable(Mark, Environment.ProcessId.ToString());
        var name = "HitomeCheck" + Environment.ProcessId;
        var desk = CreateDesktop(name, 0, 0, 0, 0x10000000, 0);
        if (desk == 0) throw new Win32Exception();
        try
        {
            var si = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>(), desktop = name, flags = 0x100, stdin = GetStdHandle(-10), stdout = GetStdHandle(-11), stderr = GetStdHandle(-12) };
            var line = string.Join(" ", args.Prepend(Environment.ProcessPath!).Select(a => $"\"{a}\""));
            if (!CreateProcess(null, new(line), 0, 0, true, 0, 0, null, ref si, out var pi)) throw new Win32Exception();
            WaitForSingleObject(pi.process, -1);
            GetExitCodeProcess(pi.process, out int code);
            CloseHandle(pi.thread); CloseHandle(pi.process);
            return code;
        }
        finally { CloseDesktop(desk); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int cb; public string? reserved, desktop, title;
        public int x, y, w, h, cw, ch, fill, flags; public short show, cbReserved2;
        public nint reserved2, stdin, stdout, stderr;
    }
    struct ProcessInfo { public nint process, thread; public int pid, tid; }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint CreateDesktop(string name, nint device, nint mode, int flags, int access, nint security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(nint h);
    [DllImport("kernel32.dll")] static extern nint GetStdHandle(int n);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string? app, System.Text.StringBuilder line, nint pa, nint ta, bool inherit, int flags, nint env, string? dir, ref StartupInfo si, out ProcessInfo pi);
    [DllImport("kernel32.dll")] static extern int WaitForSingleObject(nint h, int ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(nint h, out int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
}
