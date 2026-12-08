using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// ============================================================================
// Win32 原生 API 封装：分层窗口绘制、DIB 内存位图、窗口层级监控、DPI 与音频输出
// ============================================================================
static class Native
{
    // 分层窗口与 GDI 内存位图
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Point pptDst, ref Size psize, IntPtr hdcSrc, ref Point pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    // 内存清零/拷贝与进程工作集裁剪
    [DllImport("kernel32.dll", EntryPoint = "RtlZeroMemory")] public static extern void ZeroMemory(IntPtr dest, UIntPtr size);
    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] public static extern void CopyMemory(IntPtr dest, IntPtr src, UIntPtr size);
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    // 任务栏查找、全屏窗口检测、Z 序维护与鼠标输入
    [DllImport("user32.dll")] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr val);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point pt);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(Point pt, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hmon, int dpiType, out uint dpiX, out uint dpiY);

    // WinMM 底层 PCM 音频输出（零外部依赖）
    [DllImport("winmm.dll")] public static extern uint waveOutOpen(out IntPtr hwo, int devId, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] public static extern uint waveOutClose(IntPtr hwo);
    [DllImport("winmm.dll")] public static extern uint waveOutReset(IntPtr hwo);
    [DllImport("winmm.dll")] public static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern uint waveOutWrite(IntPtr hwo, IntPtr hdr, int size);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    public struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels;
        public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant;
    }

    // 通用范围裁剪辅助函数
    public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    public static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

    // 读取指定窗口的 Win32 类名
    public static string GetClass(IntPtr hWnd, StringBuilder buf)
    {
        if (hWnd == IntPtr.Zero) return "";
        buf.Clear();
        GetClassName(hWnd, buf, buf.Capacity);
        return buf.ToString();
    }

    // 获取指定屏幕区域的每显示器 DPI 缩放倍率
    public static float GetMonitorDpi(Rectangle b)
    {
        try
        {
            uint dx, dy;
            IntPtr hm = MonitorFromPoint(new Point(b.Left + b.Width / 2, b.Top + b.Height / 2), 2);
            if (GetDpiForMonitor(hm, 0, out dx, out dy) == 0 && dx >= 96) return dx / 96f;
        }
        catch { }
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f);
    }
}

// ============================================================================
// 预乘 Alpha 精灵结构：启动时将 GDI+ 矢量贴图烘焙为纯 uint[] 像素数组并释放 GDI 资源
// ============================================================================
struct Sprite
{
    public int W, H, Half;
    public uint[] Pix;

    // 从 Bitmap 抽取 32bpp 预乘像素并立即销毁源位图
    public static unsafe Sprite FromBitmap(Bitmap bmp, int half)
    {
        int w = bmp.Width, h = bmp.Height;
        var pix = new uint[w * h];
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < h; y++)
            {
                uint* src = (uint*)((byte*)bd.Scan0 + y * bd.Stride);
                for (int x = 0, row = y * w; x < w; x++) pix[row + x] = src[x];
            }
        }
        finally { bmp.UnlockBits(bd); bmp.Dispose(); }
        return new Sprite { W = w, H = h, Half = half, Pix = pix };
    }
}

// ============================================================================
// 主应用上下文：管理多屏覆盖窗体、系统托盘菜单、全局鼠标/窗口状态轮询与背景音乐
// ============================================================================
class SnowApp : ApplicationContext
{
    public bool Paused, ShowDecor = true, ShowFireworks = true, ShowFrost = true, MusicOn = true;
    public float MaxSnowBase = 14f, FrostScale = 1.45f, SnowDensity = 1.0f, MusicVolume = 0.22f;
    public int TargetFps = 30;

