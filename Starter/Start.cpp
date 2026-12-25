// TryMeStart.exe: the Menu Bar, the Dock and the clock from the first moment after a sign-in.
//
// After a new start of the PC Windows checks each file of a program before it may run, and may hold all
// of them back until its security service is ready. TryMe loads 165 and stood on the screen ten seconds
// after the sign-in (measured 22 Dec 2026). This is one small file. It opens TryMe and shows the picture
// that TryMe made of itself (StartPicture.cs) with the time and the numbers of now; until the picture is
// there it opens no other file. Then it has TryMe's files checked side by side. An app that is clicked
// opens at once. When TryMe's own windows stand in the same place, this program ends.

#include <windows.h>
#include <dwmapi.h>
#include <psapi.h>
#include <shellapi.h>
#include <DispatcherQueue.h>
#include <windows.ui.composition.interop.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Foundation.Numerics.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.UI.Composition.h>
#include <winrt/Windows.UI.Composition.Desktop.h>
#include <algorithm>
#include <atomic>
#include <bit>
#include <cmath>
#include <cstring>
#include <fstream>
#include <initializer_list>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

using Pixel = UINT32; // BGRA, already multiplied with its opacity

// ---- what TryMe left behind (StartSheet.cs) -----------------------------------------------------

extern "C" // ntdll.lib; every Windows has them, no other file is needed
{
    LONG NTAPI RtlGetCompressionWorkSpaceSize(USHORT how, ULONG* work, ULONG* fragment);
    LONG NTAPI RtlDecompressBufferEx(USHORT how, UCHAR* to, ULONG room, UCHAR* from, ULONG size, ULONG* got, void* work);
}

struct Picture { int x = 0, y = 0, w = 0, h = 0; const Pixel* pixels = nullptr; };

/// Numbers, words and pictures in the order in which StartPicture.Save wrote them.
class Sheet
{
    std::vector<int> all;
    size_t at = 0;

public:
    bool good = false;

    explicit Sheet(std::vector<UCHAR> packed)
    {
        const size_t head = 3;
        const int magic = 0x3350424D;
        const USHORT how = COMPRESSION_FORMAT_XPRESS_HUFF;
        ULONG size = 0, work = 0, fragment = 0, got = 0;
        if (packed.size() > sizeof size) memcpy(&size, packed.data(), sizeof size);
        if (size % 4 || size <= head * 4 || size > 64 << 20 || RtlGetCompressionWorkSpaceSize(how, &work, &fragment) < 0) return;
        all.resize(size / 4);
        std::vector<UCHAR> room(std::max(work, fragment));
        good = RtlDecompressBufferEx(how, reinterpret_cast<UCHAR*>(all.data()), size, packed.data() + sizeof size, ULONG(packed.size() - sizeof size), &got, room.data()) >= 0
            && got == size && all[0] == magic && all[1] == (int)size;
        UINT32 sum = 2166136261;
        for (size_t i = head; i < all.size(); i++) sum = (sum ^ (UINT32)all[i]) * 16777619;
        good = good && all[2] == (int)sum;
        at = head;
    }

    const int* numbers(int count)
    {
        static const int nothing[2] = {};
        if (count < 0 || (size_t)count > all.size() - at) good = false;
        if (!good) return nothing;
        const int* first = all.data() + at;
        at += count;
        return first;
    }

    int number() { return *numbers(1); }
    int count() { int n = number(); return good ? n : 0; }
    float real() { return std::bit_cast<float>(number()); }
    const wchar_t* words() { return reinterpret_cast<const wchar_t*>(numbers(number() / 2 + 1)); }

    Picture picture()
    {
        Picture p{ number(), number(), number(), number() };
        p.pixels = reinterpret_cast<const Pixel*>(numbers(p.w * p.h));
        return good ? p : Picture{};
    }
};

struct Dated { int day; Picture picture; };

static const Picture* of(const std::vector<Dated>& days, int day)
{
    for (const Dated& one : days) if (one.day == day || one.day == 0) return &one.picture;
    return nullptr;
}

// ---- windows that are a picture ------------------------------------------------------------------

static Pixel over(Pixel top, Pixel below)
{
    const UINT32 rest = 255 - (top >> 24);
    if (rest == 0) return top;
    UINT32 rb = (below & 0xFF00FF) * rest + 0x800080, ag = (below >> 8 & 0xFF00FF) * rest + 0x800080;
    rb = (rb + (rb >> 8 & 0xFF00FF)) >> 8 & 0xFF00FF;
    ag = ag + (ag >> 8 & 0xFF00FF) & 0xFF00FF00;
    return top + (rb | ag);
}

