// drvsetupxp: install the best matching driver per device from a folder or driver pack, on
// Windows XP..11. No arguments = the install window; "scan", "list", "install", "selftest" =
// command line (see Usage). Settings: drvsetup.ini or drvinst.ini beside the exe, as the C# tools.
#include "engine.h"
#include <commctrl.h>
#include <winioctl.h>
#include <commdlg.h>
#include <shlobj.h>
#include <shellapi.h>
#include <algorithm>
#include <cstdio>

#pragma comment(lib, "comctl32.lib")
#pragma comment(lib, "comdlg32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")
#pragma comment(linker, "\"/manifestdependency:type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='*' publicKeyToken='6595b64144ccf1df' language='*'\"")

#include "version.h"
#define APP_VERSION L"" APP_VER_STR

// ------------------------------------------------------------------ settings ---

struct Settings {
    wstring file, source, extractFolder, language;
    bool deleteExtracted = false, autoInstall = false, rebootSilent = false;
    int rebootAfter = -1;
    bool autoExit = false;   // /auto: always ends by closing the window, with a log file and an exit code; not set by the ini's AutoInstall=1
};

// "x\drv" or "..\p.wim:2" against the ini's folder.
static wstring ResolveIni(const wstring& value, const wstring& dir)
{
    if (value.empty()) return value;
    int image;
    wstring file = SplitImageIndex(value, image);
    bool rooted = (file.size() > 1 && file[1] == L':') || (!file.empty() && (file[0] == L'\\' || file[0] == L'/'));
    wstring full = rooted ? FullPath(file) : FullPath(Join(dir, file));
    return image != 1 || file != value ? full + value.substr(file.size()) : full;
}

static Settings LoadSettings()
{
    Settings s;
    wstring dir = ExeDir();
    s.file = Join(dir, L"drvsetup.ini");
    if (!IsFile(s.file)) s.file = Join(dir, L"drvinst.ini");
    std::string bytes;
    if (!ReadWholeFile(s.file, bytes)) return s;
    wstring text = DecodeText(bytes);
    size_t a = 0;
    while (a < text.size()) {
        size_t nl = text.find(L'\n', a);
        wstring line = text.substr(a, nl == wstring::npos ? wstring::npos : nl - a);
        a = nl == wstring::npos ? text.size() : nl + 1;
        size_t eq = line.find(L'=');
        if (eq == wstring::npos) continue;
        auto trim = [](wstring v) { size_t b = v.find_first_not_of(L" \t\r"), e = v.find_last_not_of(L" \t\r"); return b == wstring::npos ? wstring() : v.substr(b, e - b + 1); };
        wstring key = trim(line.substr(0, eq)), value = trim(line.substr(eq + 1));
        bool on = value == L"1" || IEq(value, L"true");
        if (IEq(key, L"Source") || IEq(key, L"LastSource")) s.source = ResolveIni(value, dir);
        else if (IEq(key, L"ExtractFolder")) s.extractFolder = ResolveIni(value, dir);
        else if (IEq(key, L"DeleteExtracted")) s.deleteExtracted = on;
        else if (IEq(key, L"AutoInstall")) s.autoInstall = on;
        else if (IEq(key, L"RebootSilent")) s.rebootSilent = on;
        else if (IEq(key, L"Language")) s.language = value;
        else if (IEq(key, L"RebootAfter")) s.rebootAfter = value.empty() ? -1 : _wtoi(value.c_str());
    }
    return s;
}

// "/auto", "/reboot:N", "/rebootsilent", "/index:<dir>" out of the arguments (they beat the ini).
static vector<wstring> TakeOptions(const vector<wstring>& args, Settings& s)
{
    vector<wstring> rest;
    for (auto& a : args) {
        if (IEq(a, L"/auto")) s.autoInstall = s.autoExit = true;
        else if (IEq(a, L"/rebootsilent")) s.rebootSilent = true;
        else if (a.size() > 8 && IEq(a.substr(0, 8), L"/reboot:")) s.rebootAfter = _wtoi(a.c_str() + 8);
        else if (a.size() > 7 && IEq(a.substr(0, 7), L"/index:")) g_indexDirs.push_back(a.substr(7));
        else rest.push_back(a);
    }
    return rest;
}

// ------------------------------------------------------------------- console ---

static void Out(const wstring& s)
{
    HANDLE h = GetStdHandle(STD_OUTPUT_HANDLE);
    DWORD mode, written;
    wstring t = s + L"\r\n";
    if (GetConsoleMode(h, &mode)) WriteConsoleW(h, t.c_str(), (DWORD)t.size(), &written, nullptr);
    else { std::string u = ToUtf8(t); WriteFile(h, u.data(), (DWORD)u.size(), &written, nullptr); }
}

static void Usage()
{
    Out(L"drvsetupxp " APP_VERSION L" - driver installer for Windows XP..11 (the install part of drvinst)");
    Out(L"  drvsetupxp                      the install window (source from drvsetup.ini / drvinst.ini)");
    Out(L"  drvsetupxp scan                 list devices and their first hardware ID");
    Out(L"  drvsetupxp list <source>        the driver chosen for each device (no install)");
    Out(L"  drvsetupxp install [/reboot:N] <source>   install them (administrator)");
    Out(L"  drvsetupxp selftest");
    Out(L"  <source> = a folder (loose INFs and every .zip/.7z/.wim in it) or one pack (.wim:N = image N)");
    Out(L"  packs are read from indexes\\<pack>.drvidx when fresh (driverpack_creator makes them), else with 7-Zip:");
    Out(L"  7z.exe beside this exe, installed, on PATH, or else the one built in (written to %TEMP% while running)");
    Out(L"  /index:<dir> also looks for indexes there. Window options: /auto /reboot:N /rebootsilent");
    Out(L"  /auto: install without questions, then always close (done or failed); log in logs\\ beside the exe, else %TEMP%");
    Out(L"  ini keys: Source, ExtractFolder (default C:\\drivers), DeleteExtracted, AutoInstall, RebootAfter, RebootSilent");
}

struct Preview {
    vector<DeviceInfo> devices;
    vector<InfRecord> records;
    vector<InfCandidate> hits;
    vector<DriverChoice> choices;   // install first, then by INF path (as drvinst list)
    vector<wstring> errors;
    TargetOs os;
};

static void MakePreview(const wstring& source, Preview& p)
{
    p.os = TargetOs::Current();
    p.devices = Scan(p.os);
    HwidSet present;
    present.Build(p.devices, p.os);
    p.records = ListRecords(source, p.errors);
    p.hits = MatchAll(p.records, present);
    p.choices = ChooseDrivers(p.devices, p.hits);
    std::stable_sort(p.choices.begin(), p.choices.end(), [](const DriverChoice& a, const DriverChoice& b) {
        if (a.install != b.install) return a.install;
        return wcscmp(a.inf->path.c_str(), b.inf->path.c_str()) < 0;
    });
}

static size_t InstallCount(const Preview& p, size_t& devices)
{
    std::set<wstring> infs;
    devices = 0;
    for (auto& c : p.choices) if (c.install) { infs.insert(Upper(c.inf->path)); devices++; }
    return infs.size();
}

static int CmdList(const vector<wstring>& a)
{
    if (a.empty()) { Out(L"usage: drvsetupxp list <folder|.zip|.7z|.wim[:N]>"); return 1; }
    if (!SourceExists(a[0])) { Out(L"ERROR: path not found: " + a[0]); return 2; }
    Preview p;
    MakePreview(a[0], p);
    for (auto& e : p.errors) Out(L"skipped: " + e);
    for (auto& c : p.choices) {
        wstring name = c.device->name;
        while (!name.empty() && iswspace(name.back())) name.pop_back();
        while (!name.empty() && iswspace(name[0])) name.erase(0, 1);
        Out(wstring(c.install ? L"+ " : L"- ") + c.inf->Str() + L"\r\n      for " + name + L": " + c.reason);
    }
    size_t devs, infs = InstallCount(p, devs);
    Out(Fmt(L"--- install %zu INF(s) for %zu device(s); %zu device(s) keep their driver; %zu matching INF(s) in source; target %s%s ---",
            infs, devs, p.choices.size() - devs, p.hits.size(), p.os.Str().c_str(), p.records.empty() ? L"; no .inf in source" : L""));
    return 0;
}