    readonly List<ScreenOverlay> overlays = new List<ScreenOverlay>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 32 };
    readonly MusicBox music = new MusicBox();
    readonly NotifyIcon tray;
    readonly StringBuilder clsBuf = new StringBuilder(64);
    readonly List<Native.RECT> taskbars = new List<Native.RECT>();
    readonly List<IntPtr> taskbarHwnds = new List<IntPtr>();
    readonly Stopwatch clock = Stopwatch.StartNew();

    Native.RECT fgRect;
    bool hasFg, prevDown, dirty = true, trimmed;
    Point prevCur;
    long lastFrameMs, lastWinPollMs, lastZCheckMs;
    int zBoostTicks;
    volatile bool rebuildNeeded;

    // 初始化托盘菜单、多屏特效窗体与背景音乐线程
    public SnowApp()
    {
        Native.GetCursorPos(out prevCur);
        Icon appIcon = null;
        try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        tray = new NotifyIcon { Icon = appIcon ?? SystemIcons.Application, Text = "桌面圣诞飘雪与冰冻特效", Visible = true };

        var menu = new ContextMenu();
        menu.MenuItems.Add("暂停 / 继续", delegate { Paused = !Paused; music.SetSuppressed(Paused); dirty = true; });
        menu.MenuItems.Add("显示 / 隐藏圣诞装饰", delegate { ShowDecor = !ShowDecor; foreach (var o in overlays) o.MarkFullClear(); dirty = true; });
        menu.MenuItems.Add("显示 / 隐藏烟花特效", delegate { ShowFireworks = !ShowFireworks; dirty = true; });
        menu.MenuItems.Add("显示 / 隐藏冰冻特效", delegate { ShowFrost = !ShowFrost; foreach (var o in overlays) o.MarkFullClear(); dirty = true; });
        menu.MenuItems.Add("放一场烟花", delegate { ShowFireworks = true; foreach (var o in overlays) o.StartFireworkShow(); dirty = true; });

        // 冰冻范围设置（默认：中）
        menu.MenuItems.Add(BuildRadioMenu("冰冻范围",
            new[] { "小", "中 [默认]", "大", "极寒" }, new[] { 1.0f, 1.45f, 1.95f, 2.45f }, FrostScale,
            delegate(float v) { FrostScale = v; foreach (var o in overlays) o.SetFrostScale(v); GC.Collect(1, GCCollectionMode.Optimized); dirty = true; }));

        // 飘雪密度设置（默认：中雪）
        menu.MenuItems.Add(BuildRadioMenu("飘雪密度",
            new[] { "小雪 (稀疏)", "中雪 (适中) [默认]", "大雪 (浓密)", "暴雪 (漫天飞雪)" },
            new[] { 0.45f, 1.0f, 1.8f, 3.0f }, SnowDensity,
            delegate(float v) { SnowDensity = v; foreach (var o in overlays) o.SetSnowDensity(v); dirty = true; }));

        // 积雪厚度上限设置（默认：14 px）
        menu.MenuItems.Add(BuildRadioMenu("积雪厚度上限",
            new[] { "无积雪 (0 px)", "薄雪 (8 px)", "适中 (14 px) [默认]", "较厚 (24 px)", "厚雪 (38 px)", "深雪 (56 px)" },
            new[] { 0f, 8f, 14f, 24f, 38f, 56f }, MaxSnowBase,
            delegate(float v) { MaxSnowBase = v; foreach (var o in overlays) o.ApplyMaxSnow(v); dirty = true; }));

        // 帧率设置（15 / 24 / 30 / 60 FPS）
        menu.MenuItems.Add(BuildRadioMenu("帧率设置",
            new[] { "15 FPS (极省电)", "24 FPS (电影感)", "30 FPS (流畅) [默认]", "60 FPS (丝滑高刷)" },
            new[] { 15f, 24f, 30f, 60f }, TargetFps,
            delegate(float v) { TargetFps = (int)v; ApplyTimerInterval(); dirty = true; }));

        // 背景音乐子菜单（开关、单曲循环、选曲、音量、切歌）
        menu.MenuItems.Add(BuildMusicMenu());

        menu.MenuItems.Add("清除积雪", delegate { foreach (var o in overlays) o.StartClearSnowWave(); dirty = true; });
        menu.MenuItems.Add("融化冰霜", delegate { foreach (var o in overlays) o.MeltFrost(); dirty = true; });
        menu.MenuItems.Add("-");
        menu.MenuItems.Add("退出", delegate { ExitThread(); });

        tray.ContextMenu = menu;
        tray.DoubleClick += delegate { Paused = !Paused; music.SetSuppressed(Paused); dirty = true; };

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        ApplyTimerInterval();
        RebuildOverlays();

        music.SetVolume(MusicVolume);
        music.SetEnabled(MusicOn);
        music.Start();

        lastFrameMs = clock.ElapsedMilliseconds;
        timer.Tick += delegate { StepAll(); };
        timer.Start();
    }

    // 构建通用单选子菜单
    static MenuItem BuildRadioMenu(string title, string[] labels, float[] vals, float initial, Action<float> onSelect)
    {
        var parent = new MenuItem(title);
        var items = new MenuItem[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            float val = vals[i];
            var mi = new MenuItem(labels[i]) { RadioCheck = true, Checked = Math.Abs(val - initial) < 0.02f };
            mi.Click += delegate
            {
                for (int k = 0; k < items.Length; k++) items[k].Checked = (items[k] == mi);
                onSelect(val);
            };
            items[i] = mi;
            parent.MenuItems.Add(mi);
        }
        return parent;
    }

    // 构建背景音乐控制子菜单（含单曲循环与曲目选择动态勾选同步）
    MenuItem BuildMusicMenu()
    {
        var m = new MenuItem("背景音乐");
        var miOn = new MenuItem("开启背景音乐") { Checked = MusicOn };
        miOn.Click += delegate { MusicOn = !MusicOn; miOn.Checked = MusicOn; music.SetEnabled(MusicOn); };
        var miLoop = new MenuItem("单曲循环");
        miLoop.Click += delegate { music.SingleLoop = !music.SingleLoop; miLoop.Checked = music.SingleLoop; };

        var songMenu = new MenuItem("选择曲目");
        var songItems = new MenuItem[MusicBox.SongNames.Length];
        for (int i = 0; i < MusicBox.SongNames.Length; i++)
        {
            int idx = i;
            var si = new MenuItem(MusicBox.SongNames[i]) { RadioCheck = true, Checked = (i == 0) };
            si.Click += delegate
            {
                if (!MusicOn) { MusicOn = true; miOn.Checked = true; music.SetEnabled(true); }
                music.SelectSong(idx);
            };
            songItems[i] = si;
            songMenu.MenuItems.Add(si);
        }
        // 每次展开“选择曲目”时同步当前实际正在播放的曲目勾选状态
        songMenu.Popup += delegate
        {
            int cur = music.CurrentSongIndex;
            for (int i = 0; i < songItems.Length; i++) songItems[i].Checked = (i == cur);
        };

        var volMenu = BuildRadioMenu("音量大小",
            new[] { "极轻 (12%)", "轻柔 (25%) [默认]", "适中 (45%)", "清晰 (70%)" },
            new[] { 0.11f, 0.22f, 0.42f, 0.72f }, MusicVolume,
            delegate(float v)
            {
                MusicVolume = v;
                music.SetVolume(v);
                if (!MusicOn) { MusicOn = true; miOn.Checked = true; music.SetEnabled(true); }
            });

        m.MenuItems.Add(miOn);
        m.MenuItems.Add(miLoop);
        m.MenuItems.Add(songMenu);
        m.MenuItems.Add(volMenu);
        m.MenuItems.Add("-");
        m.MenuItems.Add("下一首曲目", delegate
        {
            if (!MusicOn) { MusicOn = true; miOn.Checked = true; music.SetEnabled(true); }
            music.NextSong();
        });
        return m;
    }

    // 按目标帧率设置定时器间隔
    void ApplyTimerInterval()
    {
        timer.Interval = TargetFps >= 60 ? 15 : (TargetFps >= 30 ? 32 : (TargetFps >= 24 ? 41 : 66));
    }

    void OnDisplayChanged(object s, EventArgs e) { rebuildNeeded = true; }

    // 响应显示器热插拔或分辨率变化，重建全部屏幕覆盖层
    void RebuildOverlays()
    {
        rebuildNeeded = false;
        foreach (var o in overlays) { o.Close(); o.Dispose(); }
        overlays.Clear();
        RefreshWindowState();
        int seed = Environment.TickCount;
        foreach (var scr in Screen.AllScreens)
        {
            var ov = new ScreenOverlay(this, scr.Bounds, seed += 97);
            ov.Show();
            overlays.Add(ov);
        }
        trimmed = false;
        dirty = true;
    }

    // 判断是否为系统桌面/任务栏/开始菜单等 Shell 窗口（防止误判为全屏应用）
    static bool IsShellClass(string c)
    {
        return c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd"
            || c == "Windows.UI.Core.CoreWindow" || c == "NotifyIconOverflowWindow"
            || c == "TopLevelWindowForOverflowXamlIsland" || c == "XamlExplorerHostIslandWindow"
            || c == "MultitaskingViewFrame" || c == "TaskListThumbnailWnd" || c == "Shell_InputSwitchTopLevelWindow"
            || c == "ForegroundStaging" || c == "ApplicationManager_DesktopShellWindow"
            || c == "ImmersiveLauncher" || c == "#32768";
    }

    // 轮询前台全屏窗口与各显示器任务栏位置/句柄
    void RefreshWindowState()
    {
        IntPtr fg = Native.GetForegroundWindow();
        bool own = false;
        for (int i = 0; i < overlays.Count; i++) if (overlays[i].Handle == fg) { own = true; break; }
        int cloaked = 0;
        if (fg != IntPtr.Zero) try { Native.DwmGetWindowAttribute(fg, 14, out cloaked, 4); } catch { }
        hasFg = fg != IntPtr.Zero && !own && cloaked == 0 && Native.IsWindowVisible(fg) && !Native.IsIconic(fg)
            && !IsShellClass(Native.GetClass(fg, clsBuf)) && Native.GetWindowRect(fg, out fgRect);

        taskbars.Clear();
        taskbarHwnds.Clear();
        Native.RECT tr;
        IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
        if (tb != IntPtr.Zero && Native.GetWindowRect(tb, out tr)) { taskbars.Add(tr); taskbarHwnds.Add(tb); }
        IntPtr sec = IntPtr.Zero;
        while ((sec = Native.FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            if (Native.GetWindowRect(sec, out tr)) { taskbars.Add(tr); taskbarHwnds.Add(sec); }
    }

    // 主帧循环：按真实耗时归一化步长，驱动多屏渲染、点击检测与全屏静音联动
    void StepAll()
    {
        if (rebuildNeeded) RebuildOverlays();
        long now = clock.ElapsedMilliseconds;
        if (Paused && !dirty) { lastFrameMs = now; return; }
        dirty = false;

        // 归一化时间步长（基准 40ms），保证 15/24/30/60 FPS 动画速度一致
        float dt = Native.Clamp((now - lastFrameMs) / 40f, 0.25f, 2.5f);
        lastFrameMs = now;

        // 启动稳定后回收初始化临时内存并压缩工作集
        if (!trimmed && now > 1200)
        {
            trimmed = true;
            GC.Collect(2, GCCollectionMode.Forced, true);
            Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
        }

        Point cur;
        Native.GetCursorPos(out cur);
        float mvx = cur.X - prevCur.X, mvy = cur.Y - prevCur.Y;
        prevCur = cur;

        bool down = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
        bool clicked = down && !prevDown;
        prevDown = down;

        // 鼠标点击后短时加强任务栏 Z 序守卫，防止点击任务栏遮盖冰霜层
        if (clicked) zBoostTicks = 6;
        if (clicked || now - lastWinPollMs >= 350) { lastWinPollMs = now; RefreshWindowState(); }

        bool checkZ = zBoostTicks > 0 || (now - lastZCheckMs >= 120);
        if (zBoostTicks > 0) zBoostTicks--;
        if (checkZ) lastZCheckMs = now;

        // 仅点击桌面空白处时触发交互烟花，避免干扰普通软件操作
        bool clickOnDesktop = false;
        if (clicked)
        {
            string wcls = Native.GetClass(Native.WindowFromPoint(cur), clsBuf);
            clickOnDesktop = (wcls == "SysListView32" || wcls == "SHELLDLL_DefView" || wcls == "Progman" || wcls == "WorkerW");
        }

        bool anyFs = false;
        for (int i = 0; i < overlays.Count; i++)
        {
            overlays[i].Step(cur, mvx, mvy, clicked, clickOnDesktop, hasFg, fgRect, taskbars, taskbarHwnds, dt, checkZ);
            if (overlays[i].IsHidden) anyFs = true;
        }
        music.SetSuppressed(Paused || anyFs);
    }

    // 退出时安全关闭定时器、音乐线程、覆盖窗体与托盘图标
    protected override void ExitThreadCore()
    {
        timer.Stop();
        music.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        foreach (var o in overlays) { o.Close(); o.Dispose(); }
        overlays.Clear();
        tray.Visible = false;
        tray.Dispose();
        base.ExitThreadCore();
    }

    // 程序入口：单实例互斥锁 + 每显示器 Per-Monitor DPI v2 感知
    [STAThread]
    static void Main()
    {
        bool created;
        using (new Mutex(true, "Local\\ChristmasSnowOverlay", out created))
        {
            if (!created) return;
            try { Native.SetProcessDpiAwarenessContext((IntPtr)(-4)); }
            catch { Native.SetProcessDPIAware(); }
            Application.Run(new SnowApp());
        }
    }
}

// ============================================================================
// 单屏透明覆盖窗体：基于零拷贝 DIBSection 与 SWAR 混合的高效飘雪/积雪/烟花/装饰/冰霜渲染器
// ============================================================================
unsafe class ScreenOverlay : Form
{
    struct Flake { public float X, Y, R, Vx, Vy, Drift, Phase; public byte SpriteIdx; }
    struct Rocket { public float X, Y, Vx, Vy, TargetY; public byte ColIdx, Style; }
    struct Spark { public float X, Y, Vx, Vy, Life, MaxLife; public byte ColIdx; public bool IsFirework; }
    struct ClearBox { public int X, Y, W, H; }
    struct FrostBand { public int X, Y, W, H; public uint[] Pix; public byte[] Order; }

    static readonly Color[] FwPalette = {
        Color.FromArgb(255, 215, 85), Color.FromArgb(255, 85, 95), Color.FromArgb(90, 235, 145),
        Color.FromArgb(105, 205, 255), Color.FromArgb(255, 145, 235), Color.FromArgb(255, 248, 220)
    };
    static readonly Color[] BulbColors = {
        Color.FromArgb(255, 220, 90), Color.FromArgb(255, 85, 85), Color.FromArgb(95, 235, 130), Color.FromArgb(110, 200, 255)
    };
    static readonly float[] BulbSin = { 0.5878f, 0.9511f, 0.9511f, 0.5878f };
    static readonly float[] SnowKernel = MakeKernel(6, true);   // 积雪落点高斯扩散核
    static readonly float[] SweepKernel = MakeKernel(10, false); // 鼠标扫雪余弦平滑核

    const int BinW = 4;
    readonly SnowApp app;
    readonly Random rng;
    readonly int frostSeed, W, H, decorTop, decorH, gridW, gridH, baseFlakeCount;
    readonly float dpi;
    Flake[] flakes;
    readonly List<Rocket> rockets = new List<Rocket>(20);
    readonly List<Spark> sparks = new List<Spark>(800);
    readonly float[] snow;

    // 持久 32bpp 顶向下 DIBSection 显存缓冲，避免每帧分配 GDI 位图
    readonly IntPtr memDc, hBmp, oldBmp, dibBits;
    readonly UIntPtr dibByteCount;

    // 预烘焙粒子/彩灯/圣诞花环精灵
    readonly Sprite[] flakeSprites = new Sprite[8], starSprites = new Sprite[3], sparkSprites = new Sprite[6];
    readonly Sprite[,] bulbSprites = new Sprite[4, 3];
    readonly Sprite decorStatic;

    // 全屏四边无缝冰霜带 + 16px 网格化鼠标温热融霜图
    readonly FrostBand[] frostBands = new FrostBand[4];
    readonly byte[] thawGrid;
    int fTopH, fSideW, fBotY0, frostLevel = 95, thawedCells;
    float frostScale;
    bool frostBandDirty = true;

    // 时间累计器与清雪魔法波状态
    float simTime, nextFwTime, showNextTime, frostGrowAcc, thawAcc, smoothAcc, clearWaveX, maxSnow;
    int showWavesLeft, clearCount, prevBotY0, prevBotY1, snowStripH, snowSmoothTicks;
    bool clearWaveActive, snowDirty, hasSnow, wasHidden, fullClearNeeded = true;
    readonly ClearBox[] clearBoxes = new ClearBox[2048];
    uint[] snowPix;

    // 生成高斯积雪核或余弦钟形扫雪核
    static float[] MakeKernel(int rad, bool gaussian)
    {
        var arr = new float[rad * 2 + 1];
        for (int d = -rad; d <= rad; d++)
        {
            double v = gaussian ? Math.Exp(-d * d * 0.09) : Math.Cos(d / (double)(rad + 1) * (Math.PI * 0.5));
            arr[d + rad] = (float)(gaussian ? v : v * v);
        }
        return arr;
    }

    // 构造单屏透明覆盖层，分配 DIB 缓冲并初始化全部预烘焙贴图与冰霜纹理
    public ScreenOverlay(SnowApp owner, Rectangle bounds, int seed)
    {
        app = owner; rng = new Random(seed); frostSeed = seed ^ 0x5A17;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        W = bounds.Width; H = bounds.Height;
        dpi = Native.GetMonitorDpi(bounds);
        maxSnow = app.MaxSnowBase * dpi;
        snow = new float[W / BinW + 2];

        IntPtr sdc = Native.GetDC(IntPtr.Zero);
        memDc = Native.CreateCompatibleDC(sdc);
        var bmi = new Native.BITMAPINFO { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
        hBmp = Native.CreateDIBSection(sdc, ref bmi, 0, out dibBits, IntPtr.Zero, 0);
        oldBmp = Native.SelectObject(memDc, hBmp);
        Native.ReleaseDC(IntPtr.Zero, sdc);
        dibByteCount = (UIntPtr)(W * H * 4);

        BuildSprites();
        decorTop = (int)Math.Ceiling(20f * dpi);
        decorH = decorTop + (int)Math.Ceiling(10f * dpi);
        decorStatic = BuildDecorStrip();

        gridW = (W + 15) >> 4; gridH = (H + 15) >> 4;
        thawGrid = new byte[gridW * gridH];
        for (int i = 0; i < thawGrid.Length; i++) thawGrid[i] = 255;

        SetFrostScale(app.FrostScale);
        InitSnowCache();

        baseFlakeCount = Native.Clamp(W / 20, 55, 115);
        SetSnowDensity(app.SnowDensity);
        nextFwTime = rng.Next(45, 130);
    }

    // 动态调整飘雪密度（尽量保留屏幕现有雪花，避免切换时画面突变）
    public void SetSnowDensity(float density)
    {
        int target = Math.Max(12, (int)Math.Round(baseFlakeCount * density));
        var next = new Flake[target];
        int keep = flakes != null ? Math.Min(flakes.Length, target) : 0;
        if (keep > 0) Array.Copy(flakes, next, keep);
        for (int i = keep; i < target; i++) next[i] = NewFlake(true);
        flakes = next;
    }

    // 窗口扩展样式：分层 + 鼠标完全穿透 + 置顶 + 隐藏于任务栏/Alt-Tab + 永不抢焦点
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x80 | 0x08000000; return cp; }
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    public bool IsHidden { get { return wasHidden; } }

    // 调整四边全屏贴合冰霜的覆盖范围并重新烘焙自然霜花纹理
    public void SetFrostScale(float scale)
    {
        frostScale = scale;
        int bandH = Math.Min(H / 3, (int)Math.Ceiling(126f * scale * dpi));
        fTopH = bandH;
        fBotY0 = Math.Max(fTopH, H - bandH);
        fSideW = Math.Min(W / 4, (int)Math.Ceiling(80f * scale * dpi));
        int midH = Math.Max(0, fBotY0 - fTopH);

        frostBands[0] = MakeBand(0, 0, W, fTopH);
        frostBands[1] = MakeBand(0, fTopH, fSideW, midH);
        frostBands[2] = MakeBand(W - fSideW, fTopH, fSideW, midH);
        frostBands[3] = MakeBand(0, fBotY0, W, H - fBotY0);
        BuildNaturalFrost(frostSeed);
        fullClearNeeded = frostBandDirty = true;
    }

    static FrostBand MakeBand(int x, int y, int w, int h)
    {
        int n = Math.Max(1, w * h);
        return new FrostBand { X = x, Y = y, W = w, H = h, Pix = new uint[n], Order = new byte[n] };
    }

    // 预烘焙发光圆点精灵辅助方法（供雪花、彩灯、烟花共用，无闭包分配）
    static Sprite BakeGlowDot(float r, float haloMul, int haloA, Color haloCol, int coreA, Color coreCol, int specA)
    {
        int half = (int)Math.Ceiling(r * (haloMul + 0.2f)) + 1, sz = half * 2 + 1;
        var bmp = new Bitmap(sz, sz, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var hb = new SolidBrush(Color.FromArgb(haloA, haloCol)))
                g.FillEllipse(hb, half - r * haloMul, half - r * haloMul, r * haloMul * 2f, r * haloMul * 2f);
            using (var cb = new SolidBrush(Color.FromArgb(coreA, coreCol)))
                g.FillEllipse(cb, half - r, half - r, r * 2f, r * 2f);
            if (specA > 0)
                using (var sb = new SolidBrush(Color.FromArgb(specA, 255, 255, 255)))
                    g.FillEllipse(sb, half - r * 0.4f, half - r * 0.5f, r * 0.8f, r * 0.8f);
        }
        return Sprite.FromBitmap(bmp, half);
    }

    // 一次性预烘焙全部雪花、彩灯、四角星与烟花火星贴图
    void BuildSprites()
    {
        Color iceHalo = Color.FromArgb(225, 240, 255);
        for (int i = 0; i < flakeSprites.Length; i++)
        {
            float r = (1.5f + (i % 4) * 0.8f) * dpi;
            int a = (i < 4) ? 135 : 210;
            flakeSprites[i] = BakeGlowDot(r, 1.6f, a / 3, iceHalo, a, Color.White, 0);
        }

        float[] glowLevels = { 0.45f, 0.85f, 1.2f };
        for (int ci = 0; ci < 4; ci++)
            for (int li = 0; li < 3; li++)
                bulbSprites[ci, li] = BakeGlowDot(2.5f * dpi, 2.5f,
                    Math.Min(170, (int)(68 * glowLevels[li])), BulbColors[ci], 205, BulbColors[ci],
                    Math.Min(230, (int)(175 * glowLevels[li])));

        int sHalf = (int)Math.Ceiling(8f * dpi) + 1, sSz = sHalf * 2 + 1;
        float[] tws = { 0.72f, 0.88f, 1.0f };
        for (int i = 0; i < 3; i++)
        {
            float tw = tws[i], r = 5.2f * dpi * tw, ri = r * 0.32f;
            var bmp = new Bitmap(sSz, sSz, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var pts = new[] {
                    new PointF(sHalf, sHalf - r), new PointF(sHalf + ri, sHalf - ri), new PointF(sHalf + r, sHalf), new PointF(sHalf + ri, sHalf + ri),
                    new PointF(sHalf, sHalf + r), new PointF(sHalf - ri, sHalf + ri), new PointF(sHalf - r, sHalf), new PointF(sHalf - ri, sHalf - ri)
                };
                using (var gl = new SolidBrush(Color.FromArgb((int)(55 * tw), 255, 225, 110)))
                    g.FillEllipse(gl, sHalf - r * 1.4f, sHalf - r * 1.4f, r * 2.8f, r * 2.8f);
                using (var st = new SolidBrush(Color.FromArgb(195, 255, 232, 130)))
                    g.FillPolygon(st, pts);
            }
            starSprites[i] = Sprite.FromBitmap(bmp, sHalf);
        }

        for (int i = 0; i < FwPalette.Length; i++)
            sparkSprites[i] = BakeGlowDot(2.0f * dpi, 2.2f, 75, FwPalette[i], 220, FwPalette[i], 0);
    }

    // ========================================================================
    // 自然结霜噪声生成：四倍频 fBm 云雾 + 微晶霜尘 + 纤细冰晶丝纹
    // ========================================================================
    static float Hash2(int x, int y, int seed)
    {
        uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFFu) * (1f / 65535f);
    }

    static float ValueNoise(float x, float y, int seed)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        float a = Hash2(ix, iy, seed), b = Hash2(ix + 1, iy, seed);
        float c = Hash2(ix, iy + 1, seed), d = Hash2(ix + 1, iy + 1, seed);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    static float Fbm(float x, float y, int seed)
    {
        return ValueNoise(x, y, seed) * 0.50f
             + ValueNoise(x * 2.07f, y * 2.07f, seed + 17) * 0.27f
             + ValueNoise(x * 4.13f, y * 4.13f, seed + 37) * 0.14f
             + ValueNoise(x * 8.29f, y * 8.29f, seed + 71) * 0.09f;
    }

    // 计算全屏四边及四角对称冰霜密度遮罩（随 frostScale 等比缩放）
    float ComputeFrostBaseMask(int x, int y)
    {
        float invS = 1f / (dpi * frostScale);
        float dx = Math.Min(x, W - 1 - x) * invS, dy = Math.Min(y, H - 1 - y) * invS;
        float cd = (float)Math.Sqrt((dx / 1.75f) * (dx / 1.75f) + dy * dy);
        float corner = Math.Max(0f, (float)Math.Exp(-cd / 48.0) - 0.08f) * 1.06f;
        float edge = Math.Max(0f, (float)Math.Exp(-Math.Min(dx, dy) / 18.0) - 0.06f) * 0.48f;
        return Math.Min(1f, Math.Max(corner, edge));
    }

    // 烘焙四条边框带的自然结霜纹理与由外向内生长顺序图
    void BuildNaturalFrost(int seed)
    {
        float invScale = 1f / (52f * dpi * (0.75f + 0.25f * frostScale));
        for (int bi = 0; bi < frostBands.Length; bi++)
        {
            var b = frostBands[bi];
            if (b.W <= 0 || b.H <= 0) continue;
            for (int ly = 0; ly < b.H; ly++)
            {
                int y = b.Y + ly, row = ly * b.W;
                for (int lx = 0; lx < b.W; lx++)
                {
                    int x = b.X + lx;
                    float baseMask = ComputeFrostBaseMask(x, y);
                    if (baseMask < 0.035f) continue;

                    float n = Fbm(x * invScale, y * invScale, seed);
                    float fine = ValueNoise(x * invScale * 9.5f, y * invScale * 9.5f, seed + 101);
                    float rnd = Hash2(x, y, seed + 211);

                    float cloud = Math.Max(0f, baseMask * (0.38f + 0.92f * n) - 0.11f);
                    float dust = (rnd > 0.62f && baseMask > 0.06f) ? (rnd - 0.62f) * 2.15f * baseMask * (0.45f + 0.85f * fine) : 0f;
                    if (rnd > 0.985f && baseMask > 0.07f) dust += 0.55f * baseMask;

                    float total = Math.Min(0.78f, cloud * 0.68f + dust * 0.58f);
                    if (total < 0.015f) continue;

                    float bright = Math.Min(1f, dust * 1.4f + cloud * 0.4f);
                    uint a = (uint)(total * 245f);
                    uint r = (uint)((218f + 35f * bright) * a / 255f);
                    uint g = (uint)((232f + 22f * bright) * a / 255f);
                    uint bl = (uint)((246f + 9f * bright) * a / 255f);
                    b.Pix[row + lx] = (a << 24) | (r << 16) | (g << 8) | bl;
                    b.Order[row + lx] = (byte)Native.Clamp((int)((1f - baseMask) * 195f + (1f - n) * 78f), 0, 255);
                }
            }
        }

        // 在四角及四边叠加纤细发丝状冰晶划痕，增强真玻璃结霜质感
        var vr = new Random(seed + 409);
        int scratchCount = (int)(240 * (0.65f + 0.35f * frostScale));
        float sc = frostScale * dpi;
        for (int i = 0; i < scratchCount; i++)
        {
            int c = i % 6;
            float sx, sy, ang = (float)(vr.NextDouble() * Math.PI * 2);
            if (c < 4)
            {
                float rx = (float)(vr.NextDouble() * vr.NextDouble()) * 205f * sc;
                float ry = (float)(vr.NextDouble() * vr.NextDouble()) * 108f * sc;
                sx = (c == 1 || c == 3) ? W - rx : rx;
                sy = (c >= 2) ? H - ry : ry;
            }
            else if (c == 4)
            {
                sx = (float)(vr.NextDouble() * W);
                sy = ((i & 1) == 0) ? (float)(vr.NextDouble() * 34f * sc) : H - (float)(vr.NextDouble() * 34f * sc);
            }
            else
            {
                sx = ((i & 1) == 0) ? (float)(vr.NextDouble() * 34f * sc) : W - (float)(vr.NextDouble() * 34f * sc);
                sy = (float)(vr.NextDouble() * H);
            }
            float len = (14f + (float)vr.NextDouble() * 52f) * (0.75f + 0.25f * frostScale) * dpi;
            DrawFrostScratch(sx, sy, ang, len, (float)(vr.NextDouble() - 0.5) * 0.35f, 26f + (float)vr.NextDouble() * 52f);
        }
    }

    // 绘制单根两端渐隐的微弧冰晶丝纹并写入对应冰霜带
    void DrawFrostScratch(float x, float y, float ang, float len, float curve, float maxAlpha)
    {
        int steps = Math.Max(8, (int)len);
        for (int k = 0; k < steps; k++)
        {
            float u = k / (float)steps, aNow = ang + curve * u;
            x += (float)Math.Cos(aNow); y += (float)Math.Sin(aNow);
            int px = (int)x, py = (int)y;
            if (px < 0 || px >= W || py < 0 || py >= H) break;

            float mask = ComputeFrostBaseMask(px, py);
            if (mask < 0.08f) continue;
            uint a = (uint)(maxAlpha * Math.Sin(u * Math.PI) * Math.Min(1f, mask * 1.65f));
            if (a < 5) continue;

            uint pm = (a << 24) | ((242u * a / 255u) << 16) | ((248u * a / 255u) << 8) | (255u * a / 255u);
            byte ord = (byte)Native.Clamp((int)((1f - mask) * 205f), 0, 255);
            for (int bi = 0; bi < frostBands.Length; bi++)
            {
                var b = frostBands[bi];
                if (px >= b.X && px < b.X + b.W && py >= b.Y && py < b.Y + b.H)
                {
                    int idx = (py - b.Y) * b.W + (px - b.X);
                    if (b.Pix[idx] == 0) b.Order[idx] = ord;
                    b.Pix[idx] = BlendOver(pm, b.Pix[idx]);
                    break;
                }
            }
        }
    }

    // 预烘焙任务栏上方静态圣诞藤蔓、冬青果、迷你圣诞树与红蝴蝶结装饰条
    Sprite BuildDecorStrip()
    {
        var bmp = new Bitmap(W, decorH, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float span = 128f * dpi, peakY = decorTop - 7f * dpi, dipY = decorTop - 1.5f * dpi, s = dpi;
            using (var vine = new Pen(Color.FromArgb(138, 26, 108, 56), 2.2f * s))
            using (var hi = new Pen(Color.FromArgb(98, 72, 165, 96), 1.0f * s))
            using (var br = new SolidBrush(Color.White))
            {
                int idx = 0;
                for (float x0 = 0; x0 < W; x0 += span, idx++)
                {
                    float x1 = Math.Min(W, x0 + span), mid = (x0 + x1) * 0.5f;
                    g.DrawBezier(vine, x0, peakY, mid, dipY + 3f * s, mid, dipY + 3f * s, x1, peakY);
                    g.DrawBezier(hi, x0, peakY - 1, mid, dipY + 2f * s, mid, dipY + 2f * s, x1, peakY - 1);
                    if (x0 <= 20 * s || x0 >= W - 20 * s) continue;

                    int kind = idx & 3;
                    if (kind == 0) // 冬青叶与红浆果
                    {
                        float y = peakY + 1f * s;
                        br.Color = Color.FromArgb(158, 32, 128, 66);
                        g.FillEllipse(br, x0 - 9 * s, y - 5.5f * s, 9 * s, 4.5f * s);
                        g.FillEllipse(br, x0, y - 5.5f * s, 9 * s, 4.5f * s);
                        br.Color = Color.FromArgb(192, 228, 45, 55);
                        g.FillEllipse(br, x0 - 2.3f * s, y - 4.8f * s, 3.1f * s, 3.1f * s);
                        g.FillEllipse(br, x0 + 0.2f * s, y - 3.8f * s, 3.0f * s, 3.0f * s);
                        g.FillEllipse(br, x0 - 1.2f * s, y - 2.3f * s, 3.0f * s, 3.0f * s);
                    }
                    else if (kind == 2) // 积雪迷你圣诞树
                    {
                        float y = decorTop - 1f * s;
                        br.Color = Color.FromArgb(155, 28, 118, 65);
                        g.FillPolygon(br, new[] { new PointF(x0, y - 15 * s), new PointF(x0 - 5.5f * s, y - 5 * s), new PointF(x0 + 5.5f * s, y - 5 * s) });
                        g.FillPolygon(br, new[] { new PointF(x0, y - 10 * s), new PointF(x0 - 7.5f * s, y), new PointF(x0 + 7.5f * s, y) });
                        br.Color = Color.FromArgb(182, 255, 255, 255);
                        g.FillPolygon(br, new[] { new PointF(x0, y - 15 * s), new PointF(x0 - 2.3f * s, y - 10.8f * s), new PointF(x0 + 2.3f * s, y - 10.8f * s) });
                        br.Color = Color.FromArgb(198, 255, 220, 90);
                        g.FillEllipse(br, x0 - 1.7f * s, y - 17 * s, 3.4f * s, 3.4f * s);
                    }
                    else if (kind == 3) // 圣诞红蝴蝶结
                    {
                        float y = peakY + 1f * s;
                        br.Color = Color.FromArgb(185, 225, 45, 58);
                        g.FillPolygon(br, new[] { new PointF(x0, y - 2 * s), new PointF(x0 - 6.5f * s, y - 6 * s), new PointF(x0 - 5.5f * s, y + 1 * s) });
                        g.FillPolygon(br, new[] { new PointF(x0, y - 2 * s), new PointF(x0 + 6.5f * s, y - 6 * s), new PointF(x0 + 5.5f * s, y + 1 * s) });
                        br.Color = Color.FromArgb(198, 255, 210, 95);
                        g.FillEllipse(br, x0 - 1.8f * s, y - 3.8f * s, 3.6f * s, 3.6f * s);
                    }
                }
            }
        }
        return Sprite.FromBitmap(bmp, 0);
    }

    // ========================================================================
    // 外部交互控制：清雪魔法波、融霜、调积雪上限与放一场大型烟花秀
    // ========================================================================
    void InitSnowCache()
    {
        snowStripH = Math.Max(8, (int)Math.Ceiling(maxSnow + 6f * dpi));
        snowPix = new uint[W * snowStripH];
        snowDirty = fullClearNeeded = true;
    }

    public void MarkFullClear() { fullClearNeeded = frostBandDirty = true; }
    public void StartClearSnowWave() { clearWaveActive = true; clearWaveX = W + 24f * dpi; }

    public void MeltFrost()
    {
        frostLevel = 0; thawedCells = 0;
        for (int i = 0; i < thawGrid.Length; i++) thawGrid[i] = 255;
        fullClearNeeded = frostBandDirty = true;
    }

    public void ApplyMaxSnow(float basePx)
    {
        maxSnow = basePx * dpi;
        for (int i = 0; i < snow.Length; i++) if (snow[i] > maxSnow) snow[i] = maxSnow;
        InitSnowCache();
    }

    // 启动 6 波次盛大节日烟花秀（终场为 5 发双环齐射）
    public void StartFireworkShow()
    {
        showWavesLeft = 6;
        showNextTime = simTime;
        LaunchSalvo(4, H - 40f * dpi, true);
    }

    void LaunchSalvo(int count, float startY, bool grand)
    {
        for (int i = 0; i < count && rockets.Count < 18; i++)
        {
            float span = W * 0.80f / Math.Max(1, count);
            float rx = W * 0.10f + span * (i + 0.2f + (float)rng.NextDouble() * 0.6f);
            float ty = H * (0.11f + (float)rng.NextDouble() * 0.30f);
            SpawnRocket(rx, startY + i * 16f * dpi, ty, (byte)(grand ? ((i & 1) == 0 ? 2 : 1) : 0));
        }
    }

    void SpawnRocket(float x, float startY, float targetY, byte style)
    {
        rockets.Add(new Rocket
        {
            X = x, Y = startY, TargetY = targetY, Style = style,
            Vx = (float)(rng.NextDouble() - 0.5) * 2.4f * dpi,
            Vy = -(10.8f + (float)rng.NextDouble() * 4.2f) * dpi,
            ColIdx = (byte)rng.Next(FwPalette.Length)
        });
    }

    // 烟花礼花绽放（支持单环/双环嵌套，以及鼠标扫雪星尘，isFirework 区分归属）
    void SpawnBurst(float x, float y, byte baseCol, int count, float power, float lifeScale, bool doubleRing, bool isFirework)
    {
        byte alt = (byte)((baseCol + 2) % FwPalette.Length);
        for (int i = 0; i < count && sparks.Count < 740; i++)
        {
            double ang = (Math.PI * 2 * i / count) + (rng.NextDouble() - 0.5) * 0.22;
            float spd = (0.45f + (float)rng.NextDouble() * 0.85f) * power * dpi;
            float life = (20f + (float)rng.NextDouble() * 16f) * lifeScale;
            sparks.Add(new Spark
            {
                X = x, Y = y, Vx = (float)Math.Cos(ang) * spd, Vy = (float)Math.Sin(ang) * spd,
                Life = life, MaxLife = life, ColIdx = (i % 4 == 0) ? (byte)5 : ((i & 1) == 0 ? baseCol : alt), IsFirework = isFirework
            });
        }
        if (doubleRing)
        {
            int inner = count / 2;
            for (int i = 0; i < inner && sparks.Count < 740; i++)
            {
                double ang = (Math.PI * 2 * i / inner) + 0.15;
                float spd = (0.36f + (float)rng.NextDouble() * 0.20f) * power * dpi;
                float life = 22f * lifeScale;
                sparks.Add(new Spark
                {
                    X = x, Y = y, Vx = (float)Math.Cos(ang) * spd, Vy = (float)Math.Sin(ang) * spd,
                    Life = life, MaxLife = life, ColIdx = alt, IsFirework = isFirework
                });
            }
        }
    }

    // 生成新雪花粒子
    Flake NewFlake(bool randomY)
    {
        byte idx = (byte)rng.Next(flakeSprites.Length);
        return new Flake
        {
            X = (float)(rng.NextDouble() * W), Y = randomY ? (float)(rng.NextDouble() * H) : -rng.Next(4, 30),
            R = (1.5f + (idx % 4) * 0.8f) * dpi,
            Vy = (0.55f + (float)rng.NextDouble() * 0.95f) * dpi,
            Drift = (0.25f + (float)rng.NextDouble() * 0.55f) * dpi,
            Phase = (float)(rng.NextDouble() * Math.PI * 2), SpriteIdx = idx
        };
    }

    // ========================================================================
    // 任务栏定位与防遮挡 Z 序守卫
    // ========================================================================
    int GetLocalTaskbarTop(List<Native.RECT> taskbars)
    {
        for (int i = 0; i < taskbars.Count; i++)
        {
            var r = taskbars[i];
            int cx = (r.L + r.R) / 2, cy = (r.T + r.B) / 2;
            if (cx >= Left && cx < Left + W && cy >= Top && cy < Top + H && r.T > Top + H / 2 && r.T < Top + H - 8)
                return r.T - Top;
        }
        return H - 1;
    }

    // 向上遍历窗口链，检测是否有任务栏跃升到覆盖层之上
    IntPtr FindTaskbarAbove(List<IntPtr> tbHwnds)
    {
        IntPtr cur = Native.GetWindow(Handle, 3);
        for (int guard = 0; cur != IntPtr.Zero && guard < 64; guard++, cur = Native.GetWindow(cur, 3))
            for (int i = 0; i < tbHwnds.Count; i++) if (cur == tbHwnds[i]) return cur;
        return IntPtr.Zero;
    }

    // 将覆盖层紧贴放置于任务栏上方（同时保持在开始菜单/右键菜单之下）
    void EnsureAboveTaskbar(List<IntPtr> tbHwnds)
    {
        IntPtr tbAbove = FindTaskbarAbove(tbHwnds);
        if (tbAbove == IntPtr.Zero) return;
        IntPtr insertAfter = Native.GetWindow(tbAbove, 3);
        Native.SetWindowPos(Handle, insertAfter == IntPtr.Zero ? (IntPtr)(-1) : insertAfter, 0, 0, 0, 0, 0x0413);
        // Win10 激活任务栏兜底：零闪烁 NOTOPMOST -> TOPMOST 重置置顶层
        if (FindTaskbarAbove(tbHwnds) != IntPtr.Zero)
        {
            Native.SetWindowPos(Handle, (IntPtr)(-2), 0, 0, 0, 0, 0x041B);
            Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0413);
        }
    }

    // 单屏帧步进：全屏自动避让 + Z 序守卫 + 更新冰霜/飘雪/积雪/烟花并提交渲染
    public void Step(Point globalCur, float mvx, float mvy, bool clicked, bool clickOnDesktop, bool hasFg, Native.RECT fgRect, List<Native.RECT> taskbars, List<IntPtr> tbHwnds, float dt, bool checkZ)
    {
        simTime += dt;
        bool hide = hasFg && fgRect.L <= Left && fgRect.T <= Top && fgRect.R >= Left + W && fgRect.B >= Top + H;
        if (hide)
        {
            if (!wasHidden)
            {
                Native.ZeroMemory(dibBits, dibByteCount);
                PushLayeredBitmap();
                clearCount = prevBotY0 = prevBotY1 = 0;
                fullClearNeeded = frostBandDirty = wasHidden = true;
            }
            return;
        }
        wasHidden = false;

        int tbTop = GetLocalTaskbarTop(taskbars);
        float lx = globalCur.X - Left, ly = globalCur.Y - Top;
        bool curInside = lx >= 0 && lx < W && ly >= 0 && ly < H;

        if (checkZ) EnsureAboveTaskbar(tbHwnds);
        if (!app.Paused)
        {
            if (app.ShowFrost) UpdateFrostGrowth(curInside, lx, ly, dt);
            UpdateSnow(tbTop, curInside, lx, ly, mvx, mvy, dt);
            if (app.ShowFireworks)
            {
                if (clicked && clickOnDesktop && curInside) SpawnBurst(lx, ly, (byte)rng.Next(FwPalette.Length), 34, 4.3f, 0.95f, true, true);
                UpdateFireworks(tbTop, dt);
            }
            else
            {
                // 隐藏烟花时仅清理烟花火箭与烟花火花，保留清雪魔法波与鼠标扫雪粒子
                showWavesLeft = 0;
                if (rockets.Count > 0) rockets.Clear();
                for (int i = sparks.Count - 1; i >= 0; i--) if (sparks[i].IsFirework) sparks.RemoveAt(i);
            }
            UpdateSparks(dt);
        }
        Render(tbTop, curInside, lx, ly);
    }

    // ========================================================================
    // 冰霜生长、双线性鼠标温热融化与统一条带回填
    // ========================================================================
    bool BoxTouchesFrost(int x, int y, int w, int h)
    {
        return y < fTopH || y + h > fBotY0 || x < fSideW || x + w > W - fSideW;
    }

    // 读取单像素冰霜颜色（叠加由外向内结霜进度与 16px 网格双线性融霜权重）
    uint GetFrostPixel(int x, int y)
    {
        if (!app.ShowFrost || frostLevel == 0) return 0u;
        int bi = (y < fTopH) ? 0 : (y >= fBotY0 ? 3 : (x < fSideW ? 1 : (x >= W - fSideW ? 2 : -1)));
        if (bi < 0) return 0u;

        var b = frostBands[bi];
        int idx = (y - b.Y) * b.W + (x - b.X);
        uint raw = b.Pix[idx];
        if (raw == 0) return 0u;

        int grow = frostLevel >= 255 ? 255 : (frostLevel - b.Order[idx]) * 4;
        if (grow <= 0) return 0u;
        uint gAlpha = grow >= 255 ? 255u : (uint)grow;

        uint cell = 255u;
        if (thawedCells > 0)
        {
            int gx = x >> 4, gy = y >> 4, fx = x & 15, fy = y & 15;
            int gx1 = gx + 1 < gridW ? gx + 1 : gx, gy1 = gy + 1 < gridH ? gy + 1 : gy;
            int r0 = gy * gridW, r1 = gy1 * gridW;
            int top = thawGrid[r0 + gx] * (16 - fx) + thawGrid[r0 + gx1] * fx;
            int bot = thawGrid[r1 + gx] * (16 - fx) + thawGrid[r1 + gx1] * fx;
            cell = (uint)((top * (16 - fy) + bot * fy + 128) >> 8);
        }

        uint eff = (gAlpha * cell + 128u) >> 8;
        return eff == 0 ? 0u : (eff >= 252 ? raw : ScalePremul(raw, eff));
    }

    // 统一冰霜条带行回填（满霜无融化时走 SIMD CopyMemory 快路径）
    void CopyFrostRows(FrostBand b, int yStart, int yEnd)
    {
        if (b.W <= 0 || yEnd <= yStart) return;
        uint* dst = (uint*)dibBits;
        bool full = (frostLevel >= 255) && (thawedCells == 0);
        fixed (uint* pPix = b.Pix)
        fixed (byte* pOrd = b.Order)
        {
            if (full && b.W == W && b.X == 0)
            {
                Native.CopyMemory((IntPtr)(dst + yStart * W), (IntPtr)(pPix + (yStart - b.Y) * W), (UIntPtr)((yEnd - yStart) * W * 4));
                return;
            }
            UIntPtr rowBytes = (UIntPtr)(b.W * 4);
            for (int y = yStart; y < yEnd; y++)
            {
                uint* dRow = dst + y * W + b.X;
                int row = (y - b.Y) * b.W;
                if (full) { Native.CopyMemory((IntPtr)dRow, (IntPtr)(pPix + row), rowBytes); continue; }
                for (int lx = 0; lx < b.W; lx++)
                {
                    uint raw = pPix[row + lx];
                    if (raw == 0) { dRow[lx] = 0u; continue; }
                    int grow = frostLevel >= 255 ? 255 : (frostLevel - pOrd[row + lx]) * 4;
                    if (grow <= 0) { dRow[lx] = 0u; continue; }
                    dRow[lx] = thawedCells > 0 ? GetFrostPixel(b.X + lx, y) : (grow >= 252 ? raw : ScalePremul(raw, (uint)grow));
                }
            }
        }
    }

    // 推进屏幕结霜进度，并在鼠标靠近时温暖融霜、离开后缓慢重结
    void UpdateFrostGrowth(bool curInside, float lx, float ly, float dt)
    {
        if (frostLevel < 255 && (frostGrowAcc += dt) >= 10f)
        {
            frostGrowAcc = 0f;
            frostLevel = Math.Min(255, frostLevel + 4);
            frostBandDirty = true;
        }

        int dx0 = gridW, dy0 = gridH, dx1 = -1, dy1 = -1;
        if (curInside && BoxTouchesFrost((int)(lx - 115f * dpi), (int)(ly - 115f * dpi), (int)(230f * dpi), (int)(230f * dpi)))
        {
            float rad = 105f * dpi;
            int gx0 = Math.Max(0, (int)(lx - rad) >> 4), gx1 = Math.Min(gridW - 1, (int)(lx + rad) >> 4);
            int gy0 = Math.Max(0, (int)(ly - rad) >> 4), gy1 = Math.Min(gridH - 1, (int)(ly + rad) >> 4);
            for (int gy = gy0; gy <= gy1; gy++)
            {
                float dy = (gy << 4) + 8f - ly;
                for (int gx = gx0, row = gy * gridW; gx <= gx1; gx++)
                {
                    float dx = (gx << 4) + 8f - lx, dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dist >= rad) continue;
                    byte target = (byte)Native.Clamp((int)((dist / rad - 0.35f) * 392f), 0, 255);
                    int idx = row + gx;
                    if (thawGrid[idx] > target)
                    {
                        if (thawGrid[idx] == 255) thawedCells++;
                        thawGrid[idx] = target;
                        if (gx < dx0) dx0 = gx; if (gx > dx1) dx1 = gx;
                        if (gy < dy0) dy0 = gy; if (gy > dy1) dy1 = gy;
                    }
                }
            }
        }

        if (thawedCells > 0 && (thawAcc += dt) >= 5f)
        {
            thawAcc = 0f;
            float rad2 = (108f * dpi) * (108f * dpi);
            for (int gy = 0; gy < gridH; gy++)
            {
                float cy = (gy << 4) + 8f;
                for (int gx = 0, row = gy * gridW; gx < gridW; gx++)
                {
                    byte val = thawGrid[row + gx];
                    if (val == 255) continue;
                    if (curInside) { float dx = (gx << 4) + 8f - lx, dy = cy - ly; if (dx * dx + dy * dy < rad2) continue; }
                    if (val + 4 >= 255) { thawGrid[row + gx] = 255; thawedCells--; } else thawGrid[row + gx] = (byte)(val + 4);
                    if (gx < dx0) dx0 = gx; if (gx > dx1) dx1 = gx;
                    if (gy < dy0) dy0 = gy; if (gy > dy1) dy1 = gy;
                }
            }
        }

        // 仅局部重绘发生融化/重结的脏区域
        if (dx1 >= dx0 && !fullClearNeeded && !frostBandDirty)
        {
            int x0 = Math.Max(0, (dx0 - 1) << 4), y0 = Math.Max(0, (dy0 - 1) << 4);
            int x1 = Math.Min(W, (dx1 + 1) << 4), y1 = Math.Min(H, (dy1 + 1) << 4);
            uint* dst = (uint*)dibBits;
            for (int y = y0; y < y1; y++)
                for (int x = x0, row = y * W; x < x1; x++) dst[row + x] = GetFrostPixel(x, y);
        }
    }

    // ========================================================================
    // 飘雪物理、平滑积雪堆积、鼠标扫雪柔化、清雪魔法波与烟花更新
    // ========================================================================
    void UpdateSnow(int tbTop, bool curInside, float lx, float ly, float mvx, float mvy, float dt)
    {
        float t = simTime * 0.035f;
        float speed = (float)Math.Sqrt(mvx * mvx + mvy * mvy) / Math.Max(0.4f, dt);
        float windR = 78f * dpi, windR2 = windR * windR;

        // 清除积雪：从右向左推进魔法粒子波并平滑消融积雪
        if (clearWaveActive)
        {
            clearWaveX -= Math.Max(10f * dpi, (W / 68f) * dt);
            float fadeSpan = 56f * dpi;
            for (int i = 0; i < snow.Length; i++)
            {
                float bx = i * BinW;
                if (bx >= clearWaveX + fadeSpan) { if (snow[i] > 0f) { snow[i] = 0f; snowDirty = true; } }
                else if (bx > clearWaveX - 18f * dpi && snow[i] > 0f)
                {
                    float u = (bx - (clearWaveX - 18f * dpi)) / (fadeSpan + 18f * dpi);
                    snow[i] *= Math.Max(0f, 1f - u * 0.42f * dt);
                    if (snow[i] < 0.15f) snow[i] = 0f;
                    snowDirty = true;
                }
            }
            if (clearWaveX >= -8f * dpi && clearWaveX <= W + 8f * dpi && sparks.Count < 700)
            {
                int cBin = Native.Clamp((int)(clearWaveX / BinW), 0, snow.Length - 1);
                float sy = tbTop - Math.Max(2f * dpi, snow[cBin] * 0.8f);
                for (int k = 0, emit = Math.Max(2, (int)Math.Round(6 * dt)); k < emit; k++)
                    sparks.Add(new Spark
                    {
                        X = clearWaveX + (float)(rng.NextDouble() - 0.5) * 24f * dpi,
                        Y = sy + (float)(rng.NextDouble() - 0.5) * 10f * dpi,
                        Vx = -(0.6f + (float)rng.NextDouble() * 2.2f) * dpi,
                        Vy = -(0.9f + (float)rng.NextDouble() * 2.4f) * dpi,
                        Life = 12f + (float)rng.NextDouble() * 14f, MaxLife = 26f,
                        ColIdx = (k % 3 == 0) ? (byte)3 : (k == 1 ? (byte)0 : (byte)5)
                    });
            }
            snowSmoothTicks = 10;
            if (clearWaveX < -fadeSpan - 12f * dpi)
            {
                clearWaveActive = hasSnow = false;
                Array.Clear(snow, 0, snow.Length);
                snowDirty = true;
            }
        }

        // 鼠标划过任务栏积雪时，使用宽余弦钟形核柔和拨雪并扬起星尘
        if (curInside && maxSnow > 0f && speed > 3f && Math.Abs(ly - (tbTop - 4f * dpi)) < 28f * dpi)
        {
            int cBin = Native.Clamp((int)(lx / BinW), 0, snow.Length - 1);
            float strength = Math.Min(0.40f, speed * 0.016f * dt), sub = Math.Min(1.2f * dpi, speed * 0.055f * dt);
            for (int d = -10; d <= 10; d++)
            {
                int j = cBin + d;
                if (j >= 0 && j < snow.Length && snow[j] > 0.1f)
                {
                    float w = SweepKernel[d + 10];
                    snow[j] = Math.Max(0f, snow[j] * (1f - strength * w) - sub * w * w);
                    snowDirty = true;
                }
            }
            snowSmoothTicks = 28;
            if (snow[cBin] > 0.2f && sparks.Count < 650) SpawnBurst(lx, tbTop - snow[cBin], 5, 4, 1.5f, 0.38f, false, false);
        }

        // 雪花飘落、鼠标气流扰动及触达任务栏形成积雪
        float damp = (float)Math.Pow(0.93, dt), settle = 0.03f * dt;
        for (int i = 0; i < flakes.Length; i++)
        {
            var f = flakes[i];
            if (curInside && speed > 1.5f)
            {
                float dx = f.X - lx, dy = f.Y - ly, d2 = dx * dx + dy * dy;
                if (d2 < windR2 && d2 > 1f)
                {
                    float push = (1f - (float)Math.Sqrt(d2) / windR) * 0.32f;
                    f.Vx += Native.Clamp(mvx * 0.16f, -5f, 5f) * push;
                    f.Vy = Native.Clamp(f.Vy + mvy * 0.04f * push, -1.5f * dpi, 3.2f * dpi);
                }
            }
            f.Vx *= damp;
            f.Vy += ((0.6f + (f.R / dpi) * 0.22f) * dpi - f.Vy) * settle;
            f.Y += f.Vy * dt;
            f.X += (f.Vx + (float)Math.Sin(t + f.Phase) * f.Drift) * dt;
            if (f.X < -10) f.X = W + 10; else if (f.X > W + 10) f.X = -10;

            int bin = Native.Clamp((int)(f.X / BinW), 0, snow.Length - 1);
            if (f.Y >= tbTop - snow[bin])
            {
                if (!clearWaveActive && maxSnow > 0f && snow[bin] < maxSnow - 0.05f)
                {
                    float amt = (1.6f + f.R * 0.55f) * Math.Max(0.15f, 1f - snow[bin] / (maxSnow * 1.05f));
                    for (int d = -6; d <= 6; d++)
                    {
                        int j = bin + d;
                        if (j >= 0 && j < snow.Length) snow[j] = Math.Min(maxSnow, snow[j] + amt * SnowKernel[d + 6]);
                    }
                    snowDirty = true;
                    if (snowSmoothTicks < 6) snowSmoothTicks = 6;
                }
                f = NewFlake(false);
            }
            flakes[i] = f;
        }

        // 拉普拉斯自然松弛：持续消除积雪表面生硬棱角
        if (snowSmoothTicks > 0 && maxSnow > 0f && (smoothAcc += dt) >= 2f)
        {
            smoothAcc = 0f; snowSmoothTicks--;
            float prev = snow[0];
            for (int i = 1; i < snow.Length - 1; i++)
            {
                float cur = snow[i];
                snow[i] = prev * 0.25f + cur * 0.50f + snow[i + 1] * 0.25f;
                prev = cur;
            }
            snowDirty = true;
        }
    }

    // 更新烟花波次与升空轨迹
    void UpdateFireworks(int tbTop, float dt)
    {
        if (showWavesLeft > 0 && simTime >= showNextTime)
        {
            showWavesLeft--;
            LaunchSalvo(showWavesLeft == 0 ? 5 : 3, tbTop - 6f * dpi, true);
            showNextTime = simTime + 11f;
        }
        else if (simTime >= nextFwTime && rockets.Count < 4)
        {
            LaunchSalvo(rng.Next(2) == 0 ? 2 : 1, tbTop - 6f * dpi, false);
            nextFwTime = simTime + rng.Next(130, 260);
        }

        for (int i = rockets.Count - 1; i >= 0; i--)
        {
            var r = rockets[i];
            r.X += r.Vx * dt; r.Y += r.Vy * dt; r.Vy += 0.16f * dpi * dt;
            if (r.Y <= r.TargetY || r.Vy >= -0.8f * dpi)
            {
                SpawnBurst(r.X, r.Y, r.ColIdx, r.Style == 2 ? 42 : (r.Style == 1 ? 34 : 26), r.Style == 2 ? 4.8f : 3.9f, 1.0f, r.Style >= 1, true);
                rockets.RemoveAt(i);
            }
            else rockets[i] = r;
        }
    }

    // 独立更新火花/魔法粒子物理运动与生命周期（不受隐藏烟花开关影响）
    void UpdateSparks(float dt)
    {
        if (sparks.Count == 0) return;
        float drag = (float)Math.Pow(0.955, dt);
        for (int i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            s.X += s.Vx * dt; s.Y += s.Vy * dt;
            s.Vx *= drag; s.Vy = s.Vy * drag + 0.085f * dpi * dt;
            s.Life -= dt;
            if (s.Life <= 0f) sparks.RemoveAt(i); else sparks[i] = s;
        }
    }

    // 零 GDI+ 抗锯齿积雪条带直接光栅化（含薄边缘平滑羽化与淡蓝阴影渐变）
    void RefreshSnowCache()
    {
        snowDirty = false;
        Array.Clear(snowPix, 0, snowPix.Length);
        hasSnow = false;
        for (int i = 0; i < snow.Length; i++) if (snow[i] > 0.35f) { hasSnow = true; break; }
        if (!hasSnow) return;

        float baseY = snowStripH - 1f, invBin = 1f / BinW;
        int maxIdx = snow.Length - 2;
        for (int x = 0; x < W; x++)
        {
            float fx = x * invBin;
            int bi = (int)fx; if (bi > maxIdx) bi = maxIdx;
            float h = snow[bi] + (snow[bi + 1] - snow[bi]) * (fx - bi);
            if (h <= 0.12f) continue;

            float fade = Math.Min(1f, h / (2.4f * dpi));
            float yTop = Math.Max(0f, baseY - h);
            int iy = (int)yTop;
            float cov = (1f - (yTop - iy)) * fade;
            if (iy >= 0 && iy < snowStripH && cov > 0.02f)
            {
                uint a = (uint)(220 * cov);
                snowPix[iy * W + x] = (a << 24) | (a << 16) | (a << 8) | a;
            }
            for (int y = Math.Max(0, iy + 1); y < snowStripH; y++)
            {
                float t = (y - yTop) / Math.Max(1f, snowStripH - yTop);
                uint a = (uint)((225 - 30 * t) * fade);
                uint r = (uint)((255 - 42 * t) * a / 255f);
                uint g = (uint)((255 - 22 * t) * a / 255f);
                uint bl = (uint)((255 - 5 * t) * a / 255f);
                snowPix[y * W + x] = (a << 24) | (r << 16) | (g << 8) | bl;
            }
        }
    }

    // ========================================================================
    // SWAR 高速像素混合、脏矩形局部擦除与合成输出
    // ========================================================================
    static uint BlendOver(uint src, uint dst)
    {
        uint sa = src >> 24;
        if (sa == 255 || dst == 0) return src;
        uint inv = 255u - sa;
        uint rb = (((dst & 0x00FF00FFu) * inv + 0x00800080u) >> 8) & 0x00FF00FFu;
        uint ag = (((dst >> 8) & 0x00FF00FFu) * inv + 0x00800080u) & 0xFF00FF00u;
        return src + rb + ag;
    }

    static uint ScalePremul(uint px, uint alpha255)
    {
        uint rb = (((px & 0x00FF00FFu) * alpha255 + 0x00800080u) >> 8) & 0x00FF00FFu;
        uint ag = (((px >> 8) & 0x00FF00FFu) * alpha255 + 0x00800080u) & 0xFF00FF00u;
        return rb | ag;
    }

    void RecordClear(int x, int y, int w, int h)
    {
        if (clearCount >= clearBoxes.Length) { fullClearNeeded = true; return; }
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(W, x + w), y1 = Math.Min(H, y + h);
        if (x1 > x0 && y1 > y0) clearBoxes[clearCount++] = new ClearBox { X = x0, Y = y0, W = x1 - x0, H = y1 - y0 };
    }

    // 将预乘精灵混合到 DIB 缓冲并记录下帧待擦除脏矩形
    void Blit(Sprite sp, int dstX, int dstY, uint alpha255, bool trackClear)
    {
        int x0 = dstX < 0 ? -dstX : 0, y0 = dstY < 0 ? -dstY : 0;
        int x1 = Math.Min(sp.W, W - dstX), y1 = Math.Min(sp.H, H - dstY);
        if (x1 <= x0 || y1 <= y0) return;
        if (trackClear) RecordClear(dstX + x0, dstY + y0, x1 - x0, y1 - y0);

        uint* dstBase = (uint*)dibBits;
        fixed (uint* srcBase = sp.Pix)
        {
            for (int sy = y0; sy < y1; sy++)
            {
                uint* sRow = srcBase + sy * sp.W, dRow = dstBase + (dstY + sy) * W + dstX;
                if (alpha255 >= 250)
                    for (int sx = x0; sx < x1; sx++) { uint s = sRow[sx]; if (s != 0) dRow[sx] = BlendOver(s, dRow[sx]); }
                else
                    for (int sx = x0; sx < x1; sx++) { uint s = sRow[sx]; if (s != 0) dRow[sx] = BlendOver(ScalePremul(s, alpha255), dRow[sx]); }
            }
        }
    }

    // 绘制烟花拖尾亮线
    void DrawTrail(float x0, float y0, float x1, float y1, Color c, int alpha)
    {
        int steps = Native.Clamp((int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)), 2, 24);
        int minX = (int)Math.Min(x0, x1) - 1, minY = (int)Math.Min(y0, y1) - 1;
        RecordClear(minX, minY, (int)Math.Max(x0, x1) + 2 - minX, (int)Math.Max(y0, y1) + 2 - minY);

        uint* dst = (uint*)dibBits;
        for (int k = 0; k <= steps; k++)
        {
            float u = k / (float)steps;
            int px = (int)(x0 + (x1 - x0) * u), py = (int)(y0 + (y1 - y0) * u);
            if (px < 0 || px >= W || py < 0 || py >= H) continue;
            uint a = (uint)(alpha * u);
            if (a < 8) continue;
            uint pm = (a << 24) | (((uint)c.R * a / 255) << 16) | (((uint)c.G * a / 255) << 8) | ((uint)c.B * a / 255);
            dst[py * W + px] = BlendOver(pm, dst[py * W + px]);
        }
    }

    // 仅擦除上一帧的粒子脏矩形与底部装饰条带，并无损恢复背景冰霜
    void ErasePreviousFrame()
    {
        bool frostOn = app.ShowFrost && frostLevel > 0;
        if (fullClearNeeded)
        {
            Native.ZeroMemory(dibBits, dibByteCount);
            fullClearNeeded = false; frostBandDirty = true;
        }
        else
        {
            uint* dst = (uint*)dibBits;
            for (int i = 0; i < clearCount; i++)
            {
                var b = clearBoxes[i];
                if (frostOn && BoxTouchesFrost(b.X, b.Y, b.W, b.H))
                {
                    for (int y = b.Y, ey = b.Y + b.H; y < ey; y++)
                        for (int x = b.X, ex = b.X + b.W, row = y * W; x < ex; x++) dst[row + x] = GetFrostPixel(x, y);
                }
                else
                {
                    UIntPtr rowBytes = (UIntPtr)(b.W * 4);
                    for (int y = b.Y, ey = b.Y + b.H; y < ey; y++) Native.ZeroMemory((IntPtr)(dst + y * W + b.X), rowBytes);
                }
            }
            if (prevBotY1 > prevBotY0)
            {
                if (frostOn && prevBotY1 > fBotY0)
                {
                    if (prevBotY0 < fBotY0)
                        Native.ZeroMemory((IntPtr)(dst + prevBotY0 * W), (UIntPtr)((fBotY0 - prevBotY0) * W * 4));
                    CopyFrostRows(frostBands[3], Math.Max(fBotY0, prevBotY0), Math.Min(H, prevBotY1));
                }
                else Native.ZeroMemory((IntPtr)(dst + prevBotY0 * W), (UIntPtr)((prevBotY1 - prevBotY0) * W * 4));
            }
        }
        clearCount = prevBotY0 = prevBotY1 = 0;

        if (frostBandDirty)
        {
            frostBandDirty = false;
            if (frostOn)
                for (int bi = 0; bi < frostBands.Length; bi++)
                    CopyFrostRows(frostBands[bi], frostBands[bi].Y, frostBands[bi].Y + frostBands[bi].H);
        }
    }

    // 合成当前帧全部图层（烟花 -> 雪花 -> 积雪 -> 圣诞花环）并推送至 Win32 分层窗口
    void Render(int tbTop, bool curInside, float lx, float ly)
    {
        ErasePreviousFrame();

        int twBit = ((int)simTime) & 1;
        for (int i = 0; i < rockets.Count; i++)
        {
            var r = rockets[i];
            DrawTrail(r.X - r.Vx * 2.5f, r.Y - r.Vy * 2.5f, r.X, r.Y, FwPalette[0], 175);
            Blit(sparkSprites[5], (int)r.X - sparkSprites[5].Half, (int)r.Y - sparkSprites[5].Half, 255, true);
        }
        for (int i = 0; i < sparks.Count; i++)
        {
            var s = sparks[i];
            float ratio = s.Life / s.MaxLife;
            uint a = (uint)(240 * ratio * ((ratio < 0.35f && ((twBit + i) & 1) == 0) ? 0.55f : 1f));
            if (a < 10) continue;
            DrawTrail(s.X - s.Vx * 2.6f, s.Y - s.Vy * 2.6f, s.X, s.Y, FwPalette[s.ColIdx], (int)(a * 0.65f));
            var sp = sparkSprites[s.ColIdx];
            Blit(sp, (int)s.X - sp.Half, (int)s.Y - sp.Half, a, true);
        }
        for (int i = 0; i < flakes.Length; i++)
        {
            var f = flakes[i]; var sp = flakeSprites[f.SpriteIdx];
            Blit(sp, (int)f.X - sp.Half, (int)f.Y - sp.Half, 255, true);
        }

        int botY0 = H, botY1 = 0;
        if (maxSnow > 0f)
        {
            if (snowDirty) RefreshSnowCache();
            if (hasSnow)
            {
                int sy = tbTop - (snowStripH - (int)(3f * dpi));
                BlitFullWidthStrip(snowPix, snowStripH, sy, -1, -1);
                botY0 = Math.Min(botY0, sy); botY1 = Math.Max(botY1, sy + snowStripH);
            }
        }
        if (app.ShowDecor)
        {
            int stripY = tbTop - decorTop;
            DrawChristmasDecor(tbTop, stripY, curInside, lx, ly);
            botY0 = Math.Min(botY0, stripY - 6); botY1 = Math.Max(botY1, stripY + decorH + 8);
        }
        if (botY1 > botY0) { prevBotY0 = Math.Max(0, botY0); prevBotY1 = Math.Min(H, botY1); }

        PushLayeredBitmap();
    }

    // 通用全宽条带混合（供积雪条带与花环条带复用，支持鼠标靠近局部半透明避让）
    void BlitFullWidthStrip(uint[] srcPix, int stripH, int dstY, int fadeL, int fadeR)
    {
        int y0 = dstY < 0 ? -dstY : 0, y1 = Math.Min(stripH, H - dstY);
        if (y1 <= y0) return;
        uint* dstBase = (uint*)dibBits;
        fixed (uint* srcBase = srcPix)
        {
            for (int sy = y0; sy < y1; sy++)
            {
                uint* sRow = srcBase + sy * W, dRow = dstBase + (dstY + sy) * W;
                for (int x = 0; x < W; x++)
                {
                    uint s = sRow[x];
                    if (s == 0) continue;
                    if (x >= fadeL && x < fadeR) s = ScalePremul(s, 72);
                    dRow[x] = BlendOver(s, dRow[x]);
                }
            }
        }
    }

    // 绘制任务栏圣诞装饰及闪烁彩灯/金星（鼠标靠近时自动淡化以防遮挡图标）
    void DrawChristmasDecor(int tbTop, int stripY, bool curInside, float lx, float ly)
    {
        float span = 128f * dpi, peakY = tbTop - 7f * dpi, dipY = tbTop - 1.5f * dpi, t = simTime * 0.09f;
        bool nearBar = curInside && Math.Abs(ly - tbTop) < 95f * dpi;
        BlitFullWidthStrip(decorStatic.Pix, decorH, stripY,
            nearBar ? Math.Max(0, (int)(lx - 95f * dpi)) : -1,
            nearBar ? Math.Min(W, (int)(lx + 95f * dpi)) : -1);

        int idx = 0;
        float sag = dipY - peakY + 1.5f * dpi;
        for (float x0 = 0; x0 < W; x0 += span, idx++)
        {
            float x1 = Math.Min(W, x0 + span), mid = (x0 + x1) * 0.5f;
            bool segNear = nearBar && Math.Abs(lx - mid) < 95f * dpi;
            uint bAlpha = segNear ? 120u : 255u;

            for (int b = 1; b <= 4; b++)
            {
                float glow = 0.5f + 0.5f * (float)Math.Sin(t + idx * 1.7f + b * 1.3f);
                int lv = segNear ? 2 : (glow < 0.35f ? 0 : (glow < 0.75f ? 1 : 2));
                var bsp = bulbSprites[(idx * 4 + b) & 3, lv];
                Blit(bsp, (int)(x0 + (x1 - x0) * b * 0.2f) - bsp.Half, (int)(peakY + BulbSin[b - 1] * sag + 1f * dpi) - bsp.Half, bAlpha, false);
            }
            if ((idx & 3) == 1 && x0 > 20 * dpi && x0 < W - 20 * dpi)
            {
                float tw = 0.5f + 0.5f * (float)Math.Sin((t + idx) * 1.4f);
                var ssp = starSprites[tw < 0.35f ? 0 : (tw < 0.72f ? 1 : 2)];
                Blit(ssp, (int)x0 - ssp.Half, (int)(peakY - 4.5f * dpi) - ssp.Half, bAlpha, false);
            }
        }
    }

    // 提交内存位图至 Win32 分层窗口
    void PushLayeredBitmap()
    {
        var size = new Size(W, H); var src = Point.Empty; var dst = new Point(Left, Top);
        var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
    }

    // 释放 GDI 内存设备上下文与 DIB 位图句柄
    protected override void Dispose(bool disposing)
    {
        if (memDc != IntPtr.Zero)
        {
            if (oldBmp != IntPtr.Zero) Native.SelectObject(memDc, oldBmp);
            if (hBmp != IntPtr.Zero) Native.DeleteObject(hBmp);
            Native.DeleteDC(memDc);
        }
        base.Dispose(disposing);
    }
}