struct Canvas
{
    HWND window = nullptr;
    int x = 0, y = 0, w = 0, h = 0;
    HDC dc = nullptr;
    Pixel* pixels = nullptr;

    bool make(const wchar_t* kind, DWORD style, int left, int top, int width, int height, HWND owner = nullptr)
    {
        x = left; y = top; w = width; h = height;
        BITMAPINFO info{};
        info.bmiHeader = { sizeof(BITMAPINFOHEADER), w, -h, 1, 32 };
        dc = CreateCompatibleDC(nullptr);
        HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, reinterpret_cast<void**>(&pixels), nullptr, 0);
        if (!bitmap) return false;
        SelectObject(dc, bitmap);
        window = CreateWindowExW(style | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, kind, L"", WS_POPUP, x, y, w, h, owner, nullptr, GetModuleHandleW(nullptr), nullptr);
        return window != nullptr;
    }

    void put(const Picture& p, int dx, int dy)
    {
        const int left = p.x + dx, top = p.y + dy;
        for (int row = std::max(0, -top); row < p.h && top + row < h; row++)
        {
            const Pixel* from = p.pixels + row * p.w;
            Pixel* to = pixels + (top + row) * w + left;
            for (int column = std::max(0, -left); column < p.w && left + column < w; column++)
                if (from[column]) to[column] = over(from[column], to[column]);
        }
    }

    void present()
    {
        POINT place{ x, y }, from{};
        SIZE size{ w, h };
        BLENDFUNCTION blend{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
        UpdateLayeredWindow(window, nullptr, &place, &size, dc, &from, 0, &blend, ULW_ALPHA);
    }

    void show(HWND where) { SetWindowPos(window, where, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW); }
};

/// The blur behind the Dock and its shadow, made by Windows; the same calls as in Backdrop.cs.
struct Glass
{
    HWND window = nullptr;
    float x = 0, y = 0, w = 0, h = 0, radius = 0, blur = 0, down = 0, opacity = 0;
    int colour = 0;
    winrt::Windows::System::DispatcherQueueController queue{ nullptr };
    winrt::Windows::UI::Composition::Compositor compositor{ nullptr };
    winrt::Windows::UI::Composition::Desktop::DesktopWindowTarget target{ nullptr };

    void read(Sheet& from)
    {
        for (float* number : { &x, &y, &w, &h, &radius, &blur, &down, &opacity }) *number = from.real();
        colour = from.number();
    }

    void make(int left, int top, int width, int height)
    {
        window = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP | WS_EX_LAYERED,
            L"Static", L"", WS_POPUP, left, top, width, height, nullptr, nullptr, nullptr, nullptr);
    }

    /// Asks more of Windows than all the rest, so it comes when the rest is on the screen.
    void fill()
    {
        try
        {
            using namespace winrt::Windows::UI::Composition;
            using namespace winrt::Windows::Foundation::Numerics;
            BOOL on = TRUE;
            winrt::check_hresult(DwmSetWindowAttribute(window, DWMWA_USE_HOSTBACKDROPBRUSH, &on, sizeof on));
            winrt::check_hresult(CreateDispatcherQueueController({ sizeof(DispatcherQueueOptions), DQTYPE_THREAD_CURRENT, DQTAT_COM_STA },
                reinterpret_cast<ABI::Windows::System::IDispatcherQueueController**>(winrt::put_abi(queue))));
            compositor = Compositor();
            winrt::check_hresult(compositor.as<ABI::Windows::UI::Composition::Desktop::ICompositorDesktopInterop>()->CreateDesktopWindowTarget(
                window, FALSE, reinterpret_cast<ABI::Windows::UI::Composition::Desktop::IDesktopWindowTarget**>(winrt::put_abi(target))));

            SpriteVisual glass = compositor.CreateSpriteVisual();
            glass.Brush(compositor.CreateHostBackdropBrush());
            CompositionRoundedRectangleGeometry shape = compositor.CreateRoundedRectangleGeometry();
            glass.Clip(compositor.CreateGeometricClip(shape));
            glass.Offset({ x, y, 0 });
            glass.Size({ w, h });
            shape.Size({ w, h });
            shape.CornerRadius({ radius, radius });

            const float2 size{ w - 2, h - 2 }; // one pixel smaller all round, so nothing of it shows at the soft edge of the glass
            CompositionRoundedRectangleGeometry inner = compositor.CreateRoundedRectangleGeometry();
            inner.Size(size);
            inner.CornerRadius({ std::max(0.0f, radius - 1), std::max(0.0f, radius - 1) });
            CompositionSpriteShape filled = compositor.CreateSpriteShape(inner);
            filled.FillBrush(compositor.CreateColorBrush({ 255, 0, 0, 0 }));
            ShapeVisual caster = compositor.CreateShapeVisual();
            caster.Size(size);
            caster.Shapes().Append(filled);
            CompositionVisualSurface surface = compositor.CreateVisualSurface();
            surface.SourceVisual(caster);
            surface.SourceSize(size);
            DropShadow shadow = compositor.CreateDropShadow();
            shadow.Mask(compositor.CreateSurfaceBrush(surface));
            shadow.BlurRadius(blur);
            shadow.Offset({ 0, down, 0 });
            shadow.Opacity(opacity);
            shadow.Color({ 255, BYTE(colour >> 16), BYTE(colour >> 8), BYTE(colour) });
            SpriteVisual cast = compositor.CreateSpriteVisual();
            cast.Shadow(shadow);
            cast.Offset({ x + 1, y + 1, 0 });
            cast.Size(size);

            ContainerVisual root = compositor.CreateContainerVisual();
            root.RelativeSizeAdjustment({ 1, 1 });
            root.Children().InsertAtTop(cast);
            root.Children().InsertAtTop(glass);
            target.Root(root);
        }
        catch (const winrt::hresult_error&) {} // then the plate stands there without the blur
    }
};