static int CmdScan()
{
    auto devs = Scan(TargetOs::Current());
    for (auto& d : devs) {
        Out(d.name + (d.HasProblem() ? Fmt(L" [PROBLEM cm=%u]", d.errorCode) : L""));
        Out(L"    " + (d.hardwareIds.empty() ? d.deviceId : d.hardwareIds[0]));
    }
    Out(Fmt(L"--- shown %zu; total scanned %zu ---", devs.size(), devs.size()));
    return 0;
}

static void LogToConsole(void*, const wstring& s) { Out(s); }

static int CmdInstall(const vector<wstring>& a, const Settings& s)
{
    if (a.empty()) { Out(L"usage: drvsetupxp install [/reboot:N] <folder|.zip|.7z|.wim[:N]>"); return 1; }
    if (!IsAdmin()) { Out(L"ERROR: driver install requires Administrator. Re-run elevated."); return 2; }
    if (!SourceExists(a[0])) { Out(L"ERROR: path not found: " + a[0]); return 2; }
    Out(L"Installing matching drivers from: " + a[0]);
    Preview p;
    MakePreview(a[0], p);
    for (auto& e : p.errors) Out(L"skipped: " + e);
    size_t devs;
    if (!InstallCount(p, devs)) { Out(L"Nothing to install: this PC already has the same or better drivers."); return 0; }
    InstallSettings is;
    is.extractFolder = s.extractFolder;
    is.deleteExtracted = s.deleteExtracted;
    int installed = 0;
    int rc = InstallSelected(a[0], p.choices, is, LogToConsole, nullptr, installed);
    Out(Fmt(L"--- exit code %d ---", rc));
    if (s.rebootAfter >= 0 && installed > 0) {
        wstring err;
        Out(Reboot(s.rebootAfter, L"PackLoom: restart after installing drivers", err)
            ? Fmt(L"--- restarting in %d s (shutdown /a cancels) ---", s.rebootAfter) : L"reboot failed: " + err);
    }
    return rc;
}

// ------------------------------------------------------------------- window ---

enum { IDC_SOURCE = 100, IDC_FOLDER, IDC_FILE, IDC_PREVIEW, IDC_LIST, IDC_LOG, IDC_INSTALL, IDC_STATUS, IDC_ABOUT, IDC_MODE };
enum { WM_APP_LOG = WM_APP + 1, WM_APP_PREVIEWED, WM_APP_INSTALLED, WM_APP_STEP };

struct App {
    HWND wnd = nullptr, source, folderBtn, fileBtn, list, log, installBtn, status, aboutBtn, modeBtn, overview, specs, specs2;
    bool simple = false;
    HFONT font = nullptr, bold = nullptr;   // bold: the class rows
    Settings settings;
    Preview preview;
    std::map<size_t, InstallStep> steps;   // the install under way: a choice's index -> where it is
    std::set<wstring> unpacked;   // its INFs whose extracting has begun
    std::map<wstring, int> tried;   // TriedKey -> exit code, kept over the search after an install
    std::set<wstring> seen;     // TriedKey of every driver recommended when an install started: not ticked again by itself
    int doneSoFar = 0, failedSoFar = 0, rcSoFar = 0;   // the install the user started and the ones that followed it by themselves, together
    wstring failedNames;
    wstring previewed;          // the source the list shows
    bool busy = false;
    bool autoPending = false;   // /auto or AutoInstall: install right after the first preview
    bool rebootNeeded = false;  // an installed driver said so; off again once a restart is under way
    bool statusFailed = false;  // the status line tells a failure
    bool filling = false;       // ticks being set by code, not by the user
    wstring logFile;            // /auto: the log also goes here, line by line
    int exitCode = 0;
    wstring installResult;      // no result box after an install: the next preview's status line starts with it
} g;

// MessageBox with its buttons renamed for the action ("설치" / "취소"); a CBT hook, so it works on XP too.
static HHOOK g_hook;
static const wchar_t *g_yes, *g_no;
static LRESULT CALLBACK RenameButtons(int code, WPARAM wp, LPARAM lp)
{
    LRESULT r = CallNextHookEx(g_hook, code, wp, lp);
    if (code == HCBT_ACTIVATE) {
        HWND box = (HWND)wp;
        SetDlgItemTextW(box, IDYES, g_yes); SetDlgItemTextW(box, IDOK, g_yes);
        SetDlgItemTextW(box, IDNO, g_no); SetDlgItemTextW(box, IDCANCEL, g_no);
        UnhookWindowsHookEx(g_hook);
        g_hook = nullptr;
    }
    return r;
}
static int Ask(const wstring& text, UINT flags, const wchar_t* yes, const wchar_t* no)
{
    g_yes = yes; g_no = no;
    g_hook = SetWindowsHookExW(WH_CBT, RenameButtons, nullptr, GetCurrentThreadId());
    return MessageBoxW(g.wnd, text.c_str(), L"PackLoom", flags);
}

static void PostLog(const wstring& s) { PostMessageW(g.wnd, WM_APP_LOG, 0, (LPARAM)new wstring(s)); }
static void LogFromWorker(void*, const wstring& s) { PostLog(s); }

static void AppendLog(const wstring& s)
{
    int n = GetWindowTextLengthW(g.log);
    SendMessageW(g.log, EM_SETSEL, n, n);
    wstring t = s + L"\r\n";
    SendMessageW(g.log, EM_REPLACESEL, FALSE, (LPARAM)t.c_str());
    if (g.logFile.empty()) return;
    SYSTEMTIME now;
    GetLocalTime(&now);
    HANDLE f = CreateFileW(g.logFile.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, nullptr, OPEN_ALWAYS, FILE_FLAG_WRITE_THROUGH, nullptr);   // a PC that freezes and is switched off keeps the lines
    if (f == INVALID_HANDLE_VALUE) return;
    std::string u = ToUtf8(Fmt(L"[%02d:%02d:%02d] ", now.wHour, now.wMinute, now.wSecond) + t);
    DWORD written;
    WriteFile(f, u.data(), (DWORD)u.size(), &written, nullptr);
    CloseHandle(f);
}

// /auto: logs\drvsetupxp_<PC>_<time>.log beside the exe, or in %TEMP% when that can't be written (a read-only share).
static void StartLogFile()
{
    wchar_t pc[MAX_COMPUTERNAME_LENGTH + 1] = L"", temp[MAX_PATH] = L"";
    DWORD n = ARRAYSIZE(pc), written;
    GetComputerNameW(pc, &n);
    GetTempPathW(ARRAYSIZE(temp), temp);
    SYSTEMTIME now;
    GetLocalTime(&now);
    wstring name = Fmt(L"drvsetupxp_%s_%04d%02d%02d_%02d%02d%02d.log", pc, now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond);
    for (const wstring& dir : { Join(ExeDir(), L"logs"), wstring(temp) }) {
        MakeDirs(dir);
        HANDLE f = CreateFileW(Join(dir, name).c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, nullptr, OPEN_ALWAYS, 0, nullptr);
        if (f == INVALID_HANDLE_VALUE) continue;
        if (GetLastError() != ERROR_ALREADY_EXISTS) WriteFile(f, "\xEF\xBB\xBF", 3, &written, nullptr);   // two runs in one second share the file
        CloseHandle(f);
        g.logFile = Join(dir, name);
        break;
    }
    AppendLog(Fmt(T(L"[시작] %04d-%02d-%02d %s, 소스: %s"), now.wYear, now.wMonth, now.wDay, pc, g.settings.source.c_str()));
}

// /auto: the end, whatever happened. No more boxes; main returns the code.
static void Finish(int code)
{
    AppendLog(Fmt(T(L"[종료] 종료 코드 %d"), code));
    g.exitCode = code;
    DestroyWindow(g.wnd);
}

// failed: in red (WM_CTLCOLORSTATIC)
static void Status(const wstring& text, bool failed = false)
{
    g.statusFailed = failed;
    SetWindowTextW(g.status, text.c_str());
}

static void SetBusy(bool busy, const wstring& status, bool failed = false)
{
    g.busy = busy;
    for (HWND h : { g.source, g.folderBtn, g.fileBtn, g.installBtn, g.modeBtn }) EnableWindow(h, !busy);
    Status(status, failed);
}

static wstring SourceText()
{
    int n = GetWindowTextLengthW(g.source);
    wstring s((size_t)n + 1, L'\0');
    GetWindowTextW(g.source, &s[0], n + 1);
    s.resize((size_t)n);
    while (!s.empty() && (s.back() == L' ' || s.back() == L'"')) s.pop_back();
    while (!s.empty() && (s[0] == L' ' || s[0] == L'"')) s.erase(0, 1);
    return s;
}