// ============================================================================
// 轻柔八音盒 / 钢片琴背景音乐引擎：22050Hz 立体声实时合成 + 冬日混响 + 单曲循环
// ============================================================================
unsafe class MusicBox : IDisposable
{
    public static readonly string[] SongNames = { "《平安夜》", "《铃儿响叮当》", "《祝你圣诞快乐》", "《圣诞树》" };
    const int SampleRate = 22050, BufFrames = 4096, BufCount = 3, LutSize = 4096, LutMask = 4095;
    const uint CALLBACK_EVENT = 0x00050000u, WHDR_DONE = 0x00000001u;

    struct Voice { public byte IsMelody; public float Phase, PhaseInc, Env, Att, AttInc, DecayMul, H2Env, H2Mul, H3Env, H3Mul, AmpL, AmpR; }
    struct NoteEv { public int Step; public byte Midi, Vel, Melody; }
    struct Song { public float EighthSec; public int EndStep; public NoteEv[] Events; }

    static readonly float[] SinLut = BuildSinLut();
    static readonly Song[] Songs = BuildSongs();

    // 紧凑复音池与左右声道互耦低通混响延迟线
    readonly Voice[] voices = new Voice[16];
    readonly float[] revL = new float[1753], revR = new float[2381];
    readonly AutoResetEvent bufEvent = new AutoResetEvent(false), wakeEvent = new AutoResetEvent(false);
    readonly IntPtr[] hdrPtrs = new IntPtr[BufCount], pcmPtrs = new IntPtr[BufCount];
    readonly int hdrSize = Marshal.SizeOf(typeof(Native.WAVEHDR));

