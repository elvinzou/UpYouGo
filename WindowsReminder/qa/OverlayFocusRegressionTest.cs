using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class OverlayFocusRegressionTest
{
    private const int GwlExStyle = -20;
    private const long WsExNoActivate = 0x08000000L;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern IntPtr GetWindowLongPtr32(IntPtr hWnd, int nIndex);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : GetWindowLongPtr32(hWnd, nIndex);
    }

    private static void ForceForegroundWindow(IntPtr window)
    {
        IntPtr currentForeground = GetForegroundWindow();
        uint currentThread = GetCurrentThreadId();
        uint foregroundThread = GetWindowThreadProcessId(currentForeground, IntPtr.Zero);
        bool attached = foregroundThread != 0 && foregroundThread != currentThread &&
                        AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            BringWindowToTop(window);
            SetForegroundWindow(window);
        }
        finally
        {
            if (attached) AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--worker")
            return RunOverlayWorker(args[1]);

        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: OverlayFocusRegressionTest <LumbarReminder.exe>");
            return 2;
        }

        return RunTypingHost(args[0]);
    }

    private static int RunOverlayWorker(string reminderPath)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Give the host enough time to grant this process foreground permission.
        Thread.Sleep(300);
        Assembly reminderAssembly = Assembly.LoadFrom(reminderPath);
        Type overlayType = reminderAssembly.GetType("OverlayForm", true);
        using (var overlay = (Form)Activator.CreateInstance(
            overlayType,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new object[] { null },
            null))
        {
            PropertyInfo noActivateProperty = overlayType.GetProperty(
                "ShowWithoutActivation",
                BindingFlags.Instance | BindingFlags.NonPublic);
            bool showWithoutActivation = (bool)noActivateProperty.GetValue(overlay, null);

            overlay.Show();
            Application.DoEvents();

            long exStyle = GetWindowLongPtr(overlay.Handle, GwlExStyle).ToInt64();
            bool hasNoActivateStyle = (exStyle & WsExNoActivate) != 0;
            Console.WriteLine(
                "WORKER overlay=" + overlay.Handle +
                " ShowWithoutActivation=" + showWithoutActivation +
                " WS_EX_NOACTIVATE=" + hasNoActivateStyle +
                " exStyle=0x" + exStyle.ToString("X"));

            Thread.Sleep(900);
            overlay.Close();
            return showWithoutActivation && hasNoActivateStyle ? 0 : 5;
        }
    }

    private static int RunTypingHost(string reminderPath)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        int result = 3;

        using (var typingWindow = new Form())
        using (var typingBox = new TextBox())
        using (var launchTimer = new System.Windows.Forms.Timer())
        using (var checkTimer = new System.Windows.Forms.Timer())
        {
            Process worker = null;
            typingWindow.Text = "Typing focus owner";
            typingWindow.Width = 420;
            typingWindow.Height = 120;
            typingWindow.StartPosition = FormStartPosition.CenterScreen;
            typingWindow.TopMost = true;
            typingBox.Dock = DockStyle.Top;
            typingBox.Text = "Keep typing here";
            typingWindow.Controls.Add(typingBox);

            launchTimer.Interval = 300;
            launchTimer.Tick += delegate
            {
                launchTimer.Stop();
                typingWindow.Activate();
                typingBox.Focus();
                ForceForegroundWindow(typingWindow.Handle);

                if (GetForegroundWindow() != typingWindow.Handle)
                {
                    Console.Error.WriteLine("Test setup failed: typing host is not the foreground window.");
                    result = 3;
                    typingWindow.Close();
                    return;
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    Arguments = "--worker \"" + reminderPath + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                worker = Process.Start(startInfo);
                AllowSetForegroundWindow((uint)worker.Id);
                Console.WriteLine(
                    "HOST typingWindow=" + typingWindow.Handle +
                    " workerPid=" + worker.Id +
                    " foregroundBefore=" + GetForegroundWindow());
                checkTimer.Start();
            };

            checkTimer.Interval = 700;
            checkTimer.Tick += delegate
            {
                checkTimer.Stop();
                IntPtr foregroundAfter = GetForegroundWindow();
                Console.WriteLine("HOST foregroundAfter=" + foregroundAfter);

                if (worker != null)
                {
                    worker.WaitForExit(2000);
                    Console.Write(worker.StandardOutput.ReadToEnd());
                    Console.Error.Write(worker.StandardError.ReadToEnd());

                    if (foregroundAfter != typingWindow.Handle)
                    {
                        Console.Error.WriteLine("FAIL: reminder overlay stole foreground keyboard focus.");
                        result = 1;
                    }
                    else if (!typingBox.Focused)
                    {
                        Console.Error.WriteLine("FAIL: typing control lost keyboard focus.");
                        result = 1;
                    }
                    else if (worker.ExitCode != 0)
                    {
                        Console.Error.WriteLine("FAIL: reminder overlay lacks native no-activation safeguards.");
                        result = 1;
                    }
                    else
                    {
                        Console.WriteLine("PASS: reminder overlay remained visible without stealing keyboard focus.");
                        result = 0;
                    }

                    worker.Dispose();
                }
                typingWindow.Close();
            };

            typingWindow.Shown += delegate
            {
                typingBox.Focus();
                launchTimer.Start();
            };

            Application.Run(typingWindow);
        }

        return result;
    }
}