static DWORD WINAPI PreviewThread(LPVOID arg)
{
    wstring* src = (wstring*)arg;
    Preview* p = new Preview();
    MakePreview(*src, *p);
    delete src;
    PostMessageW(g.wnd, WM_APP_PREVIEWED, 0, (LPARAM)p);
    return 0;
}

static void StartPreview()
{
    wstring src = SourceText();
    if (src.empty() || !SourceExists(src)) {
        const wchar_t* next = T(L"폴더... 또는 팩 파일...로 소스를 다시 고르세요.");
        AppendLog(T(L"소스를 찾을 수 없습니다: ") + src);
        if (g.settings.autoExit) { Finish(2); return; }
        Status(T(L"소스를 찾을 수 없습니다. ") + wstring(next), true);
        g.autoPending = false;
        g.installResult.clear();
        return;
    }
    SetBusy(true, T(L"장치를 검색하고 소스를 읽는 중..."));
    AppendLog(T(L"[드라이버 찾기] ") + src);
    SetWindowTextW(g.overview, L"");
    ListView_DeleteAllItems(g.list);
    CloseHandle(CreateThread(nullptr, 0, PreviewThread, new wstring(src), 0, nullptr));
}

// The engine's English reason in a few Korean words (as drvsetup.exe's MainForm.ShortReason).
static wstring ShortReason(const DriverChoice& c)
{
    const wstring& r = c.reason;
    auto starts = [&](const wchar_t* p) { return r.compare(0, wcslen(p), p) == 0; };
    if (starts(L"disk drive")) return T(L"디스크는 Windows 드라이버를 유지 (자동으로 고르지 않음)");
    if (starts(L"storage controller")) return T(L"저장장치 컨트롤러가 정상이라 유지 (자동으로 고르지 않음)");
    if (starts(L"no driver installed") || c.device->errorCode == 28) return T(L"드라이버가 없어 설치");
    if (starts(L"device has a problem")) return Fmt(T(L"장치에 문제가 있어 설치 (코드 %u)"), c.device->errorCode);
    if (starts(L"basic display driver")) return T(L"기본 디스플레이 드라이버만 있어 설치");
    if (starts(L"current driver's rank unknown")) return T(L"지금 드라이버를 알 수 없어 유지");
    if (starts(L"current driver ranks same or better")) return T(L"지금 드라이버가 같거나 더 맞아 유지");
    if (starts(L"better rank, but catalog not signed")) return T(L"더 맞지만 이 Windows용 서명이 없어 유지");
    if (starts(L"better rank than current driver")) return T(L"지금 드라이버보다 더 맞아 설치");
    size_t cut = r.find(L" [");
    return cut != wstring::npos && cut > 0 ? r.substr(0, cut) : r;
}

// The tooltip's last line: what Windows calls the device now, when the list shows the new driver's name ("" = the same).
static wstring NameNow(const DriverChoice& c)
{
    wstring now = c.device->name;
    while (!now.empty() && iswspace(now.back())) now.pop_back();
    while (!now.empty() && iswspace(now[0])) now.erase(0, 1);
    return now == c.name ? L"" : L"\r\n" + (T(L"지금 이름: ") + now);
}

// "x.inf · 10.0.1 → 11.2.3" for the tooltip ("pack.7z|dir/x.inf" -> x.inf).
static wstring InfLine(const DriverChoice& c)
{
    const wstring& p = c.inf->path;
    size_t cut = p.find_last_of(L"/\\|");
    const DeviceInfo& d = *c.device;
    return (cut == wstring::npos ? p : p.substr(cut + 1)) + L" · "
         + (!d.driverInf.empty() && !d.driverVersion.empty() ? d.driverVersion + L" → " : L"") + c.inf->version.Str();
}

static LPARAM RowParam(int i)   // a choice's index, -1 = a class row
{
    LVITEMW it = {};
    it.mask = LVIF_PARAM;
    it.iItem = i;
    ListView_GetItem(g.list, &it);
    return it.lParam;
}

static int AddRow(int row, const wstring& text, LPARAM param, const vector<wstring>& cells)
{
    LVITEMW it = {};
    it.mask = LVIF_TEXT | LVIF_PARAM | LVIF_INDENT;
    it.iItem = row;
    it.iIndent = param >= 0 ? 20 : 0;   // a device under its class row: the check box steps in (units: the 1 px small images)
    it.pszText = const_cast<wchar_t*>(text.c_str());
    it.lParam = param;
    int i = ListView_InsertItem(g.list, &it);
    for (size_t k = 0; k < cells.size(); k++) ListView_SetItemText(g.list, i, (int)k + 1, const_cast<wchar_t*>(cells[k].c_str()));
    return i;
}

static bool IsDiskRow(int i) { return OnlyByHand(*g.preview.choices[(size_t)RowParam(i)].device); }

// A class row is ticked when every device under it is. Ticking a class leaves disks out, so they count only in a class of disks alone.
static void SyncClassTicks()
{
    bool was = g.filling;
    g.filling = true;
    int n = ListView_GetItemCount(g.list);
    for (int i = 0; i < n; i++) {
        if (RowParam(i) >= 0) continue;
        bool others = false, all = true, disks = true;
        for (int j = i + 1; j < n && RowParam(j) >= 0; j++) {
            bool on = ListView_GetCheckState(g.list, j) != 0;
            if (IsDiskRow(j)) disks = disks && on;
            else { others = true; all = all && on; }
        }
        ListView_SetCheckState(g.list, i, others ? all : disks);
    }
    g.filling = was;
}

static int CompareText(const wstring& a, const wstring& b)
{
    return CompareStringW(LOCALE_USER_DEFAULT, NORM_IGNORECASE, a.c_str(), -1, b.c_str(), -1) - CSTR_EQUAL;
}

static wstring TriedKey(const DriverChoice& c) { return Upper(c.device->deviceId + L"|" + c.inf->path); }

// A driver still recommended right after this window installed it says so, and is not ticked again.
static wstring Verdict(const DriverChoice& c)
{
    if (!c.install) return T(L"지금 드라이버 유지 권장");
    auto at = g.tried.find(TriedKey(c));
    if (at == g.tried.end()) return T(L"설치 권장");
    return at->second == 0 ? T(L"적용 안 됨") : at->second == 3010 ? T(L"재부팅 후 적용") : Fmt(T(L"설치 실패 (코드 %d)"), at->second);
}

// As drvsetup.exe: the drivers were looked up, nothing is ticked and nothing recommended is left untried. 설치 is then 마침, which closes.
static bool NothingLeft()
{
    if (g.previewed.empty() || !IEq(g.previewed, SourceText())) return false;
    for (int i = ListView_GetItemCount(g.list) - 1; i >= 0; i--) {
        LPARAM k = RowParam(i);
        if (k < 0) continue;
        const DriverChoice& c = g.preview.choices[(size_t)k];
        if (ListView_GetCheckState(g.list, i) || (c.install && !g.seen.count(TriedKey(c)))) return false;
    }
    return true;
}

static void UpdateInstallButton()
{
    if (!g.installBtn) return;
    SetWindowTextW(g.installBtn, NothingLeft() ? T(L"마침") : g.simple ? T(L"드라이버 설치") : T(L"설치"));
    if (g.previewed.empty() || !IEq(g.previewed, SourceText())) { SetWindowTextW(g.overview, L""); return; }
    int fresh = 0, change = 0;
    for (int i = 0; i < ListView_GetItemCount(g.list); ++i) {
        int k = (int)RowParam(i);
        if (k < 0 || !ListView_GetCheckState(g.list, i)) continue;
        if (g.preview.choices[(size_t)k].device->driverInf.empty()) ++fresh;
        else ++change;
    }
    SetWindowTextW(g.overview, Fmt(T(L"선택 %d개    ·    신규 설치 %d개    ·    기존 드라이버 변경 %d개"), fresh + change, fresh, change).c_str());
}