    Thread worker;
    IntPtr hWaveOut;
    volatile bool enabled = true, suppressed, singleLoop, disposed;
    volatile float volume = 0.22f;
    int pendingSong = -1, songIdx, evIdx, activeVoices, revPosL, revPosR;
    long songSample;
    float curGain, revLpL, revLpR;

    public int CurrentSongIndex { get { return songIdx; } }
    public bool SingleLoop { get { return singleLoop; } set { singleLoop = value; } }

    // 预计算 4096 点正弦查找表，避免音频热循环中调用 Math.Sin
    static float[] BuildSinLut()
    {
        var t = new float[LutSize];
        double k = Math.PI * 2.0 / LutSize;
        for (int i = 0; i < LutSize; i++) t[i] = (float)Math.Sin(i * k);
        return t;
    }

    // 将压缩的 2 字节旋律乐句展开为带自然节拍强弱的音符事件
    static void AddPhrase(List<NoteEv> list, int offset, byte[] pairs, int beatMod)
    {
        for (int i = 0; i < pairs.Length; i += 2)
        {
            int step = offset + pairs[i];
            byte midi = pairs[i + 1];
            int vel = (step % beatMod == 0 ? 82 : ((step & 1) == 0 ? 77 : 71)) + (midi >= 74 ? 4 : 0);
            list.Add(new NoteEv { Step = step, Midi = midi, Vel = (byte)Native.Clamp(vel, 68, 86), Melody = 1 });
        }
    }

