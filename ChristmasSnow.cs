using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// ============================================================================
// Win32 原生 API 与共享查找表：分层窗口、DIB 显存、窗口监控、DPI 与 PCM 音频
// ============================================================================
static class Native
{
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Point pptDst, ref Size psize, IntPtr hdcSrc, ref Point pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("kernel32.dll", EntryPoint = "RtlZeroMemory")] public static extern void ZeroMemory(IntPtr dest, UIntPtr size);
    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] public static extern void CopyMemory(IntPtr dest, IntPtr src, UIntPtr size);
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    public delegate bool EnumWinProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWinProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int idx);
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
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT val, int size);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr val);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point pt);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(Point pt, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hmon, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("winmm.dll")] public static extern uint waveOutOpen(out IntPtr hwo, int devId, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] public static extern uint waveOutClose(IntPtr hwo);
    [DllImport("winmm.dll")] public static extern uint waveOutReset(IntPtr hwo);
    [DllImport("winmm.dll")] public static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern uint waveOutWrite(IntPtr hwo, IntPtr hdr, int size);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public struct WinInfo { public IntPtr Hwnd; public RECT Rect; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)] public struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
    [StructLayout(LayoutKind.Sequential)] public struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFO { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant; }

    // 共享 4096 点正弦查找表（供渲染循环与八音盒合成共用）
    public const int LutSize = 4096, LutMask = 4095;
    public static readonly float[] SinLut = BuildSinLut();
    static float[] BuildSinLut()
    {
        var t = new float[LutSize];
        double k = Math.PI * 2.0 / LutSize;
        for (int i = 0; i < LutSize; i++) t[i] = (float)Math.Sin(i * k);
        return t;
    }
    public static float FastSin(float rad) { return SinLut[(int)(rad * 651.898647f) & LutMask]; }
    public static float FastCos(float rad) { return SinLut[((int)(rad * 651.898647f) + 1024) & LutMask]; }
    public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    public static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

    // 优先读取 DWM 真实可见边界（剔除透明阴影），回退 GetWindowRect
    public static bool GetExactRect(IntPtr hw, out RECT r)
    {
        RECT dr;
        if (DwmGetWindowAttribute(hw, 9, out dr, 16) == 0 && dr.R - dr.L >= 80) { r = dr; return true; }
        return GetWindowRect(hw, out r);
    }

    public static string GetClass(IntPtr hWnd, StringBuilder buf)
    {
        if (hWnd == IntPtr.Zero) return "";
        buf.Clear();
        GetClassName(hWnd, buf, buf.Capacity);
        return buf.ToString();
    }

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
// 预乘 Alpha 精灵结构：启动时烘焙为纯 uint[] 像素并立即释放 GDI 位图
// ============================================================================
struct Sprite
{
    public int W, H, Half;
    public uint[] Pix;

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

// 轻量命令菜单项：统一通过单事件回调分发，消除所有闭包 DisplayClass 与匿名委托体积
sealed class CmdItem : MenuItem
{
    public readonly byte Cmd;
    public readonly float Val;
    public CmdItem[] Group;
    public CmdItem(string text, byte cmd, float val, EventHandler onClick) : base(text, onClick) { Cmd = cmd; Val = val; }
}

// ============================================================================
// 主应用上下文：多屏覆盖管理、托盘菜单、零延迟拖拽单窗追踪与全局状态调度
// ============================================================================
class SnowApp : ApplicationContext
{
    public bool Paused, ShowDecor = true, ShowFireworks = true, ShowFrost = true, MusicOn = true, PlayMode = true, ShowWinSnow = true;
    public float MaxSnowBase = 14f, FrostScale = 1.45f, SnowDensity = 1.0f, MusicVolume = 0.22f;
    public int TargetFps = 30;

    // 多语言紧凑本地化表（中文[简/繁]、英、日、韩、西、法、德、俄，单串压缩零 IL 膨胀）
    static readonly string[] LangNames = { "简体中文", "繁體中文", "English", "日本語", "한국어", "Español", "Français", "Deutsch", "Русский" };
    static readonly string[] LangRaw = {
        // 0: 简体中文 (zh-CN)
        "桌面圣诞飘雪与冰冻特效|暂停 / 继续|显示 / 隐藏圣诞装饰|显示 / 隐藏烟花特效|显示 / 隐藏冰冻特效|放一场烟花|" +
        "冰冻范围|小|中 [默认]|大|极寒|" +
        "飘雪密度|小雪 (稀疏)|中雪 (适中) [默认]|大雪 (浓密)|暴雪 (漫天飞雪)|" +
        "积雪厚度上限|无积雪 (0 px)|薄雪 (8 px)|适中 (14 px) [默认]|较厚 (24 px)|厚雪 (38 px)|深雪 (56 px)|" +
        "帧率设置|15 FPS (极省电)|24 FPS (电影感)|30 FPS (流畅) [默认]|60 FPS (丝滑高刷)|" +
        "背景音乐|开启背景音乐|单曲循环|选择曲目|《平安夜》|《铃儿响叮当》|《祝你圣诞快乐》|《圣诞树》|音量大小|极轻 (12%)|轻柔 (25%) [默认]|适中 (45%)|清晰 (70%)|下一首曲目|" +
        "摸鱼玩法|开启摸鱼玩法 (老板键 Ctrl+Shift+H)|窗口顶边积雪|召唤一只小雪人|投放圣诞礼盒|召唤圣诞老人雪橇|给雪人换装|清空所有雪人|玩法：Alt+左键打雪球 / 拖窗抖落边雪 / 抚摸雪人 / 敲冰霜|" +
        "清除积雪|融化冰霜|语言 / Language|退出",
        // 1: 繁體中文 (zh-TW / zh-HK)
        "桌面聖誕飄雪與冰凍特效|暫停 / 繼續|顯示 / 隱藏聖誕裝飾|顯示 / 隱藏煙火特效|顯示 / 隱藏冰凍特效|放一場煙火|" +
        "冰凍範圍|小|中 [預設]|大|極寒|" +
        "飄雪密度|小雪 (稀疏)|中雪 (適中) [預設]|大雪 (濃密)|暴雪 (漫天飛雪)|" +
        "積雪厚度上限|無積雪 (0 px)|薄雪 (8 px)|適中 (14 px) [預設]|較厚 (24 px)|厚雪 (38 px)|深雪 (56 px)|" +
        "影格率設定|15 FPS (極省電)|24 FPS (電影感)|30 FPS (流暢) [預設]|60 FPS (絲滑高刷)|" +
        "背景音樂|開啟背景音樂|單曲循環|選擇曲目|《平安夜》|《鈴兒響叮噹》|《祝你聖誕快樂》|《聖誕樹》|音量大小|極輕 (12%)|輕柔 (25%) [預設]|適中 (45%)|清晰 (70%)|下一首曲目|" +
        "摸魚互動|開啟摸魚互動 (老闆鍵 Ctrl+Shift+H)|視窗頂邊積雪|召喚一隻小雪人|投放聖誕禮盒|召喚聖誕老人雪橇|幫雪人換裝|清空所有雪人|玩法：Alt+左鍵丟雪球 / 拖窗落邊雪 / 撫摸雪人 / 敲冰霜|" +
        "清除積雪|融化冰霜|語言 / Language|結束",
        // 2: English (en)
        "ChristmasSnow Desktop Snow & Frost|Pause / Resume|Show / Hide Christmas Decor|Show / Hide Fireworks|Show / Hide Frost Effect|Launch Firework Show|" +
        "Frost Range|Small|Medium [Default]|Large|Extreme|" +
        "Snow Density|Light|Medium [Default]|Heavy|Blizzard|" +
        "Max Snow Depth|None (0 px)|Thin (8 px)|Medium (14 px) [Default]|Thick (24 px)|Deep (38 px)|Very Deep (56 px)|" +
        "Frame Rate|15 FPS (Eco)|24 FPS (Cinematic)|30 FPS (Smooth) [Default]|60 FPS (Ultra)|" +
        "Background Music|Enable Music|Loop Single Track|Select Track|Silent Night|Jingle Bells|We Wish You a Merry Christmas|O Tannenbaum|Volume|Whisper (12%)|Soft (25%) [Default]|Medium (45%)|Clear (70%)|Next Track|" +
        "Desktop Toys|Enable Desktop Toys (Boss Key Ctrl+Shift+H)|Window-Top Snow|Summon Snowman|Drop Christmas Gift|Summon Santa's Sleigh|Change Snowman Outfits|Clear All Snowmen|Tip: Alt+Left Drag Snowball / Drag Window / Pet Snowman / Click Frost|" +
        "Clear Snow|Melt Frost|Language|Exit",
        // 3: 日本語 (ja)
        "ChristmasSnow デスクトップ降雪＆霜エフェクト|一時停止 / 再開|クリスマス飾りの表示 / 非表示|花火エフェクトの表示 / 非表示|霜エフェクトの表示 / 非表示|花火大会を打ち上げる|" +
        "霜の範囲|小|中 [既定]|大|極寒|" +
        "降雪密度|小雪|並雪 [既定]|大雪|吹雪|" +
        "積雪の上限|積雪なし (0 px)|薄雪 (8 px)|標準 (14 px) [既定]|厚め (24 px)|大雪 (38 px)|豪雪 (56 px)|" +
        "フレームレート|15 FPS (省電力)|24 FPS (映画風)|30 FPS (標準) [既定]|60 FPS (滑らか)|" +
        "BGM オルゴール|BGM をオン|1曲リピート|曲を選択|きよしこの夜|ジングルベル|おめでとうクリスマス|もみの木|音量|極小 (12%)|控えめ (25%) [既定]|標準 (45%)|はっきり (70%)|次の曲|" +
        "デスクトップ遊び|遊びモード (ボスキー Ctrl+Shift+H)|ウィンドウ上端の積雪|雪だるまを召喚|プレゼントを投下|サンタのそりを召喚|雪だるまの着せ替え|雪だるまを全消去|操作: Alt+左ドラッグで雪玉 / 窓移動で落雪 / 撫でる / 霜クリック|" +
        "積雪をクリア|霜を溶かす|言語 / Language|終了",
        // 4: 한국어 (ko)
        "ChristmasSnow 바탕화면 눈 & 서리 효과|일시 정지 / 계속|크리스마스 장식 표시 / 숨기기|불꽃놀이 표시 / 숨기기|서리 효과 표시 / 숨기기|불꽃놀이 쇼 시작|" +
        "서리 범위|작게|보통 [기본]|크게|극한|" +
        "눈 내리는 밀도|약한 눈|보통 눈 [기본]|함박눈|폭설|" +
        "최대 적설 높이|없음 (0 px)|얇게 (8 px)|보통 (14 px) [기본]|두껍게 (24 px)|깊게 (38 px)|매우 깊게 (56 px)|" +
        "프레임 속도|15 FPS (절전)|24 FPS (시네마틱)|30 FPS (부드럽게) [기본]|60 FPS (고주사율)|" +
        "배경 음악|배경 음악 켜기|한 곡 반복|곡 선택|고요한 밤 거룩한 밤|징글벨|위 위시 유 어 메리 크리스마스|소나무야|음량|아주 작게 (12%)|부드럽게 (25%) [기본]|보통 (45%)|선명하게 (70%)|다음 곡|" +
        "데스크톱 놀이|놀이 모드 (보스 키 Ctrl+Shift+H)|창 상단 적설|눈사람 소환|크리스마스 선물 투하|산타 썰매 소환|눈사람 의상 변경|모든 눈사람 지우기|팁: Alt+좌드래그 눈덩이 / 창 이동 눈 낙하 / 쓰다듬기 / 서리 클릭|" +
        "쌓인 눈 지우기|서리 녹이기|언어 / Language|종료",
        // 5: Español (es)
        "ChristmasSnow Nieve y Escarcha de Escritorio|Pausar / Reanudar|Mostrar / Ocultar Decoración|Mostrar / Ocultar Fuegos Artificiales|Mostrar / Ocultar Escarcha|Lanzar Fuegos Artificiales|" +
        "Alcance de Escarcha|Pequeño|Medio [Predet.]|Grande|Extremo|" +
        "Densidad de Nieve|Ligera|Media [Predet.]|Intensa|Ventisca|" +
        "Altura Máx. de Nieve|Sin nieve (0 px)|Fina (8 px)|Media (14 px) [Predet.]|Gruesa (24 px)|Profunda (38 px)|Muy profunda (56 px)|" +
        "Velocidad (FPS)|15 FPS (Ahorro)|24 FPS (Cine)|30 FPS (Fluido) [Predet.]|60 FPS (Ultra)|" +
        "Música de Fondo|Activar Música|Repetir Canción|Elegir Canción|Noche de Paz|Jingle Bells|We Wish You a Merry Christmas|O Tannenbaum|Volumen|Susurro (12%)|Suave (25%) [Predet.]|Medio (45%)|Claro (70%)|Siguiente Canción|" +
        "Juguetes de Escritorio|Activar Juguetes (Tecla Jefe Ctrl+Shift+H)|Nieve en Ventanas|Invocar Muñeco de Nieve|Lanzar Regalo Navideño|Invocar Trineo de Santa|Cambiar Traje|Quitar Muñecos|Tip: Alt+Arrastrar Bola / Mover Ventana / Acariciar / Clic Escarcha|" +
        "Limpiar Nieve|Derretir Escarcha|Idioma / Language|Salir",
        // 6: Français (fr)
        "ChristmasSnow Neige et Givre de Bureau|Pause / Reprendre|Afficher / Masquer Décorations|Afficher / Masquer Feux d'artifice|Afficher / Masquer Givre|Lancer un Feu d'artifice|" +
        "Étendue du Givre|Petit|Moyen [Défaut]|Grand|Extrême|" +
        "Densité de Neige|Légère|Moyenne [Défaut]|Forte|Blizzard|" +
        "Épaisseur Max. Neige|Aucune (0 px)|Fine (8 px)|Moyenne (14 px) [Défaut]|Épaisse (24 px)|Haute (38 px)|Très haute (56 px)|" +
        "Fréquence (FPS)|15 FPS (Éco)|24 FPS (Cinéma)|30 FPS (Fluide) [Défaut]|60 FPS (Ultra)|" +
        "Musique de Fond|Activer la Musique|Boucle sur un Titre|Choisir un Titre|Douce Nuit|Vive le Vent|We Wish You a Merry Christmas|Mon Beau Sapin|Volume|Murmure (12%)|Doux (25%) [Défaut]|Moyen (45%)|Clair (70%)|Titre Suivant|" +
        "Jouets de Bureau|Activer Jouets (Touche Boss Ctrl+Shift+H)|Neige sur Fenêtres|Invoquer un Bonhomme|Larguer un Cadeau|Invoquer le Traîneau|Changer les Tenues|Effacer les Bonshommes|Astuce : Alt+Glisser Boule / Bouger Fenêtre / Caresser / Clic Givre|" +
        "Balayer la Neige|Faire Fondre le Givre|Langue / Language|Quitter",
        // 7: Deutsch (de)
        "ChristmasSnow Desktop-Schnee & Frost|Pause / Fortsetzen|Weihnachtsdeko An / Aus|Feuerwerk An / Aus|Frost-Effekt An / Aus|Feuerwerk starten|" +
        "Frost-Bereich|Klein|Mittel [Standard]|Groß|Extrem|" +
        "Schneedichte|Leicht|Mittel [Standard]|Stark|Schneesturm|" +
        "Max. Schneehöhe|Keiner (0 px)|Dünn (8 px)|Mittel (14 px) [Standard]|Dick (24 px)|Tief (38 px)|Sehr tief (56 px)|" +
        "Bildrate (FPS)|15 FPS (Sparsam)|24 FPS (Kino)|30 FPS (Flüssig) [Standard]|60 FPS (Ultra)|" +
        "Hintergrundmusik|Musik aktivieren|Einzeltitel wiederholen|Titel wählen|Stille Nacht|Jingle Bells|We Wish You a Merry Christmas|O Tannenbaum|Lautstärke|Flüstern (12%)|Sanft (25%) [Standard]|Mittel (45%)|Klar (70%)|Nächster Titel|" +
        "Desktop-Spielerei|Spielerei An (Boss-Taste Ctrl+Shift+H)|Schnee auf Fenstern|Schneemann rufen|Geschenk abwerfen|Weihnachtsschlitten rufen|Outfit wechseln|Schneemänner entfernen|Tipp: Alt+Ziehen Schneeball / Fenster bewegen / Streicheln / Frost klicken|" +
        "Schnee entfernen|Frost schmelzen|Sprache / Language|Beenden",
        // 8: Русский (ru)
        "ChristmasSnow Снег и иней на рабочем столе|Пауза / Продолжить|Показать / Скрыть декор|Показать / Скрыть фейерверк|Показать / Скрыть иней|Запустить фейерверк|" +
        "Область инея|Малая|Средняя [По умолч.]|Большая|Экстрим|" +
        "Плотность снега|Слабый|Средний [По умолч.]|Сильный|Метель|" +
        "Макс. высота снега|Без снега (0 px)|Тонкий (8 px)|Средний (14 px) [По умолч.]|Толстый (24 px)|Глубокий (38 px)|Очень глубокий (56 px)|" +
        "Частота кадров|15 FPS (Эко)|24 FPS (Кино)|30 FPS (Плавно) [По умолч.]|60 FPS (Ультра)|" +
        "Фоновая музыка|Включить музыку|Повтор трека|Выбрать трек|Тихая ночь|Jingle Bells|We Wish You a Merry Christmas|O Tannenbaum|Громкость|Шёпот (12%)|Тихо (25%) [По умолч.]|Средне (45%)|Ясно (70%)|Следующий трек|" +
        "Игрушки на рабочем столе|Включить игрушки (Босс-клавиша Ctrl+Shift+H)|Снег на окнах|Призвать снеговика|Сбросить подарок|Призвать сани Санты|Сменить наряд снеговиков|Убрать всех снеговиков|Совет: Alt+ЛКМ снежок / Перетащить окно / Погладить / Клик по инею|" +
        "Очистить снег|Растопить иней|Язык / Language|Выход"
    };

    readonly List<ScreenOverlay> overlays = new List<ScreenOverlay>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 32 };
    readonly MusicBox music = new MusicBox();
    readonly NotifyIcon tray;
    CmdItem miPlayMode, miWinSnow, miMusicOn, miMusicLoop;
    CmdItem[] songItems;
    int langIdx;
    readonly StringBuilder clsBuf = new StringBuilder(64);
    readonly List<Native.RECT> taskbars = new List<Native.RECT>(4);
    readonly List<IntPtr> taskbarHwnds = new List<IntPtr>(4);
    readonly List<Native.WinInfo> visibleWins = new List<Native.WinInfo>(12);
    readonly Native.EnumWinProc enumWinCb;
    readonly Stopwatch clock = Stopwatch.StartNew();