// As drvsetup.exe: a row per device class ("디스플레이 어댑터 (2)") with its devices under it, one line each;
// the INF, versions and a short reason are in the tooltip (LVN_GETINFOTIP).
static void FillList()
{
    g.filling = true;
    ListView_DeleteAllItems(g.list);
    g.steps.clear();
    auto& ch = g.preview.choices;
    vector<size_t> order(ch.size());
    std::map<wstring, size_t> counts;
    for (size_t i = 0; i < ch.size(); i++) { order[i] = i; counts[ch[i].device->className]++; }
    std::stable_sort(order.begin(), order.end(), [&](size_t x, size_t y) {
        const DriverChoice &a = ch[x], &b = ch[y];
        int c = CompareText(a.device->className, b.device->className);
        if (c) return c < 0;
        if (a.install != b.install) return a.install;
        if (a.device->HasProblem() != b.device->HasProblem()) return a.device->HasProblem();
        return CompareText(a.name, b.name) < 0;
    });
    int row = 0;
    const wstring* cls = nullptr;
    for (size_t k : order) {
        const DriverChoice& c = ch[k];
        if (!cls || *cls != c.device->className) {
            cls = &c.device->className;
            AddRow(row++, Fmt(L"%s (%zu)", cls->c_str(), counts[*cls]), -1, {});
        }
        int i = AddRow(row++, c.name, (LPARAM)k,
                       { Verdict(c), c.device->driverVersion, c.inf->version.Str(), c.inf->Str() });
        ListView_SetCheckState(g.list, i, c.install && !g.seen.count(TriedKey(c)));
    }
    SyncClassTicks();
    g.filling = false;
    UpdateInstallButton();
}

struct InstallJob { wstring source; vector<DriverChoice> chosen; InstallSettings settings; int rc = 0, installed = 0; };

struct StepNote { wstring inf; InstallStep step; int rc; };

static void StepFromWorker(void*, const wstring& inf, InstallStep step, int rc) { PostMessageW(g.wnd, WM_APP_STEP, 0, (LPARAM)new StepNote{ inf, step, rc }); }

// As drvsetup.exe: the row being installed stands out (NM_CUSTOMDRAW), a done one leaves the list, a failed one stays in red.
static void ShowStep(const StepNote& s)
{
    wstring names, text = s.step == StepWaiting ? T(L"대기 중") : s.step == StepExtracting ? T(L"푸는 중...") : s.step == StepExtracted ? T(L"압축 해제됨") : s.step == StepInstalling ? T(L"설치 중...") : Fmt(T(L"설치 실패 (코드 %d)"), s.rc);
    std::set<wstring> seen;
    for (auto& k : g.steps) {
        const DriverChoice& c = g.preview.choices[k.first];
        if (c.inf->path != s.inf) continue;
        k.second = s.step;
        if (s.step >= StepDone) g.tried[TriedKey(c)] = s.rc;
        if (seen.insert(c.name).second) names += (names.empty() ? L"" : L", ") + c.name;
    }
    g.filling = true;
    SendMessageW(g.list, WM_SETREDRAW, FALSE, 0);
    int left = 0;   // devices under the class row above, counted from the bottom
    for (int i = ListView_GetItemCount(g.list) - 1; i >= 0; i--) {
        LPARAM k = RowParam(i);
        if (k < 0) {
            if (!left) { ListView_DeleteItem(g.list, i); continue; }
            wchar_t head[300] = L"";
            ListView_GetItemText(g.list, i, 0, head, ARRAYSIZE(head));
            wstring h = head;
            h = h.substr(0, h.rfind(L'(')) + Fmt(L"(%d)", left);
            ListView_SetItemText(g.list, i, 0, &h[0]);
            left = 0;
            continue;
        }
        if (g.preview.choices[(size_t)k].inf->path == s.inf && g.steps.count((size_t)k)) {
            if (s.step == StepDone) { ListView_DeleteItem(g.list, i); continue; }
            ListView_SetItemText(g.list, i, 1, &text[0]);
        }
        left++;
    }
    for (int i = 0; s.step == StepInstalling && i < ListView_GetItemCount(g.list); i++) {
        auto at = g.steps.find((size_t)RowParam(i));
        if (at != g.steps.end() && at->second == StepInstalling) { ListView_EnsureVisible(g.list, i, FALSE); break; }
    }
    SendMessageW(g.list, WM_SETREDRAW, TRUE, 0);
    InvalidateRect(g.list, nullptr, TRUE);
    g.filling = false;
    SyncClassTicks();
    size_t ended = std::count_if(g.steps.begin(), g.steps.end(), [](const std::pair<const size_t, InstallStep>& k) { return k.second >= StepDone; });
    size_t now = std::min(g.steps.size(), ended + 1), unpacked = 0;
    // Packs are extracted while others install: the status line goes by the install, and by the extracting only when that is all there is.
    if (s.step == StepExtracting) g.unpacked.insert(s.inf);
    if (s.step == StepDone && s.rc == 3010) g.rebootNeeded = true;
    bool extracting = false, installing = false;
    for (auto& k : g.steps) {
        extracting |= k.second == StepExtracting;
        installing |= k.second == StepInstalling;
        unpacked += g.unpacked.count(g.preview.choices[k.first].inf->path);
    }
    if (extracting && !installing) Status(Fmt(T(L"드라이버를 푸는 중 (%zu/%zu)... 큰 드라이버 팩은 몇 분 걸릴 수 있습니다."), unpacked, g.steps.size()));
    else if (s.step == StepInstalling) Status(Fmt(T(L"설치 중 (%zu/%zu): %s"), now, g.steps.size(), names.c_str()));
}

static DWORD WINAPI InstallThread(LPVOID arg)
{
    InstallJob* job = (InstallJob*)arg;
    job->rc = InstallSelected(job->source, job->chosen, job->settings, LogFromWorker, nullptr, job->installed);
    PostMessageW(g.wnd, WM_APP_INSTALLED, 0, (LPARAM)job);
    return 0;
}

// followUp: the window goes on by itself with what the last install brought up
static void StartInstall(bool followUp)
{
    if (g.previewed.empty() || !IEq(g.previewed, SourceText())) { StartPreview(); return; }
    InstallJob* job = new InstallJob();
    job->source = g.previewed;
    job->settings.extractFolder = g.settings.extractFolder;
    job->settings.deleteExtracted = g.settings.deleteExtracted;
    job->settings.step = StepFromWorker;
    if (g.settings.autoExit) job->settings.infTimeoutMs = 15 * 60 * 1000;
    int n = ListView_GetItemCount(g.list);
    for (int i = 0; i < n; i++) {
        LPARAM k = RowParam(i);
        if (k < 0) continue;   // a class row
        DriverChoice c = g.preview.choices[(size_t)k];
        c.install = ListView_GetCheckState(g.list, i) != 0;   // the user's ticks decide
        job->chosen.push_back(c);
    }
    size_t ticked = std::count_if(job->chosen.begin(), job->chosen.end(), [](const DriverChoice& c) { return c.install; });
    if (!ticked) {
        delete job;
        if (g.autoPending) {
            AppendLog(T(L"설치할 드라이버가 없어 끝냅니다."));
            if (g.settings.autoExit) Finish(g.preview.records.empty() || !g.preview.errors.empty() ? 1 : 0);   // an empty or unreadable source is no success
            else DestroyWindow(g.wnd);
        }
        else Status(T(L"체크한 장치가 없습니다. 설치할 장치를 체크하세요."), true);
        return;
    }
    if (!IsAdmin()) {
        delete job;
        const wchar_t* next = T(L"관리자 계정으로 drvsetupxp를 다시 실행하세요.");
        AppendLog(T(L"드라이버를 설치하려면 관리자 권한이 필요합니다."));
        if (g.settings.autoExit) { Finish(2); return; }
        Status(T(L"관리자 권한이 없어 설치하지 못했습니다. ") + wstring(next), true);
        g.autoPending = false;
        return;
    }
    if (!followUp) { g.doneSoFar = g.failedSoFar = g.rcSoFar = 0; g.failedNames.clear(); }
    for (auto& c : g.preview.choices) if (c.install) g.seen.insert(TriedKey(c));
    SetBusy(true, T(L"설치 중... (큰 드라이버 팩은 몇 분 걸릴 수 있습니다)"));
    AppendLog(Fmt(T(L"[설치] %s (체크한 장치 %zu개)"), job->source.c_str(), ticked));
    g.steps.clear();
    g.unpacked.clear();
    for (int i = 0; i < n; i++) {
        LPARAM k = RowParam(i);
        if (k < 0 || !ListView_GetCheckState(g.list, i)) continue;
        g.steps[(size_t)k] = StepWaiting;
        ListView_SetItemText(g.list, i, 1, const_cast<wchar_t*>(T(L"대기 중")));
    }
    CloseHandle(CreateThread(nullptr, 0, InstallThread, job, 0, nullptr));
}

// How many devices the install went well for, and which ones it did not.
static wstring Outcome()
{
    int &done = g.doneSoFar, &failed = g.failedSoFar;
    wstring& names = g.failedNames;
    for (auto& k : g.steps) {
        if (k.second == StepDone) done++;
        if (k.second == StepFailed && ++failed <= 10) names += (names.empty() ? L"" : L", ") + g.preview.choices[k.first].name;
    }
    if (done + failed == 0) return L"";
    return L"\n\n" + Fmt(T(L"장치 %d개 성공, %d개 실패."), done, failed)
         + (failed ? L" " + (T(L"실패한 장치: ") + names) + (failed > 10 ? L", ..." : L"") : L"");
}