    // 根据小节和弦索引表与扁平一维和弦池展开柔和琶音伴奏（1D 数组可被编译为紧凑静态二进制块）
    static void AddChords(List<NoteEv> list, int startStep, byte[] barChords, byte[] palette, int notesPerBar)
    {
        int barLen = notesPerBar * 2;
        byte[] vels = notesPerBar == 3 ? new byte[] { 34, 23, 25 } : new byte[] { 33, 22, 26, 22 };
        for (int b = 0; b < barChords.Length; b++)
        {
            int pBase = barChords[b] * notesPerBar;
            for (int n = 0; n < notesPerBar; n++)
                list.Add(new NoteEv { Step = startStep + b * barLen + n * 2, Midi = palette[pBase + n], Vel = vels[n] });
        }
    }

    static Song PackSong(float eighthSec, int endStep, List<NoteEv> list)
    {
        list.Sort(delegate(NoteEv a, NoteEv b) { return a.Step.CompareTo(b.Step); });
        return new Song { EighthSec = eighthSec, EndStep = endStep, Events = list.ToArray() };
    }

    // 乐句与和弦复用编码 4 首经典圣诞公共领域曲目（大幅缩减数据量且保持完整和声）
    static Song[] BuildSongs()
    {
        // 1. 《平安夜》Silent Night（C 大调 3/4 拍摇篮曲）
        var s1 = new List<NoteEv>(150);
        byte[] snA = { 0,67, 3,69, 4,67, 6,64 };
        byte[] snB = { 0,69, 4,69, 6,72, 9,71, 10,69, 12,67, 15,69, 16,67, 18,64 };
        AddPhrase(s1, 0, snA, 6); AddPhrase(s1, 12, snA, 6);
        AddPhrase(s1, 24, new byte[] { 0,74, 4,74, 6,71, 12,72, 16,72, 18,67 }, 6);
        AddPhrase(s1, 48, snB, 6); AddPhrase(s1, 72, snB, 6);
        AddPhrase(s1, 96, new byte[] { 0,74, 4,74, 6,77, 9,74, 10,71, 12,72, 18,76, 24,72, 26,67, 28,64, 30,67, 33,65, 34,62, 36,60 }, 6);
        s1.Add(new NoteEv { Step = 132, Midi = 72, Vel = 32, Melody = 1 }); // 尾音八度微光泛音
        AddChords(s1, 0, new byte[] { 0,0,0,0, 1,2,0,0, 3,3,0,0, 3,3,0,0, 1,1,0,4, 5,1,6 },
            new byte[] { 55,60,64, 55,59,62, 55,59,65, 53,57,60, 55,60,67, 52,55,60, 48,55,64 }, 3);

        // 2. 《铃儿响叮当》Jingle Bells（G 大调 4/4 拍轻快八音盒）
        var s2 = new List<NoteEv>(150);
        byte[] jbMain = { 0,71, 2,71, 4,71, 8,71, 10,71, 12,71, 16,71, 18,74, 20,67, 23,69, 24,71, 32,72, 34,72, 36,72, 39,72, 40,72, 42,71, 44,71, 46,71, 47,71 };
        AddPhrase(s2, 0, jbMain, 8);
        AddPhrase(s2, 48, new byte[] { 0,71, 2,69, 4,69, 6,71, 8,69, 12,74 }, 8);
        AddPhrase(s2, 64, jbMain, 8);
        AddPhrase(s2, 112, new byte[] { 0,74, 2,74, 4,72, 6,69, 8,67 }, 8);
        AddChords(s2, 0, new byte[] { 0,0,0,0, 1,0,2,3, 0,0,0,0, 1,0,4,5 },
            new byte[] { 55,62,59,62, 60,67,64,67, 57,64,61,64, 54,62,57,62, 54,62,57,60, 55,59,62,67 }, 4);

        // 3. 《祝你圣诞快乐》We Wish You a Merry Christmas（G 大调 3/4 拍圆舞曲）
        var s3 = new List<NoteEv>(130);
        AddPhrase(s3, 0, new byte[] {
            0,62, 2,67, 4,67, 5,69, 6,67, 7,66, 8,64, 10,64, 12,64, 14,69, 16,69, 17,71, 18,69, 19,67, 20,66, 22,62, 24,62,
            26,71, 28,71, 29,72, 30,71, 31,69, 32,67, 34,64, 36,62, 37,62, 38,64, 40,69, 42,66, 44,67, 48,62,
            50,67, 52,67, 54,67, 56,66, 60,66, 62,67, 64,66, 66,64, 68,62, 72,69, 74,71, 76,69, 78,67, 80,74, 82,62, 84,62, 85,62, 86,64, 88,69, 90,66, 92,67
        }, 6);
        AddChords(s3, 2, new byte[] { 0,1,2,3, 4,5,6,0, 0,3,5,3, 0,0,6,0 },
            new byte[] { 55,59,62, 52,55,60, 57,61,64, 54,57,62, 54,59,63, 52,55,59, 55,60,62 }, 3);

        // 4. 《圣诞树》O Tannenbaum（F 大调 3/4 拍宁静颂歌）
        var s4 = new List<NoteEv>(140);
        byte[] otA = { 0,65, 3,65, 4,65, 6,67, 8,69, 11,69, 12,69, 16,67, 17,69, 18,70, 20,64, 22,67, 24,65 };
        AddPhrase(s4, 0, new byte[] { 0,60, 30,60, 60,72 }, 6);
        AddPhrase(s4, 2, otA, 6); AddPhrase(s4, 32, otA, 6);
        AddPhrase(s4, 62, new byte[] { 0,72, 1,69, 2,74, 4,72, 6,72, 7,70, 8,70, 10,70, 12,70, 13,67, 14,72, 16,70, 18,70, 19,69, 20,69, 22,60 }, 6);
        AddPhrase(s4, 86, otA, 6);
        AddChords(s4, 2, new byte[] { 0,1,0,2,0, 0,1,0,2,0, 0,3,4,0, 0,1,0,2,0 },
            new byte[] { 53,57,60, 55,57,60, 55,58,60, 53,58,62, 52,55,60 }, 3);

        return new[] {
            PackSong(0.345f, 154, s1), PackSong(0.285f, 140, s2),
            PackSong(0.285f, 110, s3), PackSong(0.335f, 128, s4)
        };
    }

