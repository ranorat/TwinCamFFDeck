using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TwinCamFFDeck.Services
{
    public static class PreviewWindowSnapper
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfo(int uiAction, int uiParam, ref RECT pvParam, int fWinIni);

        private const int SPI_GETWORKAREA = 0x0030;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public int Width => Right - Left;
            public int Height => Bottom - Top;
            public override string ToString() => $"({Left},{Top},{Width}x{Height})";
        }

        /// <summary>
        /// 左右の ffplay プロセスウィンドウをプライマリ作業領域の中央に密着配置する
        /// </summary>
        public static async Task SnapSideBySideAsync(
            Process? leftProcess,
            Process? rightProcess,
            int windowWidth,
            int windowHeight,
            int timeoutMs = 4000,
            CancellationToken cancellationToken = default,
            Action<string>? log = null)
        {
            if (leftProcess == null && rightProcess == null) return;

            IntPtr leftHwnd = IntPtr.Zero;
            IntPtr rightHwnd = IntPtr.Zero;

            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
            {
                if (leftProcess != null && !leftProcess.HasExited && leftHwnd == IntPtr.Zero)
                    leftHwnd = FindMainWindowByPid(leftProcess.Id);

                if (rightProcess != null && !rightProcess.HasExited && rightHwnd == IntPtr.Zero)
                    rightHwnd = FindMainWindowByPid(rightProcess.Id);

                bool leftReady = leftProcess == null || leftHwnd != IntPtr.Zero;
                bool rightReady = rightProcess == null || rightHwnd != IntPtr.Zero;
                if (leftReady && rightReady) break;

                await Task.Delay(80, cancellationToken);
            }

            RECT workArea = GetWorkArea();
            int workWidth = workArea.Right - workArea.Left;
            int workHeight = workArea.Bottom - workArea.Top;

            int totalWidth = (leftHwnd != IntPtr.Zero ? windowWidth : 0)
                           + (rightHwnd != IntPtr.Zero ? windowWidth : 0);
            if (totalWidth == 0) return;

            int startX = workArea.Left + Math.Max(0, (workWidth - totalWidth) / 2);
            int topY = workArea.Top + Math.Max(0, (workHeight - windowHeight) / 2);

            int? leftX = leftHwnd != IntPtr.Zero ? startX : null;
            int? rightX = rightHwnd != IntPtr.Zero ? startX + (leftHwnd != IntPtr.Zero ? windowWidth : 0) : null;

            await ApplyAndVerifyAsync(
                "SnapSideBySide", leftHwnd, leftX, rightHwnd, rightX, topY, windowWidth, windowHeight, log, cancellationToken);
        }

        public static async Task SnapStereoPairAsync(
            Process? leftPlay,
            Process? rightPlay,
            int paneWidth,
            int paneHeight,
            int timeoutMs = 4000,
            Action<string>? log = null)
        {
            var leftTask = WaitForMainWindowAsync(leftPlay, timeoutMs);
            var rightTask = WaitForMainWindowAsync(rightPlay, timeoutMs);
            await Task.WhenAll(leftTask, rightTask);

            IntPtr leftHwnd = leftTask.Result;
            IntPtr rightHwnd = rightTask.Result;

            RECT workArea = GetWorkArea();
            int centerX = workArea.Left + (workArea.Right - workArea.Left) / 2;
            int topY = workArea.Top + Math.Max(0, ((workArea.Bottom - workArea.Top) - paneHeight) / 2);

            int? leftX = leftHwnd != IntPtr.Zero ? centerX - paneWidth : null;
            int? rightX = rightHwnd != IntPtr.Zero ? centerX : null;

            await ApplyAndVerifyAsync(
                "SnapStereoPair", leftHwnd, leftX, rightHwnd, rightX, topY, paneWidth, paneHeight, log, CancellationToken.None);
        }

        private static async Task ApplyAndVerifyAsync(
            string tag,
            IntPtr leftHwnd, int? leftX,
            IntPtr rightHwnd, int? rightX,
            int topY, int width, int height,
            Action<string>? log,
            CancellationToken cancellationToken)
        {
            var (leftOk, leftErr) = MoveWindow(leftHwnd, leftX, topY, width, height);
            var (rightOk, rightErr) = MoveWindow(rightHwnd, rightX, topY, width, height);

            string nowSummary = BuildRectSummary(leftHwnd, leftOk, leftErr, rightHwnd, rightOk, rightErr);
            log?.Invoke($"[{tag}] 直後 {nowSummary}");
            Debug.WriteLine($"[{tag}] 直後 {nowSummary}");

            await Task.Delay(1200, cancellationToken);

            string laterSummary = BuildRectSummary(leftHwnd, leftOk, leftErr, rightHwnd, rightOk, rightErr);
            log?.Invoke($"[{tag}] 1.2s後 {laterSummary}");
            Debug.WriteLine($"[{tag}] 1.2s後 {laterSummary}");
        }

        private static (bool Ok, int LastError) MoveWindow(IntPtr hWnd, int? x, int y, int width, int height)
        {
            if (hWnd == IntPtr.Zero || !x.HasValue)
                return (false, 0);

            bool ok = SetWindowPos(hWnd, IntPtr.Zero, x.Value, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            return (ok, err);
        }

        private static string BuildRectSummary(
            IntPtr leftHwnd, bool leftOk, int leftErr,
            IntPtr rightHwnd, bool rightOk, int rightErr)
        {
            string lRect = TryGetRectString(leftHwnd);
            string rRect = TryGetRectString(rightHwnd);
            return $"L=0x{leftHwnd.ToInt64():X}(ok={leftOk},err={leftErr}) rect={lRect} | R=0x{rightHwnd.ToInt64():X}(ok={rightOk},err={rightErr}) rect={rRect}";
        }

        private static string TryGetRectString(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return "none";
            return GetWindowRect(hWnd, out RECT r) ? r.ToString() : $"err={Marshal.GetLastWin32Error()}";
        }

        private static IntPtr FindMainWindowByPid(int targetPid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                GetWindowThreadProcessId(hWnd, out uint pid);
                if (pid != (uint)targetPid) return true;

                var sb = new StringBuilder(256);
                GetWindowText(hWnd, sb, sb.Capacity);
                if (sb.Length == 0) return true;

                found = hWnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private static RECT GetWorkArea()
        {
            var rect = new RECT();
            if (!SystemParametersInfo(SPI_GETWORKAREA, 0, ref rect, 0))
            {
                rect.Left = 0;
                rect.Top = 0;
                rect.Right = 1920;
                rect.Bottom = 1080;
            }
            return rect;
        }

        private static async Task<IntPtr> WaitForMainWindowAsync(Process? process, int timeoutMs)
        {
            if (process == null)
                return IntPtr.Zero;

            int elapsed = 0;
            const int step = 100;

            while (elapsed < timeoutMs)
            {
                if (process.HasExited)
                    return IntPtr.Zero;

                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero)
                    return process.MainWindowHandle;

                IntPtr found = FindMainWindowByPid(process.Id);
                if (found != IntPtr.Zero)
                    return found;

                await Task.Delay(step);
                elapsed += step;
            }

            return IntPtr.Zero;
        }
    }
}