static void Installed(InstallJob* job)
{
    job->rc = g.rcSoFar = Worse(g.rcSoFar, job->rc);
    bool ok = job->rc == 0 || job->rc == 3010;
    wstring result = job->rc == 0 ? T(L"완료") : job->rc == 3010 ? T(L"완료 (재부팅 필요)") : Fmt(T(L"실패 또는 일부 실패 (코드 %d)"), job->rc);
    const wstring outcome = Outcome();
    wstring line = result + (outcome.empty() ? L"" : L". " + outcome.substr(2));
    AppendLog(L"  → " + line);
    if (!ok) AppendLog(T(L"로그의 실패 줄을 보고, 드라이버 소스 파일과 풀어놓을 폴더의 빈 공간을 확인한 뒤 '설치'를 다시 누르세요."));
    SetBusy(false, result);
    g.autoPending = false;
    int installed = job->installed, rc = job->rc;
    delete job;
    if (g.settings.rebootAfter >= 0 && installed > 0) {
        wstring err;
        if (Reboot(g.settings.rebootAfter, T(L"PackLoom: 드라이버 설치 후 재부팅"), err)) {
            AppendLog(Fmt(T(L"  → %d초 뒤 재부팅합니다."), g.settings.rebootAfter));
            g.rebootNeeded = false;   // the box below asks; 마침 need not again
            if (g.settings.autoExit) { Finish(rc); return; }
            if (g.settings.rebootSilent) { DestroyWindow(g.wnd); return; }
            if (Ask(Fmt(T(L"설치 결과: %s\n\n%d초 뒤 재부팅합니다. 재부팅하지 않으려면 '재부팅 취소'를 누르세요."), (result + outcome).c_str(), g.settings.rebootAfter),
                    MB_OKCANCEL | MB_ICONINFORMATION, T(L"재부팅"), T(L"재부팅 취소")) == IDCANCEL) {
                if (CancelReboot()) AppendLog(T(L"  → 재부팅을 취소했습니다."));
                else {
                    AppendLog(T(L"  → 재부팅 취소 실패 (이미 시작됨?)"));
                    MessageBoxW(g.wnd, T(L"재부팅을 취소하지 못했습니다. 이미 시작됐을 수 있으니 열려 있는 작업을 바로 저장하세요."), L"PackLoom", MB_ICONWARNING);
                }
                StartPreview();   // as drvsetup.exe: show what changed, and 마침 when nothing is left
            }
            return;
        }
        AppendLog(T(L"재부팅을 예약하지 못했습니다: ") + err);
        line += L" " + wstring(T(L"재부팅을 예약하지 못했습니다. 드라이버를 마저 적용하려면 Windows를 직접 다시 시작하세요."));
    }
    if (g.settings.autoExit) { Finish(rc); return; }
    g.installResult = line;   // the preview rewrites the status line
    StartPreview();   // show what changed
}

// 마침: when an installed driver needs a restart, the user picks: restart now, or just close.
static void CloseOrReboot()
{
    wstring err;
    if (g.rebootNeeded
        && Ask(T(L"설치한 드라이버를 적용하려면 재부팅해야 합니다. 지금 재부팅할까요?\n\n재부팅하려면 열려 있는 작업을 먼저 저장하세요."),
               MB_YESNO | MB_ICONQUESTION, T(L"지금 재부팅"), T(L"그냥 종료")) == IDYES
        && !Reboot(0, T(L"PackLoom: 드라이버 설치 후 재부팅"), err, false)) {
        AppendLog(err);
        Status(T(L"재부팅하지 못했습니다. 드라이버를 마저 적용하려면 Windows를 직접 다시 시작하세요."), true);
        return;
    }
    DestroyWindow(g.wnd);
}

static void BrowseFolder()
{
    BROWSEINFOW bi = {};
    bi.hwndOwner = g.wnd;
    bi.lpszTitle = T(L"드라이버 폴더 (팩 파일이 든 폴더도 됩니다)");
    bi.ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE;
    PIDLIST_ABSOLUTE id = SHBrowseForFolderW(&bi);
    if (!id) return;
    wchar_t path[MAX_PATH];
    if (SHGetPathFromIDListW(id, path)) { SetWindowTextW(g.source, path); StartPreview(); }
    CoTaskMemFree(id);
}

static void BrowseFile()
{
    wchar_t path[MAX_PATH * 2] = L"";
    OPENFILENAMEW of = { sizeof(of) };
    of.hwndOwner = g.wnd;
    const wstring nul(1, L'\0');
    const wstring filter = T(L"드라이버 팩 (*.7z;*.zip;*.wim)") + nul + L"*.7z;*.zip;*.wim" + nul + T(L"모든 파일") + nul + L"*.*" + nul;
    of.lpstrFilter = filter.c_str();
    of.lpstrFile = path;
    of.nMaxFile = ARRAYSIZE(path);
    of.Flags = OFN_FILEMUSTEXIST | OFN_HIDEREADONLY;
    if (GetOpenFileNameW(&of)) { SetWindowTextW(g.source, path); StartPreview(); }
}

// Keep the installer usable on XP when newer memory and storage queries are unavailable.
static wstring MachineValue(const wchar_t* path, const wchar_t* name)
{
    HKEY key;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, path, 0, KEY_READ, &key) != ERROR_SUCCESS) return L"";
    wchar_t value[256] = {};
    DWORD bytes = sizeof(value) - sizeof(wchar_t), type = 0;
    LONG result = RegQueryValueExW(key, name, nullptr, &type, (BYTE*)value, &bytes);
    RegCloseKey(key);
    return result == ERROR_SUCCESS && type == REG_SZ ? value : L"";
}