    // 启动低优先级后台音频合成线程
    public void Start()
    {
        if (worker != null) return;
        worker = new Thread(AudioLoop) { IsBackground = true, Name = "ChristmasMusicBox", Priority = ThreadPriority.BelowNormal };
        worker.Start();
    }

    public void SetEnabled(bool on) { enabled = on; wakeEvent.Set(); }
    public void SetSuppressed(bool sup) { if (suppressed != sup) { suppressed = sup; wakeEvent.Set(); } }
    public void SetVolume(float v) { volume = v; wakeEvent.Set(); }
    public void SelectSong(int idx) { Interlocked.Exchange(ref pendingSong, ((idx % Songs.Length) + Songs.Length) % Songs.Length); wakeEvent.Set(); }
    public void NextSong() { SelectSong(songIdx + 1); }

    // 打开默认音频设备并准备三块非托管循环缓冲
    bool OpenWaveOut()
    {
        var fmt = new Native.WAVEFORMATEX { wFormatTag = 1, nChannels = 2, nSamplesPerSec = SampleRate, wBitsPerSample = 16, nBlockAlign = 4, nAvgBytesPerSec = SampleRate * 4 };
        if (Native.waveOutOpen(out hWaveOut, -1, ref fmt, bufEvent.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT) != 0)
        {
            hWaveOut = IntPtr.Zero;
            return false;
        }
        int pcmBytes = BufFrames * 4;
        for (int i = 0; i < BufCount; i++)
        {
            if (pcmPtrs[i] == IntPtr.Zero) pcmPtrs[i] = Marshal.AllocHGlobal(pcmBytes);
            if (hdrPtrs[i] == IntPtr.Zero) hdrPtrs[i] = Marshal.AllocHGlobal(hdrSize);
            Marshal.StructureToPtr(new Native.WAVEHDR { lpData = pcmPtrs[i], dwBufferLength = (uint)pcmBytes }, hdrPtrs[i], false);
            Native.waveOutPrepareHeader(hWaveOut, hdrPtrs[i], hdrSize);
        }
        return true;
    }

