using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopPet
{
    // ---------------------------------------------------------------
    // UI Automation COM 인터페이스 (UIAutomationClient.h 의 vtable 순서 그대로).
    // 쓰지 않는 메서드는 자리만 채우는 더미로 선언한다.
    // ---------------------------------------------------------------

    [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationCondition
    {
    }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationElementArray
    {
        int Length { get; }
        IUIAutomationElement GetElement(int index);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomationElement
    {
        void _SetFocus();
        void _GetRuntimeId();
        void _FindFirst();
        IUIAutomationElementArray FindAll(int scope, IUIAutomationCondition condition);
        void _FindFirstBuildCache();
        void _FindAllBuildCache();
        void _BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)]
        object GetCurrentPropertyValue(int propertyId);
    }

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUIAutomation
    {
        void _CompareElements();
        void _CompareRuntimeIds();
        void _GetRootElement();
        IUIAutomationElement ElementFromHandle(IntPtr hwnd);
        void _ElementFromPoint();
        void _GetFocusedElement();
        void _GetRootElementBuildCache();
        void _ElementFromHandleBuildCache();
        void _ElementFromPointBuildCache();
        void _GetFocusedElementBuildCache();
        void _CreateTreeWalker();
        void _get_ControlViewWalker();
        void _get_ContentViewWalker();
        void _get_RawViewWalker();
        void _get_RawViewCondition();
        void _get_ControlViewCondition();
        void _get_ContentViewCondition();
        void _CreateCacheRequest();
        IUIAutomationCondition CreateTrueCondition();
    }

    internal sealed class ScanResult
    {
        public List<Poi> Icons = new List<Poi>();
        public List<Poi> Taskbar = new List<Poi>();
        public bool DesktopIconsShown;
        public DateTime Time;
        public string Error;
    }

    /// <summary>
    /// 백그라운드 스레드에서 몇 초마다 바탕화면 아이콘과 작업 표시줄 버튼의 위치·이름을 읽는다.
    /// (Windows 의 UI Automation 을 사용 — 화면 읽기 프로그램이 쓰는 것과 같은 정식 방법)
    /// </summary>
    internal sealed class Scanner
    {
        const int TreeScope_Children = 2;
        const int TreeScope_Descendants = 4;
        const int UIA_BoundingRectanglePropertyId = 30001;
        const int UIA_ControlTypePropertyId = 30003;
        const int UIA_NamePropertyId = 30005;
        const int UIA_IsOffscreenPropertyId = 30022;
        const int UIA_ButtonControlTypeId = 50000;
        const int UIA_ListItemControlTypeId = 50007;
        const int UIA_MenuItemControlTypeId = 50011;
        const int UIA_SplitButtonControlTypeId = 50031;

        static readonly Guid CLSID_CUIAutomation = new Guid("ff48dba4-60ef-4201-aa87-54103eef594e");

        volatile ScanResult latest;
        volatile bool stop;
        Thread thread;
        public volatile bool ScanTaskbar = true;
        public volatile bool ScanIcons = true;
        public volatile int IconScanMs = 8000;      // 바탕화면 아이콘 스캔 주기(기본 8초)
        public volatile int TaskbarScanMs = 20000;  // 작업 표시줄 스캔 주기(기본 20초)

        public ScanResult Latest { get { return latest; } }

        public void Start()
        {
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "DesktopPet.Scanner";
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Stop()
        {
            stop = true;
        }

        void Run()
        {
            IUIAutomation uia;
            IUIAutomationCondition all;
            try
            {
                uia = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_CUIAutomation));
                all = uia.CreateTrueCondition();
            }
            catch (Exception ex)
            {
                Log.Error("UI Automation 초기화", ex);
                ScanResult r = new ScanResult();
                r.Time = DateTime.Now;
                r.Error = "UI Automation 초기화 실패: " + ex.Message;
                latest = r;
                return;
            }

            List<Poi> taskbar = new List<Poi>();
            DateTime nextTaskbar = DateTime.MinValue;
            bool firstLogged = false;
            while (!stop)
            {
                ScanResult r = new ScanResult();
                r.Time = DateTime.Now;
                try
                {
                    bool shown = false;
                    r.Icons = ScanIcons ? ScanDesktopIcons(uia, all, out shown) : new List<Poi>();
                    r.DesktopIconsShown = shown;
                }
                catch (Exception ex)
                {
                    r.Error = "바탕화면 아이콘 읽기 실패: " + ex.Message;
                    Log.Error("아이콘 스캔", ex);
                }
                if (DateTime.Now >= nextTaskbar)
                {
                    try
                    {
                        taskbar = ScanTaskbar ? ScanTaskbars(uia, all) : new List<Poi>();
                    }
                    catch (Exception ex)
                    {
                        r.Error = (r.Error == null ? "" : r.Error + " / ") + "작업 표시줄 읽기 실패: " + ex.Message;
                        Log.Error("작업 표시줄 스캔", ex);
                    }
                    nextTaskbar = DateTime.Now.AddMilliseconds(Math.Max(2000, TaskbarScanMs));
                }
                r.Taskbar = taskbar;
                latest = r;
                if (!firstLogged)
                {
                    firstLogged = true;
                    Log.Info("첫 스캔: 바탕화면 아이콘 " + r.Icons.Count + "개, 작업 표시줄 버튼 " + r.Taskbar.Count + "개" + (r.Error != null ? " (" + r.Error + ")" : ""));
                }
                int reps = Math.Max(5, IconScanMs / 100);   // 아이콘 스캔 주기(최소 0.5초)
                for (int i = 0; i < reps && !stop; i++) Thread.Sleep(100);
            }
        }

        static List<Poi> ScanDesktopIcons(IUIAutomation uia, IUIAutomationCondition all, out bool shown)
        {
            List<Poi> list = new List<Poi>();
            shown = false;
            IntPtr lv = Native.FindDesktopListView();
            if (lv == IntPtr.Zero || !Native.IsWindowVisible(lv)) return list;
            shown = true;
            IUIAutomationElement root = uia.ElementFromHandle(lv);
            if (root == null) return list;
            IUIAutomationElementArray arr = null;
            try
            {
                arr = root.FindAll(TreeScope_Children, all);
                if (arr == null) return list;
                Dictionary<string, int> seen = new Dictionary<string, int>();
                int n = arr.Length;
                for (int i = 0; i < n; i++)
                {
                    IUIAutomationElement e = arr.GetElement(i);
                    if (e == null) continue;
                    try
                    {
                        if (ToInt(e.GetCurrentPropertyValue(UIA_ControlTypePropertyId)) != UIA_ListItemControlTypeId) continue;
                        if (ToBool(e.GetCurrentPropertyValue(UIA_IsOffscreenPropertyId))) continue;
                        RectD rect;
                        if (!TryRect(e.GetCurrentPropertyValue(UIA_BoundingRectanglePropertyId), out rect)) continue;
                        string name = e.GetCurrentPropertyValue(UIA_NamePropertyId) as string;
                        if (string.IsNullOrEmpty(name)) name = "아이콘";
                        Poi p = new Poi();
                        p.Kind = PoiKind.DesktopIcon;
                        p.Name = name;
                        p.Key = UniqueKey(seen, "icon/" + name);
                        p.Rect = rect;
                        list.Add(p);
                    }
                    finally
                    {
                        Release(e);
                    }
                }
            }
            finally
            {
                Release(arr);
                Release(root);
            }
            return list;
        }

        static List<Poi> ScanTaskbars(IUIAutomation uia, IUIAutomationCondition all)
        {
            List<Poi> list = new List<Poi>();
            Dictionary<string, int> seen = new Dictionary<string, int>();
            foreach (IntPtr tray in Native.FindTaskbars())
            {
                Native.RECT tr;
                if (!Native.GetWindowRect(tray, out tr)) continue;
                IUIAutomationElement root = uia.ElementFromHandle(tray);
                if (root == null) continue;
                IUIAutomationElementArray arr = null;
                try
                {
                    arr = root.FindAll(TreeScope_Descendants, all);
                    if (arr == null) continue;
                    int n = Math.Min(arr.Length, 400);
                    for (int i = 0; i < n; i++)
                    {
                        IUIAutomationElement e = arr.GetElement(i);
                        if (e == null) continue;
                        try
                        {
                            int ct = ToInt(e.GetCurrentPropertyValue(UIA_ControlTypePropertyId));
                            if (ct != UIA_ButtonControlTypeId && ct != UIA_SplitButtonControlTypeId
                                && ct != UIA_MenuItemControlTypeId && ct != UIA_ListItemControlTypeId) continue;
                            RectD rect;
                            if (!TryRect(e.GetCurrentPropertyValue(UIA_BoundingRectanglePropertyId), out rect)) continue;
                            if (rect.Width < 8 || rect.Height < 8 || rect.Width > 400 || rect.Height > 200) continue;
                            if (rect.Left < tr.Left - 2 || rect.Right > tr.Right + 2 || rect.Top < tr.Top - 2 || rect.Bottom > tr.Bottom + 2) continue;
                            string name = e.GetCurrentPropertyValue(UIA_NamePropertyId) as string;
                            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0) continue;
                            bool dup = false;
                            foreach (Poi q in list)
                            {
                                if (Math.Abs(q.Rect.CenterX - rect.CenterX) < 4 && Math.Abs(q.Rect.CenterY - rect.CenterY) < 4) { dup = true; break; }
                            }
                            if (dup) continue;
                            Poi p = new Poi();
                            p.Kind = PoiKind.TaskbarButton;
                            p.Name = name.Trim();
                            p.Key = UniqueKey(seen, "tb/" + Lines.ShortName(p.Name));
                            p.Rect = rect;
                            list.Add(p);
                        }
                        finally
                        {
                            Release(e);
                        }
                    }
                }
                finally
                {
                    Release(arr);
                    Release(root);
                }
            }
            return list;
        }

        static string UniqueKey(Dictionary<string, int> seen, string baseKey)
        {
            int n;
            seen.TryGetValue(baseKey, out n);
            seen[baseKey] = n + 1;
            return baseKey + "#" + n;
        }

        static bool TryRect(object v, out RectD rect)
        {
            rect = new RectD();
            double[] a = v as double[];
            if (a == null || a.Length < 4) return false;
            if (double.IsNaN(a[0]) || double.IsInfinity(a[0]) || a[2] <= 1 || a[3] <= 1) return false;
            rect = new RectD(a[0], a[1], a[0] + a[2], a[1] + a[3]);
            return true;
        }

        static int ToInt(object v)
        {
            if (v is int) return (int)v;
            if (v == null) return 0;
            try { return Convert.ToInt32(v); } catch (Exception) { return 0; }
        }

        static bool ToBool(object v)
        {
            if (v is bool) return (bool)v;
            return false;
        }

        static void Release(object com)
        {
            if (com == null) return;
            try { if (Marshal.IsComObject(com)) Marshal.ReleaseComObject(com); } catch (Exception) { }
        }
    }
}
