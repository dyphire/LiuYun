using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.System;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace LiuYun.Services
{
    /// <summary>
    /// Provides keyboard navigation and outside-click dismissal while the popup
    /// remains visible without becoming the foreground window.
    /// Hooks are installed only for that transient presentation mode.
    /// </summary>
    public sealed class NonActivatingWindowInputService : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_XBUTTONDOWN = 0x020B;
        private const uint LLKHF_INJECTED = 0x00000010;
        private const uint LLKHF_LOWER_IL_INJECTED = 0x00000002;
        private const uint GA_ROOT = 2;

        private readonly IntPtr _windowHandle;
        private readonly DispatcherQueue _dispatcherQueue;
        private readonly uint _processId;
        private readonly HookProc _keyboardHookProc;
        private readonly HookProc _mouseHookProc;
        private IntPtr _keyboardHookHandle;
        private IntPtr _mouseHookHandle;
        private bool _disposed;

        public event Action<VirtualKey>? NavigationKeyDown;
        public event Action? OutsideClick;

        public NonActivatingWindowInputService(IntPtr windowHandle, DispatcherQueue dispatcherQueue)
        {
            _windowHandle = windowHandle;
            _dispatcherQueue = dispatcherQueue;
            _processId = GetCurrentProcessId();
            _keyboardHookProc = KeyboardHookCallback;
            _mouseHookProc = MouseHookCallback;
        }

        public void Start()
        {
            if (_disposed || (_keyboardHookHandle != IntPtr.Zero && _mouseHookHandle != IntPtr.Zero))
            {
                return;
            }

            using Process currentProcess = Process.GetCurrentProcess();
            IntPtr moduleHandle = GetModuleHandle(currentProcess.MainModule?.ModuleName);
            if (_keyboardHookHandle == IntPtr.Zero)
            {
                _keyboardHookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardHookProc, moduleHandle, 0);
                if (_keyboardHookHandle == IntPtr.Zero)
                {
                    Debug.WriteLine($"Non-activating keyboard hook failed: {Marshal.GetLastWin32Error()}");
                }
            }

            if (_mouseHookHandle == IntPtr.Zero)
            {
                _mouseHookHandle = SetWindowsHookEx(WH_MOUSE_LL, _mouseHookProc, moduleHandle, 0);
                if (_mouseHookHandle == IntPtr.Zero)
                {
                    Debug.WriteLine($"Non-activating mouse hook failed: {Marshal.GetLastWin32Error()}");
                }
            }
        }

        public void Stop()
        {
            if (_keyboardHookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_keyboardHookHandle);
                _keyboardHookHandle = IntPtr.Zero;
            }

            if (_mouseHookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHookHandle);
                _mouseHookHandle = IntPtr.Zero;
            }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0)
            {
                return CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
            }

            KBDLLHOOKSTRUCT keyboardEvent = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((keyboardEvent.flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) != 0)
            {
                return CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
            }

            VirtualKey key = (VirtualKey)keyboardEvent.vkCode;
            if (!IsNavigationKey(key))
            {
                return CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
            }

            int message = unchecked((int)wParam.ToInt64());
            if (message == WM_KEYDOWN || message == WM_SYSKEYDOWN)
            {
                _dispatcherQueue.TryEnqueue(() => NavigationKeyDown?.Invoke(key));
                return new IntPtr(1);
            }

            if (message == WM_KEYUP || message == WM_SYSKEYUP)
            {
                // Suppress the matching release as well, so the underlying editor
                // never observes only half of a navigation key sequence.
                return new IntPtr(1);
            }

            return CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0 || !IsMouseButtonDown(unchecked((int)wParam.ToInt64())))
            {
                return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
            }

            MSLLHOOKSTRUCT mouseEvent = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            IntPtr hitWindow = WindowFromPoint(mouseEvent.pt);
            if (IsOwnWindowOrPopup(hitWindow))
            {
                return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
            }

            _dispatcherQueue.TryEnqueue(() => OutsideClick?.Invoke());
            return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
        }

        private bool IsOwnWindowOrPopup(IntPtr hitWindow)
        {
            if (hitWindow == IntPtr.Zero)
            {
                return false;
            }

            if (hitWindow == _windowHandle || GetAncestor(hitWindow, GA_ROOT) == _windowHandle)
            {
                return true;
            }

            // WinUI flyouts and menus can be separate top-level HWNDs. Treat every
            // window owned by this process as part of the popup interaction surface.
            GetWindowThreadProcessId(hitWindow, out uint processId);
            return processId == _processId;
        }

        private static bool IsNavigationKey(VirtualKey key)
        {
            return key == VirtualKey.Left ||
                   key == VirtualKey.Right ||
                   key == VirtualKey.Up ||
                   key == VirtualKey.Down ||
                   key == VirtualKey.Enter ||
                   key == VirtualKey.Escape;
        }

        private static bool IsMouseButtonDown(int message)
        {
            return message == WM_LBUTTONDOWN ||
                   message == WM_RBUTTONDOWN ||
                   message == WM_MBUTTONDOWN ||
                   message == WM_XBUTTONDOWN;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            Stop();
            _disposed = true;
        }

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();
    }
}