    IntPtr lastFgHwnd;
    Native.RECT fgRect;
    bool hasFg, prevDown, prevBossKey, dirty = true, trimmed;
    Point prevCur;
    long lastFrameMs, lastWinPollMs, lastZCheckMs;
    int zBoostTicks;
    volatile bool rebuildNeeded;

    public void PlayChime(int kind) { music.PlayChime(kind); }

    // 自动识别 Windows 系统界面语言，未匹配语言默认回退 English
    static int DetectSystemLang()
    {
        string n = CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
        if (n.StartsWith("zh")) return (n.Contains("tw") || n.Contains("hk") || n.Contains("mo") || n.Contains("hant")) ? 1 : 0;
        if (n.StartsWith("ja")) return 3;
        if (n.StartsWith("ko")) return 4;
        if (n.StartsWith("es")) return 5;
        if (n.StartsWith("fr")) return 6;
        if (n.StartsWith("de")) return 7;
        if (n.StartsWith("ru")) return 8;
        return 2;
    }

    public SnowApp()
    {
        enumWinCb = CollectVisibleWindow;
        Native.GetCursorPos(out prevCur);
        langIdx = DetectSystemLang();
        Icon appIcon = null;
        try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        tray = new NotifyIcon { Icon = appIcon ?? SystemIcons.Application, Visible = true };
        ApplyLanguage(langIdx);
        tray.DoubleClick += OnTrayDoubleClick;

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        ApplyTimerInterval();
        RebuildOverlays();

        music.SetVolume(MusicVolume);
        music.SetEnabled(MusicOn);
        music.Start();

        lastFrameMs = clock.ElapsedMilliseconds;
        timer.Tick += OnTimerTick;
        timer.Start();
    }

    // 实时切换界面语言并重建托盘菜单（保留全部当前开关/参数勾选状态，零句柄泄漏）
    void ApplyLanguage(int idx)
    {
        langIdx = Native.Clamp(idx, 0, LangRaw.Length - 1);
        string[] L = LangRaw[langIdx].Split('|');
        tray.Text = L[0].Length > 63 ? L[0].Substring(0, 63) : L[0];

        var menu = new ContextMenu();
        AddCmd(menu, L[1], 1);
        AddCmd(menu, L[2], 2);
        AddCmd(menu, L[3], 3);
        AddCmd(menu, L[4], 4);
        AddCmd(menu, L[5], 5);

        menu.MenuItems.Add(BuildRadio(L[6], 6, L, 7, new[] { 1.0f, 1.45f, 1.95f, 2.45f }, FrostScale));
        menu.MenuItems.Add(BuildRadio(L[11], 7, L, 12, new[] { 0.45f, 1.0f, 1.8f, 3.0f }, SnowDensity));
        menu.MenuItems.Add(BuildRadio(L[16], 8, L, 17, new[] { 0f, 8f, 14f, 24f, 38f, 56f }, MaxSnowBase));
        menu.MenuItems.Add(BuildRadio(L[23], 9, L, 24, new[] { 15f, 24f, 30f, 60f }, TargetFps));

        // 背景音乐子菜单
        var mMusic = new MenuItem(L[28]);
        miMusicOn = AddCmd(mMusic, L[29], 10); miMusicOn.Checked = MusicOn;
        miMusicLoop = AddCmd(mMusic, L[30], 11); miMusicLoop.Checked = music.SingleLoop;
        var songMenu = new MenuItem(L[31]);
        songItems = new CmdItem[4];
        int curSong = music.CurrentSongIndex;
        for (int i = 0; i < 4; i++)
        {
            var si = new CmdItem(L[32 + i], 12, i, OnMenuCmd) { RadioCheck = true, Checked = (i == curSong), Group = songItems };
            songItems[i] = si;
            songMenu.MenuItems.Add(si);
        }
        songMenu.Popup += OnSongMenuPopup;
        mMusic.MenuItems.Add(songMenu);
        mMusic.MenuItems.Add(BuildRadio(L[36], 13, L, 37, new[] { 0.11f, 0.22f, 0.42f, 0.72f }, MusicVolume));
        mMusic.MenuItems.Add("-");
        AddCmd(mMusic, L[41], 14);
        menu.MenuItems.Add(mMusic);

        // 摸鱼互动玩法子菜单
        var mPlay = new MenuItem(L[42]);
        miPlayMode = AddCmd(mPlay, L[43], 15); miPlayMode.Checked = PlayMode;
        miWinSnow = AddCmd(mPlay, L[44], 16); miWinSnow.Checked = ShowWinSnow;
        mPlay.MenuItems.Add("-");
        AddCmd(mPlay, L[45], 17);
        AddCmd(mPlay, L[46], 18);
        AddCmd(mPlay, L[47], 19);
        AddCmd(mPlay, L[48], 20);
        AddCmd(mPlay, L[49], 21);
        mPlay.MenuItems.Add("-");
        mPlay.MenuItems.Add(new MenuItem(L[50]) { Enabled = false });
        menu.MenuItems.Add(mPlay);

        AddCmd(menu, L[51], 22);
        AddCmd(menu, L[52], 23);
        menu.MenuItems.Add(BuildRadio(L[53], 25, LangNames, 0, new[] { 0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f }, langIdx));
        menu.MenuItems.Add("-");
        AddCmd(menu, L[54], 24);

        var old = tray.ContextMenu;
        tray.ContextMenu = menu;
        if (old != null) old.Dispose();
    }

    CmdItem AddCmd(Menu parent, string text, byte cmd)
    {
        var mi = new CmdItem(text, cmd, 0f, OnMenuCmd);
        parent.MenuItems.Add(mi);
        return mi;
    }

    MenuItem BuildRadio(string title, byte cmd, string[] labels, int off, float[] vals, float initial)
    {
        var parent = new MenuItem(title);
        var grp = new CmdItem[vals.Length];
        for (int i = 0; i < vals.Length; i++)
        {
            var mi = new CmdItem(labels[off + i], cmd, vals[i], OnMenuCmd) { RadioCheck = true, Checked = Math.Abs(vals[i] - initial) < 0.02f, Group = grp };
            grp[i] = mi;
            parent.MenuItems.Add(mi);
        }
        return parent;
    }

    void OnSongMenuPopup(object s, EventArgs e)
    {
        int cur = music.CurrentSongIndex;
        for (int i = 0; i < songItems.Length; i++) songItems[i].Checked = (i == cur);
    }

    void OnTrayDoubleClick(object s, EventArgs e) { Paused = !Paused; music.SetSuppressed(Paused); dirty = true; }
    void OnDisplayChanged(object s, EventArgs e) { rebuildNeeded = true; }
    void OnTimerTick(object s, EventArgs e) { StepAll(); }

    void EnsureMusicOn() { if (!MusicOn) { MusicOn = true; miMusicOn.Checked = true; music.SetEnabled(true); } }

    // 统一处理全部托盘菜单命令（单循环分发至所有屏幕覆盖层）
    void OnMenuCmd(object s, EventArgs e)
    {
        var mi = (CmdItem)s;
        if (mi.Group != null) for (int i = 0; i < mi.Group.Length; i++) mi.Group[i].Checked = (mi.Group[i] == mi);
        byte cmd = mi.Cmd; float v = mi.Val;
        switch (cmd)
        {
            case 1: Paused = !Paused; music.SetSuppressed(Paused); dirty = true; return;
            case 2: ShowDecor = !ShowDecor; break;
            case 3: ShowFireworks = !ShowFireworks; dirty = true; return;
            case 4: ShowFrost = !ShowFrost; break;
            case 5: ShowFireworks = true; break;
            case 6: FrostScale = v; break;
            case 7: SnowDensity = v; break;
            case 8: MaxSnowBase = v; break;
            case 9: TargetFps = (int)v; ApplyTimerInterval(); dirty = true; return;
            case 10: MusicOn = !MusicOn; miMusicOn.Checked = MusicOn; music.SetEnabled(MusicOn); return;
            case 11: music.SingleLoop = !music.SingleLoop; miMusicLoop.Checked = music.SingleLoop; return;
            case 12: EnsureMusicOn(); music.SelectSong((int)v); return;
            case 13: MusicVolume = v; music.SetVolume(v); EnsureMusicOn(); return;
            case 14: EnsureMusicOn(); music.NextSong(); return;
            case 15: TogglePlayMode(); return;
            case 16: ShowWinSnow = !ShowWinSnow; miWinSnow.Checked = ShowWinSnow; break;
            case 17: case 18: case 19: case 20: if (!PlayMode) TogglePlayMode(); break;
            case 24: ExitThread(); return;
            case 25: ApplyLanguage((int)v); return;
        }
        for (int i = 0; i < overlays.Count; i++) overlays[i].RunCmd(cmd, v);
        if (cmd == 6) GC.Collect(1, GCCollectionMode.Optimized);
        dirty = true;
    }

    void TogglePlayMode()
    {
        PlayMode = !PlayMode;
        miPlayMode.Checked = PlayMode;
        if (!PlayMode) for (int i = 0; i < overlays.Count; i++) overlays[i].HidePlayElements();
        dirty = true;
    }

    void ApplyTimerInterval()
    {
        timer.Interval = TargetFps >= 60 ? 15 : (TargetFps >= 30 ? 32 : (TargetFps >= 24 ? 41 : 66));
    }

