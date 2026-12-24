using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Timer = System.Windows.Forms.Timer;
using System.Windows.Forms;

namespace GamePiP
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static Mutex _singleInstanceMutex;

        [STAThread]
        static void Main(string[] args)
        {
            const string mutexName = "Global\\GamePiP_SingleInstance_Mutex_v3";
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, mutexName, out createdNew);

            if (!createdNew)
            {
                FocusManager.ActivateExistingInstance("GamePiP");
                return;
            }

            try
            {
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainWindow(args));
            }
            finally
            {
                _singleInstanceMutex.ReleaseMutex();
                _singleInstanceMutex.Dispose();
            }
        }
    }

    #region 1. SettingsManager (Salvar preferências localmente em settings.ini)

    internal class AppSettings
    {
        public int X { get; set; } = -1;
        public int Y { get; set; } = -1;
        public int Width { get; set; } = 480;
        public int Height { get; set; } = 294;
        public double Opacity { get; set; } = 1.0;
        public bool ShowTopBar { get; set; } = true;
        public bool UseCtrlAltHotkeys { get; set; } = false;
        public bool HasCrop { get; set; } = false;
        public int CropX { get; set; } = 0;
        public int CropY { get; set; } = 0;
        public int CropW { get; set; } = 0;
        public int CropH { get; set; } = 0;
        public float GameVolume { get; set; } = 1.0f;
        public float BackgroundVolume { get; set; } = 1.0f;

        private static string SettingsPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(SettingsPath)) return s;
                foreach (var line in File.ReadAllLines(SettingsPath))
                {
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    string key = line.Substring(0, idx).Trim();
                    string val = line.Substring(idx + 1).Trim();

                    switch (key)
                    {
                        case "X": if (int.TryParse(val, out int x)) s.X = x; break;
                        case "Y": if (int.TryParse(val, out int y)) s.Y = y; break;
                        case "Width": if (int.TryParse(val, out int w)) s.Width = Math.Max(240, w); break;
                        case "Height": if (int.TryParse(val, out int h)) s.Height = Math.Max(150, h); break;
                        case "Opacity": if (double.TryParse(val, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double op)) s.Opacity = Math.Max(0.25, Math.Min(1.0, op)); break;
                        case "ShowTopBar": if (bool.TryParse(val, out bool sb)) s.ShowTopBar = sb; break;
                        case "UseCtrlAltHotkeys": if (bool.TryParse(val, out bool uca)) s.UseCtrlAltHotkeys = uca; break;
                        case "HasCrop": if (bool.TryParse(val, out bool hc)) s.HasCrop = hc; break;
                        case "CropX": if (int.TryParse(val, out int cx)) s.CropX = cx; break;
                        case "CropY": if (int.TryParse(val, out int cy)) s.CropY = cy; break;
                        case "CropW": if (int.TryParse(val, out int cw)) s.CropW = cw; break;
                        case "CropH": if (int.TryParse(val, out int ch)) s.CropH = ch; break;
                        case "GameVolume": if (float.TryParse(val, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float gv)) s.GameVolume = Math.Max(0f, Math.Min(1f, gv)); break;
                        case "BackgroundVolume": if (float.TryParse(val, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float bv)) s.BackgroundVolume = Math.Max(0f, Math.Min(1f, bv)); break;
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.AppendLine("# GamePiP v3.5.5 Configuracoes");
                sb.AppendLine($"X={X}");
                sb.AppendLine($"Y={Y}");
                sb.AppendLine($"Width={Width}");
                sb.AppendLine($"Height={Height}");
                sb.AppendLine($"Opacity={Opacity.ToString("0.00", inv)}");
                sb.AppendLine($"ShowTopBar={ShowTopBar}");
                sb.AppendLine($"UseCtrlAltHotkeys={UseCtrlAltHotkeys}");
                sb.AppendLine($"HasCrop={HasCrop}");
                sb.AppendLine($"CropX={CropX}");
                sb.AppendLine($"CropY={CropY}");
                sb.AppendLine($"CropW={CropW}");
                sb.AppendLine($"CropH={CropH}");
                sb.AppendLine($"GameVolume={GameVolume.ToString("0.00", inv)}");
                sb.AppendLine($"BackgroundVolume={BackgroundVolume.ToString("0.00", inv)}");
                File.WriteAllText(SettingsPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    #endregion

    #region 2. DwmInterop (Espelhamento 4K nativo + Crop)

    internal static class DwmInterop
    {
        public const int DWM_TNP_RECTDESTINATION = 0x00000001;
        public const int DWM_TNP_RECTSOURCE = 0x00000002;
        public const int DWM_TNP_OPACITY = 0x00000004;
        public const int DWM_TNP_VISIBLE = 0x00000008;
        public const int DWM_TNP_SOURCECLIENTAREAONLY = 0x00000010;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public RECT(int left, int top, int right, int bottom)
            {
                Left = left; Top = top; Right = right; Bottom = bottom;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PSIZE
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DWM_THUMBNAIL_PROPERTIES
        {
            public int dwFlags;
            public RECT rcDestination;
            public RECT rcSource;
            public byte opacity;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fVisible;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fSourceClientAreaOnly;
        }

        [DllImport("dwmapi.dll")]
        public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);

        [DllImport("dwmapi.dll")]
        public static extern int DwmUnregisterThumbnail(IntPtr thumb);

        [DllImport("dwmapi.dll")]
        public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out PSIZE size);

        [DllImport("dwmapi.dll")]
        public static extern int DwmUpdateThumbnailProperties(IntPtr hThumb, ref DWM_THUMBNAIL_PROPERTIES props);
    }

    #endregion

    #region 3. AudioManager (Mute e Volume por processo - Jogo e Background)

    internal static class AudioManager
    {
        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        private enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
        private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(EDataFlow dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport]
        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            int GetAudioSessionControl(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr SessionControl);
            int GetSimpleAudioVolume(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr AudioVolume);
            int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        }

        [ComImport]
        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            int GetCount(out int SessionCount);
            int GetSession(int SessionCount, out IAudioSessionControl Session);
        }

        [ComImport]
        [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl
        {
            int GetState(out int pRetVal);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            int GetGroupingParam(out Guid pRetVal);
            int SetGroupingParam(ref Guid Override, ref Guid EventContext);
            int RegisterAudioSessionNotification(IntPtr NewNotifications);
            int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        }

        [ComImport]
        [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            int GetState(out int pRetVal);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            int GetGroupingParam(out Guid pRetVal);
            int SetGroupingParam(ref Guid Override, ref Guid EventContext);
            int RegisterAudioSessionNotification(IntPtr NewNotifications);
            int UnregisterAudioSessionNotification(IntPtr NewNotifications);
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            int GetProcessId(out uint pRetVal);
            int IsSystemSoundsSession();
            int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
        }

        [ComImport]
        [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            int SetMasterVolume(float fLevel, ref Guid EventContext);
            int GetMasterVolume(out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private static string GetProcessNameSafe(uint pid)
        {
            if (pid == 0) return null;
            try
            {
                using (var p = System.Diagnostics.Process.GetProcessById((int)pid))
                {
                    return p.ProcessName;
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool ApplyForProcess(uint targetPid, Action<ISimpleAudioVolume> action)
        {
            if (targetPid == 0) return false;
            try
            {
                string targetName = GetProcessNameSafe(targetPid);
                var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out IMMDevice speakers);

                Guid iid = typeof(IAudioSessionManager2).GUID;
                speakers.Activate(ref iid, 0x17, IntPtr.Zero, out object mgrObj);
                var mgr = (IAudioSessionManager2)mgrObj;

                mgr.GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
                sessionEnum.GetCount(out int count);

                bool found = false;
                for (int i = 0; i < count; i++)
                {
                    sessionEnum.GetSession(i, out IAudioSessionControl ctl);
                    if (ctl is IAudioSessionControl2 ctl2 && ctl is ISimpleAudioVolume vol)
                    {
                        ctl2.GetProcessId(out uint pid);
                        bool match = (pid == targetPid);
                        if (!match && !string.IsNullOrEmpty(targetName) && pid != 0)
                        {
                            string sessionName = GetProcessNameSafe(pid);
                            if (!string.IsNullOrEmpty(sessionName) &&
                                sessionName.Equals(targetName, StringComparison.OrdinalIgnoreCase))
                            {
                                match = true;
                            }
                        }

                        if (match)
                        {
                            action(vol);
                            found = true;
                        }
                    }
                    if (ctl != null) Marshal.ReleaseComObject(ctl);
                }

                Marshal.ReleaseComObject(sessionEnum);
                Marshal.ReleaseComObject(mgr);
                Marshal.ReleaseComObject(speakers);
                Marshal.ReleaseComObject(enumerator);
                return found;
            }
            catch
            {
                return false;
            }
        }

        public static bool ToggleMuteForProcess(uint targetPid, out bool isMutedNow)
        {
            bool mutedResult = false;
            bool ok = ApplyForProcess(targetPid, vol =>
            {
                vol.GetMute(out bool currentMute);
                Guid ctx = Guid.Empty;
                vol.SetMute(!currentMute, ref ctx);
                mutedResult = !currentMute;
            });
            isMutedNow = mutedResult;
            return ok;
        }

        public static bool SetVolumeForProcess(uint targetPid, float level)
        {
            level = Math.Max(0f, Math.Min(1f, level));
            return ApplyForProcess(targetPid, vol =>
            {
                Guid ctx = Guid.Empty;
                vol.SetMasterVolume(level, ref ctx);
            });
        }
    }

    #endregion

    #region 4. FocusManager (Foco real no jogo + Edge visível)

    internal static class FocusManager
    {
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const int SW_RESTORE = 9;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TRANSPARENT = 0x20;
        public const int WS_EX_LAYERED = 0x80000;
        public const int WM_HOTKEY = 0x0312;

        private static IntPtr _pinnedBackgroundWindow = IntPtr.Zero;

        public static void FocusGameBehindCover(IntPtr gameHwnd, IntPtr pipHwnd, IntPtr coverWindowHwnd)
        {
            if (gameHwnd == IntPtr.Zero) return;

            if (coverWindowHwnd != IntPtr.Zero && coverWindowHwnd != gameHwnd && coverWindowHwnd != pipHwnd)
            {
                if (_pinnedBackgroundWindow != IntPtr.Zero && _pinnedBackgroundWindow != coverWindowHwnd)
                {
                    UnpinCoverWindow();
                }
                _pinnedBackgroundWindow = coverWindowHwnd;
            }

            if (IsIconic(gameHwnd))
            {
                ShowWindow(gameHwnd, SW_RESTORE);
            }

            if (_pinnedBackgroundWindow != IntPtr.Zero && IsWindow(_pinnedBackgroundWindow))
            {
                SetWindowPos(_pinnedBackgroundWindow, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }

            ForceForeground(gameHwnd);

            SetWindowPos(pipHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        public static void FocusCoverWindow(IntPtr coverWindowHwnd)
        {
            if (coverWindowHwnd != IntPtr.Zero && IsWindow(coverWindowHwnd))
            {
                ForceForeground(coverWindowHwnd);
            }
        }

        public static void UnpinCoverWindow()
        {
            if (_pinnedBackgroundWindow != IntPtr.Zero)
            {
                if (IsWindow(_pinnedBackgroundWindow))
                {
                    SetWindowPos(_pinnedBackgroundWindow, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }
                _pinnedBackgroundWindow = IntPtr.Zero;
            }
        }

        public static void ForceForeground(IntPtr hWnd)
        {
            IntPtr foreHwnd = GetForegroundWindow();
            uint foreThread = GetWindowThreadProcessId(foreHwnd, out _);
            uint appThread = GetCurrentThreadId();

            if (foreThread != appThread)
            {
                AttachThreadInput(foreThread, appThread, true);
                SetForegroundWindow(hWnd);
                AttachThreadInput(foreThread, appThread, false);
            }
            else
            {
                SetForegroundWindow(hWnd);
            }
        }

        public static List<(IntPtr Handle, string Title)> ListOpenWindows(IntPtr ignoreHwnd)
        {
            var windows = new List<(IntPtr, string)>();
            EnumWindows((hWnd, lParam) =>
            {
                if (hWnd == ignoreHwnd || !IsWindowVisible(hWnd))
                    return true;

                int len = GetWindowTextLength(hWnd);
                if (len == 0)
                    return true;

                var sb = new StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString();

                if (!string.IsNullOrWhiteSpace(title) && title != "Program Manager")
                {
                    windows.Add((hWnd, title));
                }
                return true;
            }, IntPtr.Zero);

            return windows;
        }

        public static IntPtr FindWindowByTitleContains(IntPtr ignoreHwnd, params string[] keywords)
        {
            var windows = ListOpenWindows(ignoreHwnd);
            foreach (var win in windows)
            {
                foreach (var kw in keywords)
                {
                    if (!string.IsNullOrWhiteSpace(kw) &&
                        win.Title.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return win.Handle;
                    }
                }
            }
            return IntPtr.Zero;
        }

        public static void ActivateExistingInstance(string windowTitle)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((hWnd, lParam) =>
            {
                int len = GetWindowTextLength(hWnd);
                if (len == 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                if (sb.ToString().Equals(windowTitle, StringComparison.OrdinalIgnoreCase))
                {
                    found = hWnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero)
            {
                ShowWindow(found, SW_RESTORE);
                SetWindowPos(found, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                ForceForeground(found);
            }
        }
    }

    #endregion

    #region 5. CropOverlayForm (Seleção visual de região / recorte do jogo)

    public class CropOverlayForm : Form
    {
        private Point _startPoint;
        private Rectangle _selectionRect;
        private bool _isSelecting = false;

        public Rectangle SelectedRect => _selectionRect;

        public CropOverlayForm(Rectangle targetBounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = targetBounds;
            BackColor = Color.Black;
            Opacity = 0.35;
            TopMost = true;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            ShowInTaskbar = false;

            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
            MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _isSelecting = true; _startPoint = e.Location; _selectionRect = new Rectangle(e.Location, Size.Empty); } };
            MouseMove += (s, e) =>
            {
                if (_isSelecting)
                {
                    int x = Math.Min(_startPoint.X, e.X);
                    int y = Math.Min(_startPoint.Y, e.Y);
                    int w = Math.Abs(_startPoint.X - e.X);
                    int h = Math.Abs(_startPoint.Y - e.Y);
                    _selectionRect = new Rectangle(x, y, w, h);
                    Invalidate();
                }
            };
            MouseUp += (s, e) =>
            {
                if (_isSelecting)
                {
                    _isSelecting = false;
                    DialogResult = (_selectionRect.Width > 20 && _selectionRect.Height > 20)
                        ? DialogResult.OK
                        : DialogResult.Cancel;
                    Close();
                }
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_selectionRect.Width > 0 && _selectionRect.Height > 0)
            {
                using (var brush = new SolidBrush(Color.FromArgb(60, 0, 220, 120)))
                    e.Graphics.FillRectangle(brush, _selectionRect);
                using (var pen = new Pen(Color.LimeGreen, 2))
                    e.Graphics.DrawRectangle(pen, _selectionRect);
            }
        }
    }

    #endregion

    #region 6. MainWindow (GamePiP v3.5.5 - Botões rápidos Vol Jogo / Vol BG + Atalho F5)

    public class MainWindow : Form
    {
        private const int HOTKEY_TOGGLE_FOCUS = 1;  // F9
        private const int HOTKEY_TOGGLE_HIDE = 2;   // F10
        private const int HOTKEY_CLICK_THROUGH = 3; // F8
        private const int HOTKEY_MUTE = 4;          // F7
        private const int HOTKEY_TOGGLE_BAR = 5;    // F6
        private const int HOTKEY_MUTE_BG = 6;       // F5

        // Constantes para redimensionamento nativo em todas as bordas e cantos
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int ResizeBorderHitSize = 8;

        private AppSettings _settings;
        private IntPtr _thumbHandle = IntPtr.Zero;
        private IntPtr _targetGameHwnd = IntPtr.Zero;
        private uint _targetGamePid = 0;
        private IntPtr _coverEdgeHwnd = IntPtr.Zero;
        private uint _coverEdgePid = 0;

        private bool _isDragging = false;
        private Point _dragOffset;

        private bool _isGameFocused = false;
        private bool _isClickThrough = false;
        private bool _isLocked = false;
        private bool _isHiddenByHotkey = false;
        private bool _isMuted = false;
        private bool _isBgMuted = false;
        private bool _showTopBar = true;
        private bool _useCtrlAltHotkeys = false;
        private float _gameVolume = 1.0f;
        private float _backgroundVolume = 1.0f;

        private double _currentOpacity = 1.0;
        private Rectangle? _cropRect = null;
        private const int BorderThickness = 2;
        private const int SnapMargin = 16;
        private const int SnapThreshold = 28;

        private Icon _appIcon;
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayToggleVisItem;
        private ToolStripMenuItem _trayLockItem;
        private ToolStripMenuItem _trayClickThroughItem;
        private ToolStripMenuItem _trayMuteItem;
        private ToolStripMenuItem _trayBgMuteItem;
        private ToolStripMenuItem _trayShowBarItem;
        private ToolStripMenuItem _trayCtrlAltItem;

        // Barra superior estilo Windows (MenuStrip)
        private MenuStrip _topMenuStrip;
        private ToolStripMenuItem _topGamesMenu;
        private ToolStripMenuItem _topCoverMenu;
        private ToolStripMenuItem _topLockBtn;
        private ToolStripMenuItem _topGameVolBtn;
        private ToolStripMenuItem _topBgVolBtn;
        private ToolStripMenuItem _topLockMenuItem;
        private ToolStripMenuItem _topClickThroughItem;
        private ToolStripMenuItem _topMuteItem;
        private ToolStripMenuItem _topBgMuteItem;
        private ToolStripMenuItem _topShowBarItem;
        private ToolStripMenuItem _topCtrlAltItem;

        // Menu de contexto (botão direito)
        private ContextMenuStrip _contextMenu;
        private ToolStripMenuItem _ctxGamesMenu;
        private ToolStripMenuItem _ctxCoverMenu;
        private ToolStripMenuItem _ctxLockItem;
        private ToolStripMenuItem _ctxClickThroughItem;
        private ToolStripMenuItem _ctxMuteItem;
        private ToolStripMenuItem _ctxBgMuteItem;
        private ToolStripMenuItem _ctxShowBarItem;
        private ToolStripMenuItem _ctxCtrlAltItem;

        private Label _hintLabel;
        private Timer _stateTimer;

        private string _cliGameQuery = null;
        private string _cliCoverQuery = null;
        private bool _cliStartHidden = false;
        private Timer _cliAttachTimer;
        private int _cliAttempts = 0;

        public MainWindow(string[] args = null)
        {
            ParseCliArgs(args);
            _settings = AppSettings.Load();
            _currentOpacity = _settings.Opacity;
            _showTopBar = _settings.ShowTopBar;
            _useCtrlAltHotkeys = _settings.UseCtrlAltHotkeys;
            _gameVolume = _settings.GameVolume;
            _backgroundVolume = _settings.BackgroundVolume;
            if (_settings.HasCrop && _settings.CropW > 20 && _settings.CropH > 20)
            {
                _cropRect = new Rectangle(_settings.CropX, _settings.CropY, _settings.CropW, _settings.CropH);
            }

            _appIcon = CreateGenericIcon();

            Text = "GamePiP";
            Icon = _appIcon;
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            BackColor = Color.Black;
            Padding = new Padding(BorderThickness);
            MinimumSize = new Size(240, 150);
            Size = new Size(_settings.Width, _settings.Height);
            DoubleBuffered = true;
            Opacity = _currentOpacity;

            var area = Screen.PrimaryScreen.WorkingArea;
            if (_settings.X >= 0 && _settings.Y >= 0 && _settings.X < area.Right - 60 && _settings.Y < area.Bottom - 60)
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(_settings.X, _settings.Y);
            }
            else
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(area.Right - Width - SnapMargin, area.Bottom - Height - SnapMargin);
            }

            BuildTopBar();
            BuildContextMenu();
            BuildTrayIcon();

            _topMenuStrip.Visible = _showTopBar;

            _hintLabel = new Label
            {
                Text = GetHintText(),
                ForeColor = Color.Silver,
                BackColor = Color.Black,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
            };
            Controls.Add(_hintLabel);
            _topMenuStrip.SendToBack();
            _hintLabel.BringToFront();
            _topMenuStrip.BringToFront();

            _hintLabel.ContextMenuStrip = _contextMenu;
            ContextMenuStrip = _contextMenu;

            _hintLabel.MouseDown += OnSurfaceMouseDown;
            _hintLabel.MouseMove += OnSurfaceMouseMove;
            _hintLabel.MouseUp += OnSurfaceMouseUp;

            MouseDown += OnSurfaceMouseDown;
            MouseMove += OnSurfaceMouseMove;
            MouseUp += OnSurfaceMouseUp;
            MouseWheel += OnSurfaceMouseWheel;
            Resize += (s, e) => { UpdateThumbnailRect(); Invalidate(); };

            Load += (s, e) =>
            {
                RegisterGlobalHotkeys();
                if (_cliStartHidden) MinimizeToTray();
                if (!string.IsNullOrWhiteSpace(_cliGameQuery)) StartCliAutoAttach();
            };
            FormClosing += (s, e) =>
            {
                SaveCurrentSettings();
                _stateTimer?.Stop();
                UnregisterGlobalHotkeys();
                UnregisterThumbnail();
                FocusManager.UnpinCoverWindow();
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
            };

            _stateTimer = new Timer { Interval = 250 };
            _stateTimer.Tick += OnStateTick;
            _stateTimer.Start();
        }

        private void ParseCliArgs(string[] args)
        {
            if (args == null) return;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("--game", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    _cliGameQuery = args[++i];
                else if (args[i].Equals("--cover", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    _cliCoverQuery = args[++i];
                else if (args[i].Equals("--hidden", StringComparison.OrdinalIgnoreCase))
                    _cliStartHidden = true;
            }
        }

        private void StartCliAutoAttach()
        {
            _cliAttempts = 0;
            _cliAttachTimer = new Timer { Interval = 1000 };
            _cliAttachTimer.Tick += (s, e) =>
            {
                _cliAttempts++;
                if (_cliAttempts > 30)
                {
                    _cliAttachTimer.Stop();
                    return;
                }

                var windows = FocusManager.ListOpenWindows(Handle);
                IntPtr foundGame = IntPtr.Zero;
                IntPtr foundCover = IntPtr.Zero;

                foreach (var win in windows)
                {
                    if (foundGame == IntPtr.Zero &&
                        win.Title.IndexOf(_cliGameQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        foundGame = win.Handle;
                    }
                    if (!string.IsNullOrWhiteSpace(_cliCoverQuery) &&
                        foundCover == IntPtr.Zero &&
                        win.Title.IndexOf(_cliCoverQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        foundCover = win.Handle;
                    }
                }

                if (foundGame != IntPtr.Zero)
                {
                    _cliAttachTimer.Stop();
                    if (foundCover != IntPtr.Zero) SetCoverWindowInternal(foundCover);
                    AttachGame(foundGame);
                }
            };
            _cliAttachTimer.Start();
        }

        private string GetHintText()
        {
            string p = _useCtrlAltHotkeys ? "Ctrl+Alt+" : "";
            return $"Use a barra superior ou botão direito > Selecionar Jogo\n{p}F5: Mutar BG | {p}F6: Barra | {p}F7: Mutar Jogo | {p}F8: Click-Through | {p}F9: Foco | {p}F10: Ocultar\nArraste: Mover | Bordas/Cantos: Tamanho livre | Scroll: Zoom 16:9 | Ctrl+Scroll: Opacidade";
        }

        private void OnStateTick(object sender, EventArgs e)
        {
            if (_coverEdgeHwnd != IntPtr.Zero && !FocusManager.IsWindow(_coverEdgeHwnd))
            {
                _coverEdgeHwnd = IntPtr.Zero;
                _coverEdgePid = 0;
                _isBgMuted = false;
                if (_topBgMuteItem != null) _topBgMuteItem.Checked = false;
                if (_ctxBgMuteItem != null) _ctxBgMuteItem.Checked = false;
                UpdateVolumeButtonsUI();
            }

            if (_targetGameHwnd != IntPtr.Zero)
            {
                if (!FocusManager.IsWindow(_targetGameHwnd))
                {
                    DetachGame();
                    return;
                }

                IntPtr fg = FocusManager.GetForegroundWindow();
                bool nowFocused = (fg == _targetGameHwnd);
                if (nowFocused != _isGameFocused)
                {
                    _isGameFocused = nowFocused;
                    Invalidate();
                }

                if (!_isHiddenByHotkey && Visible)
                {
                    FocusManager.SetWindowPos(Handle, FocusManager.HWND_TOPMOST, 0, 0, 0, 0,
                        FocusManager.SWP_NOMOVE | FocusManager.SWP_NOSIZE | FocusManager.SWP_NOACTIVATE);
                }
            }
        }

        private void DetachGame()
        {
            UnregisterThumbnail();
            _targetGameHwnd = IntPtr.Zero;
            _targetGamePid = 0;
            _isGameFocused = false;
            _isMuted = false;
            _isBgMuted = false;
            _isLocked = false;
            UpdateLockUI();
            _topMuteItem.Checked = false;
            _ctxMuteItem.Checked = false;
            _topBgMuteItem.Checked = false;
            _ctxBgMuteItem.Checked = false;
            UpdateVolumeButtonsUI();
            FocusManager.UnpinCoverWindow();
            _coverEdgeHwnd = IntPtr.Zero;
            _coverEdgePid = 0;
            _hintLabel.Text = GetHintText();
            _hintLabel.Visible = true;
            Invalidate();
        }

        private void SaveCurrentSettings()
        {
            _settings.X = Location.X;
            _settings.Y = Location.Y;
            _settings.Width = Width;
            _settings.Height = Height;
            _settings.Opacity = _currentOpacity;
            _settings.ShowTopBar = _showTopBar;
            _settings.UseCtrlAltHotkeys = _useCtrlAltHotkeys;
            _settings.GameVolume = _gameVolume;
            _settings.BackgroundVolume = _backgroundVolume;
            if (_cropRect.HasValue)
            {
                _settings.HasCrop = true;
                _settings.CropX = _cropRect.Value.Left;
                _settings.CropY = _cropRect.Value.Top;
                _settings.CropW = _cropRect.Value.Width;
                _settings.CropH = _cropRect.Value.Height;
            }
            else
            {
                _settings.HasCrop = false;
            }
            _settings.Save();
        }

        private Icon CreateGenericIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var bgBrush = new SolidBrush(Color.FromArgb(24, 24, 30)))
                using (var borderPen = new Pen(Color.FromArgb(0, 200, 120), 2.5f))
                {
                    g.FillRectangle(bgBrush, 2, 2, 28, 28);
                    g.DrawRectangle(borderPen, 2, 2, 28, 28);
                }

                using (var screenPen = new Pen(Color.Silver, 2f))
                    g.DrawRectangle(screenPen, 6, 7, 20, 18);

                using (var pipBrush = new SolidBrush(Color.FromArgb(0, 210, 120)))
                    g.FillRectangle(pipBrush, 15, 16, 9, 7);

                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        private void MinimizeToTray()
        {
            _isHiddenByHotkey = true;
            Visible = false;
            ShowInTaskbar = false;
            UpdateTrayMenuUI();
        }

        private void RestoreFromTray()
        {
            _isHiddenByHotkey = false;
            ShowInTaskbar = true;
            Visible = true;
            FocusManager.SetWindowPos(Handle, FocusManager.HWND_TOPMOST, 0, 0, 0, 0,
                FocusManager.SWP_NOMOVE | FocusManager.SWP_NOSIZE | FocusManager.SWP_SHOWWINDOW);
            UpdateTrayMenuUI();
        }

        private void BuildTrayIcon()
        {
            _trayMenu = new ContextMenuStrip();

            _trayToggleVisItem = new ToolStripMenuItem("Ocultar / Restaurar PiP (F10)");
            _trayToggleVisItem.Click += (s, e) => ToggleVisibility();

            var trayFocusItem = new ToolStripMenuItem("Alternar Foco Jogo / Edge (F9)");
            trayFocusItem.Click += (s, e) => ToggleGameFocus();

            _trayLockItem = new ToolStripMenuItem("Travar PiP (Bloquear Menus / Tamanho / Scroll)");
            _trayLockItem.Click += (s, e) => ToggleLock();

            _trayClickThroughItem = new ToolStripMenuItem("Modo Click-Through / Fantasma (F8)");
            _trayClickThroughItem.Click += (s, e) => ToggleClickThrough();

            _trayMuteItem = new ToolStripMenuItem("Mutar / Desmutar Jogo (F7)");
            _trayMuteItem.Click += (s, e) => ToggleMuteGame();

            _trayBgMuteItem = new ToolStripMenuItem("Mutar / Desmutar Background (F5)");
            _trayBgMuteItem.Click += (s, e) => ToggleMuteBackground();

            var trayVolMenu = BuildVolumeSubmenu("Volume do Jogo", () => _targetGamePid, v => _gameVolume = v);
            var trayBgVolMenu = BuildVolumeSubmenu("Volume do Background", () => _coverEdgePid, v => _backgroundVolume = v);
            var traySizeMenu = BuildSizePresetsSubmenu();
            var trayCornerMenu = BuildCornerPresetsSubmenu();
            var trayOpacityMenu = BuildOpacitySubmenu();

            _trayShowBarItem = new ToolStripMenuItem("Mostrar Barra Superior (F6)") { Checked = _showTopBar };
            _trayShowBarItem.Click += (s, e) => ToggleTopBar();

            _trayCtrlAltItem = new ToolStripMenuItem("Usar Ctrl+Alt nos Atalhos (evitar conflito)") { Checked = _useCtrlAltHotkeys };
            _trayCtrlAltItem.Click += (s, e) => ToggleHotkeyMode();

            var trayUnpinItem = new ToolStripMenuItem("Destravar Edge / Background");
            trayUnpinItem.Click += (s, e) => { FocusManager.UnpinCoverWindow(); _coverEdgeHwnd = IntPtr.Zero; _coverEdgePid = 0; UpdateVolumeButtonsUI(); };

            var trayExitItem = new ToolStripMenuItem("Sair");
            trayExitItem.Click += (s, e) => Close();

            _trayMenu.Opening += (s, e) => UpdateTrayMenuUI();

            _trayMenu.Items.Add(_trayToggleVisItem);
            _trayMenu.Items.Add(trayFocusItem);
            _trayMenu.Items.Add(_trayLockItem);
            _trayMenu.Items.Add(_trayClickThroughItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayMuteItem);
            _trayMenu.Items.Add(trayVolMenu);
            _trayMenu.Items.Add(_trayBgMuteItem);
            _trayMenu.Items.Add(trayBgVolMenu);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(traySizeMenu);
            _trayMenu.Items.Add(trayCornerMenu);
            _trayMenu.Items.Add(trayOpacityMenu);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayShowBarItem);
            _trayMenu.Items.Add(_trayCtrlAltItem);
            _trayMenu.Items.Add(trayUnpinItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(trayExitItem);

            _trayIcon = new NotifyIcon
            {
                Icon = _appIcon,
                Text = "GamePiP",
                ContextMenuStrip = _trayMenu,
                Visible = true
            };

            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
            UpdateTrayMenuUI();
        }

        private void UpdateTrayMenuUI()
        {
            if (_trayToggleVisItem != null)
            {
                _trayToggleVisItem.Text = (_isHiddenByHotkey || !Visible)
                    ? "Restaurar PiP (F10)"
                    : "Ocultar PiP (F10)";
            }
            if (_trayLockItem != null) _trayLockItem.Checked = _isLocked;
            if (_trayClickThroughItem != null) _trayClickThroughItem.Checked = _isClickThrough;
            if (_trayMuteItem != null) _trayMuteItem.Checked = _isMuted;
            if (_trayBgMuteItem != null) _trayBgMuteItem.Checked = _isBgMuted;
            if (_trayShowBarItem != null) _trayShowBarItem.Checked = _showTopBar;
            if (_trayCtrlAltItem != null) _trayCtrlAltItem.Checked = _useCtrlAltHotkeys;
        }

        private void UpdateVolumeButtonsUI()
        {
            if (_topGameVolBtn != null)
            {
                int pct = (int)Math.Round(_gameVolume * 100);
                _topGameVolBtn.Text = _isMuted ? "Jogo: Mudo" : $"Jogo: {pct}%";
                _topGameVolBtn.ForeColor = _isMuted ? Color.LightCoral : Color.LightGreen;
            }
            if (_topBgVolBtn != null)
            {
                int pct = (int)Math.Round(_backgroundVolume * 100);
                _topBgVolBtn.Text = _isBgMuted ? "BG: Mudo" : $"BG: {pct}%";
                _topBgVolBtn.ForeColor = _isBgMuted ? Color.LightCoral : Color.LightSkyBlue;
            }
        }

        private void BuildTopBar()
        {
            _topMenuStrip = new MenuStrip
            {
                Dock = DockStyle.Top,
                RenderMode = ToolStripRenderMode.Professional,
                BackColor = Color.FromArgb(30, 30, 36),
                ForeColor = Color.WhiteSmoke,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                Padding = new Padding(4, 2, 4, 2),
                Renderer = new DarkMenuRenderer()
            };

            _topMenuStrip.MouseDown += OnSurfaceMouseDown;
            _topMenuStrip.MouseMove += OnSurfaceMouseMove;
            _topMenuStrip.MouseUp += OnSurfaceMouseUp;

            _topGamesMenu = new ToolStripMenuItem("Jogo") { ForeColor = Color.WhiteSmoke };
            _topGamesMenu.DropDownOpening += (s, e) => PopulateWindowMenu(_topGamesMenu, _targetGameHwnd, AttachGame);

            _topCoverMenu = new ToolStripMenuItem("Background") { ForeColor = Color.WhiteSmoke };
            _topCoverMenu.DropDownOpening += (s, e) => PopulateWindowMenu(_topCoverMenu, _coverEdgeHwnd, SetCoverWindow);

            _topLockBtn = new ToolStripMenuItem("Travar: Off")
            {
                ForeColor = Color.WhiteSmoke,
                ToolTipText = "Bloqueia arrasto, redimensionamento, scroll e menu de botão direito para evitar cliques acidentais"
            };
            _topLockBtn.Click += (s, e) => ToggleLock();

            var topOptionsMenu = new ToolStripMenuItem("Opções") { ForeColor = Color.WhiteSmoke };

            var optFocus = new ToolStripMenuItem("Alternar Foco Jogo / Edge (F9)");
            optFocus.Click += (s, e) => ToggleGameFocus();

            _topLockMenuItem = new ToolStripMenuItem("Travar PiP (Bloquear Menus / Tamanho / Scroll)");
            _topLockMenuItem.Click += (s, e) => ToggleLock();

            _topClickThroughItem = new ToolStripMenuItem("Modo Click-Through / Fantasma (F8)");
            _topClickThroughItem.Click += (s, e) => ToggleClickThrough();

            _topMuteItem = new ToolStripMenuItem("Mutar / Desmutar Jogo (F7)");
            _topMuteItem.Click += (s, e) => ToggleMuteGame();

            _topBgMuteItem = new ToolStripMenuItem("Mutar / Desmutar Background (F5)");
            _topBgMuteItem.Click += (s, e) => ToggleMuteBackground();

            var optVolumeMenu = BuildVolumeSubmenu("Volume do Jogo", () => _targetGamePid, v => _gameVolume = v);
            var optBgVolumeMenu = BuildVolumeSubmenu("Volume do Background", () => _coverEdgePid, v => _backgroundVolume = v);
            var optSizeMenu = BuildSizePresetsSubmenu();
            var optCornerMenu = BuildCornerPresetsSubmenu();
            var optOpacityMenu = BuildOpacitySubmenu();

            var optCrop = new ToolStripMenuItem("Recortar Área do Jogo (Crop)...");
            optCrop.Click += (s, e) => StartCropSelection();

            var optResetCrop = new ToolStripMenuItem("Remover Recorte (Mostrar Tudo)");
            optResetCrop.Click += (s, e) => { _cropRect = null; UpdateThumbnailRect(); SaveCurrentSettings(); };

            _topShowBarItem = new ToolStripMenuItem("Mostrar Barra Superior (F6)") { Checked = _showTopBar };
            _topShowBarItem.Click += (s, e) => ToggleTopBar();

            _topCtrlAltItem = new ToolStripMenuItem("Usar Ctrl+Alt nos Atalhos (evitar conflito)") { Checked = _useCtrlAltHotkeys };
            _topCtrlAltItem.Click += (s, e) => ToggleHotkeyMode();

            var optUnpin = new ToolStripMenuItem("Destravar Edge / Background");
            optUnpin.Click += (s, e) => { FocusManager.UnpinCoverWindow(); _coverEdgeHwnd = IntPtr.Zero; _coverEdgePid = 0; };

            var optHide = new ToolStripMenuItem("Ocultar / Mostrar PiP (F10)");
            optHide.Click += (s, e) => ToggleVisibility();

            var optExit = new ToolStripMenuItem("Sair");
            optExit.Click += (s, e) => Close();

            topOptionsMenu.DropDownItems.Add(optFocus);
            topOptionsMenu.DropDownItems.Add(_topLockMenuItem);
            topOptionsMenu.DropDownItems.Add(_topClickThroughItem);
            topOptionsMenu.DropDownItems.Add(new ToolStripSeparator());
            topOptionsMenu.DropDownItems.Add(_topMuteItem);
            topOptionsMenu.DropDownItems.Add(optVolumeMenu);
            topOptionsMenu.DropDownItems.Add(_topBgMuteItem);
            topOptionsMenu.DropDownItems.Add(optBgVolumeMenu);
            topOptionsMenu.DropDownItems.Add(new ToolStripSeparator());
            topOptionsMenu.DropDownItems.Add(optSizeMenu);
            topOptionsMenu.DropDownItems.Add(optCornerMenu);
            topOptionsMenu.DropDownItems.Add(optOpacityMenu);
            topOptionsMenu.DropDownItems.Add(new ToolStripSeparator());
            topOptionsMenu.DropDownItems.Add(optCrop);
            topOptionsMenu.DropDownItems.Add(optResetCrop);
            topOptionsMenu.DropDownItems.Add(new ToolStripSeparator());
            topOptionsMenu.DropDownItems.Add(_topShowBarItem);
            topOptionsMenu.DropDownItems.Add(_topCtrlAltItem);
            topOptionsMenu.DropDownItems.Add(optUnpin);
            topOptionsMenu.DropDownItems.Add(optHide);
            topOptionsMenu.DropDownItems.Add(new ToolStripSeparator());
            topOptionsMenu.DropDownItems.Add(optExit);

            // Botões rápidos de volume ao lado de "Opções"
            _topGameVolBtn = BuildVolumeSubmenu("Jogo: 100%", () => _targetGamePid, v => _gameVolume = v, includeMute: true, onMuteClick: ToggleMuteGame, muteLabel: "Mutar / Desmutar Jogo (F7)");
            _topGameVolBtn.ToolTipText = "Volume do Jogo";

            _topBgVolBtn = BuildVolumeSubmenu("BG: 100%", () => _coverEdgePid, v => _backgroundVolume = v, includeMute: true, onMuteClick: ToggleMuteBackground, muteLabel: "Mutar / Desmutar Background (F5)");
            _topBgVolBtn.ToolTipText = "Volume do Background";

            UpdateVolumeButtonsUI();

            var closeBtn = new ToolStripMenuItem("✕")
            {
                Alignment = ToolStripItemAlignment.Right,
                ForeColor = Color.LightCoral,
                ToolTipText = "Fechar GamePiP"
            };
            closeBtn.Click += (s, e) => Close();

            var hideBarBtn = new ToolStripMenuItem("—")
            {
                Alignment = ToolStripItemAlignment.Right,
                ForeColor = Color.Silver,
                ToolTipText = "Ocultar barra superior (F6)"
            };
            hideBarBtn.Click += (s, e) => ToggleTopBar();

            var edgeQuickBtn = new ToolStripMenuItem("Edge")
            {
                ForeColor = Color.LightSkyBlue,
                ToolTipText = "Auto-detectar janela do Microsoft Edge como background"
            };
            edgeQuickBtn.Click += (s, e) => AutoDetectEdgeCover();

            _topMenuStrip.Items.Add(_topGamesMenu);
            _topMenuStrip.Items.Add(_topCoverMenu);
            _topMenuStrip.Items.Add(edgeQuickBtn);
            _topMenuStrip.Items.Add(_topLockBtn);
            _topMenuStrip.Items.Add(topOptionsMenu);
            _topMenuStrip.Items.Add(_topGameVolBtn);
            _topMenuStrip.Items.Add(_topBgVolBtn);
            _topMenuStrip.Items.Add(closeBtn);
            _topMenuStrip.Items.Add(hideBarBtn);

            MainMenuStrip = _topMenuStrip;
            Controls.Add(_topMenuStrip);
        }

        private void BuildContextMenu()
        {
            _contextMenu = new ContextMenuStrip();
            _ctxGamesMenu = new ToolStripMenuItem("Selecionar Jogo (PiP)");
            _ctxCoverMenu = new ToolStripMenuItem("Fixar Janela por Cima (ex: Edge)");

            _contextMenu.Opening += (s, e) =>
            {
                if (_isLocked)
                {
                    e.Cancel = true;
                    return;
                }
                PopulateWindowMenu(_ctxGamesMenu, _targetGameHwnd, AttachGame);
                PopulateWindowMenu(_ctxCoverMenu, _coverEdgeHwnd, SetCoverWindow);
            };

            var toggleFocusItem = new ToolStripMenuItem("Alternar Foco Jogo / Edge (F9)");
            toggleFocusItem.Click += (s, e) => ToggleGameFocus();

            _ctxLockItem = new ToolStripMenuItem("Travar PiP (Bloquear Menus / Tamanho / Scroll)");
            _ctxLockItem.Click += (s, e) => ToggleLock();

            _ctxClickThroughItem = new ToolStripMenuItem("Modo Click-Through / Fantasma (F8)");
            _ctxClickThroughItem.Click += (s, e) => ToggleClickThrough();

            _ctxMuteItem = new ToolStripMenuItem("Mutar / Desmutar Jogo (F7)");
            _ctxMuteItem.Click += (s, e) => ToggleMuteGame();

            _ctxBgMuteItem = new ToolStripMenuItem("Mutar / Desmutar Background (F5)");
            _ctxBgMuteItem.Click += (s, e) => ToggleMuteBackground();

            var volumeMenu = BuildVolumeSubmenu("Volume do Jogo", () => _targetGamePid, v => _gameVolume = v);
            var bgVolumeMenu = BuildVolumeSubmenu("Volume do Background", () => _coverEdgePid, v => _backgroundVolume = v);
            var sizeMenu = BuildSizePresetsSubmenu();
            var cornerMenu = BuildCornerPresetsSubmenu();
            var opacityMenu = BuildOpacitySubmenu();

            var cropItem = new ToolStripMenuItem("Recortar Área do Jogo (Crop)...");
            cropItem.Click += (s, e) => StartCropSelection();

            var resetCropItem = new ToolStripMenuItem("Remover Recorte (Mostrar Tudo)");
            resetCropItem.Click += (s, e) => { _cropRect = null; UpdateThumbnailRect(); SaveCurrentSettings(); };

            _ctxShowBarItem = new ToolStripMenuItem("Mostrar Barra Superior (F6)") { Checked = _showTopBar };
            _ctxShowBarItem.Click += (s, e) => ToggleTopBar();

            _ctxCtrlAltItem = new ToolStripMenuItem("Usar Ctrl+Alt nos Atalhos (evitar conflito)") { Checked = _useCtrlAltHotkeys };
            _ctxCtrlAltItem.Click += (s, e) => ToggleHotkeyMode();

            var restoreItem = new ToolStripMenuItem("Restaurar / Mostrar PiP (F10)");
            restoreItem.Click += (s, e) => RestoreFromTray();

            var unpinItem = new ToolStripMenuItem("Destravar Edge / Background");
            unpinItem.Click += (s, e) => { FocusManager.UnpinCoverWindow(); _coverEdgeHwnd = IntPtr.Zero; _coverEdgePid = 0; };

            var exitItem = new ToolStripMenuItem("Sair");
            exitItem.Click += (s, e) => Close();

            var ctxEdgeBtn = new ToolStripMenuItem("Auto-detectar Microsoft Edge (Background)");
            ctxEdgeBtn.Click += (s, e) => AutoDetectEdgeCover();

            _contextMenu.Items.Add(_ctxGamesMenu);
            _contextMenu.Items.Add(_ctxCoverMenu);
            _contextMenu.Items.Add(ctxEdgeBtn);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(toggleFocusItem);
            _contextMenu.Items.Add(_ctxLockItem);
            _contextMenu.Items.Add(_ctxClickThroughItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(_ctxMuteItem);
            _contextMenu.Items.Add(volumeMenu);
            _contextMenu.Items.Add(_ctxBgMuteItem);
            _contextMenu.Items.Add(bgVolumeMenu);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(sizeMenu);
            _contextMenu.Items.Add(cornerMenu);
            _contextMenu.Items.Add(opacityMenu);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(cropItem);
            _contextMenu.Items.Add(resetCropItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(_ctxShowBarItem);
            _contextMenu.Items.Add(_ctxCtrlAltItem);
            _contextMenu.Items.Add(restoreItem);
            _contextMenu.Items.Add(unpinItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(exitItem);
        }

        private ToolStripMenuItem BuildVolumeSubmenu(string title, Func<uint> getPid, Action<float> setStoredVolume, bool includeMute = false, Action onMuteClick = null, string muteLabel = "Mutar / Desmutar")
        {
            var menu = new ToolStripMenuItem(title);
            if (includeMute && onMuteClick != null)
            {
                var muteItem = new ToolStripMenuItem(muteLabel);
                muteItem.Click += (s, e) => onMuteClick();
                menu.DropDownItems.Add(muteItem);
                menu.DropDownItems.Add(new ToolStripSeparator());
            }
            foreach (int pct in new[] { 100, 75, 50, 25, 10, 0 })
            {
                var item = new ToolStripMenuItem($"{pct}%");
                int captured = pct;
                item.Click += (s, e) =>
                {
                    float level = captured / 100f;
                    setStoredVolume(level);
                    uint pid = getPid();
                    if (pid != 0)
                    {
                        AudioManager.SetVolumeForProcess(pid, level);
                    }
                    UpdateVolumeButtonsUI();
                    SaveCurrentSettings();
                };
                menu.DropDownItems.Add(item);
            }
            return menu;
        }

        private ToolStripMenuItem BuildSizePresetsSubmenu()
        {
            var menu = new ToolStripMenuItem("Tamanho Rápido");
            var presets = new[] { ("Pequeno (480×270)", 480, 270), ("Médio (640×360)", 640, 360), ("Grande (800×450)", 800, 450) };
            foreach (var p in presets)
            {
                var item = new ToolStripMenuItem(p.Item1);
                int w = p.Item2, h = p.Item3;
                item.Click += (s, e) =>
                {
                    int topOffset = _showTopBar ? _topMenuStrip.Height : 0;
                    Size = new Size(w, h + topOffset);
                    SaveCurrentSettings();
                };
                menu.DropDownItems.Add(item);
            }
            return menu;
        }

        private ToolStripMenuItem BuildCornerPresetsSubmenu()
        {
            var menu = new ToolStripMenuItem("Mover para Canto");
            var items = new[] { ("Superior Esquerdo", 0), ("Superior Direito", 1), ("Inferior Esquerdo", 2), ("Inferior Direito", 3) };
            foreach (var c in items)
            {
                var item = new ToolStripMenuItem(c.Item1);
                int corner = c.Item2;
                item.Click += (s, e) => MoveToCorner(corner);
                menu.DropDownItems.Add(item);
            }
            return menu;
        }

        private void MoveToCorner(int corner)
        {
            var area = Screen.FromControl(this).WorkingArea;
            int x = (corner == 0 || corner == 2) ? area.Left + SnapMargin : area.Right - Width - SnapMargin;
            int y = (corner == 0 || corner == 1) ? area.Top + SnapMargin : area.Bottom - Height - SnapMargin;
            Location = new Point(x, y);
            SaveCurrentSettings();
        }

        private ToolStripMenuItem BuildOpacitySubmenu()
        {
            var opacityMenu = new ToolStripMenuItem("Opacidade");
            foreach (int pct in new[] { 100, 90, 80, 70, 50 })
            {
                var item = new ToolStripMenuItem($"{pct}%");
                item.Click += (s, e) => SetWindowOpacity(pct / 100.0);
                opacityMenu.DropDownItems.Add(item);
            }
            return opacityMenu;
        }

        private void PopulateWindowMenu(ToolStripMenuItem parentMenu, IntPtr selectedHwnd, Action<IntPtr> onSelect)
        {
            parentMenu.DropDownItems.Clear();
            var windows = FocusManager.ListOpenWindows(Handle);
            foreach (var win in windows)
            {
                string shortTitle = win.Title.Length > 45 ? win.Title.Substring(0, 45) + "..." : win.Title;
                var item = new ToolStripMenuItem(shortTitle);
                if (win.Handle == selectedHwnd) item.Checked = true;
                IntPtr capturedHandle = win.Handle;
                item.Click += (s, e) => onSelect(capturedHandle);
                parentMenu.DropDownItems.Add(item);
            }
        }

        private void ToggleHotkeyMode()
        {
            UnregisterGlobalHotkeys();
            _useCtrlAltHotkeys = !_useCtrlAltHotkeys;
            _topCtrlAltItem.Checked = _useCtrlAltHotkeys;
            _ctxCtrlAltItem.Checked = _useCtrlAltHotkeys;
            RegisterGlobalHotkeys();
            _hintLabel.Text = GetHintText();
            SaveCurrentSettings();
        }

        private void RegisterGlobalHotkeys()
        {
            uint mod = _useCtrlAltHotkeys ? (FocusManager.MOD_CONTROL | FocusManager.MOD_ALT) : 0;
            FocusManager.RegisterHotKey(Handle, HOTKEY_TOGGLE_FOCUS, mod, (uint)Keys.F9);
            FocusManager.RegisterHotKey(Handle, HOTKEY_TOGGLE_HIDE, mod, (uint)Keys.F10);
            FocusManager.RegisterHotKey(Handle, HOTKEY_CLICK_THROUGH, mod, (uint)Keys.F8);
            FocusManager.RegisterHotKey(Handle, HOTKEY_MUTE, mod, (uint)Keys.F7);
            FocusManager.RegisterHotKey(Handle, HOTKEY_TOGGLE_BAR, mod, (uint)Keys.F6);
            FocusManager.RegisterHotKey(Handle, HOTKEY_MUTE_BG, mod, (uint)Keys.F5);
        }

        private void UnregisterGlobalHotkeys()
        {
            FocusManager.UnregisterHotKey(Handle, HOTKEY_TOGGLE_FOCUS);
            FocusManager.UnregisterHotKey(Handle, HOTKEY_TOGGLE_HIDE);
            FocusManager.UnregisterHotKey(Handle, HOTKEY_CLICK_THROUGH);
            FocusManager.UnregisterHotKey(Handle, HOTKEY_MUTE);
            FocusManager.UnregisterHotKey(Handle, HOTKEY_TOGGLE_BAR);
            FocusManager.UnregisterHotKey(Handle, HOTKEY_MUTE_BG);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == FocusManager.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_TOGGLE_FOCUS) ToggleGameFocus();
                else if (id == HOTKEY_TOGGLE_HIDE) ToggleVisibility();
                else if (id == HOTKEY_CLICK_THROUGH) ToggleClickThrough();
                else if (id == HOTKEY_MUTE) ToggleMuteGame();
                else if (id == HOTKEY_TOGGLE_BAR) ToggleTopBar();
                else if (id == HOTKEY_MUTE_BG) ToggleMuteBackground();
            }
            else if (m.Msg == WM_NCHITTEST && !_isClickThrough && !_isLocked)
            {
                base.WndProc(ref m);
                int lp = m.LParam.ToInt32();
                int screenX = (short)(lp & 0xFFFF);
                int screenY = (short)((lp >> 16) & 0xFFFF);
                Point pt = PointToClient(new Point(screenX, screenY));

                bool left = pt.X <= ResizeBorderHitSize;
                bool right = pt.X >= ClientSize.Width - ResizeBorderHitSize;
                bool top = pt.Y <= ResizeBorderHitSize;
                bool bottom = pt.Y >= ClientSize.Height - ResizeBorderHitSize;

                if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                if (left) { m.Result = (IntPtr)HTLEFT; return; }
                if (right) { m.Result = (IntPtr)HTRIGHT; return; }
                if (top) { m.Result = (IntPtr)HTTOP; return; }
                if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
                return;
            }
            else if (m.Msg == WM_EXITSIZEMOVE)
            {
                SaveCurrentSettings();
            }

            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Color borderColor = _isGameFocused ? Color.LimeGreen : Color.FromArgb(90, 90, 95);
            if (_isLocked) borderColor = Color.Orange;
            if (_isClickThrough) borderColor = Color.DeepSkyBlue;

            using (var pen = new Pen(borderColor, BorderThickness))
            {
                e.Graphics.DrawRectangle(pen, BorderThickness / 2, BorderThickness / 2,
                    Width - BorderThickness, Height - BorderThickness);
            }

            if (!_isLocked)
            {
                using (var gripPen = new Pen(Color.FromArgb(140, 200, 200, 200), 1.5f))
                {
                    e.Graphics.DrawLine(gripPen, Width - 11, Height - 3, Width - 3, Height - 11);
                    e.Graphics.DrawLine(gripPen, Width - 7, Height - 3, Width - 3, Height - 7);
                }
            }
        }

        private void ToggleLock()
        {
            _isLocked = !_isLocked;
            _isDragging = false;
            UpdateLockUI();
            Invalidate();
        }

        private void UpdateLockUI()
        {
            if (_topLockBtn != null)
            {
                _topLockBtn.Text = _isLocked ? "Travado" : "Travar: Off";
                _topLockBtn.ForeColor = _isLocked ? Color.Orange : Color.WhiteSmoke;
            }
            if (_topLockMenuItem != null) _topLockMenuItem.Checked = _isLocked;
            if (_ctxLockItem != null) _ctxLockItem.Checked = _isLocked;
            if (_trayLockItem != null) _trayLockItem.Checked = _isLocked;

            ContextMenuStrip = _isLocked ? null : _contextMenu;
            if (_hintLabel != null)
                _hintLabel.ContextMenuStrip = _isLocked ? null : _contextMenu;
        }

        private void ToggleTopBar()
        {
            _showTopBar = !_showTopBar;
            _topMenuStrip.Visible = _showTopBar;
            _topShowBarItem.Checked = _showTopBar;
            _ctxShowBarItem.Checked = _showTopBar;
            UpdateThumbnailRect();
            Invalidate();
            SaveCurrentSettings();
        }

        private void AttachGame(IntPtr gameHwnd)
        {
            UnregisterThumbnail();
            _targetGameHwnd = gameHwnd;
            FocusManager.GetWindowThreadProcessId(_targetGameHwnd, out _targetGamePid);

            int hr = DwmInterop.DwmRegisterThumbnail(Handle, _targetGameHwnd, out _thumbHandle);
            if (hr == 0 && _thumbHandle != IntPtr.Zero)
            {
                _hintLabel.Visible = false;
                if (_gameVolume < 0.99f)
                {
                    AudioManager.SetVolumeForProcess(_targetGamePid, _gameVolume);
                }
                UpdateVolumeButtonsUI();
                UpdateThumbnailRect();
                ActivateGameFocus();
            }
            else
            {
                MessageBox.Show($"Não foi possível espelhar a janela (HRESULT: 0x{hr:X}).", "GamePiP");
            }
        }

        private void SetCoverWindowInternal(IntPtr coverHwnd)
        {
            _coverEdgeHwnd = coverHwnd;
            if (_coverEdgeHwnd != IntPtr.Zero)
            {
                FocusManager.GetWindowThreadProcessId(_coverEdgeHwnd, out _coverEdgePid);
                if (_backgroundVolume < 0.99f)
                {
                    AudioManager.SetVolumeForProcess(_coverEdgePid, _backgroundVolume);
                }
            }
            else
            {
                _coverEdgePid = 0;
            }
            UpdateVolumeButtonsUI();
        }

        private void SetCoverWindow(IntPtr coverHwnd)
        {
            FocusManager.UnpinCoverWindow();
            SetCoverWindowInternal(coverHwnd);
            ActivateGameFocus();
        }

        private void AutoDetectEdgeCover()
        {
            IntPtr edgeHwnd = FocusManager.FindWindowByTitleContains(Handle, "Microsoft\u200b Edge", "Microsoft Edge", "- Edge");
            if (edgeHwnd != IntPtr.Zero)
            {
                if (_coverEdgeHwnd != edgeHwnd)
                {
                    FocusManager.UnpinCoverWindow();
                    SetCoverWindowInternal(edgeHwnd);
                }

                FocusManager.FocusCoverWindow(_coverEdgeHwnd);
                _isGameFocused = false;
                Invalidate();
            }
            else
            {
                MessageBox.Show(
                    "Nenhuma janela aberta do Microsoft Edge foi encontrada.\nVocê pode escolher qualquer outro programa no menu 'Background'.",
                    "GamePiP - Edge",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        private void ActivateGameFocus()
        {
            if (_targetGameHwnd == IntPtr.Zero) return;
            IntPtr cover = _coverEdgeHwnd != IntPtr.Zero ? _coverEdgeHwnd : FocusManager.GetForegroundWindow();
            FocusManager.FocusGameBehindCover(_targetGameHwnd, Handle, cover);
            _isGameFocused = true;
            Invalidate();
        }

        private void ToggleGameFocus()
        {
            if (_targetGameHwnd == IntPtr.Zero) return;
            IntPtr fg = FocusManager.GetForegroundWindow();
            if (fg == _targetGameHwnd && _coverEdgeHwnd != IntPtr.Zero)
            {
                FocusManager.FocusCoverWindow(_coverEdgeHwnd);
                _isGameFocused = false;
                Invalidate();
            }
            else
            {
                ActivateGameFocus();
            }
        }

        private void ToggleVisibility()
        {
            if (_isHiddenByHotkey || !Visible) RestoreFromTray();
            else
            {
                _isHiddenByHotkey = true;
                Visible = false;
                UpdateTrayMenuUI();
            }
        }

        private void ToggleClickThrough()
        {
            _isClickThrough = !_isClickThrough;
            int exStyle = FocusManager.GetWindowLong(Handle, FocusManager.GWL_EXSTYLE);
            if (_isClickThrough)
            {
                FocusManager.SetWindowLong(Handle, FocusManager.GWL_EXSTYLE, exStyle | FocusManager.WS_EX_LAYERED | FocusManager.WS_EX_TRANSPARENT);
            }
            else
            {
                FocusManager.SetWindowLong(Handle, FocusManager.GWL_EXSTYLE, exStyle & ~FocusManager.WS_EX_TRANSPARENT);
            }
            _topClickThroughItem.Checked = _isClickThrough;
            _ctxClickThroughItem.Checked = _isClickThrough;
            Invalidate();
        }

        private void ToggleMuteGame()
        {
            if (_targetGamePid == 0) return;
            if (AudioManager.ToggleMuteForProcess(_targetGamePid, out bool muted))
            {
                _isMuted = muted;
                _topMuteItem.Checked = _isMuted;
                _ctxMuteItem.Checked = _isMuted;
                UpdateVolumeButtonsUI();
            }
        }

        private void ToggleMuteBackground()
        {
            if (_coverEdgePid == 0) return;
            if (AudioManager.ToggleMuteForProcess(_coverEdgePid, out bool muted))
            {
                _isBgMuted = muted;
                _topBgMuteItem.Checked = _isBgMuted;
                _ctxBgMuteItem.Checked = _isBgMuted;
                UpdateVolumeButtonsUI();
            }
        }

        private void SetWindowOpacity(double value)
        {
            _currentOpacity = Math.Max(0.25, Math.Min(1.0, value));
            Opacity = _currentOpacity;
            SaveCurrentSettings();
        }

        private void StartCropSelection()
        {
            if (_thumbHandle == IntPtr.Zero) return;

            DwmInterop.DwmQueryThumbnailSourceSize(_thumbHandle, out DwmInterop.PSIZE srcSize);
            if (srcSize.x <= 0 || srcSize.y <= 0) return;

            int topOffset = _showTopBar ? _topMenuStrip.Height : 0;
            Rectangle videoBounds = new Rectangle(
                Left + BorderThickness,
                Top + BorderThickness + topOffset,
                ClientSize.Width - BorderThickness * 2,
                ClientSize.Height - BorderThickness * 2 - topOffset
            );

            using (var overlay = new CropOverlayForm(videoBounds))
            {
                if (overlay.ShowDialog(this) == DialogResult.OK)
                {
                    Rectangle r = overlay.SelectedRect;
                    double scaleX = (double)srcSize.x / Math.Max(1, videoBounds.Width);
                    double scaleY = (double)srcSize.y / Math.Max(1, videoBounds.Height);

                    int baseLeft = _cropRect?.Left ?? 0;
                    int baseTop = _cropRect?.Top ?? 0;

                    int newLeft = baseLeft + (int)(r.Left * scaleX);
                    int newTop = baseTop + (int)(r.Top * scaleY);
                    int newW = (int)(r.Width * scaleX);
                    int newH = (int)(r.Height * scaleY);

                    _cropRect = new Rectangle(
                        Math.Max(0, newLeft),
                        Math.Max(0, newTop),
                        Math.Max(20, newW),
                        Math.Max(20, newH)
                    );
                    UpdateThumbnailRect();
                    SaveCurrentSettings();
                }
            }
        }

        private void UpdateThumbnailRect()
        {
            if (_thumbHandle == IntPtr.Zero) return;

            int topOffset = (_topMenuStrip != null && _showTopBar) ? _topMenuStrip.Height : 0;

            var props = new DwmInterop.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DwmInterop.DWM_TNP_RECTDESTINATION | DwmInterop.DWM_TNP_VISIBLE | DwmInterop.DWM_TNP_SOURCECLIENTAREAONLY,
                fVisible = true,
                fSourceClientAreaOnly = true,
                rcDestination = new DwmInterop.RECT(
                    BorderThickness,
                    BorderThickness + topOffset,
                    ClientSize.Width - BorderThickness,
                    ClientSize.Height - BorderThickness
                )
            };

            if (_cropRect.HasValue)
            {
                Rectangle c = _cropRect.Value;
                props.dwFlags |= DwmInterop.DWM_TNP_RECTSOURCE;
                props.rcSource = new DwmInterop.RECT(c.Left, c.Top, c.Right, c.Bottom);
            }

            DwmInterop.DwmUpdateThumbnailProperties(_thumbHandle, ref props);
        }

        private void UnregisterThumbnail()
        {
            if (_thumbHandle != IntPtr.Zero)
            {
                DwmInterop.DwmUnregisterThumbnail(_thumbHandle);
                _thumbHandle = IntPtr.Zero;
            }
        }

        private void ApplyCornerSnap()
        {
            var area = Screen.FromControl(this).WorkingArea;
            int newX = Location.X;
            int newY = Location.Y;

            if (Math.Abs(newX - area.Left) <= SnapThreshold) newX = area.Left + SnapMargin;
            else if (Math.Abs((newX + Width) - area.Right) <= SnapThreshold) newX = area.Right - Width - SnapMargin;

            if (Math.Abs(newY - area.Top) <= SnapThreshold) newY = area.Top + SnapMargin;
            else if (Math.Abs((newY + Height) - area.Bottom) <= SnapThreshold) newY = area.Bottom - Height - SnapMargin;

            Location = new Point(newX, newY);
        }

        private void OnSurfaceMouseDown(object sender, MouseEventArgs e)
        {
            if (_isLocked) return;
            if (e.Button != MouseButtons.Left) return;

            Point pt = (sender == this) ? e.Location : PointToClient(((Control)sender).PointToScreen(e.Location));
            _isDragging = true;
            _dragOffset = pt;
            ActivateGameFocus();
        }

        private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
        {
            if (_isLocked) return;
            if (_isDragging)
            {
                Point screenPt = Cursor.Position;
                Location = new Point(screenPt.X - _dragOffset.X, screenPt.Y - _dragOffset.Y);
            }
        }

        private void OnSurfaceMouseUp(object sender, MouseEventArgs e)
        {
            if (_isLocked) return;
            if (_isDragging)
            {
                _isDragging = false;
                ApplyCornerSnap();
                SaveCurrentSettings();
            }
        }

        private void OnSurfaceMouseWheel(object sender, MouseEventArgs e)
        {
            if (_isLocked) return;

            if ((ModifierKeys & Keys.Control) == Keys.Control)
            {
                double delta = e.Delta > 0 ? 0.05 : -0.05;
                SetWindowOpacity(_currentOpacity + delta);
                return;
            }

            int topOffset = _showTopBar ? _topMenuStrip.Height : 0;
            int deltaW = e.Delta > 0 ? 64 : -64;
            int newW = Math.Max(240, Width + deltaW);
            int newH = (int)(newW * 9.0 / 16.0) + topOffset;
            Size = new Size(newW, newH);
            SaveCurrentSettings();
        }
    }

    internal class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.ForeColor == SystemColors.ControlText ? Color.WhiteSmoke : e.Item.ForeColor;
            base.OnRenderItemText(e);
        }
    }

    internal class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin => Color.FromArgb(30, 30, 36);
        public override Color MenuStripGradientEnd => Color.FromArgb(30, 30, 36);
        public override Color MenuItemSelected => Color.FromArgb(55, 55, 65);
        public override Color MenuItemBorder => Color.FromArgb(75, 75, 88);
        public override Color MenuBorder => Color.FromArgb(65, 65, 75);
        public override Color ToolStripDropDownBackground => Color.FromArgb(34, 34, 40);
        public override Color ImageMarginGradientBegin => Color.FromArgb(34, 34, 40);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(34, 34, 40);
        public override Color ImageMarginGradientEnd => Color.FromArgb(34, 34, 40);
        public override Color MenuItemPressedGradientBegin => Color.FromArgb(45, 45, 55);
        public override Color MenuItemPressedGradientEnd => Color.FromArgb(45, 45, 55);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(55, 55, 65);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(55, 55, 65);
    }

    #endregion
}
