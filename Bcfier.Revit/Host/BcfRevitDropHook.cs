using Autodesk.Revit.UI;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Bcfier.Revit.Host
{
    /// <summary>
    /// Drop .bcf/.bcfzip на окно Revit по схеме Tammik:
    /// Windows API замечает drag из Explorer, add-in поднимает ExternalEvent
    /// и открывает панель в валидном контексте API.
    ///
    /// Не оборачиваем OLE холста Revit (Revoke/Register/subclass) — это крашило R2026.
    /// UIApplication.DoDragDrop не вызываем: это исходящий drag семейств, .bcf Revit не открывает.
    /// Drop на панель BCF по-прежнему через WPF AllowDrop.
    ///
    /// WH_MOUSE_LL крутится на отдельном STA-потоке со своим message loop.
    /// Если ставить хук на UI Revit, при зависании окна мышь тормозит во всей системе.
    /// </summary>
    public static class BcfRevitDropHook
    {
        private const int WhMouseLl = 14;
        private const int WmLButtonDown = 0x0201;
        private const int WmLButtonUp = 0x0202;
        private const int WmMouseMove = 0x0200;
        private const int WmRButtonDown = 0x0204;
        private const int WmAppSnapshot = 0x8001;
        private const int WmAppCommit = 0x8002;
        private const int WmAppQuit = 0x8003;
        private const int SmCxDrag = 68;
        private const int SmCyDrag = 69;
        private const int GaParent = 1;
        private const int GaRoot = 2;
        private const int GwOwner = 4;
        private const int VkEscape = 0x1B;
        private const int VkLButton = 0x01;
        private const int SwcDesktop = 8;
        private const int SwfoNeedDispatch = 1;
        private const string OwnerProp = "BCFier.BcfRevitDropHook.Owner";

        private static readonly ConcurrentQueue<string> PendingPaths = new ConcurrentQueue<string>();
        private static readonly object InstallLock = new object();
        private static readonly IntPtr OwnerToken = Marshal.AllocHGlobal(4);
        private static readonly BindingFlags GetPropFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.GetProperty;
        private static readonly BindingFlags CallFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.InvokeMethod;
        private const int DragIdDesktopBit = 0x40000000;

        private static ExternalEvent _externalEvent;
        private static IntPtr _mainHwnd;
        private static bool _isOwner;
        private static IntPtr _mouseHook;
        private static LowLevelMouseProc _mouseProc;
        private static SinkWindow _sink;
        private static Thread _hookThread;
        private static uint _ourPid;

        private static int _dragId;
        private static bool _dragCandidate;
        private static bool _passedThreshold;
        private static int _downX;
        private static int _downY;
        private static IntPtr _shellHwnd;
        private static bool _shellIsDesktop;
        private static List<string> _snapshotBcf = new List<string>();
        private static int _snapshotDragId;

        public static bool IsArmed => _externalEvent != null && _mouseHook != IntPtr.Zero;

        /// <summary>Создаёт ExternalEvent. Вызывать из OnStartup / Idling.</summary>
        public static void Initialize()
        {
            if (_externalEvent != null)
                return;

            _externalEvent = ExternalEvent.Create(new BcfDropOpenHandler());
            Log("Initialize: ExternalEvent created");
        }

        /// <summary>
        /// Ставит глобальный WH_MOUSE_LL на отдельном потоке и sink для COM Shell.Application.
        /// HWND Revit не subclass'ится и OLE не трогается.
        /// </summary>
        public static bool TryInstall(IntPtr mainHwnd)
        {
            Initialize();
            if (mainHwnd == IntPtr.Zero)
            {
                Log("TryInstall: mainHwnd=0");
                return false;
            }

            lock (InstallLock)
            {
                _mainHwnd = mainHwnd;
                if (_mouseHook != IntPtr.Zero && _hookThread != null && _hookThread.IsAlive)
                    return true;

                if (!TryClaimOwnership(mainHwnd))
                {
                    Log("TryInstall: ownership held elsewhere");
                    return false;
                }

                StopHookThread_NoLock();

                _ourPid = (uint)Process.GetCurrentProcess().Id;
                var start = new HookThreadStart();
                var thread = new Thread(HookThreadMain)
                {
                    IsBackground = true,
                    Name = "BCFier.BcfDropHook"
                };
                thread.SetApartmentState(ApartmentState.STA);
                _hookThread = thread;
                thread.Start(start);

                if (!start.Ready.Wait(5000))
                {
                    Log("TryInstall: hook thread timeout");
                    start.Ready.Dispose();
                    StopHookThread_NoLock();
                    ReleaseOwnership();
                    return false;
                }

                start.Ready.Dispose();
                if (!start.Ok || _mouseHook == IntPtr.Zero)
                {
                    Log("TryInstall: failed err=" + start.Win32Error
                        + (start.Error != null ? " " + start.Error : string.Empty));
                    StopHookThread_NoLock();
                    ReleaseOwnership();
                    return false;
                }

                Log("TryInstall: WH_MOUSE_LL dedicated-thread hwnd="
                    + mainHwnd.ToInt64().ToString("X"));
                return true;
            }
        }

        /// <summary>
        /// STA-поток: sink + WH_MOUSE_LL + свой message loop (не зависит от UI Revit).
        /// </summary>
        private static void HookThreadMain(object state)
        {
            var start = (HookThreadStart)state;
            try
            {
                _sink = new SinkWindow();
                _mouseProc = MouseProc;
                IntPtr module = GetModuleHandle(null);
                _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
                if (_mouseHook == IntPtr.Zero)
                {
                    start.Win32Error = Marshal.GetLastWin32Error();
                    DestroySink_NoLock();
                    start.Ready.Set();
                    return;
                }

                start.Ok = true;
                start.Ready.Set();
                Application.Run();
            }
            catch (Exception ex)
            {
                start.Error = ex.Message;
                try { start.Ready.Set(); }
                catch { }
            }
            finally
            {
                UnhookMouse_NoLock();
                DestroySink_NoLock();
            }
        }

        private sealed class HookThreadStart
        {
            public readonly ManualResetEventSlim Ready = new ManualResetEventSlim(false);
            public bool Ok;
            public int Win32Error;
            public string Error;
        }

        public static void Refresh()
        {
            Refresh(IntPtr.Zero);
        }

        /// <summary>Только запоминает MainWindowHandle, без обхода детей Revit.</summary>
        public static void Refresh(IntPtr mainHwnd)
        {
            if (mainHwnd != IntPtr.Zero)
                _mainHwnd = mainHwnd;
        }

        public static void Uninstall()
        {
            lock (InstallLock)
            {
                ResetDrag();
                StopHookThread_NoLock();
                ReleaseOwnership();
                _mainHwnd = IntPtr.Zero;
                while (PendingPaths.TryDequeue(out _))
                {
                }

                Log("Uninstall done");
            }
        }

        private static List<string> TakePending()
        {
            var paths = new List<string>();
            while (PendingPaths.TryDequeue(out string path))
                paths.Add(path);
            return paths;
        }

        private static bool TryClaimOwnership(IntPtr mainHwnd)
        {
            IntPtr existing = GetProp(mainHwnd, OwnerProp);
            if (existing != IntPtr.Zero && existing != OwnerToken)
                return false;

            if (existing == IntPtr.Zero && !SetProp(mainHwnd, OwnerProp, OwnerToken))
                return false;

            _isOwner = true;
            return true;
        }

        private static void ReleaseOwnership()
        {
            if (_isOwner && _mainHwnd != IntPtr.Zero)
            {
                try
                {
                    RemoveProp(_mainHwnd, OwnerProp);
                }
                catch
                {
                }
            }

            _isOwner = false;
        }

        /// <summary>Останавливает hook-поток: quit → unhook → join.</summary>
        private static void StopHookThread_NoLock()
        {
            Thread thread = _hookThread;
            IntPtr sinkHwnd = _sink != null ? _sink.Handle : IntPtr.Zero;

            if (sinkHwnd != IntPtr.Zero)
                PostMessage(sinkHwnd, WmAppQuit, IntPtr.Zero, IntPtr.Zero);

            if (thread != null && thread.IsAlive)
            {
                if (!thread.Join(2000))
                {
                    Log("StopHookThread: join timeout, force unhook");
                    UnhookMouse_NoLock();
                    try { thread.Join(500); }
                    catch { }
                }
            }

            _hookThread = null;
            UnhookMouse_NoLock();
            DestroySink_NoLock();
        }

        private static void UnhookMouse_NoLock()
        {
            if (_mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }

            _mouseProc = null;
        }

        private static void DestroySink_NoLock()
        {
            if (_sink == null)
                return;

            try
            {
                _sink.DestroyHandle();
            }
            catch
            {
            }

            _sink = null;
        }

        /// <summary>
        /// Колбэк WH_MOUSE_LL: только флаги и PostMessage. COM и Revit API здесь нельзя.
        /// </summary>
        private static IntPtr MouseProc(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && lParam != IntPtr.Zero)
            {
                try
                {
                    int msg = wParam.ToInt32();
                    var info = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                    if (msg == WmLButtonDown)
                        OnLeftDown(info.pt);
                    else if (msg == WmMouseMove)
                        OnMouseMove(info.pt);
                    else if (msg == WmLButtonUp)
                        OnLeftUp(info.pt);
                    else if (msg == WmRButtonDown)
                        ResetDrag();
                }
                catch (Exception ex)
                {
                    Log("MouseProc exception: " + ex.Message);
                }
            }

            return CallNextHookEx(_mouseHook, code, wParam, lParam);
        }

        private static void OnLeftDown(Point pt)
        {
            ResetDrag();
            IntPtr hit = WindowFromPoint(pt);
            IntPtr shell = FindShellWindow(hit, out bool desktop);
            if (shell == IntPtr.Zero)
                return;

            _dragCandidate = true;
            _downX = pt.x;
            _downY = pt.y;
            _shellHwnd = shell;
            _shellIsDesktop = desktop;
            _dragId++;
            int packed = _dragId;
            if (desktop)
                packed |= DragIdDesktopBit;
            PostSink(WmAppSnapshot, packed, shell);
        }

        private static void OnMouseMove(Point pt)
        {
            if (!_dragCandidate)
                return;

            if ((GetAsyncKeyState(VkEscape) & 0x8000) != 0)
            {
                ResetDrag();
                return;
            }

            if (!_passedThreshold)
            {
                int cx = Math.Max(1, GetSystemMetrics(SmCxDrag));
                int cy = Math.Max(1, GetSystemMetrics(SmCyDrag));
                if (Math.Abs(pt.x - _downX) >= cx || Math.Abs(pt.y - _downY) >= cy)
                    _passedThreshold = true;
            }

            // На время OLE DoDragDrop WM_LBUTTONUP иногда не доходит до LL-хука.
            // Отпускание ЛКМ ловим по GetAsyncKeyState.
            if (_passedThreshold && (GetAsyncKeyState(VkLButton) & 0x8000) == 0)
                TryCommitDrop(pt, "move-btn-up");
        }

        private static void OnLeftUp(Point pt)
        {
            TryCommitDrop(pt, "lbuttonup");
        }

        /// <summary>
        /// Завершает drag: если порог пройден и курсор над нашим Revit — очередь + ExternalEvent.
        /// </summary>
        private static void TryCommitDrop(Point pt, string reason)
        {
            if (!_dragCandidate)
                return;

            bool threshold = _passedThreshold;
            bool over = IsPointOverOurRevit(pt, out string detail);
            int id = _dragId;
            ResetDrag();

            if (!threshold || !over)
            {
                Log("Commit reject src=" + reason
                    + " thr=" + threshold
                    + " over=" + over
                    + " " + detail);
                return;
            }

            Log("Commit ok src=" + reason + " drag=" + id + " " + detail);
            PostSink(WmAppCommit, id, new IntPtr(1));
        }

        private static void ResetDrag()
        {
            _dragCandidate = false;
            _passedThreshold = false;
            _shellHwnd = IntPtr.Zero;
            _shellIsDesktop = false;
        }

        private static void PostSink(int msg, int dragId, IntPtr lParam)
        {
            IntPtr hwnd = _sink != null ? _sink.Handle : IntPtr.Zero;
            if (hwnd == IntPtr.Zero)
                return;

            PostMessage(hwnd, (uint)msg, new IntPtr(dragId), lParam);
        }

        private static void OnSinkMessage(int msg, IntPtr wParam, IntPtr lParam)
        {
            int packed = wParam.ToInt32();
            bool desktop = (packed & DragIdDesktopBit) != 0;
            int dragId = packed & ~DragIdDesktopBit;
            try
            {
                if (msg == WmAppSnapshot)
                {
                    _snapshotBcf = ReadExplorerBcfSelection(lParam, desktop);
                    _snapshotDragId = dragId;
                    Log("Snapshot drag=" + dragId + " desktop=" + desktop + " bcf=" + _snapshotBcf.Count);
                    return;
                }

                if (msg != WmAppCommit)
                    return;

                if (dragId != _snapshotDragId || _snapshotBcf == null || _snapshotBcf.Count == 0)
                {
                    Log("Commit skipped drag=" + dragId + " snap=" + _snapshotDragId);
                    return;
                }

                EnqueueBcfAndRaise(_snapshotBcf);
            }
            catch (Exception ex)
            {
                Log("OnSinkMessage exception: " + ex.Message);
            }
        }

        private static void EnqueueBcfAndRaise(IEnumerable<string> paths)
        {
            bool any = false;
            foreach (string path in paths)
            {
                if (!IsBcfPath(path))
                    continue;

                if (Array.Exists(PendingPaths.ToArray(), p =>
                    string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
                    continue;

                PendingPaths.Enqueue(path);
                any = true;
                Log("Enqueue: " + path);
            }

            if (!any)
                return;

            try
            {
                if (_externalEvent == null)
                {
                    Log("Raise skipped: ExternalEvent is null");
                    return;
                }

                _externalEvent.Raise();
                Log("Raise ExternalEvent: ok");
            }
            catch (Exception ex)
            {
                Log("Raise failed: " + ex.Message);
            }
        }

        private static bool IsBcfPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            string extension = Path.GetExtension(path);
            return extension.Equals(".bcf", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".bcfzip", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Курсор над окном нашего процесса Revit (не Explorer).
        /// WPF-панель BCF пропускаем — у неё свой AllowDrop.
        /// Не требуем точного MainWindowHandle: у R2023 дерево HWND другое, чем у root.
        /// </summary>
        private static bool IsPointOverOurRevit(Point pt, out string detail)
        {
            detail = "pt=" + pt.x + "," + pt.y;
            IntPtr hwnd = WindowFromPoint(pt);
            if (hwnd == IntPtr.Zero)
            {
                detail += " hwnd=0";
                return false;
            }

            string cls = GetWindowClass(hwnd);
            GetWindowThreadProcessId(hwnd, out uint pid);
            IntPtr root = GetAncestor(hwnd, GaRoot);
            detail += " hwnd=" + hwnd.ToInt64().ToString("X")
                + " cls=" + cls
                + " pid=" + pid
                + " our=" + _ourPid
                + " root=" + root.ToInt64().ToString("X")
                + " main=" + _mainHwnd.ToInt64().ToString("X");

            if (pid != _ourPid)
                return false;

            // Холст вида — MFC AfxFrameOrView*. Выше по дереву у Revit часто есть
            // HwndWrapper (лента/WPF host); из-за этого старый HasWpfAncestor ложно
            // отсекал именно рабочий drop на модель.
            if (IsRevitNativeView(cls))
            {
                detail += " canvas=1";
                return true;
            }

            if (HasWpfAncestor(hwnd))
            {
                detail += " wpf=1";
                return false;
            }

            // Достаточно того же процесса: canvas / MDI / floating view.
            if (_mainHwnd == IntPtr.Zero)
                return true;

            if (hwnd == _mainHwnd || root == _mainHwnd)
                return true;

            if (IsChild(_mainHwnd, hwnd) || IsChild(root, _mainHwnd) || IsChild(_mainHwnd, root))
                return true;

            IntPtr owner = GetWindow(root, GwOwner);
            if (owner == _mainHwnd)
                return true;

            // R2022/R2023: MainWindowHandle часто не корень дерева холста.
            // Раз pid наш и это не WPF — считаем hit валидным.
            detail += " samePidFallback=1";
            return true;
        }

        /// <summary>Native-холст вида Revit (не WPF-панель).</summary>
        private static bool IsRevitNativeView(string className)
        {
            if (string.IsNullOrEmpty(className))
                return false;

            return className.StartsWith("AfxFrameOrView", StringComparison.OrdinalIgnoreCase)
                || className.StartsWith("AfxWnd", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasWpfAncestor(IntPtr hwnd)
        {
            IntPtr current = hwnd;
            for (int i = 0; i < 12 && current != IntPtr.Zero; i++)
            {
                if (GetWindowClass(current).StartsWith("HwndWrapper", StringComparison.Ordinal))
                    return true;

                IntPtr parent = GetParentWindow(current);
                if (parent == current)
                    break;
                current = parent;
            }

            return false;
        }

        private static IntPtr FindShellWindow(IntPtr hwnd, out bool desktop)
        {
            desktop = false;
            IntPtr current = hwnd;
            for (int i = 0; i < 16 && current != IntPtr.Zero; i++)
            {
                string cls = GetWindowClass(current);
                if (cls == "CabinetWClass" || cls == "ExploreWClass")
                    return current;

                if (cls == "Progman" || cls == "WorkerW")
                {
                    desktop = true;
                    return current;
                }

                IntPtr parent = GetParentWindow(current);
                if (parent == IntPtr.Zero || parent == current)
                    break;
                current = parent;
            }

            return IntPtr.Zero;
        }

        private static IntPtr GetParentWindow(IntPtr hwnd)
        {
            IntPtr parent = GetParent(hwnd);
            if (parent != IntPtr.Zero)
                return parent;
            return GetAncestor(hwnd, GaParent);
        }

        private static string GetWindowClass(IntPtr hwnd)
        {
            var buffer = new StringBuilder(256);
            int length = GetClassName(hwnd, buffer, buffer.Capacity);
            return length > 0 ? buffer.ToString() : string.Empty;
        }

        /// <summary>Пути выбранных файлов в окне Explorer / на рабочем столе.</summary>
        private static List<string> ReadExplorerBcfSelection(IntPtr shellHwnd, bool desktop)
        {
            var result = new List<string>();
            if (shellHwnd == IntPtr.Zero && !desktop)
                return result;

            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null)
                return result;

            object shell = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                object windows = InvokeMember(shell, "Windows");
                if (windows == null)
                    return result;

                try
                {
                    if (desktop)
                        TryReadDesktopSelection(windows, result);
                    else
                        TryReadExplorerWindowSelection(windows, shellHwnd, result);
                }
                finally
                {
                    ReleaseCom(windows);
                }
            }
            catch (Exception ex)
            {
                Log("ReadExplorerBcfSelection: " + ex.Message);
            }
            finally
            {
                ReleaseCom(shell);
            }

            return result;
        }

        private static void TryReadExplorerWindowSelection(object windows, IntPtr shellHwnd, List<string> result)
        {
            int count = Convert.ToInt32(GetMember(windows, "Count") ?? 0);
            for (int i = 0; i < count; i++)
            {
                object window = InvokeMember(windows, "Item", i);
                if (window == null)
                    continue;

                try
                {
                    object hwndObj = GetMember(window, "HWND");
                    if (hwndObj == null)
                        continue;

                    if (Convert.ToInt64(hwndObj) != shellHwnd.ToInt64())
                        continue;

                    AddBcfFromSelectedItems(window, result);
                    return;
                }
                finally
                {
                    ReleaseCom(window);
                }
            }
        }

        private static void TryReadDesktopSelection(object windows, List<string> result)
        {
            var args = new object[] { 0, Type.Missing, SwcDesktop, 0, SwfoNeedDispatch };
            var mods = new ParameterModifier[1];
            mods[0] = new ParameterModifier(5);
            mods[0][3] = true;

            object desktopWindow;
            try
            {
                desktopWindow = windows.GetType().InvokeMember(
                    "FindWindowSW",
                    BindingFlags.InvokeMethod,
                    null,
                    windows,
                    args,
                    mods,
                    null,
                    null);
            }
            catch
            {
                return;
            }

            if (desktopWindow == null)
                return;

            try
            {
                AddBcfFromSelectedItems(desktopWindow, result);
            }
            finally
            {
                ReleaseCom(desktopWindow);
            }
        }

        private static void AddBcfFromSelectedItems(object window, List<string> result)
        {
            object document = GetMember(window, "Document");
            if (document == null)
                return;

            object selected = InvokeMember(document, "SelectedItems");
            if (selected == null)
                return;

            try
            {
                int count = Convert.ToInt32(GetMember(selected, "Count") ?? 0);
                for (int i = 0; i < count; i++)
                {
                    object item = InvokeMember(selected, "Item", i)
                        ?? InvokeMember(selected, "Item", i + 1);
                    if (item == null)
                        continue;

                    try
                    {
                        string path = Convert.ToString(GetMember(item, "Path"));
                        if (IsBcfPath(path))
                            result.Add(path);
                    }
                    finally
                    {
                        ReleaseCom(item);
                    }
                }
            }
            finally
            {
                ReleaseCom(selected);
            }
        }

        private static object GetMember(object target, string name)
        {
            return TryDispatch(target, name, GetPropFlags, null)
                ?? TryDispatch(target, name, CallFlags, null);
        }

        private static object InvokeMember(object target, string name, params object[] args)
        {
            return TryDispatch(target, name, CallFlags, args)
                ?? TryDispatch(target, name, GetPropFlags, args);
        }

        private static object TryDispatch(object target, string name, BindingFlags flags, object[] args)
        {
            if (target == null)
                return null;

            try
            {
                return target.GetType().InvokeMember(name, flags, null, target, args);
            }
            catch
            {
                return null;
            }
        }

        private static void ReleaseCom(object com)
        {
            if (com == null || !Marshal.IsComObject(com))
                return;

            try
            {
                Marshal.FinalReleaseComObject(com);
            }
            catch
            {
            }
        }

        private static void Log(string message)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BCFier");
                Directory.CreateDirectory(dir);
                File.AppendAllText(
                    Path.Combine(dir, "bcf-drop.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " [BCFier] " + message + Environment.NewLine);
            }
            catch
            {
            }
        }

        private sealed class SinkWindow : NativeWindow
        {
            public SinkWindow()
            {
                try
                {
                    var cp = new CreateParams
                    {
                        Caption = "BCFier.BcfExplorerDropSink",
                        Parent = new IntPtr(-3)
                    };
                    CreateHandle(cp);
                }
                catch
                {
                    var cp = new CreateParams
                    {
                        Caption = "BCFier.BcfExplorerDropSink",
                        X = 0,
                        Y = 0,
                        Width = 1,
                        Height = 1,
                        Style = unchecked((int)0x80000000)
                    };
                    CreateHandle(cp);
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmAppSnapshot || m.Msg == WmAppCommit)
                {
                    OnSinkMessage(m.Msg, m.WParam, m.LParam);
                    return;
                }

                if (m.Msg == WmAppQuit)
                {
                    try
                    {
                        Application.ExitThread();
                    }
                    catch
                    {
                    }

                    return;
                }

                base.WndProc(ref m);
            }
        }

        private sealed class BcfDropOpenHandler : IExternalEventHandler
        {
            /// <summary>Открывает панель BCF и грузит файлы из очереди.</summary>
            public void Execute(UIApplication app)
            {
                try
                {
                    if (app == null)
                        return;

                    BcfierRevitHost.EnsurePrivateAssemblyResolve();

                    List<string> paths = TakePending();
                    Log("BcfDropOpenHandler Execute paths=" + paths.Count);
                    if (paths.Count == 0)
                        return;

                    IntPtr owner = app.MainWindowHandle;
                    if (owner == IntPtr.Zero)
                        owner = _mainHwnd;

                    BcfierRevitHost.OpenPanelAndLoadFiles(app, owner, paths);
                }
                catch (Exception ex)
                {
                    Log("BcfDropOpenHandler exception: " + ex);
                    BcfierRevitHost.ShowRevitError("BCF", ex.Message);
                }
            }

            public string GetName() => "BcfDropOpenHandler";
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MsllHookStruct
        {
            public Point pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, int gaFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, int uCmd);

        [DllImport("user32.dll")]
        private static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetProp(IntPtr hWnd, string lpString);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetProp(IntPtr hWnd, string lpString, IntPtr hData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr RemoveProp(IntPtr hWnd, string lpString);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);
    }
}