    void RebuildOverlays()
    {
        rebuildNeeded = false;
        for (int i = 0; i < overlays.Count; i++) { overlays[i].Close(); overlays[i].Dispose(); }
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

    static bool IsShellClass(string c)
    {
        return c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd"
            || c == "Windows.UI.Core.CoreWindow" || c == "NotifyIconOverflowWindow"
            || c == "TopLevelWindowForOverflowXamlIsland" || c == "XamlExplorerHostIslandWindow"
            || c == "MultitaskingViewFrame" || c == "TaskListThumbnailWnd" || c == "Shell_InputSwitchTopLevelWindow"
            || c == "ForegroundStaging" || c == "ApplicationManager_DesktopShellWindow"
            || c == "ImmersiveLauncher" || c == "#32768";
    }

    // EnumWindows 回调：先低开销几何过滤，再查 DWM 隐身/真实边框，按 Z 序收集全部可见普通窗口
    bool CollectVisibleWindow(IntPtr hw, IntPtr lp)
    {
        if (visibleWins.Count >= 12) return false;
        if (!Native.IsWindowVisible(hw) || Native.IsIconic(hw)) return true;
        for (int i = 0; i < overlays.Count; i++) if (overlays[i].Handle == hw) return true;
        if ((Native.GetWindowLong(hw, -20) & 0xA0) != 0) return true;
        Native.RECT r;
        if (!Native.GetWindowRect(hw, out r) || r.R - r.L < 120 || r.B - r.T < 60) return true;
        int cloaked = 0;
        try { Native.DwmGetWindowAttribute(hw, 14, out cloaked, 4); } catch { }
        if (cloaked != 0 || IsShellClass(Native.GetClass(hw, clsBuf))) return true;
        Native.GetExactRect(hw, out r);
        visibleWins.Add(new Native.WinInfo { Hwnd = hw, Rect = r });
        return true;
    }

    void RefreshWindowState()
    {
        IntPtr fg = Native.GetForegroundWindow();
        bool own = false;
        for (int i = 0; i < overlays.Count; i++) if (overlays[i].Handle == fg) { own = true; break; }
        int cloaked = 0;
        if (fg != IntPtr.Zero) try { Native.DwmGetWindowAttribute(fg, 14, out cloaked, 4); } catch { }
        hasFg = fg != IntPtr.Zero && !own && cloaked == 0 && Native.IsWindowVisible(fg) && !Native.IsIconic(fg)
            && !IsShellClass(Native.GetClass(fg, clsBuf)) && Native.GetExactRect(fg, out fgRect);

        visibleWins.Clear();
        if (PlayMode && ShowWinSnow) Native.EnumWindows(enumWinCb, IntPtr.Zero);

        taskbars.Clear();
        taskbarHwnds.Clear();
        Native.RECT tr;
        IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
        if (tb != IntPtr.Zero && Native.GetWindowRect(tb, out tr)) { taskbars.Add(tr); taskbarHwnds.Add(tb); }
        IntPtr sec = IntPtr.Zero;
        while ((sec = Native.FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            if (Native.GetWindowRect(sec, out tr)) { taskbars.Add(tr); taskbarHwnds.Add(sec); }
    }

    // 拖拽窗口时的极速单窗坐标刷新：仅查询前台 1 个 HWND（零 EnumWindows 开销 + 满帧跟手无延迟）
    void RefreshForegroundLiveRect(IntPtr fg)
    {
        if (fg == IntPtr.Zero) return;
        for (int i = 0; i < visibleWins.Count; i++)
        {
            if (visibleWins[i].Hwnd != fg) continue;
            Native.RECT r;
            if (Native.GetExactRect(fg, out r)) { visibleWins[i] = new Native.WinInfo { Hwnd = fg, Rect = r }; fgRect = r; }
            break;
        }
    }

    // 主帧循环：按耗时归一化步长，驱动多屏渲染、老板键、满帧拖窗追踪与全屏静音
    void StepAll()
    {
        if (rebuildNeeded) RebuildOverlays();
        long now = clock.ElapsedMilliseconds;
        if (Paused && !dirty) { lastFrameMs = now; return; }
        dirty = false;

        float dt = Native.Clamp((now - lastFrameMs) / 40f, 0.25f, 2.5f);
        lastFrameMs = now;

        if (!trimmed && now > 1200)
        {
            trimmed = true;
            GC.Collect(2, GCCollectionMode.Forced, true);
            Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
        }

        bool bossKey = (Native.GetAsyncKeyState(0x11) & 0x8000) != 0
            && (Native.GetAsyncKeyState(0x10) & 0x8000) != 0
            && (Native.GetAsyncKeyState(0x48) & 0x8000) != 0;
        if (bossKey && !prevBossKey) TogglePlayMode();
        prevBossKey = bossKey;

        Point cur;
        Native.GetCursorPos(out cur);
        float mvx = cur.X - prevCur.X, mvy = cur.Y - prevCur.Y;
        prevCur = cur;

        bool down = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
        bool altDown = (Native.GetAsyncKeyState(0x12) & 0x8000) != 0;
        bool clicked = down && !prevDown;
        bool released = !down && prevDown;
        prevDown = down;

        if (clicked) zBoostTicks = 6;
        IntPtr curFg = Native.GetForegroundWindow();
        bool fgChanged = curFg != lastFgHwnd;
        lastFgHwnd = curFg;
        if (clicked || released || fgChanged || now - lastWinPollMs >= 480) { lastWinPollMs = now; RefreshWindowState(); }
        else if (down && PlayMode && ShowWinSnow) RefreshForegroundLiveRect(curFg);

        bool checkZ = zBoostTicks > 0 || (now - lastZCheckMs >= 120);
        if (zBoostTicks > 0) zBoostTicks--;
        if (checkZ) lastZCheckMs = now;

        bool clickOnDesktop = false;
        if (clicked && !altDown)
        {
            string wcls = Native.GetClass(Native.WindowFromPoint(cur), clsBuf);
            clickOnDesktop = (wcls == "SysListView32" || wcls == "SHELLDLL_DefView" || wcls == "Progman" || wcls == "WorkerW");
        }

        bool anyFs = false;
        for (int i = 0; i < overlays.Count; i++)
        {
            overlays[i].Step(cur, mvx, mvy, down, clicked, altDown, clickOnDesktop, hasFg, fgRect, visibleWins, taskbars, taskbarHwnds, dt, checkZ);
            if (overlays[i].IsHidden) anyFs = true;
        }
        music.SetSuppressed(Paused || anyFs);
    }

    protected override void ExitThreadCore()
    {
        timer.Stop();
        music.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        for (int i = 0; i < overlays.Count; i++) { overlays[i].Close(); overlays[i].Dispose(); }
        overlays.Clear();
        tray.Visible = false;
        tray.Dispose();
        base.ExitThreadCore();
    }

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
// 单屏透明覆盖窗体：零拷贝 DIBSection + SWAR 混合 + 窗口边雪滑落到底部积雪物理
// ============================================================================
unsafe class ScreenOverlay : Form
{
    struct Flake { public float X, Y, R, Vx, Vy, Drift, Phase; public byte SpriteIdx; }
    struct Rocket { public float X, Y, Vx, Vy, TargetY; public byte ColIdx, Style; }
    struct Spark { public float X, Y, Vx, Vy, Life, MaxLife; public byte ColIdx; public bool IsFirework; }
    struct SnowClump { public float X, Y, Vx, Vy, Mass; public byte SpriteIdx; }
    struct ClearBox { public int X, Y, W, H; }
    struct FrostBand { public int X, Y, W, H; public uint[] Pix; public byte[] Order; }
    struct Snowman { public float X, Y, Vx, Vy, HopPhase, IdleTimer, DizzyTimer, CelebrateTimer, PetAcc, TargetX; public IntPtr WinHwnd; public byte HatIdx; public bool Sleeping; }
    struct Snowball { public float X, Y, Vx, Vy; }
    struct GiftBox { public float X, Y, Vx, Phase; public byte Style; }
    struct GiftDrop { public float X, Y, Vx, Vy; public byte ForceHat; }
    class WinLedge { public IntPtr Hwnd; public int L, R, T, VisL, VisR; public float[] Snow; public float SlideAcc; public bool HasSnow, Seen; }

    static readonly uint[] FwPalette = { 0xFFFFD755u, 0xFFFF555Fu, 0xFF5AEB91u, 0xFF69CDFFu, 0xFFFF91EBu, 0xFFFFF8DCu };
    static readonly uint[] BulbColors = { 0xFFFFDC5Au, 0xFFFF5555u, 0xFF5FEB82u, 0xFF6EC8FFu };
    static readonly float[] BulbSin = { 0.5878f, 0.9511f, 0.9511f, 0.5878f };
    static readonly float[] SnowKernel = MakeKernel(6, true);
    static readonly float[] SweepKernel = MakeKernel(10, false);

    const int BinW = 4;
    readonly SnowApp app;
    readonly Random rng;
    readonly int frostSeed, W, H, decorTop, decorH, gridW, gridH, baseFlakeCount;
    readonly float dpi, invDpi;
    Flake[] flakes;
    readonly float[] snow;

    // 固定容量结构体池 + O(1) 交换删除：零 List<T> 泛型膨胀、零 GC 扩容、零 RemoveAt 搬移
    readonly Rocket[] rockets = new Rocket[20];
    readonly Spark[] sparks = new Spark[760];
    readonly SnowClump[] clumps = new SnowClump[240];
    readonly Snowman[] snowmen = new Snowman[3];
    readonly Snowball[] snowballs = new Snowball[8];
    readonly GiftBox[] gifts = new GiftBox[3];
    readonly GiftDrop[] giftDrops = new GiftDrop[4];
    readonly List<WinLedge> ledges = new List<WinLedge>(8);
    int rocketCount, sparkCount, clumpCount, snowmanCount, snowballCount, giftCount, giftDropCount, giftCombo;

    bool aiming, sleighActive, sleighDropped;
    float aimX, aimY, aimCurX, aimCurY, rollCharge, rollX, rollY, nextGiftTime, nextSleighTime;
    float sleighX, sleighY, sleighVx, sleighPhase;

    readonly IntPtr memDc, hBmp, oldBmp, dibBits;
    readonly UIntPtr dibByteCount;

    readonly Sprite[] flakeSprites = new Sprite[8], starSprites = new Sprite[3], sparkSprites = new Sprite[6];
    readonly Sprite[] snowmanSprites = new Sprite[5], giftSprites = new Sprite[2], sleighSprites = new Sprite[2];
    readonly Sprite[,] bulbSprites = new Sprite[4, 3];
    Sprite snowballSprite;
    readonly int[] decorOff;
    readonly uint[] decorVal;

    readonly FrostBand[] frostBands = new FrostBand[4];
    readonly byte[] thawGrid;
    int fTopH, fSideW, fBotY0, frostLevel = 95, thawedCells;
    float frostScale;
    bool frostBandDirty = true;

    float simTime, nextFwTime, showNextTime, frostGrowAcc, thawAcc, smoothAcc, clearWaveX, maxSnow;
    float cachedDt = -1f, damp93 = 0.93f, drag955 = 0.955f, damp85 = 0.85f, drag985 = 0.985f;
    int showWavesLeft, clearCount, prevBotY0, prevBotY1, snowStripH, snowMinY, snowSmoothTicks;
    bool clearWaveActive, snowDirty, hasSnow, wasHidden, fullClearNeeded = true;
    readonly ClearBox[] clearBoxes = new ClearBox[2048];
    uint[] snowPix;

    static Color C(uint argb) { return Color.FromArgb(unchecked((int)argb)); }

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

    public ScreenOverlay(SnowApp owner, Rectangle bounds, int seed)
    {
        app = owner; rng = new Random(seed); frostSeed = seed ^ 0x5A17;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        W = bounds.Width; H = bounds.Height;
        dpi = Native.GetMonitorDpi(bounds); invDpi = 1f / dpi;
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
        Sprite rawDecor = BuildDecorStrip();
        int nz = 0;
        for (int i = 0; i < rawDecor.Pix.Length; i++) if (rawDecor.Pix[i] != 0) nz++;
        decorOff = new int[nz]; decorVal = new uint[nz];
        for (int i = 0, k = 0; i < rawDecor.Pix.Length; i++)
            if (rawDecor.Pix[i] != 0) { decorOff[k] = i; decorVal[k] = rawDecor.Pix[i]; k++; }

        gridW = (W + 15) >> 4; gridH = (H + 15) >> 4;
        thawGrid = new byte[gridW * gridH];
        for (int i = 0; i < thawGrid.Length; i++) thawGrid[i] = 255;

        SetFrostScale(app.FrostScale);
        InitSnowCache();

        baseFlakeCount = Native.Clamp(W / 20, 55, 115);
        SetSnowDensity(app.SnowDensity);
        nextFwTime = rng.Next(45, 130);
        nextGiftTime = 160f + rng.Next(80);
        nextSleighTime = 950f + rng.Next(500);
        if (app.PlayMode) SpawnSnowmanAt(W * 0.78f, H - 42f * dpi, 1, false);
    }

    public void SetSnowDensity(float density)
    {
        int target = Math.Max(12, (int)Math.Round(baseFlakeCount * density));
        var next = new Flake[target];
        int keep = flakes != null ? Math.Min(flakes.Length, target) : 0;
        if (keep > 0) Array.Copy(flakes, next, keep);
        for (int i = keep; i < target; i++) next[i] = NewFlake(true);
        flakes = next;
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x8 | 0x80 | 0x08000000; return cp; }
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    public bool IsHidden { get { return wasHidden; } }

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

    // ========================================================================
    // 紧凑 GDI+ 精灵烘焙辅助方法（复用单画笔/单画刷，削减 65% 烘焙 IL 体积）
    // ========================================================================
    static void FE(Graphics g, SolidBrush b, uint col, float x, float y, float w, float h) { b.Color = C(col); g.FillEllipse(b, x, y, w, h); }
    static void FR(Graphics g, SolidBrush b, uint col, float x, float y, float w, float h) { b.Color = C(col); g.FillRectangle(b, x, y, w, h); }
    static void DL(Graphics g, Pen p, uint col, float lw, float x1, float y1, float x2, float y2) { p.Color = C(col); p.Width = lw; g.DrawLine(p, x1, y1, x2, y2); }
    static void FT(Graphics g, SolidBrush b, uint col, float x1, float y1, float x2, float y2, float x3, float y3)
    {
        b.Color = C(col);
        g.FillPolygon(b, new[] { new PointF(x1, y1), new PointF(x2, y2), new PointF(x3, y3) });
    }

    static Sprite BakeGlowDot(float r, float haloMul, int haloA, uint rgb, int coreA, int specA)
    {
        int half = (int)Math.Ceiling(r * (haloMul + 0.2f)) + 1, sz = half * 2 + 1;
        uint cRgb = rgb & 0xFFFFFFu;
        var bmp = new Bitmap(sz, sz, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var br = new SolidBrush(Color.White))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            FE(g, br, ((uint)haloA << 24) | cRgb, half - r * haloMul, half - r * haloMul, r * haloMul * 2f, r * haloMul * 2f);
            FE(g, br, ((uint)coreA << 24) | (specA < 0 ? 0xFFFFFFu : cRgb), half - r, half - r, r * 2f, r * 2f);
            if (specA > 0) FE(g, br, ((uint)specA << 24) | 0xFFFFFFu, half - r * 0.4f, half - r * 0.5f, r * 0.8f, r * 0.8f);
        }
        return Sprite.FromBitmap(bmp, half);
    }

    // 预烘焙雪花、彩灯、星光、烟花火星与全部摸鱼精灵（5 套雪人、礼盒、圣诞雪橇）
    void BuildSprites()
    {
        float s = dpi;
        for (int i = 0; i < 8; i++)
            flakeSprites[i] = BakeGlowDot((1.5f + (i & 3) * 0.8f) * s, 1.6f, (i < 4 ? 135 : 210) / 3, 0xE1F0FFu, i < 4 ? 135 : 210, -1);

        float[] gl = { 0.45f, 0.85f, 1.2f };
        for (int ci = 0; ci < 4; ci++)
            for (int li = 0; li < 3; li++)
                bulbSprites[ci, li] = BakeGlowDot(2.5f * s, 2.5f, Math.Min(170, (int)(68 * gl[li])), BulbColors[ci], 205, Math.Min(230, (int)(175 * gl[li])));

        int sHalf = (int)Math.Ceiling(8f * s) + 1, sSz = sHalf * 2 + 1;
        float[] tws = { 0.72f, 0.88f, 1.0f };
        for (int i = 0; i < 3; i++)
        {
            float tw = tws[i], r = 5.2f * s * tw, ri = r * 0.32f;
            var bmp = new Bitmap(sSz, sSz, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var br = new SolidBrush(Color.White))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                FE(g, br, ((uint)(55 * tw) << 24) | 0xFFE16Eu, sHalf - r * 1.4f, sHalf - r * 1.4f, r * 2.8f, r * 2.8f);
                br.Color = C(0xC3FFE882u);
                g.FillPolygon(br, new[] {
                    new PointF(sHalf, sHalf - r), new PointF(sHalf + ri, sHalf - ri), new PointF(sHalf + r, sHalf), new PointF(sHalf + ri, sHalf + ri),
                    new PointF(sHalf, sHalf + r), new PointF(sHalf - ri, sHalf + ri), new PointF(sHalf - r, sHalf), new PointF(sHalf - ri, sHalf - ri)
                });
            }
            starSprites[i] = Sprite.FromBitmap(bmp, sHalf);
        }

        for (int i = 0; i < FwPalette.Length; i++)
            sparkSprites[i] = BakeGlowDot(2.0f * s, 2.2f, 75, FwPalette[i], 220, 0);

        snowballSprite = BakeGlowDot(6.2f * s, 1.55f, 95, 0xA5E1FFu, 245, 210);
        BuildPlaySprites();
    }

    void BuildPlaySprites()
    {
        float s = dpi;
        int sw = (int)Math.Ceiling(48f * s), sh = (int)Math.Ceiling(62f * s);
        int gw = (int)Math.Ceiling(36f * s), gh = (int)Math.Ceiling(48f * s);
        int slW = (int)Math.Ceiling(68f * s), slH = (int)Math.Ceiling(28f * s);

        using (var br = new SolidBrush(Color.White))
        using (var pen = new Pen(Color.White, 1f))
        {
            // 5 套装扮雪人：使用 GDI+ 逻辑缩放矩阵消除所有重复 *dpi 乘法指令
            for (int hat = 0; hat < 5; hat++)
            {
                var bmp = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.ScaleTransform(s, s);
                    g.TranslateTransform(24f, 0f);
                    FE(g, br, 0x3C0F192Du, -13f, 56f, 26f, 5.5f);
                    DL(g, pen, 0xE1764C2Cu, 2f, -10f, 44f, -20f, 36f);
                    DL(g, pen, 0xE1764C2Cu, 2f, -16f, 39f, -19f, 32f);
                    DL(g, pen, 0xE1764C2Cu, 2f, 10f, 44f, 20f, 36f);
                    DL(g, pen, 0xE1764C2Cu, 2f, 16f, 39f, 19f, 32f);

                    pen.Color = C(0xB9C3DEF5u); pen.Width = 1.3f;
                    FE(g, br, 0xF8F8FCFFu, -13f, 35f, 26f, 24f); g.DrawEllipse(pen, -13f, 35f, 26f, 24f);
                    FE(g, br, 0xF8F8FCFFu, -9.5f, 18.5f, 19f, 19f); g.DrawEllipse(pen, -9.5f, 18.5f, 19f, 19f);

                    if (hat == 1 || hat == 2)
                    {
                        uint sc = hat == 2 ? 0xF0DC2A36u : 0xEB269852u;
                        FR(g, br, sc, -8.5f, 35.5f, 17f, 3.6f);
                        FR(g, br, sc, 2.5f, 37.5f, 4.2f, 8.5f);
                    }
                    FE(g, br, 0x73FF8291u, -7.2f, 28.5f, 3.8f, 2.4f);
                    FE(g, br, 0x73FF8291u, 3.4f, 28.5f, 3.8f, 2.4f);
                    if (hat != 3) { FE(g, br, 0xF0202630u, -4.4f, 24.4f, 2.4f, 2.4f); FE(g, br, 0xF0202630u, 2f, 24.4f, 2.4f, 2.4f); }
                    FE(g, br, 0xF0202630u, -1.4f, 43f, 2.8f, 2.8f);
                    FE(g, br, 0xF0202630u, -1.4f, 49f, 2.8f, 2.8f);

                    if (hat == 4) FE(g, br, 0xF5EB2D37u, -2.3f, 26.8f, 4.6f, 4.6f);
                    else FT(g, br, 0xF5F58223u, 0f, 26.8f, 7.2f, 28.8f, 0f, 30.3f);

                    if (hat == 1)
                    {
                        FT(g, br, 0xF5DE2630u, -9f, 21.5f, 8.5f, 21.5f, 4.5f, 8f);
                        FR(g, br, 0xFFFFFFFFu, -10f, 19.5f, 20f, 3.6f);
                        FE(g, br, 0xFFFFFFFFu, 2.5f, 5.5f, 5.2f, 5.2f);
                    }
                    else if (hat == 2)
                    {
                        FR(g, br, 0xF5242834u, -11.5f, 18.5f, 23f, 3.2f);
                        FR(g, br, 0xF5242834u, -7.2f, 7f, 14.4f, 12f);
                        FR(g, br, 0xF5E13038u, -7.2f, 15.8f, 14.4f, 2.8f);
                    }
                    else if (hat == 3)
                    {
                        FR(g, br, 0xF5161A24u, -7.8f, 23.5f, 6.4f, 4.2f);
                        FR(g, br, 0xF5161A24u, 1.4f, 23.5f, 6.4f, 4.2f);
                        FR(g, br, 0xF5161A24u, -1.6f, 24.7f, 3.2f, 1.5f);
                        DL(g, pen, 0xC88CDCFFu, 1.1f, -6.5f, 24.5f, -4f, 26.5f);
                        DL(g, pen, 0xC88CDCFFu, 1.1f, 2.7f, 24.5f, 5.2f, 26.5f);
                        br.Color = C(0xF8FFD041u);
                        g.FillPolygon(br, new[] { new PointF(-7.5f, 20f), new PointF(-8.5f, 10.5f), new PointF(-3.5f, 15.5f), new PointF(0f, 8.5f), new PointF(3.5f, 15.5f), new PointF(8.5f, 10.5f), new PointF(7.5f, 20f) });
                    }
                    else if (hat == 4)
                    {
                        DL(g, pen, 0xF08A562Eu, 2.3f, -4.5f, 19.5f, -11f, 8f);
                        DL(g, pen, 0xF08A562Eu, 2.3f, -8.2f, 13.5f, -4.5f, 9.5f);
                        DL(g, pen, 0xF08A562Eu, 2.3f, 4.5f, 19.5f, 11f, 8f);
                        DL(g, pen, 0xF08A562Eu, 2.3f, 8.2f, 13.5f, 4.5f, 9.5f);
                    }
                }
                snowmanSprites[hat] = Sprite.FromBitmap(bmp, sw >> 1);
            }

            // 2 款圣诞降落伞礼盒
            for (int gi = 0; gi < 2; gi++)
            {
                var bmp = new Bitmap(gw, gh, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.ScaleTransform(s, s); g.TranslateTransform(18f, 0f);
                    DL(g, pen, 0xB4EBF0FAu, 1.1f, -12f, 14f, -5f, 28f);
                    DL(g, pen, 0xB4EBF0FAu, 1.1f, 0f, 13f, 0f, 28f);
                    DL(g, pen, 0xB4EBF0FAu, 1.1f, 12f, 14f, 5f, 28f);
                    br.Color = C(gi == 0 ? 0xEBE83E48u : 0xEB48A5F5u); g.FillPie(br, -14f, 3f, 28f, 24f, 180, 180);
                    br.Color = C(0xEBFAFCFFu); g.FillPie(br, -6f, 3f, 12f, 24f, 180, 180);
                    FR(g, br, gi == 0 ? 0xF5E0303Eu : 0xF524A860u, -9f, 28f, 18f, 16f);
                    FR(g, br, 0xF8FFD64Eu, -2f, 28f, 4f, 16f);
                    FR(g, br, 0xF8FFD64Eu, -9f, 34f, 18f, 3.6f);
                    FE(g, br, 0xF8FFD64Eu, -6.5f, 24.5f, 6.5f, 4.5f);
                    FE(g, br, 0xF8FFD64Eu, 0f, 24.5f, 6.5f, 4.5f);
                }
                giftSprites[gi] = Sprite.FromBitmap(bmp, gw >> 1);
            }

            // 圣诞老人驯鹿雪橇（0=右飞 1=左飞）
            for (int dir = 0; dir < 2; dir++)
            {
                var bmp = new Bitmap(slW, slH, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    if (dir == 1) { g.TranslateTransform(slW, 0); g.ScaleTransform(-s, s); } else g.ScaleTransform(s, s);
                    FE(g, br, 0x2AFFDA6Eu, 4f, 3f, 60f, 22f);
                    DL(g, pen, 0xF5FFD252u, 1.8f, 5f, 23f, 30f, 23f); g.DrawArc(pen, 25f, 16f, 8f, 7f, 0, 110);
                    br.Color = C(0xF5D42430u);
                    g.FillPolygon(br, new[] { new PointF(6f, 14f), new PointF(28f, 14f), new PointF(26f, 21f), new PointF(8f, 21f) });
                    FE(g, br, 0xFFFFFFFFu, 14f, 8f, 7f, 7f);
                    FT(g, br, 0xF5EB2D37u, 14f, 9f, 21f, 9f, 15f, 4f);
                    DL(g, pen, 0xC8FFE182u, 1f, 24f, 15f, 49f, 12f);
                    FE(g, br, 0xF2A26638u, 41f, 13f, 14f, 7f);
                    FE(g, br, 0xF2A26638u, 51f, 9f, 7f, 5.5f);
                    DL(g, pen, 0xF28E562Cu, 1.6f, 44f, 19f, 41f, 24f);
                    DL(g, pen, 0xF28E562Cu, 1.6f, 52f, 19f, 56f, 23f);
                    DL(g, pen, 0xF28E562Cu, 1.6f, 53f, 9f, 50f, 4f);
                    DL(g, pen, 0xF28E562Cu, 1.6f, 55f, 9f, 58f, 4f);
                    FE(g, br, 0xFFFF3741u, 57.5f, 10.5f, 3.2f, 3.2f);
                }
                sleighSprites[dir] = Sprite.FromBitmap(bmp, slW >> 1);
            }
        }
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
        return ValueNoise(x, y, seed) * 0.50f + ValueNoise(x * 2.07f, y * 2.07f, seed + 17) * 0.27f
             + ValueNoise(x * 4.13f, y * 4.13f, seed + 37) * 0.14f + ValueNoise(x * 8.29f, y * 8.29f, seed + 71) * 0.09f;
    }

    float ComputeFrostBaseMask(int x, int y)
    {
        float invS = invDpi / frostScale;
        float dx = Math.Min(x, W - 1 - x) * invS, dy = Math.Min(y, H - 1 - y) * invS;
        float cd = (float)Math.Sqrt((dx / 1.75f) * (dx / 1.75f) + dy * dy);
        float corner = Math.Max(0f, (float)Math.Exp(-cd / 48.0) - 0.08f) * 1.06f;
        float edge = Math.Max(0f, (float)Math.Exp(-Math.Min(dx, dy) / 18.0) - 0.06f) * 0.48f;
        return Math.Min(1f, Math.Max(corner, edge));
    }

    void BuildNaturalFrost(int seed)
    {
        float invScale = invDpi / (52f * (0.75f + 0.25f * frostScale));
        for (int bi = 0; bi < 4; bi++)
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
                    uint r = (uint)((218f + 35f * bright) * a / 255f), g = (uint)((232f + 22f * bright) * a / 255f), bl = (uint)((246f + 9f * bright) * a / 255f);
                    b.Pix[row + lx] = (a << 24) | (r << 16) | (g << 8) | bl;
                    b.Order[row + lx] = (byte)Native.Clamp((int)((1f - baseMask) * 195f + (1f - n) * 78f), 0, 255);
                }
            }
        }

        var vr = new Random(seed + 409);
        int scratchCount = (int)(240 * (0.65f + 0.35f * frostScale));
        float sc = frostScale * dpi;
        for (int i = 0; i < scratchCount; i++)
        {
            int c = i % 6;
            float sx, sy, ang = (float)(vr.NextDouble() * Math.PI * 2);
            if (c < 4)
            {
                float rx = (float)(vr.NextDouble() * vr.NextDouble()) * 205f * sc, ry = (float)(vr.NextDouble() * vr.NextDouble()) * 108f * sc;
                sx = (c == 1 || c == 3) ? W - rx : rx; sy = (c >= 2) ? H - ry : ry;
            }
            else if (c == 4) { sx = (float)(vr.NextDouble() * W); sy = ((i & 1) == 0) ? (float)(vr.NextDouble() * 34f * sc) : H - (float)(vr.NextDouble() * 34f * sc); }
            else { sx = ((i & 1) == 0) ? (float)(vr.NextDouble() * 34f * sc) : W - (float)(vr.NextDouble() * 34f * sc); sy = (float)(vr.NextDouble() * H); }
            DrawFrostScratch(sx, sy, ang, (14f + (float)vr.NextDouble() * 52f) * (0.75f + 0.25f * frostScale) * dpi, (float)(vr.NextDouble() - 0.5) * 0.35f, 26f + (float)vr.NextDouble() * 52f);
        }
    }

    void DrawFrostScratch(float x, float y, float ang, float len, float curve, float maxAlpha)
    {
        int steps = Math.Max(8, (int)len);
        for (int k = 0; k < steps; k++)
        {
            float u = k / (float)steps, aNow = ang + curve * u;
            x += Native.FastCos(aNow); y += Native.FastSin(aNow);
            int px = (int)x, py = (int)y;
            if ((uint)px >= (uint)W || (uint)py >= (uint)H) break;
            float mask = ComputeFrostBaseMask(px, py);
            if (mask < 0.08f) continue;
            uint a = (uint)(maxAlpha * Native.FastSin(u * 3.14159f) * Math.Min(1f, mask * 1.65f));
            if (a < 5) continue;
            uint pm = (a << 24) | ((242u * a / 255u) << 16) | ((248u * a / 255u) << 8) | (255u * a / 255u);
            byte ord = (byte)Native.Clamp((int)((1f - mask) * 205f), 0, 255);
            for (int bi = 0; bi < 4; bi++)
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

    // 预烘焙任务栏上方静态圣诞藤蔓、冬青果、迷你圣诞树与红蝴蝶结（逻辑坐标缩放消除重复乘法）
    Sprite BuildDecorStrip()
    {
        var bmp = new Bitmap(W, decorH, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var pen = new Pen(Color.White, 1f))
        using (var br = new SolidBrush(Color.White))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(dpi, dpi);
            float lw = W * invDpi, top = decorTop * invDpi, peakY = top - 7f, dipY = top - 1.5f;
            int idx = 0;
            for (float x0 = 0; x0 < lw; x0 += 128f, idx++)
            {
                float x1 = Math.Min(lw, x0 + 128f), mid = (x0 + x1) * 0.5f;
                pen.Color = C(0x8A1A6C38u); pen.Width = 2.2f; g.DrawBezier(pen, x0, peakY, mid, dipY + 3f, mid, dipY + 3f, x1, peakY);
                pen.Color = C(0x6248A560u); pen.Width = 1f; g.DrawBezier(pen, x0, peakY - 1f, mid, dipY + 2f, mid, dipY + 2f, x1, peakY - 1f);
                if (x0 <= 20f || x0 >= lw - 20f) continue;

                int kind = idx & 3;
                if (kind == 0)
                {
                    float y = peakY + 1f;
                    FE(g, br, 0x9E208042u, x0 - 9f, y - 5.5f, 9f, 4.5f);
                    FE(g, br, 0x9E208042u, x0, y - 5.5f, 9f, 4.5f);
                    FE(g, br, 0xC0E42D37u, x0 - 2.3f, y - 4.8f, 3.1f, 3.1f);
                    FE(g, br, 0xC0E42D37u, x0 + 0.2f, y - 3.8f, 3f, 3f);
                    FE(g, br, 0xC0E42D37u, x0 - 1.2f, y - 2.3f, 3f, 3f);
                }
                else if (kind == 2)
                {
                    float y = top - 1f;
                    FT(g, br, 0x9B1C7641u, x0, y - 15f, x0 - 5.5f, y - 5f, x0 + 5.5f, y - 5f);
                    FT(g, br, 0x9B1C7641u, x0, y - 10f, x0 - 7.5f, y, x0 + 7.5f, y);
                    FT(g, br, 0xB6FFFFFFu, x0, y - 15f, x0 - 2.3f, y - 10.8f, x0 + 2.3f, y - 10.8f);
                    FE(g, br, 0xC6FFDC5Au, x0 - 1.7f, y - 17f, 3.4f, 3.4f);
                }
                else if (kind == 3)
                {
                    float y = peakY + 1f;
                    FT(g, br, 0xB9E12D3Au, x0, y - 2f, x0 - 6.5f, y - 6f, x0 - 5.5f, y + 1f);
                    FT(g, br, 0xB9E12D3Au, x0, y - 2f, x0 + 6.5f, y - 6f, x0 + 5.5f, y + 1f);
                    FE(g, br, 0xC6FFD25Fu, x0 - 1.8f, y - 3.8f, 3.6f, 3.6f);
                }
            }
        }
        return Sprite.FromBitmap(bmp, 0);
    }

    // ========================================================================
    // 外部控制、粒子与雪块池操作、底面积雪累积辅助
    // ========================================================================
    void InitSnowCache()
    {
        snowStripH = Math.Max(8, (int)Math.Ceiling(maxSnow + 6f * dpi));
        snowPix = new uint[W * snowStripH];
        snowDirty = fullClearNeeded = true;
    }

    float Rnd() { return (float)rng.NextDouble(); }
    float Rnd(float lo, float hi) { return lo + (float)rng.NextDouble() * (hi - lo); }

    // 单入口分发来自托盘菜单的屏幕控制指令（消除 SnowApp 内 14 处重复循环）
    public void RunCmd(byte cmd, float v)
    {
        switch (cmd)
        {
            case 2: case 4: fullClearNeeded = frostBandDirty = true; break;
            case 5: StartFireworkShow(); break;
            case 6: SetFrostScale(v); break;
            case 7: SetSnowDensity(v); break;
            case 8: ApplyMaxSnow(v); break;
            case 16: ClearWinSnow(false); break;
            case 17: SpawnSnowman(true); break;
            case 18: SpawnGiftBox(); break;
            case 19: SpawnSleigh(); break;
            case 20: CycleSnowmanOutfits(); break;
            case 21: snowmanCount = 0; fullClearNeeded = true; break;
            case 22: clearWaveActive = true; clearWaveX = W + 24f * dpi; break;
            case 23: MeltFrost(); break;
        }
    }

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

    void AddSpark(float x, float y, float vx, float vy, float life, byte col, bool isFw)
    {
        if (sparkCount < sparks.Length)
            sparks[sparkCount++] = new Spark { X = x, Y = y, Vx = vx, Vy = vy, Life = life, MaxLife = life, ColIdx = col, IsFirework = isFw };
    }

    // 发射真实物理掉落雪块（脱离窗口后沿重力坠落，最终堆积到任务栏底部积雪）
    void EmitSnowClump(float x, float y, float vx, float vy, float mass)
    {
        if (mass < 0.25f) return;
        if (clumpCount >= clumps.Length) { clumps[rng.Next(clumpCount)].Mass += mass * 0.5f; return; }
        byte spIdx = (byte)(mass >= 2.1f * dpi ? 7 : (mass >= 1.2f * dpi ? 6 : 5));
        clumps[clumpCount++] = new SnowClump { X = x, Y = y, Vx = vx, Vy = vy, Mass = mass, SpriteIdx = spIdx };
    }

    // 统一任务栏底部积雪累加（供飘雪、雪球落地、窗口滑落雪块共用）
    void AddBottomSnow(float x, float amount)
    {
        if (clearWaveActive || maxSnow <= 0f) return;
        int bin = Native.Clamp((int)(x * 0.25f), 0, snow.Length - 1);
        if (snow[bin] >= maxSnow - 0.05f) return;
        float amt = amount * Math.Max(0.15f, 1f - snow[bin] / (maxSnow * 1.05f));
        for (int d = -6; d <= 6; d++)
        {
            int j = bin + d;
            if ((uint)j < (uint)snow.Length) snow[j] = Math.Min(maxSnow, snow[j] + amt * SnowKernel[d + 6]);
        }
        snowDirty = true;
        if (snowSmoothTicks < 10) snowSmoothTicks = 10;
    }

    public void StartFireworkShow()
    {
        showWavesLeft = 6; showNextTime = simTime;
        LaunchSalvo(4, H - 40f * dpi, true);
    }

    void LaunchSalvo(int count, float startY, bool grand)
    {
        for (int i = 0; i < count && rocketCount < 18; i++)
        {
            float span = W * 0.80f / Math.Max(1, count);
            float rx = W * 0.10f + span * (i + 0.2f + (float)rng.NextDouble() * 0.6f);
            float ty = H * (0.11f + (float)rng.NextDouble() * 0.30f);
            rockets[rocketCount++] = new Rocket
            {
                X = rx, Y = startY + i * 16f * dpi, TargetY = ty,
                Vx = (float)(rng.NextDouble() - 0.5) * 2.4f * dpi,
                Vy = -(10.8f + (float)rng.NextDouble() * 4.2f) * dpi,
                ColIdx = (byte)rng.Next(FwPalette.Length),
                Style = (byte)(grand ? ((i & 1) == 0 ? 2 : 1) : 0)
            };
        }
    }

    void SpawnBurst(float x, float y, byte baseCol, int count, float power, float lifeScale, bool doubleRing, bool isFw)
    {
        byte alt = (byte)((baseCol + 2) % FwPalette.Length);
        for (int i = 0; i < count && sparkCount < 740; i++)
        {
            float ang = (6.283185f * i / count) + ((float)rng.NextDouble() - 0.5f) * 0.22f;
            float spd = (0.45f + (float)rng.NextDouble() * 0.85f) * power * dpi;
            AddSpark(x, y, Native.FastCos(ang) * spd, Native.FastSin(ang) * spd, (20f + (float)rng.NextDouble() * 16f) * lifeScale,
                (i & 3) == 0 ? (byte)5 : ((i & 1) == 0 ? baseCol : alt), isFw);
        }
        if (doubleRing)
        {
            int inner = count >> 1;
            for (int i = 0; i < inner && sparkCount < 740; i++)
            {
                float ang = (6.283185f * i / inner) + 0.15f;
                float spd = (0.36f + (float)rng.NextDouble() * 0.20f) * power * dpi;
                AddSpark(x, y, Native.FastCos(ang) * spd, Native.FastSin(ang) * spd, 22f * lifeScale, alt, isFw);
            }
        }
    }

    Flake NewFlake(bool randomY)
    {
        byte idx = (byte)rng.Next(8);
        return new Flake
        {
            X = (float)(rng.NextDouble() * W), Y = randomY ? (float)(rng.NextDouble() * H) : -rng.Next(4, 30),
            R = (1.5f + (idx & 3) * 0.8f) * dpi, Vy = (0.55f + (float)rng.NextDouble() * 0.95f) * dpi,
            Drift = (0.25f + (float)rng.NextDouble() * 0.55f) * dpi, Phase = (float)(rng.NextDouble() * 6.283185), SpriteIdx = idx
        };
    }

    int GetLocalTaskbarTop(List<Native.RECT> taskbars)
    {
        for (int i = 0; i < taskbars.Count; i++)
        {
            var r = taskbars[i];
            int cx = (r.L + r.R) >> 1, cy = (r.T + r.B) >> 1;
            if (cx >= Left && cx < Left + W && cy >= Top && cy < Top + H && r.T > Top + (H >> 1) && r.T < Top + H - 8)
                return r.T - Top;
        }
        return H - 1;
    }

    IntPtr FindTaskbarAbove(List<IntPtr> tbHwnds)
    {
        IntPtr cur = Native.GetWindow(Handle, 3);
        for (int guard = 0; cur != IntPtr.Zero && guard < 64; guard++, cur = Native.GetWindow(cur, 3))
            for (int i = 0; i < tbHwnds.Count; i++) if (cur == tbHwnds[i]) return cur;
        return IntPtr.Zero;
    }

    void EnsureAboveTaskbar(List<IntPtr> tbHwnds)
    {
        IntPtr tbAbove = FindTaskbarAbove(tbHwnds);
        if (tbAbove == IntPtr.Zero) return;
        IntPtr after = Native.GetWindow(tbAbove, 3);
        Native.SetWindowPos(Handle, after == IntPtr.Zero ? (IntPtr)(-1) : after, 0, 0, 0, 0, 0x0413);
        if (FindTaskbarAbove(tbHwnds) != IntPtr.Zero)
        {
            Native.SetWindowPos(Handle, (IntPtr)(-2), 0, 0, 0, 0, 0x041B);
            Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0413);
        }
    }

    void Pop(float x, float y, byte col, int count, float power, float life) { SpawnBurst(x, y, col, count, power, life, false, false); }

    public void SpawnSnowman(bool fx) { SpawnSnowmanAt(W * Rnd(0.22f, 0.78f), H - 42f * dpi, (byte)rng.Next(5), fx); }

    void SpawnSnowmanAt(float x, float y, byte hat, bool fx)
    {
        if (snowmanCount >= snowmen.Length) { for (int i = 1; i < snowmanCount; i++) snowmen[i - 1] = snowmen[i]; snowmanCount--; }
        snowmen[snowmanCount++] = new Snowman { X = Native.Clamp(x, 36f * dpi, W - 36f * dpi), Y = y, HatIdx = hat, TargetX = x, CelebrateTimer = fx ? 30f : 0f };
        if (fx) { Pop(x, y - 24f * dpi, 5, 16, 2.8f, 0.65f); app.PlayChime(2); }
    }

    public void SpawnGiftBox()
    {
        if (giftCount >= 2) return;
        bool fromLeft = rng.Next(2) == 0;
        SpawnGiftAt(fromLeft ? -22f * dpi : W + 22f * dpi, H * Rnd(0.16f, 0.44f), fromLeft);
    }

    void SpawnGiftAt(float x, float y, bool moveRight)
    {
        if (giftCount >= gifts.Length) return;
        gifts[giftCount++] = new GiftBox { X = x, Y = y, Vx = (moveRight ? 1f : -1f) * Rnd(1.25f, 2.1f) * dpi, Phase = Rnd(0f, 6.283185f), Style = (byte)rng.Next(2) };
    }

    public void SpawnSleigh()
    {
        if (sleighActive) return;
        bool fromLeft = rng.Next(2) == 0;
        sleighActive = true; sleighDropped = false;
        sleighX = fromLeft ? -45f * dpi : W + 45f * dpi;
        sleighY = H * Rnd(0.14f, 0.32f);
        sleighVx = (fromLeft ? 1f : -1f) * 3.1f * dpi;
        sleighPhase = 0f;
    }

    public void CycleSnowmanOutfits()
    {
        if (snowmanCount == 0) { SpawnSnowman(true); return; }
        for (int i = 0; i < snowmanCount; i++)
        {
            snowmen[i].HatIdx = (byte)((snowmen[i].HatIdx + 1) % 5);
            snowmen[i].CelebrateTimer = 28f; snowmen[i].Sleeping = false; snowmen[i].IdleTimer = 0f;
            Pop(snowmen[i].X, snowmen[i].Y - 30f * dpi, 0, 14, 2.6f, 0.55f);
        }
        app.PlayChime(2);
    }

    public void ClearWinSnow(bool avalanche)
    {
        if (avalanche) for (int i = 0; i < ledges.Count; i++) if (ledges[i].HasSnow) TriggerLedgeAvalanche(ledges[i], 0, ledges[i].Snow.Length - 1, 22);
        ledges.Clear();
        fullClearNeeded = true;
    }

    public void HidePlayElements()
    {
        aiming = sleighActive = false; rollCharge = 0f;
        snowballCount = giftCount = giftDropCount = clumpCount = 0;
        ledges.Clear();
        fullClearNeeded = true;
    }

    // 单屏帧步进
    public void Step(Point globalCur, float mvx, float mvy, bool down, bool clicked, bool altDown, bool clickOnDesktop, bool hasFg, Native.RECT fgRect, List<Native.WinInfo> visibleWins, List<Native.RECT> taskbars, List<IntPtr> tbHwnds, float dt, bool checkZ)
    {
        simTime += dt;
        if (Math.Abs(dt - cachedDt) > 0.004f)
        {
            cachedDt = dt;
            damp93 = (float)Math.Pow(0.93, dt); drag955 = (float)Math.Pow(0.955, dt);
            damp85 = (float)Math.Pow(0.85, dt); drag985 = (float)Math.Pow(0.985, dt);
        }

        if (hasFg && fgRect.L <= Left && fgRect.T <= Top && fgRect.R >= Left + W && fgRect.B >= Top + H)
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
            if (app.ShowFrost)
            {
                UpdateFrostGrowth(curInside, lx, ly, dt);
                if (clicked && !altDown && curInside && frostLevel > 30 && BoxTouchesFrost((int)lx - 2, (int)ly - 2, 4, 4))
                    ShatterFrostAt(lx, ly);
            }
            if (app.PlayMode && app.ShowWinSnow) SyncWindowLedges(visibleWins, tbTop);
            else if (ledges.Count > 0) ClearWinSnow(false);

            UpdateSnow(tbTop, curInside, lx, ly, mvx, mvy, down, dt);
            if (app.PlayMode) UpdatePlayFeatures(tbTop, curInside, lx, ly, mvx, mvy, down, clicked, altDown, dt);
            if (app.ShowFireworks)
            {
                if (clicked && clickOnDesktop && curInside) SpawnBurst(lx, ly, (byte)rng.Next(FwPalette.Length), 34, 4.3f, 0.95f, true, true);
                UpdateFireworks(tbTop, dt);
            }
            else
            {
                showWavesLeft = 0; rocketCount = 0;
                for (int i = sparkCount - 1; i >= 0; i--) if (sparks[i].IsFirework) sparks[i] = sparks[--sparkCount];
            }
            UpdateSparks(dt);
        }
        Render(tbTop, curInside, lx, ly);
    }

    // ========================================================================
    // 冰霜生长、统一圆形融霜/破冰、双线性网格采样与条带拷贝
    // ========================================================================
    bool BoxTouchesFrost(int x, int y, int w, int h) { return y < fTopH || y + h > fBotY0 || x < fSideW || x + w > W - fSideW; }

    // 圆形融霜共用逻辑（供鼠标温热融霜与点击/雪球破冰共用）
    bool ThawFrostCircle(float fx, float fy, float rad, float edgeBias, float slope, ref int dx0, ref int dy0, ref int dx1, ref int dy1)
    {
        int gx0 = Math.Max(0, (int)(fx - rad) >> 4), gx1 = Math.Min(gridW - 1, (int)(fx + rad) >> 4);
        int gy0 = Math.Max(0, (int)(fy - rad) >> 4), gy1 = Math.Min(gridH - 1, (int)(fy + rad) >> 4);
        bool changed = false;
        for (int gy = gy0; gy <= gy1; gy++)
        {
            float dy = (gy << 4) + 8f - fy;
            for (int gx = gx0, row = gy * gridW; gx <= gx1; gx++)
            {
                float dx = (gx << 4) + 8f - fx, dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dist >= rad) continue;
                byte target = (byte)Native.Clamp((int)((dist / rad - edgeBias) * slope), 0, 255);
                int idx = row + gx;
                if (thawGrid[idx] > target)
                {
                    if (thawGrid[idx] == 255) thawedCells++;
                    thawGrid[idx] = target;
                    if (gx < dx0) dx0 = gx; if (gx > dx1) dx1 = gx;
                    if (gy < dy0) dy0 = gy; if (gy > dy1) dy1 = gy;
                    changed = true;
                }
            }
        }
        return changed;
    }

    void RedrawFrostGridBox(int gx0, int gy0, int gx1, int gy1)
    {
        int x0 = Math.Max(0, (gx0 - 1) << 4), y0 = Math.Max(0, (gy0 - 1) << 4);
        int x1 = Math.Min(W, (gx1 + 1) << 4), y1 = Math.Min(H, (gy1 + 1) << 4);
        uint* dst = (uint*)dibBits;
        for (int y = y0; y < y1; y++)
            for (int x = x0, row = y * W; x < x1; x++) dst[row + x] = GetFrostPixel(x, y);
    }

    void ShatterFrostAt(float fx, float fy)
    {
        if (!app.ShowFrost || frostLevel == 0) return;
        int dx0 = gridW, dy0 = gridH, dx1 = -1, dy1 = -1;
        if (ThawFrostCircle(fx, fy, 64f * dpi, 0.5f, 510f, ref dx0, ref dy0, ref dx1, ref dy1))
        {
            RedrawFrostGridBox(dx0, dy0, dx1, dy1);
            SpawnBurst(fx, fy, 3, 12, 2.4f, 0.45f, false, false);
            app.PlayChime(3);
        }
    }

    uint GetFrostPixel(int x, int y)
    {
        if (!app.ShowFrost || frostLevel == 0) return 0u;
        int bi = (y < fTopH) ? 0 : (y >= fBotY0 ? 3 : (x < fSideW ? 1 : (x >= W - fSideW ? 2 : -1)));
        if (bi < 0) return 0u;
        var b = frostBands[bi];
        int idx = (y - b.Y) * b.W + (x - b.X);
        uint raw = b.Pix[idx];
        if (raw == 0) return 0u;
        int grow = frostLevel >= 255 ? 255 : (frostLevel - b.Order[idx]) << 2;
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
                    int grow = frostLevel >= 255 ? 255 : (frostLevel - pOrd[row + lx]) << 2;
                    if (grow <= 0) { dRow[lx] = 0u; continue; }
                    dRow[lx] = thawedCells > 0 ? GetFrostPixel(b.X + lx, y) : (grow >= 252 ? raw : ScalePremul(raw, (uint)grow));
                }
            }
        }
    }

    void UpdateFrostGrowth(bool curInside, float lx, float ly, float dt)
    {
        if (frostLevel < 255 && (frostGrowAcc += dt) >= 22f) { frostGrowAcc = 0f; frostLevel = Math.Min(255, frostLevel + 8); frostBandDirty = true; }
        int dx0 = gridW, dy0 = gridH, dx1 = -1, dy1 = -1;
        if (curInside && BoxTouchesFrost((int)(lx - 115f * dpi), (int)(ly - 115f * dpi), (int)(230f * dpi), (int)(230f * dpi)))
            ThawFrostCircle(lx, ly, 105f * dpi, 0.35f, 392f, ref dx0, ref dy0, ref dx1, ref dy1);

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
        if (dx1 >= dx0 && !fullClearNeeded && !frostBandDirty) RedrawFrostGridBox(dx0, dy0, dx1, dy1);
    }

    // ========================================================================
    // 飘雪、窗口掉落雪块坠落至底部积雪、扫雪、清雪魔法波与雪面拉普拉斯平滑
    // ========================================================================
    void UpdateSnow(int tbTop, bool curInside, float lx, float ly, float mvx, float mvy, bool down, float dt)
    {
        float d = dpi, t = simTime * 0.035f;
        float speed = (float)Math.Sqrt(mvx * mvx + mvy * mvy) / Math.Max(0.4f, dt);
        float windR = 78f * d, windR2 = windR * windR;

        // 1. 清雪魔法波（右 -> 左）
        if (clearWaveActive)
        {
            clearWaveX -= Math.Max(10f * d, (W / 68f) * dt);
            float fadeSpan = 56f * d;
            for (int i = 0; i < snow.Length; i++)
            {
                float bx = i * BinW;
                if (bx >= clearWaveX + fadeSpan) { if (snow[i] > 0f) { snow[i] = 0f; snowDirty = true; } }
                else if (bx > clearWaveX - 18f * d && snow[i] > 0f)
                {
                    float u = (bx - (clearWaveX - 18f * d)) / (fadeSpan + 18f * d);
                    snow[i] *= Math.Max(0f, 1f - u * 0.42f * dt);
                    if (snow[i] < 0.15f) snow[i] = 0f;
                    snowDirty = true;
                }
            }
            if (clearWaveX >= -8f * d && clearWaveX <= W + 8f * d && sparkCount < 700)
            {
                int cBin = Native.Clamp((int)(clearWaveX * 0.25f), 0, snow.Length - 1);
                float sy = tbTop - Math.Max(2f * d, snow[cBin] * 0.8f);
                for (int k = 0, emit = Math.Max(2, (int)Math.Round(6 * dt)); k < emit; k++)
                    AddSpark(clearWaveX + Rnd(-12f, 12f) * d, sy + Rnd(-5f, 5f) * d, -Rnd(0.6f, 2.8f) * d, -Rnd(0.9f, 3.3f) * d, Rnd(12f, 26f), (k % 3 == 0) ? (byte)3 : (k == 1 ? (byte)0 : (byte)5), false);
            }
            snowSmoothTicks = 10;
            if (clearWaveX < -fadeSpan - 12f * d) { clearWaveActive = hasSnow = false; Array.Clear(snow, 0, snow.Length); snowDirty = true; }
        }

        // 2. 鼠标扫任务栏积雪 + 搓雪球生雪人
        if (curInside && maxSnow > 0f && speed > 3f && Math.Abs(ly - (tbTop - 4f * d)) < 28f * d)
        {
            int cBin = Native.Clamp((int)(lx * 0.25f), 0, snow.Length - 1);
            float strength = Math.Min(0.40f, speed * 0.016f * dt), sub = Math.Min(1.2f * d, speed * 0.055f * dt);
            for (int k = -10; k <= 10; k++)
            {
                int j = cBin + k;
                if ((uint)j < (uint)snow.Length && snow[j] > 0.1f) { float w = SweepKernel[k + 10]; snow[j] = Math.Max(0f, snow[j] * (1f - strength * w) - sub * w * w); snowDirty = true; }
            }
            snowSmoothTicks = 28;
            if (snow[cBin] > 0.2f && sparkCount < 650) Pop(lx, tbTop - snow[cBin], 5, 4, 1.5f, 0.38f);
            if (app.PlayMode && snow[cBin] > 1.2f)
            {
                rollCharge += Math.Min(0.08f, speed * 0.0022f * dt);
                rollX = lx; rollY = tbTop - snow[cBin] - 4f * d;
                if (rollCharge >= 1f) { rollCharge = 0f; SpawnSnowmanAt(lx, tbTop, (byte)rng.Next(5), true); }
            }
        }
        else if (rollCharge > 0f) rollCharge = Math.Max(0f, rollCharge - 0.025f * dt);

        // 3. 鼠标悬停划过窗口顶边积雪（非左键拖拽窗口状态）-> 雪块瀑布坠落至底部积雪
        if (app.PlayMode && !down && curInside && speed > 3f && ledges.Count > 0)
        {
            for (int li = 0; li < ledges.Count; li++)
            {
                var lg = ledges[li];
                if (!lg.HasSnow || lx < lg.VisL || lx > lg.VisR || Math.Abs(ly - (lg.T - 4f * d)) > 20f * d) continue;
                int cBin = Native.Clamp((int)((lx - lg.L) * 0.25f), 0, lg.Snow.Length - 1);
                if (lg.Snow[cBin] <= 0.4f) continue;
                int b0 = Math.Max(0, cBin - 5), b1 = Math.Min(lg.Snow.Length - 1, cBin + 5);
                TriggerLedgeAvalanche(lg, b0, b1, 10);
                for (int j = b0; j <= b1; j++) lg.Snow[j] *= 0.45f;
                for (int mi = 0; mi < snowmanCount; mi++)
                    if (snowmen[mi].Y > lg.T + 20f * d && Math.Abs(snowmen[mi].X - lx) < 70f * d && snowmen[mi].CelebrateTimer <= 0f)
                    { snowmen[mi].CelebrateTimer = 24f; snowmen[mi].Sleeping = false; snowmen[mi].IdleTimer = 0f; }
            }
        }

        // 4. 更新从窗口外边缘掉落的真实雪块，自然重力坠落并在底部堆积形成下方积雪
        float clumpGrav = 0.30f * d * dt, maxFallVy = 12f * d;
        fixed (SnowClump* pCl = clumps)
        for (int i = clumpCount - 1; i >= 0; i--)
        {
            SnowClump* c = pCl + i;
            c->Vx *= drag985;
            c->Vy = Math.Min(maxFallVy, c->Vy + clumpGrav);
            c->X += (c->Vx + Native.FastSin(simTime * 0.22f + i) * 0.16f * d) * dt;
            c->Y += c->Vy * dt;
            if (c->X < -24f || c->X > W + 24f || c->Y > H + 24f) { pCl[i] = pCl[--clumpCount]; continue; }
            int bin = Native.Clamp((int)(c->X * 0.25f), 0, snow.Length - 1);
            if (c->Y >= tbTop - snow[bin])
            {
                AddBottomSnow(c->X, c->Mass * 1.15f);
                if (c->Mass > 1.6f * d && sparkCount < 680)
                    AddSpark(c->X, tbTop - snow[bin], Rnd(-0.7f, 0.7f) * d, -Rnd(0.6f, 1.5f) * d, 8f, 5, false);
                pCl[i] = pCl[--clumpCount];
            }
        }

        // 5. 飘雪主物理循环（先做 ledgeMinT..ledgeMaxT 纵轴快速裁剪，为 85% 雪花跳过多窗检测）
        float damp = damp93, settle = 0.03f * dt, winCap = Math.Min(maxSnow, 11f * dpi);
        bool fastWind = curInside && speed > 1.5f;
        float pushVx = fastWind ? Native.Clamp(mvx * 0.16f, -5.5f, 5.5f) : 0f;
        float swirl = (fastWind && speed > 14f) ? Math.Min(1.6f, (speed - 14f) * 0.045f) * Math.Sign(mvx + 0.01f) : 0f;
        int ledgeCount = ledges.Count, ledgeMinT = H, ledgeMaxT = 0;
        if (ledgeCount > 0 && winCap > 0f)
        {
            for (int li = 0; li < ledgeCount; li++) { int lt = ledges[li].T; if (lt < ledgeMinT) ledgeMinT = lt; if (lt > ledgeMaxT) ledgeMaxT = lt; }
        }
        float yLo = ledgeMinT - winCap - 2f, yHi = ledgeMaxT + 7f * dpi;

        fixed (Flake* pFl = flakes)
        for (int i = 0, n = flakes.Length; i < n; i++)
        {
            Flake* f = pFl + i;
            if (fastWind)
            {
                float dx = f->X - lx, dy = f->Y - ly, d2 = dx * dx + dy * dy;
                if (d2 < windR2 && d2 > 1f)
                {
                    float invD = 1f / (float)Math.Sqrt(d2), push = (1f - d2 * invD / windR) * 0.32f;
                    f->Vx += pushVx * push;
                    f->Vy = Native.Clamp(f->Vy + mvy * 0.04f * push, -1.6f * dpi, 3.2f * dpi);
                    if (swirl != 0f) { f->Vx -= dy * invD * swirl * push * 2.2f; f->Vy += dx * invD * swirl * push * 1.4f; }
                }
            }
            f->Vx *= damp;
            f->Vy += ((0.6f + f->R * invDpi * 0.22f) * dpi - f->Vy) * settle;
            f->Y += f->Vy * dt;
            f->X += (f->Vx + Native.FastSin(t + f->Phase) * f->Drift) * dt;
            if (f->X < -10) f->X = W + 10; else if (f->X > W + 10) f->X = -10;

            bool landed = false;
            if (ledgeCount > 0 && winCap > 0f && f->Y >= yLo && f->Y <= yHi)
            {
                for (int li = 0; li < ledgeCount; li++)
                {
                    var lg = ledges[li];
                    if (f->X < lg.VisL + 3 || f->X > lg.VisR - 3 || f->Y < lg.T - winCap - 2 || f->Y > lg.T + 7f * dpi) continue;
                    int wBin = Native.Clamp((int)((f->X - lg.L) * 0.25f), 0, lg.Snow.Length - 1);
                    if (f->Y >= lg.T - lg.Snow[wBin])
                    {
                        if (lg.Snow[wBin] < winCap - 0.05f)
                        {
                            float amt = (1.35f + f->R * 0.45f) * Math.Max(0.18f, 1f - lg.Snow[wBin] / (winCap * 1.05f));
                            int bMin = Math.Max(0, (lg.VisL - lg.L) >> 2), bMax = Math.Min(lg.Snow.Length - 1, (lg.VisR - lg.L) >> 2);
                            for (int k = -4; k <= 4; k++) { int j = wBin + k; if (j >= bMin && j <= bMax) lg.Snow[j] = Math.Min(winCap, lg.Snow[j] + amt * SnowKernel[k + 6]); }
                            lg.HasSnow = true;
                        }
                        *f = NewFlake(false); landed = true; break;
                    }
                }
            }
            if (!landed)
            {
                int bin = Native.Clamp((int)(f->X * 0.25f), 0, snow.Length - 1);
                if (f->Y >= tbTop - snow[bin]) { AddBottomSnow(f->X, 1.6f + f->R * 0.55f); *f = NewFlake(false); }
            }
        }

        // 6. 拉普拉斯自然松弛消除棱角
        if (snowSmoothTicks > 0 && maxSnow > 0f && (smoothAcc += dt) >= 2f)
        {
            smoothAcc = 0f; snowSmoothTicks--;
            float prev = snow[0];
            for (int i = 1; i < snow.Length - 1; i++) { float cur = snow[i]; snow[i] = prev * 0.25f + cur * 0.50f + snow[i + 1] * 0.25f; prev = cur; }
            snowDirty = true;
        }
    }

    // ========================================================================
    // 多窗口顶边积雪同步：移动窗口时保留主体积雪，惯性滑移并让边缘雪掉落到窗口外
    // ========================================================================
    void SyncWindowLedges(List<Native.WinInfo> allWins, int tbTop)
    {
        for (int i = 0; i < ledges.Count; i++) ledges[i].Seen = false;

        int minW = (int)(120 * dpi), minVisW = (int)(60 * dpi), minT = -(int)(4 * dpi), maxT = tbTop - (int)(32 * dpi);
        for (int wi = 0; wi < allWins.Count; wi++)
        {
            var r = allWins[wi].Rect;
            int nl = r.L - Left, nr = r.R - Left, nt = r.T - Top;
            if (nr - nl < minW || nr <= 0 || nl >= W || nt < minT || nt > maxT) continue;

            // 按 Z 序裁剪被更高层窗口遮挡的顶边区段
            int vl = Math.Max(0, nl), vr = Math.Min(W, nr);
            for (int hi = 0; hi < wi && vr - vl >= minVisW; hi++)
            {
                var hr = allWins[hi].Rect;
                int ht = hr.T - Top, hb = hr.B - Top;
                if (ht > nt + 4 || hb < nt - 2) continue;
                int hl = hr.L - Left, hri = hr.R - Left;
                if (hl <= vl && hri >= vr) { vl = vr; break; }
                if (hl <= vl && hri > vl) vl = hri;
                else if (hri >= vr && hl < vr) vr = hl;
            }
            if (vr - vl < minVisW) continue;

            WinLedge found = null;
            for (int i = 0; i < ledges.Count; i++) if (ledges[i].Hwnd == allWins[wi].Hwnd) { found = ledges[i]; break; }
            if (found != null)
            {
                found.Seen = true;
                int dL = nl - found.L, dR = nr - found.R, dy = nt - found.T;
                if (dL != 0 || dR != 0 || dy != 0)
                {
                    // 站在该窗口顶部的活雪人随窗口同步移动，剧烈晃动时还会轻跳一下
                    for (int mi = 0; mi < snowmanCount; mi++)
                        if (snowmen[mi].WinHwnd == found.Hwnd)
                        {
                            snowmen[mi].X = Native.Clamp(snowmen[mi].X + dL, 26f * dpi, W - 26f * dpi);
                            snowmen[mi].TargetX = Native.Clamp(snowmen[mi].TargetX + dL, 26f * dpi, W - 26f * dpi);
                            if (Math.Abs(snowmen[mi].Y - found.T) < 8f * dpi) snowmen[mi].Y += dy;
                            if (Math.Abs(dL) + Math.Abs(dy) > 18) snowmen[mi].Vy = Math.Min(snowmen[mi].Vy, -2.5f * dpi);
                        }
                    if (found.HasSnow) MoveLedgeSnow(found, nl, nr, nt, dL, dR, dy);
                    else
                    {
                        int need = Math.Max(2, (nr - nl) / BinW + 2);
                        if (found.Snow.Length < need) found.Snow = new float[need];
                    }
                    found.L = nl; found.R = nr; found.T = nt;
                }
                found.VisL = vl; found.VisR = vr;
            }
            else if (ledges.Count < 8)
            {
                ledges.Add(new WinLedge { Hwnd = allWins[wi].Hwnd, L = nl, R = nr, T = nt, VisL = vl, VisR = vr, Snow = new float[(nr - nl) / BinW + 2], Seen = true });
            }
        }

        // 窗口关闭或最小化：原有积雪化为真实雪块全部坠落到下方积雪
        for (int i = ledges.Count - 1; i >= 0; i--)
        {
            if (ledges[i].Seen) continue;
            if (ledges[i].HasSnow) TriggerLedgeAvalanche(ledges[i], 0, ledges[i].Snow.Length - 1, 24);
            ledges.RemoveAt(i);
        }
    }

    // 移动或缩放窗口时处理积雪：主体积雪紧跟窗口不消失，边缘雪因惯性/裁剪溢出窗口外并掉到底部积雪
    void MoveLedgeSnow(WinLedge lg, int nl, int nr, int nt, int dL, int dR, int dy)
    {
        float[] s = lg.Snow;
        int len = s.Length;
        bool resized = Math.Abs(dL - dR) > 2;

        if (resized)
        {
            // 缩放窗口：保留重合区积雪，裁掉的左右边缘积雪直接掉落到窗口外
            int need = Math.Max(2, (nr - nl) / BinW + 2);
            var next = new float[need];
            int shift = (int)Math.Round(dL * 0.25f);
            bool any = false;
            for (int b = 0; b < len; b++)
            {
                float h = s[b];
                if (h <= 0.15f) continue;
                int nb = b - shift;
                if ((uint)nb < (uint)need) { next[nb] = h; any = true; }
                else
                {
                    float dir = nb < 0 ? -1f : 1f;
                    EmitSnowClump((nb < 0 ? nl : nr) + dir * (2f + (float)rng.NextDouble() * 8f) * dpi,
                        nt - h * 0.4f, dir * (0.9f + (float)rng.NextDouble() * 1.6f) * dpi, (0.3f + (float)rng.NextDouble()) * dpi, h * 0.65f);
                }
            }
            lg.Snow = next; lg.HasSnow = any;
            return;
        }

        // 平移拖拽窗口：水平移动产生惯性滑移，越过窗角的雪直接滑出窗外；同时两边缘按速度自然崩落碎雪
        int move = Math.Abs(dL) + Math.Abs(dy);
        if (dL != 0)
        {
            lg.SlideAcc += -dL * 0.24f;
            int step = Native.Clamp((int)(lg.SlideAcc * 0.25f), -4, 4);
            if (step != 0)
            {
                lg.SlideAcc -= step * BinW;
                bool toLeft = step < 0;
                int sh = Math.Min(Math.Abs(step), len - 1), bStart = toLeft ? 0 : len - sh;
                float dir = toLeft ? -1f : 1f, edgeX = toLeft ? nl : nr, spdBoost = Math.Min(4.2f, Math.Abs(dL) * 0.14f);
                for (int b = bStart; b < bStart + sh; b++)
                    if (s[b] > 0.25f)
                        EmitSnowClump(edgeX + dir * Rnd(2f, 11f) * dpi, nt - s[b] * 0.4f, dir * (1.3f + spdBoost + Rnd(0f, 1.4f)) * dpi, Rnd(0.2f, 1.3f) * dpi, s[b] * 0.72f);
                if (toLeft) { Array.Copy(s, sh, s, 0, len - sh); Array.Clear(s, len - sh, sh); }
                else { Array.Copy(s, 0, s, sh, len - sh); Array.Clear(s, 0, sh); }
            }
        }

        if (move >= 2)
        {
            int edgeSpan = Native.Clamp(4 + (move >> 2), 4, Math.Min(14, len >> 1));
            float frac = Native.Clamp(move * 0.017f, 0.05f, 0.34f);
            // 水平拖动时仅从尾侧边缘掉落（确保雪块永不被前进中的窗口吞没）；纯垂直拖动时两侧边缘同步外抛掉落
            bool vertDom = Math.Abs(dy) > Math.Abs(dL);
            if (dL > 0 || vertDom) ShedEdgeBins(s, 0, edgeSpan, nl, nt, -1f, frac, move);
            if (dL < 0 || vertDom) ShedEdgeBins(s, len - 1 - edgeSpan, len - 1, nr, nt, 1f, frac, move);
        }

        bool leftAny = false;
        for (int b = 0; b < len; b++) if (s[b] > 0.15f) { leftAny = true; break; }
        lg.HasSnow = leftAny;
    }

    // 剥离窗口左/右边缘一定比例的积雪，化作掉落到窗口之外的真实雪块并柔化残留雪坡
    void ShedEdgeBins(float[] s, int b0, int b1, int edgeX, int topY, float dir, float frac, int move)
    {
        float d = dpi, accMass = 0f;
        int span = Math.Max(1, b1 - b0);
        for (int b = b0; b <= b1; b++)
        {
            float h = s[b];
            if (h <= 0.2f) continue;
            float w = dir < 0 ? 1f - (b - b0) / (float)(span + 1) : 1f - (b1 - b) / (float)(span + 1);
            float drop = h * frac * (0.45f + 0.75f * w);
            s[b] = h - drop < 0.12f ? 0f : h - drop;
            accMass += drop;
            if (accMass >= 1.15f * d)
            {
                EmitSnowClump(edgeX + dir * Rnd(3f, 12f) * d, topY - h * 0.35f,
                    dir * (1.3f + Math.Min(3.5f, move * 0.10f) + Rnd(0f, 1.5f)) * d, Rnd(0.25f, 1.35f) * d, Math.Min(3.2f * d, accMass * 0.85f));
                accMass = 0f;
            }
        }
        if (accMass >= 0.35f)
            EmitSnowClump(edgeX + dir * Rnd(3f, 10f) * d, topY - 2f * d, dir * Rnd(1.2f, 2.6f) * d, Rnd(0.3f, 1.3f) * d, accMass * 0.85f);
        // 轻度柔化残留边缘雪坡，避免生硬切口
        for (int b = Math.Max(1, b0); b <= Math.Min(s.Length - 2, b1); b++) s[b] = s[b - 1] * 0.2f + s[b] * 0.6f + s[b + 1] * 0.2f;
    }

    // 窗口积雪雪崩（扫雪/雪球砸中/关窗）：转化为真实下落雪块，最终落到底部形成积雪
    void TriggerLedgeAvalanche(WinLedge lg, int b0, int b1, int maxClumps)
    {
        int emitted = 0, end = Math.Min(lg.Snow.Length - 1, b1);
        for (int b = Math.Max(0, b0); b <= end && emitted < maxClumps; b += 2)
        {
            float h = lg.Snow[b];
            if (h < 0.6f) continue;
            EmitSnowClump(lg.L + b * BinW, lg.T - h * 0.5f,
                ((float)rng.NextDouble() - 0.5f) * 2.4f * dpi, (0.3f + (float)rng.NextDouble() * 1.5f) * dpi, Math.Min(3.0f * dpi, h * 0.6f));
            emitted++;
        }
    }

    // ========================================================================
    // 摸鱼玩法更新：Alt+左键雪球弹弓、礼盒、圣诞老人雪橇与活雪人 AI
    // ========================================================================
    void UpdatePlayFeatures(int tbTop, bool curInside, float lx, float ly, float mvx, float mvy, bool down, bool clicked, bool altDown, float dt)
    {
        float speed = (float)Math.Sqrt(mvx * mvx + mvy * mvy) / Math.Max(0.4f, dt);

        if (altDown && clicked && curInside) { aiming = true; aimX = aimCurX = lx; aimY = aimCurY = ly; }
        if (aiming)
        {
            aimCurX = lx; aimCurY = ly;
            if (!down)
            {
                aiming = false;
                float dx = aimX - aimCurX, dy = aimY - aimCurY, dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dist > 10f * dpi && snowballCount < snowballs.Length)
                {
                    float sc = Math.Min(dist, 190f * dpi) / dist * 0.145f;
                    snowballs[snowballCount++] = new Snowball { X = aimX, Y = aimY, Vx = dx * sc, Vy = dy * sc };
                    Pop(aimX, aimY, 5, 6, 1.8f, 0.35f);
                }
            }
        }

        if (simTime >= nextGiftTime && giftCount < 1) { SpawnGiftBox(); nextGiftTime = simTime + rng.Next(450, 820); }
        for (int i = giftCount - 1; i >= 0; i--)
        {
            gifts[i].X += gifts[i].Vx * dt; gifts[i].Phase += 0.08f * dt;
            gifts[i].Y += Native.FastSin(gifts[i].Phase) * 0.45f * dpi * dt;
            if (gifts[i].X < -60f * dpi || gifts[i].X > W + 60f * dpi) gifts[i] = gifts[--giftCount];
        }

        if (!sleighActive && simTime >= nextSleighTime) { SpawnSleigh(); nextSleighTime = simTime + rng.Next(1200, 1900); }
        if (sleighActive)
        {
            sleighX += sleighVx * dt; sleighPhase += 0.11f * dt;
            sleighY += Native.FastSin(sleighPhase) * 0.55f * dpi * dt;
            if ((((int)simTime) & 1) == 0) AddSpark(sleighX - Math.Sign(sleighVx) * 26f * dpi, sleighY + 4f * dpi, -sleighVx * 0.12f, 0.2f * dpi, 14f, 0, false);
            if (!sleighDropped && Math.Abs(sleighX - W * 0.5f) < 60f * dpi) { sleighDropped = true; SpawnGiftAt(sleighX, sleighY + 14f * dpi, sleighVx > 0f); }
            if (sleighX < -90f * dpi || sleighX > W + 90f * dpi) sleighActive = false;
        }

        // 飞行雪球物理及五类碰撞
        float giftR2 = (32f * dpi) * (32f * dpi), manR2 = (26f * dpi) * (26f * dpi);
        for (int i = snowballCount - 1; i >= 0; i--)
        {
            var sb = snowballs[i];
            sb.X += sb.Vx * dt; sb.Y += sb.Vy * dt; sb.Vy += 0.32f * dpi * dt;
            if ((((int)simTime + i) & 1) == 0) AddSpark(sb.X, sb.Y, -sb.Vx * 0.08f, -sb.Vy * 0.08f, 7f, 5, false);

            bool hit = false;
            if (sleighActive && Math.Abs(sb.X - sleighX) < 38f * dpi && Math.Abs(sb.Y - sleighY) < 22f * dpi)
            {
                SpawnBurst(sleighX, sleighY, 0, 42, 4.8f, 1.0f, true, false);
                Pop(sleighX - 42f * dpi, sleighY + 10f * dpi, 1, 24, 3.6f, 0.8f);
                Pop(sleighX + 42f * dpi, sleighY + 10f * dpi, 3, 24, 3.6f, 0.8f);
                if (giftDropCount < giftDrops.Length) giftDrops[giftDropCount++] = new GiftDrop { X = sleighX, Y = sleighY, Vy = -4f * dpi, ForceHat = 4 };
                app.PlayChime(1); sleighActive = false; hit = true;
            }
            if (!hit)
            {
                for (int gi = giftCount - 1; gi >= 0; gi--)
                {
                    float dx = sb.X - gifts[gi].X, dy = sb.Y - gifts[gi].Y;
                    if (dx * dx + dy * dy >= giftR2) continue;
                    SpawnBurst(gifts[gi].X, gifts[gi].Y, (byte)rng.Next(FwPalette.Length), 36, 4.2f, 0.9f, true, false);
                    if (giftDropCount < giftDrops.Length) giftDrops[giftDropCount++] = new GiftDrop { X = gifts[gi].X, Y = gifts[gi].Y, Vx = Rnd(-1.5f, 1.5f) * dpi, Vy = -3.5f * dpi };
                    gifts[gi] = gifts[--giftCount];
                    app.PlayChime(1);
                    if (++giftCombo >= 2) { giftCombo = 0; SpawnSleigh(); }
                    hit = true; break;
                }
            }
            if (!hit)
            {
                for (int li = 0; li < ledges.Count; li++)
                {
                    var lg = ledges[li];
                    if (sb.X < lg.VisL || sb.X > lg.VisR || Math.Abs(sb.Y - lg.T) >= 16f * dpi) continue;
                    int cBin = Native.Clamp((int)((sb.X - lg.L) * 0.25f), 0, lg.Snow.Length - 1);
                    int b0 = Math.Max(0, cBin - 10), b1 = Math.Min(lg.Snow.Length - 1, cBin + 10);
                    TriggerLedgeAvalanche(lg, b0, b1, 18);
                    for (int j = b0; j <= b1; j++) lg.Snow[j] *= 0.15f;
                    Pop(sb.X, lg.T, 5, 10, 2.2f, 0.45f); app.PlayChime(3); hit = true; break;
                }
            }
            if (!hit)
            {
                for (int mi = 0; mi < snowmanCount; mi++)
                {
                    float dx = sb.X - snowmen[mi].X, dy = sb.Y - (snowmen[mi].Y - 24f * dpi);
                    if (dx * dx + dy * dy >= manR2) continue;
                    snowmen[mi].DizzyTimer = 42f; snowmen[mi].Sleeping = false; snowmen[mi].IdleTimer = 0f;
                    snowmen[mi].Vy = -4.6f * dpi; snowmen[mi].Vx = Native.Clamp(sb.Vx * 0.25f, -4f * dpi, 4f * dpi);
                    Pop(snowmen[mi].X, snowmen[mi].Y - 26f * dpi, 5, 12, 2.5f, 0.5f); app.PlayChime(3); hit = true; break;
                }
            }
            if (!hit && sb.Y >= tbTop - 2f * dpi) { Pop(sb.X, tbTop - 2f * dpi, 5, 8, 2.0f, 0.4f); AddBottomSnow(sb.X, 3.2f * dpi); hit = true; }
            if (!hit && (sb.X < 6f * dpi || sb.X > W - 6f * dpi || sb.Y < 6f * dpi))
            {
                ShatterFrostAt(Native.Clamp(sb.X, 4f, W - 4f), Native.Clamp(sb.Y, 4f, H - 4f));
                hit = true;
            }
            if (hit || sb.X < -40f * dpi || sb.X > W + 40f * dpi || sb.Y > H + 40f * dpi) snowballs[i] = snowballs[--snowballCount];
            else snowballs[i] = sb;
        }

        // 换装金色光球飞向最近雪人
        for (int i = giftDropCount - 1; i >= 0; i--)
        {
            var gd = giftDrops[i];
            if (snowmanCount == 0) SpawnSnowmanAt(gd.X, tbTop, 1, true);
            int best = 0; float bestD = float.MaxValue;
            for (int m = 0; m < snowmanCount; m++) { float d = Math.Abs(snowmen[m].X - gd.X); if (d < bestD) { bestD = d; best = m; } }
            float dx = snowmen[best].X - gd.X, dy = (snowmen[best].Y - 28f * dpi) - gd.Y;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            if (dist < 22f * dpi)
            {
                snowmen[best].HatIdx = gd.ForceHat > 0 ? (byte)(gd.ForceHat - 1) : (byte)((snowmen[best].HatIdx + 1) % 5);
                snowmen[best].CelebrateTimer = 36f; snowmen[best].Sleeping = false; snowmen[best].IdleTimer = 0f; snowmen[best].Vy = -5.2f * dpi;
                Pop(snowmen[best].X, snowmen[best].Y - 30f * dpi, 0, 22, 3.2f, 0.7f); app.PlayChime(2);
                giftDrops[i] = giftDrops[--giftDropCount]; continue;
            }
            gd.Vx = (gd.Vx + (dx / Math.Max(1f, dist)) * 1.15f * dpi * dt) * 0.90f;
            gd.Vy = (gd.Vy + (dy / Math.Max(1f, dist)) * 1.15f * dpi * dt) * 0.90f;
            gd.X += gd.Vx * dt; gd.Y += gd.Vy * dt;
            AddSpark(gd.X, gd.Y, Rnd(-0.5f, 0.5f) * dpi, -0.5f * dpi, 10f, 0, false);
            giftDrops[i] = gd;
        }

        // 活雪人 AI（指针直接修改零越界检查 + 精简 IL）
        float petR2 = (34f * dpi) * (34f * dpi), playR2 = (200f * dpi) * (200f * dpi);
        fixed (Snowman* pMen = snowmen)
        for (int i = 0; i < snowmanCount; i++)
        {
            Snowman* m = pMen + i;
            if (m->DizzyTimer > 0f) m->DizzyTimer = Math.Max(0f, m->DizzyTimer - dt);
            if (m->CelebrateTimer > 0f) m->CelebrateTimer = Math.Max(0f, m->CelebrateTimer - dt);

            float groundY = tbTop;
            WinLedge curLedge = null;
            if (m->WinHwnd != IntPtr.Zero)
            {
                for (int li = 0; li < ledges.Count; li++)
                    if (ledges[li].Hwnd == m->WinHwnd && m->X >= ledges[li].VisL + 14f * dpi && m->X <= ledges[li].VisR - 14f * dpi) { curLedge = ledges[li]; break; }
                if (curLedge != null) groundY = curLedge.T; else m->WinHwnd = IntPtr.Zero;
            }

            float mdx = lx - m->X, mdy = ly - (m->Y - 26f * dpi), md2 = mdx * mdx + mdy * mdy;
            if (curInside && speed > 1.2f && speed < 22f && md2 < petR2 && m->DizzyTimer <= 0f)
            {
                m->PetAcc += dt; m->Sleeping = false; m->IdleTimer = 0f;
                if (m->PetAcc > 10f)
                {
                    m->PetAcc = 0f; m->CelebrateTimer = 22f; m->Vy = -3.8f * dpi;
                    Pop(m->X, m->Y - 38f * dpi, 4, 10, 2.0f, 0.55f); app.PlayChime(2);
                }
            }
            else if (m->PetAcc > 0f) m->PetAcc = Math.Max(0f, m->PetAcc - 0.5f * dt);

            bool mousePlay = curInside && speed > 2.2f && md2 < playR2;
            if (mousePlay && m->DizzyTimer <= 0f)
            {
                m->Sleeping = false; m->IdleTimer = 0f;
                m->TargetX = Native.Clamp(lx, 32f * dpi, W - 32f * dpi);
                if (Math.Abs(m->Y - groundY) < 2f && Math.Abs(mdx) < 55f * dpi && rng.Next(24) == 0) m->Vy = -3.8f * dpi;
            }
            else if (m->DizzyTimer <= 0f && m->CelebrateTimer <= 0f)
            {
                m->IdleTimer += dt;
                if (m->IdleTimer > 260f) m->Sleeping = true;
                else if (Math.Abs(m->TargetX - m->X) < 10f * dpi && rng.Next(75) == 0)
                {
                    m->TargetX = curLedge != null
                        ? curLedge.VisL + 24f * dpi + Rnd() * Math.Max(10f, (curLedge.VisR - curLedge.VisL) - 48f * dpi)
                        : 48f * dpi + Rnd() * Math.Max(40f, W - 96f * dpi);
                    if (ledges.Count > 0 && rng.Next(4) == 0)
                        for (int li = 0; li < ledges.Count; li++)
                        {
                            var lg = ledges[li];
                            if (lg.Hwnd != m->WinHwnd && m->Y - lg.T > 20f * dpi && m->Y - lg.T < 260f * dpi && m->X >= lg.VisL + 20f * dpi && m->X <= lg.VisR - 20f * dpi)
                            { m->WinHwnd = lg.Hwnd; m->Vy = -6.2f * dpi; break; }
                        }
                }
            }

            if (!m->Sleeping && m->DizzyTimer <= 0f)
            {
                float diff = m->TargetX - m->X;
                if (Math.Abs(diff) > 6f * dpi) { m->Vx += (Math.Sign(diff) * (mousePlay ? 2.6f : 1.15f) * dpi - m->Vx) * 0.18f * dt; m->HopPhase += (mousePlay ? 0.36f : 0.20f) * dt; }
                else { m->Vx *= 0.8f; m->HopPhase *= 0.85f; }
            }
            else m->Vx *= damp85;

            m->X = Native.Clamp(m->X + m->Vx * dt, 26f * dpi, W - 26f * dpi);
            m->Vy += 0.34f * dpi * dt; m->Y += m->Vy * dt;
            if (m->Y >= groundY) { m->Y = groundY; m->Vy = (m->CelebrateTimer > 0f) ? -3.4f * dpi : 0f; }
        }
    }

    // 极速光栅化所有可见窗口顶边积雪（空桶 4px 跳步 + 透明目标直写跳过混合）
    void RenderAllWinSnow()
    {
        if (ledges.Count == 0) return;
        uint* dst = (uint*)dibBits;
        int maxH = (int)Math.Ceiling(12f * dpi);
        float invFade = 1f / (2.0f * dpi);

        for (int li = 0; li < ledges.Count; li++)
        {
            var lg = ledges[li];
            if (!lg.HasSnow) continue;
            int x0 = Math.Max(0, lg.VisL), x1 = Math.Min(W, lg.VisR);
            if (x1 <= x0) continue;
            RecordClear(x0, lg.T - maxH - 2, x1 - x0, maxH + 4);

            int maxIdx = lg.Snow.Length - 2, ey = Math.Min(H, lg.T + 2);
            for (int x = x0; x < x1; x++)
            {
                float fx = (x - lg.L) * 0.25f;
                int bi = Native.Clamp((int)fx, 0, maxIdx);
                float h0 = lg.Snow[bi], h1 = lg.Snow[bi + 1];
                if (h0 <= 0.2f && h1 <= 0.2f) continue;
                float h = h0 + (h1 - h0) * (fx - bi);
                if (h <= 0.2f) continue;
                float fade = h * invFade; if (fade > 1f) fade = 1f;
                float yTop = Math.Max(0f, lg.T - h);
                int iy = (int)yTop;
                if ((uint)iy < (uint)H)
                {
                    uint a = (uint)(220 * (1f - (yTop - iy)) * fade);
                    if (a > 4) { uint px = (a << 24) | (a << 16) | (a << 8) | a; uint d = dst[iy * W + x]; dst[iy * W + x] = d == 0 ? px : BlendOver(px, d); }
                }
                float invSpan = 1f / Math.Max(1f, ey - yTop);
                for (int y = Math.Max(0, iy + 1); y < ey; y++)
                {
                    float t = (y - yTop) * invSpan;
                    uint a = (uint)((228 - 28 * t) * fade);
                    uint px = (a << 24) | ((uint)((255 - 38 * t) * a / 255f) << 16) | ((uint)((255 - 18 * t) * a / 255f) << 8) | (uint)((255 - 4 * t) * a / 255f);
                    uint d = dst[y * W + x];
                    dst[y * W + x] = d == 0 ? px : BlendOver(px, d);
                }
            }
        }
    }

    void RenderPlayFeatures()
    {
        if (!app.PlayMode) return;
        RenderAllWinSnow();
        for (int i = 0; i < clumpCount; i++)
        {
            var sp = flakeSprites[clumps[i].SpriteIdx];
            Blit(sp, (int)clumps[i].X - sp.Half, (int)clumps[i].Y - sp.Half, 255, true);
        }
        if (sleighActive) { var sp = sleighSprites[sleighVx >= 0f ? 0 : 1]; Blit(sp, (int)sleighX - sp.Half, (int)sleighY - (sp.H >> 1), 255, true); }
        for (int i = 0; i < giftCount; i++) { var sp = giftSprites[gifts[i].Style]; Blit(sp, (int)gifts[i].X - sp.Half, (int)gifts[i].Y - (sp.H >> 1), 255, true); }
        for (int i = 0; i < giftDropCount; i++) { var sp = starSprites[2]; Blit(sp, (int)giftDrops[i].X - sp.Half, (int)giftDrops[i].Y - sp.Half, 255, true); }
        for (int i = 0; i < snowmanCount; i++)
        {
            var m = snowmen[i]; var sp = snowmanSprites[m.HatIdx];
            float bob = m.Sleeping ? Native.FastSin(simTime * 0.08f) * 1.2f * dpi : Math.Abs(Native.FastSin(m.HopPhase)) * 5.2f * dpi;
            float wob = m.DizzyTimer > 0f ? Native.FastSin(m.DizzyTimer * 0.8f) * 4.5f * dpi : 0f;
            Blit(sp, (int)(m.X + wob) - sp.Half, (int)(m.Y - bob) - sp.H + (int)(2f * dpi), 255, true);
            if (m.DizzyTimer > 0f)
            {
                float ang = simTime * 0.35f;
                for (int k = 0; k < 2; k++)
                {
                    float a2 = ang + k * 3.14159f;
                    Blit(starSprites[0], (int)(m.X + Native.FastCos(a2) * 14f * dpi) - starSprites[0].Half, (int)(m.Y - sp.H + Native.FastSin(a2) * 4f * dpi) - starSprites[0].Half, 230, true);
                }
            }
        }
        if (rollCharge > 0.08f) Blit(snowballSprite, (int)rollX - snowballSprite.Half, (int)rollY - snowballSprite.Half, (uint)Native.Clamp((int)(120 + rollCharge * 135), 0, 255), true);
        if (aiming)
        {
            float dx = aimX - aimCurX, dy = aimY - aimCurY, dist = (float)Math.Sqrt(dx * dx + dy * dy);
            DrawTrail(aimCurX, aimCurY, aimX, aimY, FwPalette[3], 175);
            Blit(snowballSprite, (int)aimX - snowballSprite.Half, (int)aimY - snowballSprite.Half, 255, true);
            if (dist > 10f * dpi)
            {
                float sc = Math.Min(dist, 190f * dpi) / dist * 0.145f, vx = dx * sc, vy = dy * sc;
                for (int k = 1; k <= 12; k++)
                {
                    float t = k * 3.0f; var dot = sparkSprites[(k & 1) == 0 ? 0 : 3];
                    Blit(dot, (int)(aimX + vx * t) - dot.Half, (int)(aimY + vy * t + 0.16f * dpi * t * t) - dot.Half, (uint)(235 - k * 14), true);
                }
            }
        }
        for (int i = 0; i < snowballCount; i++) Blit(snowballSprite, (int)snowballs[i].X - snowballSprite.Half, (int)snowballs[i].Y - snowballSprite.Half, 255, true);
    }

    void UpdateFireworks(int tbTop, float dt)
    {
        if (showWavesLeft > 0 && simTime >= showNextTime) { showWavesLeft--; LaunchSalvo(showWavesLeft == 0 ? 5 : 3, tbTop - 6f * dpi, true); showNextTime = simTime + 11f; }
        else if (simTime >= nextFwTime && rocketCount < 4) { LaunchSalvo(rng.Next(2) == 0 ? 2 : 1, tbTop - 6f * dpi, false); nextFwTime = simTime + rng.Next(130, 260); }
        for (int i = rocketCount - 1; i >= 0; i--)
        {
            rockets[i].X += rockets[i].Vx * dt; rockets[i].Y += rockets[i].Vy * dt; rockets[i].Vy += 0.16f * dpi * dt;
            if (rockets[i].Y <= rockets[i].TargetY || rockets[i].Vy >= -0.8f * dpi)
            {
                var r = rockets[i];
                SpawnBurst(r.X, r.Y, r.ColIdx, r.Style == 2 ? 42 : (r.Style == 1 ? 34 : 26), r.Style == 2 ? 4.8f : 3.9f, 1.0f, r.Style >= 1, true);
                rockets[i] = rockets[--rocketCount];
            }
        }
    }

    void UpdateSparks(float dt)
    {
        float drag = drag955, grav = 0.085f * dpi * dt;
        fixed (Spark* p = sparks)
        for (int i = sparkCount - 1; i >= 0; i--)
        {
            Spark* s = p + i;
            s->X += s->Vx * dt; s->Y += s->Vy * dt;
            s->Vx *= drag; s->Vy = s->Vy * drag + grav;
            if ((s->Life -= dt) <= 0f) p[i] = p[--sparkCount];
        }
    }

    void RefreshSnowCache()
    {
        snowDirty = false;
        Array.Clear(snowPix, 0, snowPix.Length);
        hasSnow = false; snowMinY = snowStripH;
        for (int i = 0; i < snow.Length; i++) if (snow[i] > 0.35f) { hasSnow = true; break; }
        if (!hasSnow) return;

        float baseY = snowStripH - 1f, invFade = 1f / (2.4f * dpi);
        int maxIdx = snow.Length - 2;
        for (int x = 0; x < W; x++)
        {
            float fx = x * 0.25f;
            int bi = (int)fx; if (bi > maxIdx) bi = maxIdx;
            float h = snow[bi] + (snow[bi + 1] - snow[bi]) * (fx - bi);
            if (h <= 0.12f) continue;

            float fade = h * invFade; if (fade > 1f) fade = 1f;
            float yTop = Math.Max(0f, baseY - h);
            int iy = (int)yTop;
            if (iy < snowMinY) snowMinY = Math.Max(0, iy);
            float cov = (1f - (yTop - iy)) * fade;
            if ((uint)iy < (uint)snowStripH && cov > 0.02f) { uint a = (uint)(220 * cov); snowPix[iy * W + x] = (a << 24) | (a << 16) | (a << 8) | a; }
            float invSpan = 1f / Math.Max(1f, snowStripH - yTop);
            for (int y = Math.Max(0, iy + 1); y < snowStripH; y++)
            {
                float t = (y - yTop) * invSpan;
                uint a = (uint)((225 - 30 * t) * fade);
                snowPix[y * W + x] = (a << 24) | ((uint)((255 - 42 * t) * a / 255f) << 16) | ((uint)((255 - 22 * t) * a / 255f) << 8) | (uint)((255 - 5 * t) * a / 255f);
            }
        }
    }

    // ========================================================================
    // SWAR 高速混合、零 P/Invoke 小框擦除与图层合成输出
    // ========================================================================
    static uint BlendOver(uint src, uint dst)
    {
        uint sa = src >> 24;
        if (sa == 255 || dst == 0) return src;
        uint inv = 255u - sa;
        return src + ((((dst & 0x00FF00FFu) * inv + 0x00800080u) >> 8) & 0x00FF00FFu)
                   + ((((dst >> 8) & 0x00FF00FFu) * inv + 0x00800080u) & 0xFF00FF00u);
    }

    static uint ScalePremul(uint px, uint alpha255)
    {
        return ((((px & 0x00FF00FFu) * alpha255 + 0x00800080u) >> 8) & 0x00FF00FFu)
             | ((((px >> 8) & 0x00FF00FFu) * alpha255 + 0x00800080u) & 0xFF00FF00u);
    }

    void RecordClear(int x, int y, int w, int h)
    {
        if (clearCount >= clearBoxes.Length) { fullClearNeeded = true; return; }
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(W, x + w), y1 = Math.Min(H, y + h);
        if (x1 > x0 && y1 > y0) clearBoxes[clearCount++] = new ClearBox { X = x0, Y = y0, W = x1 - x0, H = y1 - y0 };
    }

    void Blit(Sprite sp, int dstX, int dstY, uint alpha255, bool trackClear)
    {
        int x0 = dstX < 0 ? -dstX : 0, y0 = dstY < 0 ? -dstY : 0;
        int x1 = Math.Min(sp.W, W - dstX), y1 = Math.Min(sp.H, H - dstY);
        if (x1 <= x0 || y1 <= y0) return;
        if (trackClear) RecordClear(dstX + x0, dstY + y0, x1 - x0, y1 - y0);

        uint* dstBase = (uint*)dibBits;
        bool full = alpha255 >= 250;
        fixed (uint* srcBase = sp.Pix)
        {
            for (int sy = y0; sy < y1; sy++)
            {
                uint* sRow = srcBase + sy * sp.W, dRow = dstBase + (dstY + sy) * W + dstX;
                for (int sx = x0; sx < x1; sx++)
                {
                    uint s = sRow[sx];
                    if (s == 0) continue;
                    if (!full) s = ScalePremul(s, alpha255);
                    uint d = dRow[sx];
                    dRow[sx] = d == 0 ? s : BlendOver(s, d);
                }
            }
        }
    }

    void DrawTrail(float x0, float y0, float x1, float y1, uint rgb, int alpha)
    {
        int steps = Native.Clamp((int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)), 2, 24);
        int minX = (int)Math.Min(x0, x1) - 1, minY = (int)Math.Min(y0, y1) - 1;
        RecordClear(minX, minY, (int)Math.Max(x0, x1) + 2 - minX, (int)Math.Max(y0, y1) + 2 - minY);

        uint* dst = (uint*)dibBits;
        uint cr = (rgb >> 16) & 255u, cg = (rgb >> 8) & 255u, cb = rgb & 255u;
        for (int k = 0; k <= steps; k++)
        {
            float u = k / (float)steps;
            int px = (int)(x0 + (x1 - x0) * u), py = (int)(y0 + (y1 - y0) * u);
            if ((uint)px >= (uint)W || (uint)py >= (uint)H) continue;
            uint a = (uint)(alpha * u);
            if (a < 8) continue;
            uint pm = (a << 24) | ((cr * a / 255u) << 16) | ((cg * a / 255u) << 8) | (cb * a / 255u);
            dst[py * W + px] = BlendOver(pm, dst[py * W + px]);
        }
    }

    // 极速冰霜脏框回填：完全位于单条霜带内时跳过冗余清零，小框走零 P/Invoke 内联拷贝
    void RestoreFrostBoxFast(ClearBox b)
    {
        uint* dst = (uint*)dibBits;
        int bx1 = b.X + b.W, by1 = b.Y + b.H;
        bool insideOne = by1 <= fTopH || b.Y >= fBotY0 || (b.Y >= fTopH && by1 <= fBotY0 && (bx1 <= fSideW || b.X >= W - fSideW));
        if (!insideOne)
        {
            if (b.W <= 32)
            {
                for (int y = b.Y; y < by1; y++) { uint* p = dst + y * W + b.X; for (int x = 0; x < b.W; x++) p[x] = 0u; }
            }
            else
            {
                UIntPtr rb = (UIntPtr)(b.W * 4);
                for (int y = b.Y; y < by1; y++) Native.ZeroMemory((IntPtr)(dst + y * W + b.X), rb);
            }
        }
        for (int bi = 0; bi < 4; bi++)
        {
            var fb = frostBands[bi];
            int ix0 = Math.Max(b.X, fb.X), ix1 = Math.Min(bx1, fb.X + fb.W);
            int iy0 = Math.Max(b.Y, fb.Y), iy1 = Math.Min(by1, fb.Y + fb.H);
            int cw = ix1 - ix0;
            if (cw <= 0 || iy1 <= iy0) continue;
            fixed (uint* pPix = fb.Pix)
            {
                if (cw <= 32)
                {
                    for (int y = iy0; y < iy1; y++)
                    {
                        uint* d = dst + y * W + ix0, s = pPix + (y - fb.Y) * fb.W + (ix0 - fb.X);
                        for (int x = 0; x < cw; x++) d[x] = s[x];
                    }
                }
                else
                {
                    UIntPtr cb = (UIntPtr)(cw * 4);
                    for (int y = iy0; y < iy1; y++) Native.CopyMemory((IntPtr)(dst + y * W + ix0), (IntPtr)(pPix + (y - fb.Y) * fb.W + (ix0 - fb.X)), cb);
                }
            }
        }
    }

    void ErasePreviousFrame()
    {
        bool frostOn = app.ShowFrost && frostLevel > 0;
        bool frostFull = frostOn && frostLevel >= 255 && thawedCells == 0;
        if (fullClearNeeded) { Native.ZeroMemory(dibBits, dibByteCount); fullClearNeeded = false; frostBandDirty = true; }
        else
        {
            uint* dst = (uint*)dibBits;
            for (int i = 0; i < clearCount; i++)
            {
                var b = clearBoxes[i];
                if (frostOn && BoxTouchesFrost(b.X, b.Y, b.W, b.H))
                {
                    if (frostFull) RestoreFrostBoxFast(b);
                    else for (int y = b.Y, ey = b.Y + b.H; y < ey; y++) for (int x = b.X, ex = b.X + b.W, row = y * W; x < ex; x++) dst[row + x] = GetFrostPixel(x, y);
                }
                else if (b.W <= 32)
                {
                    // 小粒子框直接走内联寄存器清零，避免每帧上千次 P/Invoke 切换开销
                    for (int y = b.Y, ey = b.Y + b.H; y < ey; y++) { uint* p = dst + y * W + b.X; for (int x = 0; x < b.W; x++) p[x] = 0u; }
                }
                else
                {
                    UIntPtr rb = (UIntPtr)(b.W * 4);
                    for (int y = b.Y, ey = b.Y + b.H; y < ey; y++) Native.ZeroMemory((IntPtr)(dst + y * W + b.X), rb);
                }
            }
            if (prevBotY1 > prevBotY0)
            {
                if (frostOn && prevBotY1 > fBotY0)
                {
                    if (prevBotY0 < fBotY0) Native.ZeroMemory((IntPtr)(dst + prevBotY0 * W), (UIntPtr)((fBotY0 - prevBotY0) * W * 4));
                    CopyFrostRows(frostBands[3], Math.Max(fBotY0, prevBotY0), Math.Min(H, prevBotY1));
                }
                else Native.ZeroMemory((IntPtr)(dst + prevBotY0 * W), (UIntPtr)((prevBotY1 - prevBotY0) * W * 4));
            }
        }
        clearCount = prevBotY0 = prevBotY1 = 0;
        if (frostBandDirty)
        {
            frostBandDirty = false;
            if (frostOn) for (int bi = 0; bi < 4; bi++) CopyFrostRows(frostBands[bi], frostBands[bi].Y, frostBands[bi].Y + frostBands[bi].H);
        }
    }

    void Render(int tbTop, bool curInside, float lx, float ly)
    {
        ErasePreviousFrame();
        int twBit = ((int)simTime) & 1;
        for (int i = 0; i < rocketCount; i++)
        {
            var r = rockets[i];
            DrawTrail(r.X - r.Vx * 2.5f, r.Y - r.Vy * 2.5f, r.X, r.Y, FwPalette[0], 175);
            Blit(sparkSprites[5], (int)r.X - sparkSprites[5].Half, (int)r.Y - sparkSprites[5].Half, 255, true);
        }
        for (int i = 0; i < sparkCount; i++)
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
            var sp = flakeSprites[flakes[i].SpriteIdx];
            Blit(sp, (int)flakes[i].X - sp.Half, (int)flakes[i].Y - sp.Half, 255, true);
        }

        int botY0 = H, botY1 = 0;
        if (maxSnow > 0f)
        {
            if (snowDirty) RefreshSnowCache();
            if (hasSnow)
            {
                int sy = tbTop - (snowStripH - (int)(3f * dpi));
                BlitSnowStrip(sy);
                botY0 = Math.Min(botY0, sy + snowMinY); botY1 = Math.Max(botY1, sy + snowStripH);
            }
        }
        if (app.ShowDecor)
        {
            int stripY = tbTop - decorTop;
            DrawChristmasDecor(tbTop, stripY, curInside, lx, ly);
            botY0 = Math.Min(botY0, stripY - 6); botY1 = Math.Max(botY1, stripY + decorH + 8);
        }
        if (botY1 > botY0) { prevBotY0 = Math.Max(0, botY0); prevBotY1 = Math.Min(H, botY1); }

        RenderPlayFeatures();
        PushLayeredBitmap();
    }

    void BlitSnowStrip(int dstY)
    {
        int y0 = Math.Max(snowMinY, dstY < 0 ? -dstY : 0), y1 = Math.Min(snowStripH, H - dstY);
        if (y1 <= y0) return;
        uint* dstBase = (uint*)dibBits;
        fixed (uint* srcBase = snowPix)
        {
            for (int sy = y0; sy < y1; sy++)
            {
                uint* sRow = srcBase + sy * W, dRow = dstBase + (dstY + sy) * W;
                for (int x = 0; x < W; x++) { uint s = sRow[x]; if (s != 0) { uint d = dRow[x]; dRow[x] = d == 0 ? s : BlendOver(s, d); } }
            }
        }
    }

    void DrawChristmasDecor(int tbTop, int stripY, bool curInside, float lx, float ly)
    {
        float span = 128f * dpi, peakY = tbTop - 7f * dpi, dipY = tbTop - 1.5f * dpi, t = simTime * 0.09f;
        bool nearBar = curInside && Math.Abs(ly - tbTop) < 95f * dpi;
        int baseOff = stripY * W, maxPix = W * H;

        uint* dst = (uint*)dibBits;
        fixed (int* pOff = decorOff)
        fixed (uint* pVal = decorVal)
        {
            if (!nearBar)
            {
                // 常规无分支极速路径（95% 帧无需判断鼠标避让与取模）
                for (int i = 0, n = decorOff.Length; i < n; i++)
                {
                    int dIdx = baseOff + pOff[i];
                    if ((uint)dIdx < (uint)maxPix) { uint s = pVal[i], d = dst[dIdx]; dst[dIdx] = d == 0 ? s : BlendOver(s, d); }
                }
            }
            else
            {
                int fadeL = Math.Max(0, (int)(lx - 95f * dpi)), fadeR = Math.Min(W, (int)(lx + 95f * dpi));
                for (int i = 0, n = decorOff.Length; i < n; i++)
                {
                    int off = pOff[i], dIdx = baseOff + off;
                    if ((uint)dIdx >= (uint)maxPix) continue;
                    uint s = pVal[i];
                    int x = off % W;
                    if (x >= fadeL && x < fadeR) s = ScalePremul(s, 72);
                    uint d = dst[dIdx]; dst[dIdx] = d == 0 ? s : BlendOver(s, d);
                }
            }
        }

        int idx = 0;
        float sag = dipY - peakY + 1.5f * dpi;
        for (float x0 = 0; x0 < W; x0 += span, idx++)
        {
            float x1 = Math.Min(W, x0 + span), mid = (x0 + x1) * 0.5f;
            bool segNear = nearBar && Math.Abs(lx - mid) < 95f * dpi;
            uint bAlpha = segNear ? 120u : 255u;
            for (int b = 1; b <= 4; b++)
            {
                float glow = 0.5f + 0.5f * Native.FastSin(t + idx * 1.7f + b * 1.3f);
                var bsp = bulbSprites[(idx * 4 + b) & 3, segNear ? 2 : (glow < 0.35f ? 0 : (glow < 0.75f ? 1 : 2))];
                Blit(bsp, (int)(x0 + (x1 - x0) * b * 0.2f) - bsp.Half, (int)(peakY + BulbSin[b - 1] * sag + 1f * dpi) - bsp.Half, bAlpha, false);
            }
            if ((idx & 3) == 1 && x0 > 20 * dpi && x0 < W - 20 * dpi)
            {
                float tw = 0.5f + 0.5f * Native.FastSin((t + idx) * 1.4f);
                var ssp = starSprites[tw < 0.35f ? 0 : (tw < 0.72f ? 1 : 2)];
                Blit(ssp, (int)x0 - ssp.Half, (int)(peakY - 4.5f * dpi) - ssp.Half, bAlpha, false);
            }
        }
    }

    void PushLayeredBitmap()
    {
        var size = new Size(W, H); var src = Point.Empty; var dst = new Point(Left, Top);
        var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
    }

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
// 轻柔八音盒背景音乐引擎：单块压缩曲谱 + 零锁交互音效 + 22050Hz 立体声混响
// ============================================================================
unsafe class MusicBox : IDisposable
{
    const int SampleRate = 22050, BufFrames = 4096, BufCount = 3, LutSize = Native.LutSize, LutMask = Native.LutMask;
    const uint CALLBACK_EVENT = 0x00050000u, WHDR_DONE = 0x00000001u;