    // 停止输出并释放音频设备句柄
    void CloseWaveOut()
    {
        if (hWaveOut == IntPtr.Zero) return;
        Native.waveOutReset(hWaveOut);
        for (int i = 0; i < BufCount; i++) if (hdrPtrs[i] != IntPtr.Zero) Native.waveOutUnprepareHeader(hWaveOut, hdrPtrs[i], hdrSize);
        Native.waveOutClose(hWaveOut);
        hWaveOut = IntPtr.Zero;
    }

    // 事件驱动音频流主循环：静音或全屏时自动淡出并深度休眠（0% CPU）
    void AudioLoop()
    {
        WaitHandle[] waits = { bufEvent, wakeEvent };
        try
        {
            while (!disposed)
            {
                if (!enabled || suppressed) { wakeEvent.WaitOne(500); continue; }
                if (!OpenWaveOut()) { wakeEvent.WaitOne(4000); continue; }

                bool ok = true, draining = false;
                for (int i = 0; i < BufCount; i++)
                {
                    RenderBuffer(pcmPtrs[i], BufFrames);
                    if (Native.waveOutWrite(hWaveOut, hdrPtrs[i], hdrSize) != 0) { ok = false; break; }
                }
                while (ok && !disposed)
                {
                    WaitHandle.WaitAny(waits, 220);
                    if (disposed) break;
                    bool wantPlay = enabled && !suppressed;
                    int doneCount = 0;
                    for (int i = 0; i < BufCount; i++)
                    {
                        if ((((Native.WAVEHDR*)hdrPtrs[i])->dwFlags & WHDR_DONE) == 0) continue;
                        doneCount++;
                        if (!wantPlay && curGain <= 0.0002f) { draining = true; continue; }
                        draining = false;
                        RenderBuffer(pcmPtrs[i], BufFrames);
                        if (Native.waveOutWrite(hWaveOut, hdrPtrs[i], hdrSize) != 0) { ok = false; break; }
                    }
                    if (draining && doneCount == BufCount) break;
                }

                CloseWaveOut();
                activeVoices = 0;
                Array.Clear(revL, 0, revL.Length); Array.Clear(revR, 0, revR.Length);
                revLpL = revLpR = 0f;
            }
        }
        finally
        {
            CloseWaveOut();
            for (int i = 0; i < BufCount; i++)
            {
                if (hdrPtrs[i] != IntPtr.Zero) { Marshal.FreeHGlobal(hdrPtrs[i]); hdrPtrs[i] = IntPtr.Zero; }
                if (pcmPtrs[i] != IntPtr.Zero) { Marshal.FreeHGlobal(pcmPtrs[i]); pcmPtrs[i] = IntPtr.Zero; }
            }
            bufEvent.Close(); wakeEvent.Close();
        }
    }

