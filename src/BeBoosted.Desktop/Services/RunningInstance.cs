using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BeBoosted.Desktop.Services;

/// <summary>
/// What a refused second launch does instead of starting: bring the copy that holds the
/// data root to the front, so clicking the shortcut again behaves like switching to the
/// app. Best effort only — the refused launch exits either way, and a failure to find
/// or raise the window costs nothing but the focus change.
/// </summary>
internal static class RunningInstance
{
    private const int SwRestore = 9;

    public static void BringToFront()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            using var self = Process.GetCurrentProcess();
            var selfPath = self.MainModule?.FileName;
            foreach (var other in Process.GetProcessesByName(self.ProcessName))
            {
                using (other)
                {
                    // Same executable only: an installed copy and a dev build share a
                    // process name, and the gate is per data root, not per name.
                    if (other.Id == self.Id
                        || other.MainWindowHandle == IntPtr.Zero
                        || !string.Equals(other.MainModule?.FileName, selfPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (IsIconic(other.MainWindowHandle))
                    {
                        ShowWindow(other.MainWindowHandle, SwRestore);
                    }

                    SetForegroundWindow(other.MainWindowHandle);
                    return;
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or System.ComponentModel.Win32Exception
            or NotSupportedException)
        {
            // The other process exited mid-enumeration or its module is unreadable.
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);
}