// ---- the three parts -----------------------------------------------------------------------------

static SYSTEMTIME s_now;
static int today() { return s_now.wYear * 10000 + s_now.wMonth * 100 + s_now.wDay; }

/// A letter in the bar begins anywhere: there is a picture for each eighth of a pixel.
struct Sign { float step = 0; Picture places[8]; };

struct Bar
{
    struct Item
    {
        int kind = 0, step[3] = {}, mark[3] = {}, pen = 0, end = 0, gb = 0;
        Picture picture;
        struct Day { int day, step; float pen; Picture picture; };
        std::vector<Day> days;
        std::vector<Picture> charge; // by its level, and one more for while it charges
        Sign before, after;
    };

    Canvas canvas;
    int height = 0, right = 0;
    Picture left;
    Sign signs[13]; // 0-9 : % .
    std::vector<Item> items; // from the right to the left

    static Sign sign(Sheet& from)
    {
        Sign one{ from.real() };
        for (Picture& place : one.places) place = from.picture();
        return one;
    }

    void put(const Sign& one, float pen)
    {
        const int eighths = (int)std::floor(pen * 8 + 0.5f);
        canvas.put(one.places[eighths & 7], eighths >> 3, 0);
    }

    void read(Sheet& from)
    {
        height = from.number();
        left = from.picture();
        right = from.number();
        for (Sign& one : signs) one = sign(from);
        for (int n = from.count(); n > 0; n--)
        {
            Item item;
            item.kind = from.number();
            if (item.kind == 0)
            {
                item.step[0] = from.number();
                item.picture = from.picture();
            }
            else if (item.kind == 1)
                for (int days = from.count(); days > 0; days--)
                {
                    int day = from.number(), step = from.number();
                    float pen = from.real();
                    item.days.push_back({ day, step, pen, from.picture() });
                }
            else if (item.kind == 2)
            {
                item.pen = from.number();
                for (int i = 0; i < 3; i++) item.step[i] = from.number(), item.mark[i] = from.number();
                for (int levels = from.count() + 2; levels > 0; levels--) item.charge.push_back(from.picture());
            }
            else
            {
                item.step[0] = from.number();
                item.end = from.number();
                item.gb = from.number();
                item.before = sign(from);
                item.after = sign(from);
            }
            items.push_back(std::move(item));
        }
    }

    void write(const char* text, float pen)
    {
        for (; *text; text++)
        {
            const Sign& one = signs[*text == ':' ? 10 : *text == '%' ? 11 : *text == '.' ? 12 : *text - '0'];
            put(one, pen);
            pen += one.step;
        }
    }