    // 触发单个八音盒/柔和伴奏复音并按音高分布立体声声像
    void TriggerNote(NoteEv ev)
    {
        int slot;
        if (activeVoices < voices.Length) slot = activeVoices++;
        else
        {
            slot = 0;
            for (int i = 1; i < activeVoices; i++) if (voices[i].Env < voices[slot].Env) slot = i;
        }
        double freq = 440.0 * Math.Pow(2.0, (ev.Midi - 69) / 12.0);
        bool mel = ev.Melody != 0;
        float vel = (ev.Vel / 100f) * (mel ? 0.72f : 0.40f);
        float pan = Native.Clamp(0.5f + (ev.Midi - 66) * 0.022f, 0.26f, 0.74f);

        voices[slot] = new Voice
        {
            IsMelody = ev.Melody, PhaseInc = (float)(freq * LutSize / SampleRate),
            Env = 1f, AttInc = mel ? (1f / 154f) : (1f / 352f),
            DecayMul = mel ? 0.999959f : 0.999968f,
            H2Env = mel ? 0.24f : 0.14f, H2Mul = 0.999890f,
            H3Env = mel ? 0.085f : 0f, H3Mul = 0.999650f,
            AmpL = vel * (float)Math.Sqrt(1f - pan), AmpR = vel * (float)Math.Sqrt(pan)
        };
    }

    // 实时合成立体声 PCM 缓冲（支持单曲循环、无爆音切歌、低通冬日混响与软限幅）
    public void RenderBuffer(IntPtr dstPtr, int frames)
    {
        short* dst = (short*)dstPtr;
        int sel = Interlocked.Exchange(ref pendingSong, -1);
        if (sel >= 0)
        {
            songIdx = sel; evIdx = 0; songSample = 0;
            for (int i = 0; i < activeVoices; i++) { voices[i].DecayMul = 0.993f; voices[i].H2Mul = 0.990f; voices[i].H3Mul = 0.985f; }
        }

        Song song = Songs[songIdx];
        double stepSamples = song.EighthSec * SampleRate;
        long endSamples = (long)(song.EndStep * stepSamples);
        float targetGain = (enabled && !suppressed) ? volume : 0f;
        float fadeInStep = 1f / (SampleRate * 1.15f), fadeOutStep = 1f / (SampleRate * 0.35f);
        int revLenL = revL.Length, revLenR = revR.Length;

        fixed (float* lut = SinLut, rL = revL, rR = revR)
        fixed (Voice* vp = voices)
        {
            for (int f = 0; f < frames; f++)
            {
                while (evIdx < song.Events.Length && songSample >= (long)(song.Events[evIdx].Step * stepSamples))
                    TriggerNote(song.Events[evIdx++]);

                // 曲目播放完毕：单曲循环保持当前曲目，否则自动切到下一首
                if (++songSample >= endSamples)
                {
                    if (!singleLoop) songIdx = (songIdx + 1) % Songs.Length;
                    song = Songs[songIdx];
                    stepSamples = song.EighthSec * SampleRate;
                    endSamples = (long)(song.EndStep * stepSamples);
                    evIdx = 0; songSample = 0;
                }

                // 叠加活跃复音的基频与高次泛音
                float dryL = 0f, dryR = 0f;
                for (int v = 0; v < activeVoices; v++)
                {
                    Voice* vv = vp + v;
                    float att = vv->Att;
                    if (att < 1f) { att = Math.Min(1f, att + vv->AttInc); vv->Att = att; }

                    float env = vv->Env;
                    uint p = (uint)vv->Phase;
                    float s = lut[p & LutMask] * 0.78f + lut[(p << 1) & LutMask] * vv->H2Env;
                    if (vv->IsMelody != 0) s += (lut[(p * 3u) & LutMask] + lut[(p << 2) & LutMask] * 0.45f) * vv->H3Env;

                    float mag = s * env * att;
                    dryL += mag * vv->AmpL; dryR += mag * vv->AmpR;

                    float nextPh = vv->Phase + vv->PhaseInc;
                    vv->Phase = nextPh >= LutSize ? nextPh - LutSize : nextPh;
                    vv->Env = env *= vv->DecayMul;
                    vv->H2Env *= vv->H2Mul; vv->H3Env *= vv->H3Mul;
                    if (env < 0.0005f) { vp[v] = vp[--activeVoices]; v--; }
                }

                // 立体声互耦低通混响
                revLpL += 0.25f * (rL[revPosL] - revLpL);
                revLpR += 0.25f * (rR[revPosR] - revLpR);
                rL[revPosL] = dryL + revLpR * 0.34f;
                rR[revPosR] = dryR + revLpL * 0.34f;
                if (++revPosL >= revLenL) revPosL = 0;
                if (++revPosR >= revLenR) revPosR = 0;

                // 平滑音量淡入淡出与防削波软限幅
                if (curGain < targetGain) curGain = Math.Min(targetGain, curGain + fadeInStep);
                else if (curGain > targetGain) curGain = Math.Max(targetGain, curGain - fadeOutStep);

                float outL = (dryL + revLpL * 0.28f) * curGain, outR = (dryR + revLpR * 0.28f) * curGain;
                outL /= (1f + Math.Abs(outL) * 0.4f);
                outR /= (1f + Math.Abs(outR) * 0.4f);

                dst[f << 1] = (short)Native.Clamp((int)(outL * 32767f), -32768, 32767);
                dst[(f << 1) + 1] = (short)Native.Clamp((int)(outR * 32767f), -32768, 32767);
            }
        }
    }

    // 优雅结束后台音乐线程
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        wakeEvent.Set();
        if (worker != null && worker.IsAlive) worker.Join(800);
    }
}