    struct Voice { public byte IsMelody; public float Phase, PhaseInc, Env, Att, AttInc, DecayMul, H2Env, H2Mul, H3Env, H3Mul, AmpL, AmpR; }
    struct NoteEv { public int Step; public byte Midi, Vel, Melody; }
    struct Song { public float EighthSec; public int EndStep; public NoteEv[] Events; }

    // 4 首经典圣诞曲目合并为单一静态字节块（消除 13 个编译器静态数组元数据结构体）
    static readonly byte[] Blob = {
        // [0..7] snA(8)   [8..25] snB(18)   [26..37] snC(12)   [38..65] snD(28)
        0,67, 3,69, 4,67, 6,64,
        0,69, 4,69, 6,72, 9,71, 10,69, 12,67, 15,69, 16,67, 18,64,
        0,74, 4,74, 6,71, 12,72, 16,72, 18,67,
        0,74, 4,74, 6,77, 9,74, 10,71, 12,72, 18,76, 24,72, 26,67, 28,64, 30,67, 33,65, 34,62, 36,60,
        // [66..88] snBars(23)   [89..109] snPal(21)
        0,0,0,0, 1,2,0,0, 3,3,0,0, 3,3,0,0, 1,1,0,4, 5,1,6,
        55,60,64, 55,59,62, 55,59,65, 53,57,60, 55,60,67, 52,55,60, 48,55,64,
        // [110..149] jbMain(40)   [150..161] jbB(12)   [162..171] jbC(10)
        0,71, 2,71, 4,71, 8,71, 10,71, 12,71, 16,71, 18,74, 20,67, 23,69, 24,71, 32,72, 34,72, 36,72, 39,72, 40,72, 42,71, 44,71, 46,71, 47,71,
        0,71, 2,69, 4,69, 6,71, 8,69, 12,74,
        0,74, 2,74, 4,72, 6,69, 8,67,
        // [172..187] jbBars(16)   [188..211] jbPal(24)
        0,0,0,0, 1,0,2,3, 0,0,0,0, 1,0,4,5,
        55,62,59,62, 60,67,64,67, 57,64,61,64, 54,62,57,62, 54,62,57,60, 55,59,62,67,
        // [212..315] wmA(104)
        0,62, 2,67, 4,67, 5,69, 6,67, 7,66, 8,64, 10,64, 12,64, 14,69, 16,69, 17,71, 18,69, 19,67, 20,66, 22,62, 24,62,
        26,71, 28,71, 29,72, 30,71, 31,69, 32,67, 34,64, 36,62, 37,62, 38,64, 40,69, 42,66, 44,67, 48,62,
        50,67, 52,67, 54,67, 56,66, 60,66, 62,67, 64,66, 66,64, 68,62, 72,69, 74,71, 76,69, 78,67, 80,74, 82,62, 84,62, 85,62, 86,64, 88,69, 90,66, 92,67,
        // [316..331] wmBars(16)   [332..352] wmPal(21)
        0,1,2,3, 4,5,6,0, 0,3,5,3, 0,0,6,0,
        55,59,62, 52,55,60, 57,61,64, 54,57,62, 54,59,63, 52,55,59, 55,60,62,
        // [353..378] otA(26)   [379..384] otLead(6)   [385..416] otB(32)
        0,65, 3,65, 4,65, 6,67, 8,69, 11,69, 12,69, 16,67, 17,69, 18,70, 20,64, 22,67, 24,65,
        0,60, 30,60, 60,72,
        0,72, 1,69, 2,74, 4,72, 6,72, 7,70, 8,70, 10,70, 12,70, 13,67, 14,72, 16,70, 18,70, 19,69, 20,69, 22,60,
        // [417..435] otBars(19)   [436..450] otPal(15)
        0,1,0,2,0, 0,1,0,2,0, 0,3,4,0, 0,1,0,2,0,
        53,57,60, 55,57,60, 55,58,60, 53,58,62, 52,55,60
    };
    static readonly Song[] Songs = BuildSongs();