    void draw()
    {
        std::fill_n(canvas.pixels, canvas.w * canvas.h, 0x01000000u); // as good as invisible, but clicks on the bar stay here
        canvas.put(left, 0, 0);
        int at = canvas.w - right;
        char text[16];
        for (const Item& item : items)
        {
            if (item.kind == 0)
            {
                at -= item.step[0];
                canvas.put(item.picture, at, 0);
            }
            else if (item.kind == 1 && !item.days.empty())
            {
                const Item::Day* day = &item.days.back();
                for (const Item::Day& one : item.days) if (one.day == today()) day = &one;
                at -= day->step;
                if (day->day == today()) canvas.put(day->picture, at, 0);
                sprintf_s(text, "%02d:%02d", s_now.wHour, s_now.wMinute);
                write(text, at + day->pen);
            }
            else if (item.kind == 2)
            {
                SYSTEM_POWER_STATUS power;
                GetSystemPowerStatus(&power);
                const int percent = std::min<int>(power.BatteryLifePercent, 100), levels = (int)item.charge.size() - 2, digits = percent > 99 ? 2 : percent > 9 ? 1 : 0;
                at -= item.step[digits];
                sprintf_s(text, "%d%%", percent);
                write(text, (float)(at + item.pen));
                const Picture& mark = item.charge[power.ACLineStatus == 1 ? levels + 1 : (percent * levels + 50) / 100];
                canvas.put(mark, at + item.mark[digits], 0);
            }
            else if (item.kind == 3)
            {
                MEMORYSTATUSEX memory{ sizeof memory };
                GlobalMemoryStatusEx(&memory);
                const double used = double(memory.ullTotalPhys - memory.ullAvailPhys);
                if (item.gb) sprintf_s(text, "%.1f", used / (1 << 30));
                else sprintf_s(text, "%d", (int)std::lround(used * 100 / memory.ullTotalPhys));
                at -= item.step[0];
                float pen = at + item.end - item.after.step;
                put(item.after, pen);
                for (const char* c = text; *c; c++) pen -= signs[*c == '.' ? 12 : *c - '0'].step;
                write(text, pen);
                put(item.before, pen - item.before.step);
            }
        }
        canvas.present();
    }
};

struct Dock
{
    struct Icon
    {
        int left = 0, right = 0;
        const wchar_t *file = L"", *words = L"";
        std::vector<Dated> looks;
        ULONGLONG hops = 0; // since when
    };

    Canvas canvas;
    Glass glass;
    bool there = false, blurred = false;
    int x = 0, y = 0, w = 0, h = 0;
    Picture plate;
    float lift = 0, period = 1;
    std::vector<Icon> icons;

    void read(Sheet& from)
    {
        there = from.number() == 1;
        if (!there) return;
        x = from.number(); y = from.number(); w = from.number(); h = from.number();
        blurred = from.number() == 1;
        glass.read(from);
        plate = from.picture();
        lift = from.real();
        period = from.real();
        for (int n = from.count(); n > 0; n--)
        {
            Icon icon;
            icon.left = from.number(); icon.right = from.number();
            icon.file = from.words(); icon.words = from.words();
            for (int looks = from.count(); looks > 0; looks--)
            {
                int day = from.number();
                icon.looks.push_back({ day, from.picture() });
            }
            icons.push_back(std::move(icon));
        }
    }

    /// True while an icon hops.
    bool draw()
    {
        bool moves = false;
        std::fill_n(canvas.pixels, canvas.w * canvas.h, 0u);
        canvas.put(plate, 0, 0);
        for (Icon& icon : icons)
        {
            float up = 0;
            if (icon.hops)
            {
                const double hop = (GetTickCount64() - icon.hops) / 1000.0 / period, part = hop - std::floor(hop);
                if (hop * period > 8) icon.hops = 0;
                else { up = float(4 * part * (1 - part) * lift); moves = true; }
            }
            if (const Picture* look = of(icon.looks, today())) canvas.put(*look, 0, -(int)std::lround(up));
        }
        canvas.present();
        return moves;
    }
};

struct Desk
{
    Canvas top, corner;
    const Pixel *rows = nullptr, *shade = nullptr;
    int high = 0, coarse = 1, columns = 0, lines = 0, width = 0, height = 0, right = 0;
    struct Digit { int step; Picture picture; } signs[11]; // 0-9 :
    std::vector<Dated> days;

    void read(Sheet& from)
    {
        high = from.number();
        rows = reinterpret_cast<const Pixel*>(from.numbers(high));
        coarse = from.number(); columns = from.number(); lines = from.number();
        shade = reinterpret_cast<const Pixel*>(from.numbers((columns + 1) * (lines + 1)));
        width = from.number(); height = from.number(); right = from.number();
        for (Digit& one : signs)
        {
            one.step = from.number();
            one.picture = from.picture();
        }
        for (int n = from.count(); n > 0; n--)
        {
            int day = from.number();
            days.push_back({ day, from.picture() });
        }
    }

    void drawTop()
    {
        for (int y = 0; y < top.h; y++) std::fill_n(top.pixels + y * top.w, top.w, rows[y]);
        top.present();
    }