static const wchar_t* DriveMedia()
{
    const wchar_t* unknown = T(L"확인 불가");
    HANDLE h = CreateFileW(L"\\\\.\\C:", 0, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return unknown;
    STORAGE_DEVICE_NUMBER number = {};
    DWORD bytes = 0;
    BOOL ok = DeviceIoControl(h, IOCTL_STORAGE_GET_DEVICE_NUMBER, nullptr, 0, &number, sizeof(number), &bytes, nullptr);
    CloseHandle(h);
    if (!ok || bytes < sizeof(number) || number.DeviceType != FILE_DEVICE_DISK) return unknown;
    h = CreateFileW(Fmt(L"\\\\.\\PhysicalDrive%u", number.DeviceNumber).c_str(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return unknown;
    DWORD query[] = { 7, 0, 0 }; // StorageDeviceSeekPenaltyProperty, PropertyStandardQuery
    struct { DWORD version, size; BOOLEAN penalty; } seek = {};
    ok = DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, query, sizeof(query), &seek, sizeof(seek), &bytes, nullptr);
    CloseHandle(h);
    return ok && bytes >= 9 && seek.size >= 9 ? (seek.penalty ? L"HDD" : L"SSD") : unknown;
}

static wstring SystemSummary()
{
    const wchar_t* unknown = T(L"확인 불가");
    wstring cpu = MachineValue(L"HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", L"ProcessorNameString");
    ULONGLONG kb = 0;
    typedef BOOL (WINAPI *RamFn)(PULONGLONG);
    auto installed = (RamFn)GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "GetPhysicallyInstalledSystemMemory");
    if (!installed || !installed(&kb)) {
        MEMORYSTATUSEX ms = { sizeof(ms) };
        if (GlobalMemoryStatusEx(&ms)) kb = ms.ullTotalPhys / 1024;
    }
    wstring gpu, fallback;
    DISPLAY_DEVICEW dd = { sizeof(dd) };
    for (DWORD i = 0; EnumDisplayDevicesW(nullptr, i, &dd, 0); ++i) {
        if (dd.StateFlags & DISPLAY_DEVICE_MIRRORING_DRIVER) continue;
        if (fallback.empty()) fallback = dd.DeviceString;
        if (_wcsnicmp(dd.DeviceID, L"PCI\\", 4)) continue;
        if (!gpu.empty() && gpu.find(dd.DeviceString) != wstring::npos) continue;
        if (!gpu.empty()) gpu += L" + ";
        gpu += dd.DeviceString;
    }
    if (gpu.empty()) gpu = fallback;
    ULARGE_INTEGER avail = {}, total = {};
    wstring drive = unknown;
    if (GetDriveTypeW(L"C:\\") == DRIVE_FIXED && GetDiskFreeSpaceExW(L"C:\\", &avail, &total, nullptr))
        drive = Fmt(L"%s  %s %.1f / %.1f GB", DriveMedia(), T(L"여유 / 전체"), avail.QuadPart / 1073741824., total.QuadPart / 1073741824.);
    const wchar_t* path = L"SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";
    TargetOs os = TargetOs::Current();
    wstring name = MachineValue(path, L"ProductName");
    if (os.productType == 1 && os.major == 10) name = os.build >= 22000 ? L"Windows 11" : L"Windows 10";
    wstring release = MachineValue(path, L"DisplayVersion");
    return L"CPU  " + (cpu.empty() ? unknown : cpu) + L"     |     RAM  " + (kb ? Fmt(L"%.1f GB", kb / 1048576.) : unknown)
         + L"     |     GPU  " + (gpu.empty() ? unknown : gpu) + L"\r\nC:  " + drive + L"     |     OS  "
         + (name.empty() ? L"Windows" : name) + L" " + release + Fmt(L"  (%d)  ", os.build) + (os.arch == L"amd64" ? L"x64" : os.arch);
}

// One label per line: a static with SS_ENDELLIPSIS draws a single line and drops the line break.
static void ShowSpecs()
{
    wstring all = SystemSummary();
    size_t at = all.find(L"\r\n");
    SetWindowTextW(g.specs, all.substr(0, at).c_str());
    SetWindowTextW(g.specs2, all.substr(at + 2).c_str());
}

static void Layout(int w, int h)
{
    const int m = 8, rowH = 24, btnW = 80, logH = 150;
    MoveWindow(g.source, m, m, w - 2 * btnW - 4 * m, rowH, TRUE);
    MoveWindow(g.folderBtn, w - 2 * btnW - 2 * m, m, btnW, rowH, TRUE);
    MoveWindow(g.fileBtn, w - btnW - m, m, btnW, rowH, TRUE);
    int specTop = m + rowH + m, modeTop = specTop + 44;
    MoveWindow(g.specs, m, specTop, w - 2*m, 20, TRUE);
    MoveWindow(g.specs2, m, specTop + 21, w - 2*m, 20, TRUE);
    int listTop = modeTop + rowH + m, bottomTop = h - m - rowH;
    MoveWindow(g.modeBtn, w - 136, modeTop, 128, rowH, TRUE);
    MoveWindow(g.overview, m, g.simple ? h / 2 - 46 : modeTop + 3, g.simple ? w - 2*m : w - 152, rowH, TRUE);
    MoveWindow(g.list, m, listTop, w - 2 * m, bottomTop - logH - 2 * m - listTop, TRUE);
    MoveWindow(g.log, m, bottomTop - logH - m, w - 2 * m, logH, TRUE);
    MoveWindow(g.status, m, bottomTop + 4, w - 2 * btnW - 4 * m, rowH - 4, TRUE);
    MoveWindow(g.aboutBtn, w - 2 * btnW - 2 * m, bottomTop, btnW, rowH, TRUE);
    if (g.simple) MoveWindow(g.installBtn, (w - 240) / 2, h / 2, 240, 46, TRUE);
    else MoveWindow(g.installBtn, w - btnW - m, bottomTop, btnW, rowH, TRUE);
}

// The list keeps a row's tooltip up anywhere on that row: close it when the mouse leaves the cell.
// The row comes from the row height, not a hit test: while a tooltip is up the list counts the rows the tip covers as its own row.
// TTM_POP alone does not do: the list shows the tip again on the next mouse move. Off and on resets it to wait for a fresh hover.
static LRESULT CALLBACK ListProc(HWND h, UINT m, WPARAM w, LPARAM l, UINT_PTR, DWORD_PTR)
{
    static int hotRow = -1, hotCol = -1;
    if (m == WM_MOUSEMOVE || m == WM_MOUSELEAVE) {
        int row = -1, col = -1, n = ListView_GetItemCount(h);
        if (m == WM_MOUSEMOVE && n > 0) {
            int y = (short)HIWORD(l), top = ListView_GetTopIndex(h);
            RECT r = {};
            ListView_GetItemRect(h, top, &r, LVIR_BOUNDS);
            int height = r.bottom - r.top;
            if (height > 0 && y >= r.top && top + (y - r.top) / height < n) row = top + (y - r.top) / height;
            LVHITTESTINFO hit = {};
            hit.pt.x = (short)LOWORD(l); hit.pt.y = y;
            if (row >= 0 && ListView_SubItemHitTest(h, &hit) >= 0) col = hit.iSubItem;
        }
        HWND tip = ListView_GetToolTips(h);
        if ((row != hotRow || col != hotCol) && tip) { SendMessageW(tip, TTM_ACTIVATE, FALSE, 0); SendMessageW(tip, TTM_ACTIVATE, TRUE, 0); }
        hotRow = row; hotCol = col;
    }
    return DefSubclassProc(h, m, w, l);
}

static LRESULT CALLBACK AboutProc(HWND h, UINT m, WPARAM w, LPARAM l, UINT_PTR, DWORD_PTR)
{
    if (m == WM_KEYDOWN && w == VK_ESCAPE) { DestroyWindow(h); return 0; }
    return DefSubclassProc(h, m, w, l);
}

// The program's license and 7-Zip's: a read-only edit box as a window of its own, beside the main one.
static void ShowAbout()
{
    static HWND open = nullptr;
    if (open && IsWindow(open)) { SetForegroundWindow(open); return; }
    wstring raw = wstring(L"PackLoom (drvsetupxp " APP_VERSION L")\nCopyright (C) 2026 Zerojinny\n\n")
        + T(L"자유 소프트웨어입니다. GNU GPL 버전 3 또는 그 이후 버전의 조건으로 쓰고, 고치고, 다시 배포할 수 있습니다. 아무 보증도 하지 않습니다.") + L"\n\n"
        + T(L"소스 코드: ") + L"https://github.com/Zerojinny/PackLoom\n\n"
        + T(L"함께 쓴 프로젝트: Snappy Driver Installer Origin (GPL 3 이상), 7-Zip (LGPL, 일부는 unRAR 제한과 BSD), zlib의 puff (drvsetupxp만, zlib 라이선스)") + L"\n\n\n"
        + ResourceText(705) + L"\n\n" + ResourceText(703);
    wstring text;
    for (wchar_t c : raw) { if (c == L'\n') text += L"\r\n"; else if (c != L'\r') text += c; }
    RECT r = {};
    GetWindowRect(g.wnd, &r);
    open = CreateWindowExW(0, L"EDIT", (wstring(L"PackLoom - ") + T(L"정보 및 라이선스")).c_str(),
                           WS_POPUPWINDOW | WS_CAPTION | WS_THICKFRAME | WS_VSCROLL | ES_MULTILINE | ES_READONLY | ES_AUTOVSCROLL,
                           r.left + 40, r.top + 40, 680, 560, g.wnd, nullptr, GetModuleHandleW(nullptr), nullptr);
    if (!open) return;
    SetWindowSubclass(open, AboutProc, 1, 0);
    SendMessageW(open, WM_SETFONT, (WPARAM)g.font, FALSE);
    SendMessageW(open, EM_SETLIMITTEXT, 0, 0);
    SendMessageW(open, EM_REPLACESEL, FALSE, (LPARAM)text.c_str());   // not WM_SETTEXT: that is also its title
    SendMessageW(open, EM_SETSEL, 0, 0);
    SendMessageW(open, EM_SCROLLCARET, 0, 0);
    ShowWindow(open, SW_SHOW);
}

static LRESULT CALLBACK WndProc(HWND wnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg) {
    case WM_CREATE: {
        g.wnd = wnd;
        NONCLIENTMETRICSW ncm = { sizeof(ncm) };
        SystemParametersInfoW(SPI_GETNONCLIENTMETRICS, sizeof(ncm), &ncm, 0);
        g.font = CreateFontIndirectW(&ncm.lfMessageFont);
        ncm.lfMessageFont.lfWeight = FW_BOLD;
        g.bold = CreateFontIndirectW(&ncm.lfMessageFont);
        HINSTANCE inst = ((CREATESTRUCTW*)lp)->hInstance;
        auto make = [&](const wchar_t* cls, const wchar_t* text, DWORD style, DWORD ex, int id) {
            HWND h = CreateWindowExW(ex, cls, text, WS_CHILD | WS_VISIBLE | style, 0, 0, 10, 10, wnd, (HMENU)(INT_PTR)id, inst, nullptr);
            SendMessageW(h, WM_SETFONT, (WPARAM)g.font, TRUE);
            return h;
        };
        g.source = make(L"EDIT", g.settings.source.c_str(), WS_TABSTOP | ES_AUTOHSCROLL, WS_EX_CLIENTEDGE, IDC_SOURCE);
        g.folderBtn = make(L"BUTTON", T(L"폴더..."), WS_TABSTOP, 0, IDC_FOLDER);
        g.fileBtn = make(L"BUTTON", T(L"팩 파일..."), WS_TABSTOP, 0, IDC_FILE);
        g.list = make(WC_LISTVIEWW, L"", WS_TABSTOP | LVS_REPORT | LVS_SHOWSELALWAYS, WS_EX_CLIENTEDGE, IDC_LIST);
        ListView_SetExtendedListViewStyle(g.list, LVS_EX_CHECKBOXES | LVS_EX_FULLROWSELECT | LVS_EX_GRIDLINES | LVS_EX_INFOTIP);
        SetWindowSubclass(g.list, ListProc, 1, 0);
        // 1 px wide small images: one indent unit per pixel, so a device row's iIndent of 20 moves its check box by 20 px.
        ListView_SetImageList(g.list, ImageList_Create(1, 1, ILC_COLOR32, 1, 0), LVSIL_SMALL);
        // No 고급 button here, so 고른 드라이버 stays a column (keyboard users can read it); the reason is in the tooltip.
        const wchar_t* cols[] = { T(L"장치"), T(L"판단"), T(L"현재 버전"), T(L"설치할 버전"), T(L"고른 드라이버 (날짜, 버전)") };
        int widths[] = { 330, 165, 155, 155, 420 };   // no 상태: see MainForm.cs
        for (int i = 0; i < 5; i++) {
            LVCOLUMNW c = {};
            c.mask = LVCF_TEXT | LVCF_WIDTH;
            c.pszText = (LPWSTR)cols[i];
            c.cx = widths[i];
            ListView_InsertColumn(g.list, i, &c);
        }
        g.log = make(L"EDIT", L"", WS_VSCROLL | ES_MULTILINE | ES_READONLY | ES_AUTOVSCROLL, WS_EX_CLIENTEDGE, IDC_LOG);
        g.status = make(L"STATIC", L"", SS_LEFTNOWORDWRAP | SS_ENDELLIPSIS, 0, IDC_STATUS);
        g.aboutBtn = make(L"BUTTON", T(L"정보"), WS_TABSTOP, 0, IDC_ABOUT);
        g.specs = make(L"STATIC", L"", SS_LEFT | SS_NOPREFIX | SS_ENDELLIPSIS, 0, 0);
        g.specs2 = make(L"STATIC", L"", SS_LEFT | SS_NOPREFIX | SS_ENDELLIPSIS, 0, 0);
        ShowSpecs();
        g.modeBtn = make(L"BUTTON", T(L"간편 모드"), WS_TABSTOP, 0, IDC_MODE);
        g.overview = make(L"STATIC", L"", SS_CENTER | SS_CENTERIMAGE, 0, 0);
        SendMessageW(g.overview, WM_SETFONT, (WPARAM)g.bold, TRUE);
        g.installBtn = make(L"BUTTON", T(L"설치"), WS_TABSTOP, 0, IDC_INSTALL);
        if (g.settings.autoExit) {
            g.exitCode = ERROR_CANCELLED;   // unless Finish says otherwise: the window was closed by hand
            StartLogFile();
        }
        wstring os = TargetOs::Current().Str();
        AppendLog(L"drvsetupxp " APP_VERSION L" · " + os + (IsAdmin() ? L"" : T(L" · 관리자 아님: 설치할 수 없습니다")));
        if (IsWow64()) AppendLog(T(L"주의: 64비트 Windows에서는 x64 빌드로 설치하세요 (32비트 빌드는 드라이버 찾기만 됩니다)."));
        // As drvsetup.exe: no 드라이버 찾기 button; they are found at start, after an install, and when the source is picked
        // (폴더... / 팩 파일..., or Enter in the source box).
        if (!g.settings.source.empty()) PostMessageW(wnd, WM_COMMAND, IDC_PREVIEW, 0);
        else Status(T(L"드라이버 폴더나 팩 파일을 고르면 설치할 드라이버를 찾습니다."));
        return 0;
    }
    case WM_CTLCOLORSTATIC:
        if ((HWND)lp == g.status && g.statusFailed) {
            LRESULT brush = DefWindowProcW(wnd, msg, wp, lp);
            SetTextColor((HDC)wp, RGB(192, 0, 0));
            return brush;
        }
        break;
    case WM_SIZE:
        Layout(LOWORD(lp), HIWORD(lp));
        return 0;
    case WM_GETMINMAXINFO:
        ((MINMAXINFO*)lp)->ptMinTrackSize = { 640, 420 };
        return 0;
    case WM_COMMAND:
        if (LOWORD(wp) == IDC_ABOUT) { ShowAbout(); return 0; }
        if (g.busy) return 0;
        switch (LOWORD(wp)) {
        case IDC_MODE: {
            g.simple = !g.simple;
            SetWindowTextW(g.modeBtn, g.simple ? T(L"관리 모드") : T(L"간편 모드"));
            ShowWindow(g.list, g.simple ? SW_HIDE : SW_SHOW);
            ShowWindow(g.log, g.simple ? SW_HIDE : SW_SHOW);
            RECT r;
            GetClientRect(wnd, &r);
            Layout(r.right, r.bottom);
            UpdateInstallButton();
            return 0;
        }
        case IDC_FOLDER: BrowseFolder(); return 0;
        case IDC_FILE: BrowseFile(); return 0;
        case IDC_PREVIEW: StartPreview(); return 0;
        case IDOK: if (GetFocus() == g.source) StartPreview(); return 0;   // Enter (IsDialogMessage); not from the list, which would drop the ticks
        case IDC_INSTALL: if (NothingLeft()) CloseOrReboot(); else StartInstall(false); return 0;
        case IDC_SOURCE: if (HIWORD(wp) == EN_CHANGE) UpdateInstallButton(); return 0;
        }
        break;
    case WM_NOTIFY: {
        NMHDR* h = (NMHDR*)lp;
        if (h->hwndFrom != g.list) break;
        if (h->code == LVN_ITEMCHANGED) {
            NMLISTVIEW* nm = (NMLISTVIEW*)lp;
            if (g.filling || !(nm->uChanged & LVIF_STATE) || !((nm->uNewState ^ nm->uOldState) & LVIS_STATEIMAGEMASK)) return 0;
            if (nm->lParam < 0) {   // a class row: tick or clear its devices
                bool on = ListView_GetCheckState(g.list, nm->iItem) != 0;
                g.filling = true;
                int n = ListView_GetItemCount(g.list), set = 0;
                for (int j = nm->iItem + 1; j < n && RowParam(j) >= 0; j++)
                    if (!on || !IsDiskRow(j)) { ListView_SetCheckState(g.list, j, on); set++; }
                g.filling = false;
                if (!set) Status(T(L"디스크와 저장장치 컨트롤러는 한꺼번에 체크되지 않습니다. 필요하면 장치를 하나씩 체크하세요."));
            }
            SyncClassTicks();
            UpdateInstallButton();
            if (g.statusFailed) {   // told, and acted on
                int ticked = 0;
                for (int j = ListView_GetItemCount(g.list) - 1; j >= 0; j--) ticked += RowParam(j) >= 0 && ListView_GetCheckState(g.list, j);
                Status(Fmt(T(L"체크한 장치 %d개를 설치합니다."), ticked));
            }
            return 0;
        }
        if (h->code == LVN_GETINFOTIPW) {
            NMLVGETINFOTIPW* tip = (NMLVGETINFOTIPW*)lp;
            LPARAM k = RowParam(tip->iItem);
            if (k >= 0 && (size_t)k < g.preview.choices.size()) {
                const DriverChoice& c = g.preview.choices[(size_t)k];
                lstrcpynW(tip->pszText, (InfLine(c) + L"\r\n" + ShortReason(c) + NameNow(c)).c_str(), tip->cchTextMax);
            }
            return 0;
        }
        if (h->code == NM_CUSTOMDRAW) {
            NMLVCUSTOMDRAW* cd = (NMLVCUSTOMDRAW*)lp;
            if (cd->nmcd.dwDrawStage == CDDS_PREPAINT) return CDRF_NOTIFYITEMDRAW;
            if (cd->nmcd.dwDrawStage == CDDS_ITEMPREPAINT && (LPARAM)cd->nmcd.lItemlParam < 0) { SelectObject(cd->nmcd.hdc, g.bold); return CDRF_NEWFONT; }
            if (cd->nmcd.dwDrawStage == CDDS_ITEMPREPAINT) {
                auto at = g.steps.find((size_t)cd->nmcd.lItemlParam);
                if (at != g.steps.end() && at->second == StepFailed) cd->clrText = RGB(192, 0, 0);
                else if (g.preview.choices[(size_t)cd->nmcd.lItemlParam].install) cd->clrText = RGB(0, 84, 166);   // needs a driver: blue, as drvsetup.exe
                if (at != g.steps.end() && at->second == StepInstalling) {
                    cd->clrText = GetSysColor(COLOR_INFOTEXT);
                    cd->clrTextBk = GetSysColor(COLOR_INFOBK);
                    SelectObject(cd->nmcd.hdc, g.bold);
                    return CDRF_NEWFONT;
                }
            }
            return CDRF_DODEFAULT;
        }
        break;
    }
    case WM_APP_LOG: {
        wstring* s = (wstring*)lp;
        AppendLog(*s);
        delete s;
        return 0;
    }
    case WM_APP_PREVIEWED: {
        Preview* p = (Preview*)lp;
        g.preview = std::move(*p);
        delete p;
        g.previewed = SourceText();
        ShowSpecs();
        FillList();
        for (auto& e : g.preview.errors) AppendLog(T(L"건너뜀: ") + e);
        size_t devs, infs = InstallCount(g.preview, devs);
        wstring summary = Fmt(T(L"설치 권장 %zu개 장치 (INF %zu개), 유지 %zu개, 소스의 맞는 INF %zu개"), devs, infs, g.preview.choices.size() - devs, g.preview.hits.size());
        size_t none = 0;
        for (auto& d : g.preview.devices) {
            if (!HasNoDriver(d) || std::any_of(g.preview.choices.begin(), g.preview.choices.end(), [&](const DriverChoice& c) { return c.device == &d; })) continue;
            none++;
            AppendLog(Fmt(T(L"드라이버 없음: %s (Windows에서는 정상, 소스에도 맞는 드라이버 없음) %s"), d.name.c_str(), d.hardwareIds[0].c_str()));
        }
        if (none) summary += Fmt(T(L", 드라이버 없음 %zu개"), none);
        AppendLog(L"  → " + summary);
        if (devs && NothingLeft()) summary = T(L"더 설치할 드라이버가 없습니다. 장치를 체크하면 설치합니다.");
        SetBusy(false, (g.installResult.empty() ? L"" : T(L"설치 결과: ") + g.installResult + L" · ") + summary, !g.installResult.empty() && g.rcSoFar != 0 && g.rcSoFar != 3010);
        // a driver just installed brought up devices or drivers that weren't there before; g.seen grows each time, so this ends
        size_t more = g.installResult.empty() ? 0 : std::count_if(g.preview.choices.begin(), g.preview.choices.end(), [](const DriverChoice& c) { return c.install && !g.seen.count(TriedKey(c)); });
        g.installResult.clear();
        if (more) {
            AppendLog(Fmt(T(L"새로 찾은 장치 %zu개를 이어서 설치합니다."), more));
            StartInstall(true);
        }
        else if (g.autoPending) StartInstall(false);
        return 0;
    }
    case WM_APP_STEP: {
        StepNote* s = (StepNote*)lp;
        ShowStep(*s);
        delete s;
        return 0;
    }
    case WM_APP_INSTALLED:
        Installed((InstallJob*)lp);
        return 0;
    case WM_CLOSE:
        if (g.busy && MessageBoxW(wnd, T(L"작업 중입니다. 그래도 닫을까요?"), L"PackLoom", MB_YESNO | MB_ICONWARNING) != IDYES) return 0;
        break;
    case WM_DESTROY:
        PostQuitMessage(g.exitCode);
        return 0;
    }
    return DefWindowProcW(wnd, msg, wp, lp);
}