    readonly Voice[] voices = new Voice[16];
    readonly float[] revL = new float[1753], revR = new float[2381];
    readonly AutoResetEvent bufEvent = new AutoResetEvent(false), wakeEvent = new AutoResetEvent(false);
    readonly IntPtr[] hdrPtrs = new IntPtr[BufCount], pcmPtrs = new IntPtr[BufCount];
    readonly int hdrSize = Marshal.SizeOf(typeof(Native.WAVEHDR));

    Thread worker;
    IntPtr hWaveOut;
    volatile bool enabled = true, suppressed, singleLoop, disposed;
    volatile float volume = 0.22f;
    volatile int pendingChime;
    int pendingSong = -1, chimeStep, chimeDelay, songIdx, evIdx, activeVoices, revPosL, revPosR;
    long songSample;
    float curGain, revLpL, revLpR;

    public int CurrentSongIndex { get { return songIdx; } }
    public bool SingleLoop { get { return singleLoop; } set { singleLoop = value; } }
    public void PlayChime(int kind) { pendingChime = kind; }

    static void AddPhrase(List<NoteEv> list, int stepOff, int blobOff, int len, int beatMod)
    {
        for (int i = 0; i < len; i += 2)
        {
            int step = stepOff + Blob[blobOff + i];
            byte midi = Blob[blobOff + i + 1];
            int vel = (step % beatMod == 0 ? 82 : ((step & 1) == 0 ? 77 : 71)) + (midi >= 74 ? 4 : 0);
            list.Add(new NoteEv { Step = step, Midi = midi, Vel = (byte)Native.Clamp(vel, 68, 86), Melody = 1 });
        }
    }