    /// The time and the date. Where two signs meet, the denser one is on top: the halo of one must not dim the ink of the other.
    std::vector<Pixel> clock() const
    {
        std::vector<Pixel> all(width * height);
        auto lay = [&](const Picture& sign, int dx)
        {
            for (int row = 0; row < sign.h; row++)
                for (int column = 0; column < sign.w; column++)
                {
                    const int x = sign.x + dx + column, y = sign.y + row;
                    if (x < 0 || x >= width || y < 0 || y >= height) continue;
                    const Pixel one = sign.pixels[row * sign.w + column];
                    Pixel& at = all[y * width + x];
                    at = one > at ? over(one, at) : over(at, one); // the highest byte is how dense it is
                }
        };
        char time[8];
        sprintf_s(time, "%02d:%02d", s_now.wHour, s_now.wMinute);
        int pen = right; // whole pixels, as in LiveDesktop.DrawClock
        for (const char* c = time; *c; c++) pen -= signs[*c == ':' ? 10 : *c - '0'].step;
        for (const char* c = time; *c; c++)
        {
            // Each picture shows its sign alone at the right end.
            const Digit& one = signs[*c == ':' ? 10 : *c - '0'];
            lay(one.picture, pen - (right - one.step));
            pen += one.step;
        }
        if (const Picture* day = of(days, today())) lay(*day, 0);
        return all;
    }

    /// The shade enlarged as Windows does it for TryMe, and the clock on it.
    void drawCorner()
    {
        for (int y = 0; y < corner.h; y++)
        {
            const float v = std::max(0.0f, (y + 0.5f) / coarse - 0.5f);
            const int j = std::min((int)v, lines - 1);
            for (int x = 0; x < corner.w; x++)
            {
                const float u = std::max(0.0f, (x + 0.5f) / coarse - 0.5f);
                const int i = std::min((int)u, columns - 1);
                const float fx = u - i, fy = v - j;
                const Pixel* cell = shade + j * (columns + 1) + i;
                Pixel mixed = 0;
                for (int shift = 0; shift < 32; shift += 8)
                {
                    auto part = [shift](Pixel p) { return float(p >> shift & 255); };
                    const float value = (part(cell[0]) * (1 - fx) + part(cell[1]) * fx) * (1 - fy) + (part(cell[columns + 1]) * (1 - fx) + part(cell[columns + 2]) * fx) * fy;
                    mixed |= Pixel(value + 0.5f) << shift;
                }
                corner.pixels[y * corner.w + x] = mixed;
            }
        }
        const std::vector<Pixel> text = clock();
        corner.put({ 0, 0, width, height, text.data() }, corner.w - width, corner.h - height);
        corner.present();
    }
};

static Bar s_bar;
static Dock s_dock;
static Desk s_desk;

static int s_width, s_height; // of the screen that the picture is for
static bool s_hideTaskbar;

static bool readAll(Sheet& from)
{
    s_width = from.number(); s_height = from.number();
    s_hideTaskbar = from.number() == 1;
    s_bar.read(from);
    s_dock.read(from);
    s_desk.read(from);
    return from.good;
}

static bool fits() { return s_width == GetSystemMetrics(SM_CXSCREEN) && s_height == GetSystemMetrics(SM_CYSCREEN); }

static bool makeAll()
{
    const int w = s_width, h = s_height;
    const wchar_t* part = L"TryMe Start Part";
    if (s_dock.there && s_dock.blurred) s_dock.glass.make(s_dock.x, s_dock.y, s_dock.w, s_dock.h);
    const int cw = s_desk.columns * s_desk.coarse, ch = s_desk.lines * s_desk.coarse;
    return s_bar.canvas.make(L"TryMe Start", WS_EX_TOPMOST, 0, 0, w, s_bar.height)
        && s_desk.top.make(part, WS_EX_TRANSPARENT, 0, 0, w, s_desk.high)
        && s_desk.corner.make(part, WS_EX_TRANSPARENT, w - cw, h - ch, cw, ch)
        && (!s_dock.there || s_dock.canvas.make(part, WS_EX_TOPMOST, s_dock.x, s_dock.y, s_dock.w, s_dock.h, s_dock.glass.window));
}

static void drawAll()
{
    GetLocalTime(&s_now);
    s_desk.drawTop();
    s_desk.drawCorner();
    s_bar.draw();
    if (s_dock.there) s_dock.draw();
}

#ifndef CHECK

// ---- TryMe and its files ------------------------------------------------------------------------

static std::wstring s_home, s_folder; // %AppData%\TryMe and the folder of this program, with a \ at the end
static std::atomic<HANDLE> s_tryme;
static std::atomic<bool> s_failed;
static std::mutex s_gate;
static std::string s_steps;

/// The moment for start.log. TryMe turns it into seconds after the sign-in.
static void mark(const char* name, FILETIME at = {})
{
    if (!at.dwHighDateTime) GetSystemTimePreciseAsFileTime(&at);
    std::lock_guard lock(s_gate);
    s_steps += std::string(name) + "=" + std::to_string(ULONGLONG(at.dwHighDateTime) << 32 | at.dwLowDateTime) + "\n";
}