// all = the arguments with their options, for the elevated copy.
static int RunWindow(const vector<wstring>& args, const vector<wstring>& all)
{
    if (!args.empty()) g.settings.source = args[0];
    if (g.settings.source.empty() && IsDir(Join(ExeDir(), L"drivers"))) g.settings.source = Join(ExeDir(), L"drivers");   // as drvsetup.exe
    g.autoPending = g.settings.autoInstall && !g.settings.source.empty();
    // Vista+: ask for administrator rights up front, as drvsetup.exe does (XP users are usually admins).
    OSVERSIONINFOW v = { sizeof(v) };
#pragma warning(suppress : 4996)
    GetVersionExW(&v);
    if (!IsAdmin() && v.dwMajorVersion >= 6) {
        wchar_t exe[MAX_PATH * 2];
        GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
        wstring params;
        for (auto& a : all) params += Q(a) + L" ";
        SHELLEXECUTEINFOW run = { sizeof(run) };
        run.fMask = SEE_MASK_NOCLOSEPROCESS;
        run.lpVerb = L"runas";
        run.lpFile = exe;
        run.lpParameters = params.c_str();
        run.nShow = SW_SHOWNORMAL;
        if (ShellExecuteExW(&run)) {
            DWORD code = 0;
            if (g.settings.autoExit && run.hProcess) {   // the caller waits for us, so wait for the elevated copy
                WaitForSingleObject(run.hProcess, INFINITE);
                GetExitCodeProcess(run.hProcess, &code);
            }
            if (run.hProcess) CloseHandle(run.hProcess);
            return (int)code;
        }
    }
    INITCOMMONCONTROLSEX icc = { sizeof(icc), ICC_LISTVIEW_CLASSES };
    InitCommonControlsEx(&icc);
    OleInitialize(nullptr);
    HINSTANCE inst = GetModuleHandleW(nullptr);
    WNDCLASSEXW wc = {};
    wc.cbSize = sizeof wc;
    wc.lpfnWndProc = WndProc;
    wc.hInstance = inst;
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.hbrBackground = (HBRUSH)(COLOR_BTNFACE + 1);
    wc.lpszClassName = L"drvsetupxp";
    // ICON 1 from build.cmd's app.rc; a small one of its own so the title bar is not a shrunk 32 px icon.
    wc.hIcon = LoadIconW(inst, MAKEINTRESOURCEW(1));
    wc.hIconSm = (HICON)LoadImageW(inst, MAKEINTRESOURCEW(1), IMAGE_ICON, GetSystemMetrics(SM_CXSMICON),
                                   GetSystemMetrics(SM_CYSMICON), LR_DEFAULTCOLOR);
    RegisterClassExW(&wc);
    HWND wnd = CreateWindowExW(0, wc.lpszClassName, T(L"PackLoom - 드라이버 설치"), WS_OVERLAPPEDWINDOW,
                               CW_USEDEFAULT, CW_USEDEFAULT, 1100, 700, nullptr, nullptr, inst, nullptr);
    ShowWindow(wnd, SW_SHOWNORMAL);
    if (g.settings.autoExit && g.settings.source.empty()) { AppendLog(T(L"드라이버 소스를 지정하지 않았습니다.")); Finish(2); }
    MSG msg;
    while (GetMessageW(&msg, nullptr, 0, 0)) {
        if (IsDialogMessageW(wnd, &msg)) continue;
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }
    return g.exitCode;
}

// --------------------------------------------------------------------- main ---

int wmain(int argc, wchar_t** argv)
{
    vector<wstring> args(argv + 1, argv + argc);
    g.settings = LoadSettings();
    LoadLanguage(g.settings.language);
    const vector<wstring> all = args;
    args = TakeOptions(args, g.settings);
    wstring cmd = args.empty() ? L"" : Upper(args[0]);
    vector<wstring> rest(args.size() > 1 ? args.begin() + 1 : args.end(), args.end());
    if (cmd == L"LIST") return CmdList(rest);
    if (cmd == L"SCAN") return CmdScan();
    if (cmd == L"INSTALL") return CmdInstall(rest, g.settings);
    if (cmd == L"SELFTEST") { wstring m; bool ok = SelfTest(m); Out(m); return ok ? 0 : 1; }
    if (cmd == L"HELP" || cmd == L"/?" || cmd == L"-H" || cmd == L"--HELP") { Usage(); return 0; }
    // The window: drop the console Windows made for us when started from Explorer.
    DWORD procs[2];
    if (GetConsoleProcessList(procs, 2) == 1) FreeConsole();
    return RunWindow(args, all);
}
