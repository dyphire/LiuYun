using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LiuYun.Services
{
    /// <summary>
    /// 提供获取剪贴板所有者进程信息的 Windows API 封装
    /// </summary>
    public static class ProcessInfoHelper
    {
        private const int MAX_PATH = 260;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("user32.dll")]
        private static extern IntPtr GetClipboardOwner();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        /// <summary>
        /// 获取当前剪贴板所有者进程的可执行文件完整路径
        /// </summary>
        /// <returns>进程路径，如果获取失败则返回 null</returns>
        public static string? GetClipboardOwnerProcessPath()
        {
            IntPtr ownerHwnd = GetClipboardOwner();
            if (ownerHwnd == IntPtr.Zero)
            {
                return null;
            }

            return GetProcessPathFromWindowHandle(ownerHwnd);
        }

        /// <summary>
        /// 根据窗口句柄获取所属进程的可执行文件完整路径
        /// </summary>
        /// <param name="hWnd">窗口句柄</param>
        /// <returns>进程路径，如果获取失败则返回 null</returns>
        public static string? GetProcessPathFromWindowHandle(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero)
            {
                return null;
            }

            GetWindowThreadProcessId(hWnd, out uint processId);
            if (processId == 0)
            {
                return null;
            }

            return GetProcessPathFromProcessId(processId);
        }

        /// <summary>
        /// 根据进程 ID 获取可执行文件完整路径
        /// </summary>
        /// <param name="processId">进程 ID</param>
        /// <returns>进程路径，如果获取失败则返回 null</returns>
        public static string? GetProcessPathFromProcessId(uint processId)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                StringBuilder pathBuilder = new StringBuilder(MAX_PATH);
                int size = MAX_PATH;
                if (QueryFullProcessImageName(hProcess, 0, pathBuilder, ref size))
                {
                    return pathBuilder.ToString(0, size);
                }
                return null;
            }
            finally
            {
                CloseHandle(hProcess);
            }
        }

        /// <summary>
        /// 从进程路径中提取应用程序名称（不含扩展名）
        /// </summary>
        /// <param name="processPath">进程完整路径</param>
        /// <returns>应用名称，如果路径无效则返回 null</returns>
        public static string? GetAppNameFromPath(string? processPath)
        {
            if (string.IsNullOrWhiteSpace(processPath))
            {
                return null;
            }

            try
            {
                return System.IO.Path.GetFileNameWithoutExtension(processPath);
            }
            catch
            {
                return null;
            }
        }
    }
}