static std::string readFile(const std::wstring& path)
{
    std::string text;
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) return text;
    DWORD size = GetFileSize(file, nullptr), read = 0;
    if (size < 1 << 20) text.resize(size);
    if (!ReadFile(file, text.data(), (DWORD)text.size(), &read, nullptr)) read = 0;
    text.resize(read);
    CloseHandle(file);
    return text;
}

static void writeFile(const std::wstring& path, const std::string& text)
{
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    DWORD written;
    WriteFile(file, text.data(), (DWORD)text.size(), &written, nullptr);
    CloseHandle(file);
}

/// From the registry: it is there with the sign-in, and no other program has to look at it first.
static std::vector<UCHAR> packedPicture()
{
    DWORD size = 0;
    auto get = [&](void* to) { return RegGetValueW(HKEY_CURRENT_USER, L"Software\\TryMe", L"Start picture", RRF_RT_REG_BINARY, nullptr, to, &size) == ERROR_SUCCESS; };
    if (!get(nullptr)) return {};
    std::vector<UCHAR> packed(size);
    return get(packed.data()) ? packed : std::vector<UCHAR>{};
}

static void openTryMe()
{
    std::wstring program = s_folder + L"TryMe.exe", line = L"\"" + program + L"\"";
    STARTUPINFOW how{ sizeof how };
    how.dwFlags = STARTF_FORCEOFFFEEDBACK; // no busy pointer
    PROCESS_INFORMATION made;
    if (!CreateProcessW(program.c_str(), line.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &how, &made))
    {
        s_failed = true;
        return;
    }
    CloseHandle(made.hThread);
    s_tryme = made.hProcess;
}