    static void AddChords(List<NoteEv> list, int startStep, int barOff, int barLen, int palOff, int notesPerBar)
    {
        int barSteps = notesPerBar * 2;
        for (int b = 0; b < barLen; b++)
        {
            int pBase = palOff + Blob[barOff + b] * notesPerBar;
            for (int n = 0; n < notesPerBar; n++)
            {
                byte vel = (byte)(n == 0 ? (notesPerBar == 3 ? 34 : 33) : (n == 2 ? (notesPerBar == 3 ? 25 : 26) : (notesPerBar == 3 ? 23 : 22)));
                list.Add(new NoteEv { Step = startStep + b * barSteps + n * 2, Midi = Blob[pBase + n], Vel = vel });
            }
        }
    }

    static int CmpEv(NoteEv a, NoteEv b) { return a.Step.CompareTo(b.Step); }

    static Song PackSong(float eighthSec, int endStep, List<NoteEv> list)
    {
        list.Sort(CmpEv);
        return new Song { EighthSec = eighthSec, EndStep = endStep, Events = list.ToArray() };
    }

    static Song[] BuildSongs()
    {
        var s1 = new List<NoteEv>(150);
        AddPhrase(s1, 0, 0, 8, 6); AddPhrase(s1, 12, 0, 8, 6); AddPhrase(s1, 24, 26, 12, 6);
        AddPhrase(s1, 48, 8, 18, 6); AddPhrase(s1, 72, 8, 18, 6); AddPhrase(s1, 96, 38, 28, 6);
        s1.Add(new NoteEv { Step = 132, Midi = 72, Vel = 32, Melody = 1 });
        AddChords(s1, 0, 66, 23, 89, 3);

        var s2 = new List<NoteEv>(150);
        AddPhrase(s2, 0, 110, 40, 8); AddPhrase(s2, 48, 150, 12, 8); AddPhrase(s2, 64, 110, 40, 8); AddPhrase(s2, 112, 162, 10, 8);
        AddChords(s2, 0, 172, 16, 188, 4);

        var s3 = new List<NoteEv>(130);
        AddPhrase(s3, 0, 212, 104, 6);
        AddChords(s3, 2, 316, 16, 332, 3);

        var s4 = new List<NoteEv>(140);
        AddPhrase(s4, 0, 379, 6, 6); AddPhrase(s4, 2, 353, 26, 6); AddPhrase(s4, 32, 353, 26, 6);
        AddPhrase(s4, 62, 385, 32, 6); AddPhrase(s4, 86, 353, 26, 6);
        AddChords(s4, 2, 417, 19, 436, 3);

        return new[] { PackSong(0.345f, 154, s1), PackSong(0.285f, 140, s2), PackSong(0.285f, 110, s3), PackSong(0.335f, 128, s4) };
    }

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

