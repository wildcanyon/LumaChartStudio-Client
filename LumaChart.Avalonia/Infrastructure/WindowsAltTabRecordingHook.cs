#if !LUMACHART_SHARED
using System.Runtime.InteropServices;

namespace LumaChart.Avalonia.Infrastructure;

/// <summary>
/// Windows delivers Alt+Tab to the shell before an Avalonia KeyDown handler sees
/// it, so the in-app Alt+Tab recording-range shortcut needs a low-level keyboard
/// hook. The hook is armed only while this process window is the foreground
/// window: Alt+Tab outside LumaChart keeps its normal OS app-switch behaviour.
/// </summary>
internal sealed class WindowsAltTabRecordingHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyUp = 0x0105;
    private const int VkTab = 0x09;
    private const int VkMenu = 0x12;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hmod, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private readonly Action onAltTab;
    private readonly LowLevelKeyboardProc proc;
    private IntPtr hook;
    private IntPtr targetWindow;
    private bool altTabHeld;

    internal WindowsAltTabRecordingHook(Action onAltTab)
    {
        this.onAltTab = onAltTab;
        proc = HookCallback;
    }

    internal void Install(IntPtr windowHandle)
    {
        targetWindow = windowHandle;
        if (hook != IntPtr.Zero) return;
        hook = SetWindowsHookEx(WhKeyboardLl, proc, GetModuleHandle(null), 0);
    }

    private static bool IsMenuDown() =>
        (GetAsyncKeyState(VkMenu) & 0x8000) != 0 ||
        (GetAsyncKeyState(VkLMenu) & 0x8000) != 0 ||
        (GetAsyncKeyState(VkRMenu) & 0x8000) != 0;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            var message = wParam.ToInt32();
            var foreground = GetForegroundWindow();
            var targetRoot = targetWindow == IntPtr.Zero ? IntPtr.Zero : GetAncestor(targetWindow, 2); // GA_ROOT
            var foregroundRoot = foreground == IntPtr.Zero ? IntPtr.Zero : GetAncestor(foreground, 2);
            if (info.VkCode == VkTab && targetWindow != IntPtr.Zero &&
                (foreground == targetWindow || (targetRoot != IntPtr.Zero && targetRoot == foregroundRoot)))
            {
                if (message is WmKeyDown or WmSysKeyDown && IsMenuDown())
                {
                    if (!altTabHeld)
                    {
                        altTabHeld = true;
                        onAltTab();
                    }
                    return (IntPtr)1; // swallow Alt+Tab only while LumaChart is active
                }
                if (message is WmKeyUp or WmSysKeyUp)
                {
                    altTabHeld = false;
                    if (IsMenuDown()) return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(hook); } catch { }
            hook = IntPtr.Zero;
        }
    }
}
#endif