/// Opens the files of last time the way a program does, several at once. Windows has then checked
/// them when TryMe comes to them one after another. They stay open until this program ends.
static void checkFiles(const std::string& list)
{
    std::vector<std::wstring> files;
    const std::wstring_view all(reinterpret_cast<const wchar_t*>(list.data()), list.size() / 2);
    for (size_t from = 0, to; (to = all.find(L'\n', from)) != all.npos; from = to + 1) files.emplace_back(all.substr(from, to - from));
    if (files.empty()) return;
    std::atomic<size_t> next = 0;
    std::vector<std::thread> hands;
    for (int i = 0; i < 12; i++)
        hands.emplace_back([&]
        {
            for (size_t n; (n = next++) < files.size();)
            {
                HANDLE file = CreateFileW(files[n].c_str(), GENERIC_READ | GENERIC_EXECUTE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
                if (file == INVALID_HANDLE_VALUE) continue;
                CreateFileMappingW(file, nullptr, PAGE_EXECUTE_READ | SEC_IMAGE, 0, 0, nullptr);
                CloseHandle(file);
            }
        });
    for (std::thread& hand : hands) hand.join();
    mark("files checked");
}

/// What TryMe has loaded by now, for the next time.
static void keepFiles(const std::string& before)
{
    HMODULE modules[1024];
    DWORD size = 0;
    if (!s_tryme || !K32EnumProcessModulesEx(s_tryme, modules, sizeof modules, &size, LIST_MODULES_64BIT)) return;
    std::wstring list;
    for (DWORD i = 1; i < std::min<DWORD>(size / sizeof(HMODULE), 1024); i++)
    {
        wchar_t path[1024];
        if (K32GetModuleFileNameExW(s_tryme, modules[i], path, 1024)) list += std::wstring(path) + L"\n";
    }
    std::string now(reinterpret_cast<const char*>(list.data()), list.size() * 2);
    if (now.size() > 2000 && now != before) writeFile(s_home + L"start.files", now);
}

// ---- while the picture stands --------------------------------------------------------------------

const UINT RealWindows = WM_APP + 1, RealDesktop = WM_APP + 2; // as in StartPicture.cs
const int InDock = 0xFFFF; // in place of y: x is the number of the icon. The real Dock may be wider by then, with other apps open
static bool s_windowsThere, s_desktopThere, s_taskbarHidden;
static LPARAM s_click;
static std::vector<std::thread> s_opening;

/// All in the same frame of the screen.
static void hide(std::initializer_list<HWND> windows)
{
    HDWP together = BeginDeferWindowPos((int)windows.size());
    for (HWND window : windows)
        if (window && together) together = DeferWindowPos(together, window, nullptr, 0, 0, 0, 0, SWP_HIDEWINDOW | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    if (together) EndDeferWindowPos(together);
}

static void hideWindows() { hide({ s_bar.canvas.window, s_dock.canvas.window, s_dock.glass.window }); }
static void hideDesktop() { hide({ s_desk.top.window, s_desk.corner.window }); }

/// Everything that TryMe has not replaced yet, as long as the screen has the size that it was drawn for.
static void show()
{
    if (!fits())
    {
        hideWindows();
        hideDesktop();
        return;
    }
    drawAll();
    if (!s_desktopThere)
    {
        s_desk.top.show(HWND_BOTTOM);
        s_desk.corner.show(HWND_BOTTOM);
    }
    if (s_windowsThere) return;
    if (s_dock.there)
    {
        if (s_dock.glass.window) ShowWindow(s_dock.glass.window, SW_SHOWNOACTIVATE);
        s_dock.canvas.show(HWND_TOPMOST);
    }
    s_bar.canvas.show(HWND_TOPMOST);
}

static void open(Dock::Icon& icon)
{
    if (icon.hops) return; // it is on its way
    icon.hops = GetTickCount64();
    s_opening.emplace_back([file = icon.file, words = icon.words]
    {
        winrt::init_apartment(winrt::apartment_type::single_threaded);
        SHELLEXECUTEINFOW what{ sizeof what };
        what.fMask = SEE_MASK_FLAG_NO_UI | SEE_MASK_NOASYNC;
        what.lpFile = file;
        what.lpParameters = words;
        what.nShow = SW_SHOWNORMAL;
        ShellExecuteExW(&what);
    });
}

/// Asked in the same way as the hiding, so that a busy Explorer does it after that.
static void giveTaskbarBack()
{
    if (s_taskbarHidden) ShowWindowAsync(FindWindowW(L"Shell_TrayWnd", nullptr), SW_SHOWNA);
    s_taskbarHidden = false;
}

static LRESULT CALLBACK procedure(HWND window, UINT message, WPARAM w, LPARAM l)
{
    const bool bar = window == s_bar.canvas.window, dock = s_dock.there && window == s_dock.canvas.window;
    POINT place{ (short)LOWORD(l), (short)HIWORD(l) };
    switch (message)
    {
    case WM_MOUSEACTIVATE:
        return MA_NOACTIVATE;
    case WM_LBUTTONDOWN:
        if (bar) s_click = MAKELPARAM(std::max<int>(place.x, 1), place.y); // TryMe opens it when it is there. The corner 0, 0 would mean no click
        return 0;
    case WM_LBUTTONUP:
        if (!dock) return 0;
        for (Dock::Icon& icon : s_dock.icons)
            if (place.x >= icon.left && place.x < icon.right)
            {
                if (*icon.file) open(icon);
                else s_click = MAKELPARAM(&icon - s_dock.icons.data(), InDock);
            }
        return 0;
    case WM_DISPLAYCHANGE: // often only another refresh rate
        if (bar) show();
        break;
    case RealWindows:
        hideWindows();
        s_windowsThere = true;
        if (!w) giveTaskbarBack(); // the user's choice of now: the picture may be older
        return s_click;
    case RealDesktop:
        hideDesktop();
        s_desktopThere = true;
        return 0;
    }
    return DefWindowProcW(window, message, w, l);
}

/// Whether the user sees the desktop: before that Windows shows its welcome on a desktop of its own.
static bool desktopIsSeen()
{
    HDESK desk = OpenInputDesktop(0, FALSE, DESKTOP_READOBJECTS);
    if (!desk) return false;
    wchar_t name[32] = L"";
    GetUserObjectInformationW(desk, UOI_NAME, name, sizeof name, nullptr);
    CloseDesktop(desk);
    return _wcsicmp(name, L"Default") == 0;
}

int WINAPI wWinMain(HINSTANCE self, HINSTANCE, PWSTR, int)
{
    if (OpenMutexW(SYNCHRONIZE, FALSE, L"Local\\TryMe.SingleInstance")) return 0; // it is open already
    CreateMutexW(nullptr, FALSE, L"Local\\TryMe.Start");
    if (GetLastError() == ERROR_ALREADY_EXISTS) return 0;

    FILETIME born, other;
    GetProcessTimes(GetCurrentProcess(), &born, &other, &other, &other);
    mark("starter", born);
    wchar_t path[1024];
    GetModuleFileNameW(nullptr, path, 1024);
    s_folder = std::wstring(path).substr(0, std::wstring(path).find_last_of(L'\\') + 1);
    if (GetEnvironmentVariableW(L"APPDATA", path, 1024)) s_home = std::wstring(path) + L"\\TryMe\\";
    std::thread opening(openTryMe);

    winrt::init_apartment(winrt::apartment_type::single_threaded);
    for (const wchar_t* name : { L"TryMe Start", L"TryMe Start Part" })
    {
        WNDCLASSW kind{};
        kind.lpfnWndProc = procedure;
        kind.hInstance = self;
        kind.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        kind.lpszClassName = name;
        RegisterClassW(&kind);
    }
    Sheet sheet(packedPicture());
    const bool shows = sheet.good && readAll(sheet) && makeAll();
    if (shows)
    {
        show();
        DwmFlush();
        mark(fits() ? "picture" : "picture for another screen");
    }
    std::string files;
    std::thread checking([&] { checkFiles(files = readFile(s_home + L"start.files")); });
    if (shows && s_dock.glass.window)
    {
        s_dock.glass.fill();
        mark("glass");
    }

    bool seen = false, explorer = false, taskbar = false;
    const ULONGLONG since = GetTickCount64();
    ULONGLONG numbers = since, windowsAt = 0;
    while (!(s_windowsThere && s_desktopThere))
    {
        HANDLE tryme = s_tryme;
        const DWORD count = tryme ? 1 : 0;
        if (MsgWaitForMultipleObjectsEx(count, &tryme, 10, QS_ALLINPUT, MWMO_INPUTAVAILABLE) == WAIT_OBJECT_0 && count) break; // it ended
        for (MSG message; PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE);) DispatchMessageW(&message);
        const ULONGLONG now = GetTickCount64();
        if (s_failed || now - since > 60000) break;
        if (s_windowsThere && !windowsAt) windowsAt = now;
        if (windowsAt && now - windowsAt > 10000) break;

        if (!seen && desktopIsSeen()) mark("desktop seen"), seen = true;
        if (!explorer && GetShellWindow()) mark("desktop of Explorer"), explorer = true;
        HWND tray = FindWindowW(L"Shell_TrayWnd", nullptr);
        if (tray && !taskbar) mark("taskbar"), taskbar = true;
        if (shows && s_hideTaskbar && IsWindowVisible(s_bar.canvas.window) && tray && IsWindowVisible(tray)) // TryMe does the same as soon as it is there
        {
            ShowWindowAsync(tray, SW_HIDE);
            s_taskbarHidden = true;
        }
        if (!shows || s_windowsThere) continue;

        SYSTEMTIME clock;
        GetLocalTime(&clock);
        if (clock.wMinute != s_now.wMinute) drawAll();
        else if (now - numbers > 2000) s_bar.draw(), numbers = now;
        if (s_dock.there && std::any_of(s_dock.icons.begin(), s_dock.icons.end(), [](const Dock::Icon& i) { return i.hops != 0; })) s_dock.draw();
    }
    if (shows)
    {
        hideWindows();
        hideDesktop();
        if (!s_windowsThere) giveTaskbarBack(); // TryMe did not come
    }
    mark(s_windowsThere ? "starter ends" : "starter gives up");
    for (std::thread& one : s_opening) one.join();
    opening.join();
    checking.join();
    keepFiles(files);
    writeFile(s_home + L"start.steps", s_steps);
    ExitProcess(0);
}

#else

// ---- for the tests: the same drawing, into files ------------------------------------------------

static void save(const Canvas& canvas, const std::wstring& path)
{
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    int head[4] = { canvas.x, canvas.y, canvas.w, canvas.h };
    DWORD written;
    WriteFile(file, head, sizeof head, &written, nullptr);
    WriteFile(file, canvas.pixels, canvas.w * canvas.h * 4, &written, nullptr);
    CloseHandle(file);
}

/// Start-check.exe <packed picture> <folder>: draws everything and writes it there; shows nothing.
int wmain(int count, wchar_t** words)
{
    if (count < 3) return 2;
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); // the real one has it in its manifest
    std::ifstream file(words[1], std::ios::binary);
    Sheet sheet({ std::istreambuf_iterator<char>(file), {} });
    if (!sheet.good || !readAll(sheet)) return 1;
    if (!fits()) return 4;
    WNDCLASSW kind{};
    kind.lpfnWndProc = DefWindowProcW;
    for (const wchar_t* name : { L"TryMe Start", L"TryMe Start Part" }) kind.lpszClassName = name, RegisterClassW(&kind);
    s_dock.blurred = false;
    if (!makeAll()) return 3;
    LARGE_INTEGER from, to, second;
    QueryPerformanceFrequency(&second);
    QueryPerformanceCounter(&from);
    drawAll();
    QueryPerformanceCounter(&to);
    wprintf(L"drawn in %.1f ms\n", (to.QuadPart - from.QuadPart) * 1000.0 / second.QuadPart);
    const std::wstring folder = std::wstring(words[2]) + L"\\";
    save(s_bar.canvas, folder + L"bar.raw");
    if (s_dock.there) save(s_dock.canvas, folder + L"dock.raw");
    save(s_desk.top, folder + L"top.raw");
    save(s_desk.corner, folder + L"corner.raw");
    s_desk.days.clear(); // once more without the clock
    for (Desk::Digit& one : s_desk.signs) one.picture = {};
    s_desk.drawCorner();
    save(s_desk.corner, folder + L"shade.raw");
    return 0;
}

#endif