    bool OpenWaveOut()
    {
        var fmt = new Native.WAVEFORMATEX { wFormatTag = 1, nChannels = 2, nSamplesPerSec = SampleRate, wBitsPerSample = 16, nBlockAlign = 4, nAvgBytesPerSec = SampleRate * 4 };
        if (Native.waveOutOpen(out hWaveOut, -1, ref fmt, bufEvent.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT) != 0) { hWaveOut = IntPtr.Zero; return false; }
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

    void CloseWaveOut()
    {
        if (hWaveOut == IntPtr.Zero) return;
        Native.waveOutReset(hWaveOut);
        for (int i = 0; i < BufCount; i++) if (hdrPtrs[i] != IntPtr.Zero) Native.waveOutUnprepareHeader(hWaveOut, hdrPtrs[i], hdrSize);
        Native.waveOutClose(hWaveOut);
        hWaveOut = IntPtr.Zero;
    }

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

    void TriggerNote(NoteEv ev)
    {
        int slot;
        if (activeVoices < voices.Length) slot = activeVoices++;
        else { slot = 0; for (int i = 1; i < activeVoices; i++) if (voices[i].Env < voices[slot].Env) slot = i; }
        double freq = 440.0 * Math.Pow(2.0, (ev.Midi - 69) / 12.0);
        bool mel = ev.Melody != 0;
        float vel = (ev.Vel / 100f) * (mel ? 0.72f : 0.40f);
        float pan = Native.Clamp(0.5f + (ev.Midi - 66) * 0.022f, 0.26f, 0.74f);
        voices[slot] = new Voice
        {
            IsMelody = ev.Melody, PhaseInc = (float)(freq * LutSize / SampleRate),
            Env = 1f, AttInc = mel ? (1f / 154f) : (1f / 352f), DecayMul = mel ? 0.999959f : 0.999968f,
            H2Env = mel ? 0.24f : 0.14f, H2Mul = 0.999890f, H3Env = mel ? 0.085f : 0f, H3Mul = 0.999650f,
            AmpL = vel * (float)Math.Sqrt(1f - pan), AmpR = vel * (float)Math.Sqrt(pan)
        };
    }

    // 实时合成立体声 PCM（移除内循环原子锁，预计算下一音符采样点）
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
        long nextEvSample = evIdx < song.Events.Length ? (long)(song.Events[evIdx].Step * stepSamples) : long.MaxValue;
        float targetGain = (enabled && !suppressed) ? volume : 0f;
        float fadeInStep = 1f / (SampleRate * 1.15f), fadeOutStep = 1f / (SampleRate * 0.35f);
        int revLenL = revL.Length, revLenR = revR.Length;

        fixed (float* lut = Native.SinLut, rL = revL, rR = revR)
        fixed (Voice* vp = voices)
        {
            for (int f = 0; f < frames; f++)
            {
                if ((f & 255) == 0 && pendingChime != 0)
                {
                    int ch = pendingChime; pendingChime = 0;
                    chimeStep = ch * 10; chimeDelay = 0;
                }
                if (chimeStep > 0 && --chimeDelay <= 0)
                {
                    byte midi = chimeStep == 10 ? (byte)84 : chimeStep == 11 ? (byte)88 : chimeStep == 12 ? (byte)91 : chimeStep == 20 ? (byte)79 : chimeStep == 21 ? (byte)84 : (byte)76;
                    TriggerNote(new NoteEv { Midi = midi, Vel = 90, Melody = 1 });
                    chimeStep = (chimeStep == 10 || chimeStep == 11 || chimeStep == 20) ? chimeStep + 1 : 0;
                    chimeDelay = 1400;
                }

                while (songSample >= nextEvSample)
                {
                    TriggerNote(song.Events[evIdx++]);
                    nextEvSample = evIdx < song.Events.Length ? (long)(song.Events[evIdx].Step * stepSamples) : long.MaxValue;
                }
                if (++songSample >= endSamples)
                {
                    if (!singleLoop) songIdx = (songIdx + 1) % Songs.Length;
                    song = Songs[songIdx]; stepSamples = song.EighthSec * SampleRate;
                    endSamples = (long)(song.EndStep * stepSamples); evIdx = 0; songSample = 0;
                    nextEvSample = song.Events.Length > 0 ? (long)(song.Events[0].Step * stepSamples) : long.MaxValue;
                }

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
                    vv->Env = env *= vv->DecayMul; vv->H2Env *= vv->H2Mul; vv->H3Env *= vv->H3Mul;
                    if (env < 0.0005f) { vp[v] = vp[--activeVoices]; v--; }
                }

                revLpL += 0.25f * (rL[revPosL] - revLpL); revLpR += 0.25f * (rR[revPosR] - revLpR);
                rL[revPosL] = dryL + revLpR * 0.34f; rR[revPosR] = dryR + revLpL * 0.34f;
                if (++revPosL >= revLenL) revPosL = 0; if (++revPosR >= revLenR) revPosR = 0;

                if (curGain < targetGain) curGain = Math.Min(targetGain, curGain + fadeInStep);
                else if (curGain > targetGain) curGain = Math.Max(targetGain, curGain - fadeOutStep);

                float outL = (dryL + revLpL * 0.28f) * curGain, outR = (dryR + revLpR * 0.28f) * curGain;
                outL /= (1f + Math.Abs(outL) * 0.4f); outR /= (1f + Math.Abs(outR) * 0.4f);
                dst[f << 1] = (short)Native.Clamp((int)(outL * 32767f), -32768, 32767);
                dst[(f << 1) + 1] = (short)Native.Clamp((int)(outR * 32767f), -32768, 32767);
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; wakeEvent.Set();
        if (worker != null && worker.IsAlive) worker.Join(800);
    }
}
