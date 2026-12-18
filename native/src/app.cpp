// drvsetupxp: install the best matching driver per device from a folder or driver pack, on
// Windows XP..11. No arguments = the install window; "scan", "list", "install", "selftest" =
// command line (see Usage). Settings: drvsetup.ini or drvinst.ini beside the exe, as the C# tools.
#include "engine.h"
#include <commctrl.h>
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

#define APP_VERSION L"0.1"

// ------------------------------------------------------------------ settings ---

struct Settings {
    wstring file, source, extractFolder;
    bool deleteExtracted = false, autoInstall = false, rebootSilent = false;
    int rebootAfter = -1;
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
        else if (IEq(key, L"RebootAfter")) s.rebootAfter = value.empty() ? -1 : _wtoi(value.c_str());
    }
    return s;
}

// "/auto", "/reboot:N", "/rebootsilent", "/index:<dir>" out of the arguments (they beat the ini).
static vector<wstring> TakeOptions(const vector<wstring>& args, Settings& s)
{
    vector<wstring> rest;
    for (auto& a : args) {
        if (IEq(a, L"/auto")) s.autoInstall = true;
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
    Out(L"  packs are read from indexes\\<pack>.drvidx when fresh (drvinst index), else with 7-Zip:");
    Out(L"  7z.exe beside this exe, installed, on PATH, or else the one built in (written to %TEMP% while running)");
    Out(L"  /index:<dir> also looks for indexes there. Window options: /auto /reboot:N /rebootsilent");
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
        Out(Reboot(s.rebootAfter, L"drvinst: restart after installing drivers", err)
            ? Fmt(L"--- restarting in %d s (shutdown /a cancels) ---", s.rebootAfter) : L"reboot failed: " + err);
    }
    return rc;
}

// ------------------------------------------------------------------- window ---

enum { IDC_SOURCE = 100, IDC_FOLDER, IDC_FILE, IDC_PREVIEW, IDC_LIST, IDC_LOG, IDC_INSTALL, IDC_STATUS };
enum { WM_APP_LOG = WM_APP + 1, WM_APP_PREVIEWED, WM_APP_INSTALLED };

struct App {
    HWND wnd = nullptr, source, folderBtn, fileBtn, list, log, installBtn, status;
    HFONT font = nullptr;
    Settings settings;
    Preview preview;
    wstring previewed;          // the source the list shows
    bool busy = false;
    bool autoPending = false;   // /auto or AutoInstall: install right after the first preview
} g;

static void PostLog(const wstring& s) { PostMessageW(g.wnd, WM_APP_LOG, 0, (LPARAM)new wstring(s)); }
static void LogFromWorker(void*, const wstring& s) { PostLog(s); }

static void AppendLog(const wstring& s)
{
    int n = GetWindowTextLengthW(g.log);
    SendMessageW(g.log, EM_SETSEL, n, n);
    wstring t = s + L"\r\n";
    SendMessageW(g.log, EM_REPLACESEL, FALSE, (LPARAM)t.c_str());
}

static void SetBusy(bool busy, const wstring& status)
{
    g.busy = busy;
    for (HWND h : { g.source, g.folderBtn, g.fileBtn, g.installBtn }) EnableWindow(h, !busy);
    SetWindowTextW(g.status, status.c_str());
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
    if (src.empty() || !SourceExists(src)) { MessageBoxW(g.wnd, (L"소스를 찾을 수 없습니다:\n" + src).c_str(), L"PackLoom", MB_ICONWARNING); g.autoPending = false; return; }
    SetBusy(true, L"장치를 검색하고 소스를 읽는 중...");
    AppendLog(L"[드라이버 찾기] " + src);
    ListView_DeleteAllItems(g.list);
    CloseHandle(CreateThread(nullptr, 0, PreviewThread, new wstring(src), 0, nullptr));
}

static void FillList()
{
    ListView_DeleteAllItems(g.list);
    int row = 0;
    for (auto& c : g.preview.choices) {
        LVITEMW it = {};
        it.mask = LVIF_TEXT | LVIF_PARAM;
        it.iItem = row;
        wstring name = c.device->name;
        it.pszText = &name[0];
        it.lParam = (LPARAM)(&c - &g.preview.choices[0]);
        int i = ListView_InsertItem(g.list, &it);
        wstring verdict = c.install ? L"설치" : L"유지", inf = c.inf->Str(), reason = c.reason;
        ListView_SetItemText(g.list, i, 1, &verdict[0]);
        ListView_SetItemText(g.list, i, 2, &inf[0]);
        ListView_SetItemText(g.list, i, 3, &reason[0]);
        ListView_SetCheckState(g.list, i, c.install);
        row++;
    }
}

struct InstallJob { wstring source; vector<DriverChoice> chosen; InstallSettings settings; int rc = 0, installed = 0; };

static DWORD WINAPI InstallThread(LPVOID arg)
{
    InstallJob* job = (InstallJob*)arg;
    job->rc = InstallSelected(job->source, job->chosen, job->settings, LogFromWorker, nullptr, job->installed);
    PostMessageW(g.wnd, WM_APP_INSTALLED, 0, (LPARAM)job);
    return 0;
}

static void StartInstall(bool ask)
{
    if (g.previewed.empty() || !IEq(g.previewed, SourceText())) { StartPreview(); return; }
    InstallJob* job = new InstallJob();
    job->source = g.previewed;
    job->settings.extractFolder = g.settings.extractFolder;
    job->settings.deleteExtracted = g.settings.deleteExtracted;
    int n = ListView_GetItemCount(g.list);
    for (int i = 0; i < n; i++) {
        LVITEMW it = {};
        it.mask = LVIF_PARAM;
        it.iItem = i;
        ListView_GetItem(g.list, &it);
        DriverChoice c = g.preview.choices[(size_t)it.lParam];
        c.install = ListView_GetCheckState(g.list, i) != 0;   // the user's ticks decide
        job->chosen.push_back(c);
    }
    size_t ticked = std::count_if(job->chosen.begin(), job->chosen.end(), [](const DriverChoice& c) { return c.install; });
    if (!ticked) {
        delete job;
        if (g.autoPending) { AppendLog(L"설치할 드라이버가 없어 끝냅니다."); DestroyWindow(g.wnd); }
        else MessageBoxW(g.wnd, L"체크한 장치가 없습니다.", L"PackLoom", MB_ICONINFORMATION);
        return;
    }
    if (!IsAdmin()) { delete job; MessageBoxW(g.wnd, L"드라이버를 설치하려면 관리자 권한이 필요합니다.", L"PackLoom", MB_ICONWARNING); g.autoPending = false; return; }
    if (ask && MessageBoxW(g.wnd, Fmt(L"체크한 장치 %zu개에 드라이버를 설치합니다. 계속할까요?", ticked).c_str(), L"PackLoom", MB_YESNO | MB_ICONQUESTION) != IDYES) {
        delete job;
        return;
    }
    SetBusy(true, L"설치 중... (큰 드라이버 팩은 몇 분 걸릴 수 있습니다)");
    AppendLog(Fmt(L"[설치] %s (체크한 장치 %zu개)", job->source.c_str(), ticked));
    CloseHandle(CreateThread(nullptr, 0, InstallThread, job, 0, nullptr));
}

static void Installed(InstallJob* job)
{
    wstring result = job->rc == 0 ? L"완료" : job->rc == 3010 ? L"완료 (재부팅 필요)" : Fmt(L"실패 또는 일부 실패 (코드 %d)", job->rc);
    AppendLog(L"  → " + result);
    SetBusy(false, result);
    bool autoRun = g.autoPending;
    g.autoPending = false;
    int installed = job->installed;
    delete job;
    if (g.settings.rebootAfter >= 0 && installed > 0) {
        wstring err;
        if (Reboot(g.settings.rebootAfter, L"drvinst: 드라이버 설치 후 재부팅", err)) {
            AppendLog(Fmt(L"  → %d초 뒤 재부팅합니다.", g.settings.rebootAfter));
            if (g.settings.rebootSilent) { DestroyWindow(g.wnd); return; }
            if (MessageBoxW(g.wnd, Fmt(L"설치 결과: %s\n\n%d초 뒤 재부팅합니다. 재부팅하지 않으려면 '취소'를 누르세요.", result.c_str(), g.settings.rebootAfter).c_str(),
                            L"PackLoom", MB_OKCANCEL | MB_ICONINFORMATION) == IDCANCEL)
                AppendLog(CancelReboot() ? L"  → 재부팅을 취소했습니다." : L"  → 재부팅 취소 실패 (이미 시작됨?)");
            return;
        }
        AppendLog(L"재부팅을 예약하지 못했습니다: " + err);
    }
    (void)autoRun;
    MessageBoxW(g.wnd, (L"설치 결과: " + result).c_str(), L"PackLoom",
                MB_OK | (result[0] == L'완' ? MB_ICONINFORMATION : MB_ICONWARNING));
    StartPreview();   // show what changed
}

static void BrowseFolder()
{
    BROWSEINFOW bi = {};
    bi.hwndOwner = g.wnd;
    bi.lpszTitle = L"드라이버 폴더 (팩 파일이 든 폴더도 됩니다)";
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
    of.lpstrFilter = L"드라이버 팩 (*.7z;*.zip;*.wim)\0*.7z;*.zip;*.wim\0모든 파일\0*.*\0";
    of.lpstrFile = path;
    of.nMaxFile = ARRAYSIZE(path);
    of.Flags = OFN_FILEMUSTEXIST | OFN_HIDEREADONLY;
    if (GetOpenFileNameW(&of)) { SetWindowTextW(g.source, path); StartPreview(); }
}

static void Layout(int w, int h)
{
    const int m = 8, rowH = 24, btnW = 80, logH = 150;
    MoveWindow(g.source, m, m, w - 2 * btnW - 4 * m, rowH, TRUE);
    MoveWindow(g.folderBtn, w - 2 * btnW - 2 * m, m, btnW, rowH, TRUE);
    MoveWindow(g.fileBtn, w - btnW - m, m, btnW, rowH, TRUE);
    int listTop = m + rowH + m, bottomTop = h - m - rowH;
    MoveWindow(g.list, m, listTop, w - 2 * m, bottomTop - logH - 2 * m - listTop, TRUE);
    MoveWindow(g.log, m, bottomTop - logH - m, w - 2 * m, logH, TRUE);
    MoveWindow(g.status, m, bottomTop + 4, w - btnW - 3 * m, rowH - 4, TRUE);
    MoveWindow(g.installBtn, w - btnW - m, bottomTop, btnW, rowH, TRUE);
}

static LRESULT CALLBACK WndProc(HWND wnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg) {
    case WM_CREATE: {
        g.wnd = wnd;
        NONCLIENTMETRICSW ncm = { sizeof(ncm) };
        SystemParametersInfoW(SPI_GETNONCLIENTMETRICS, sizeof(ncm), &ncm, 0);
        g.font = CreateFontIndirectW(&ncm.lfMessageFont);
        HINSTANCE inst = ((CREATESTRUCTW*)lp)->hInstance;
        auto make = [&](const wchar_t* cls, const wchar_t* text, DWORD style, DWORD ex, int id) {
            HWND h = CreateWindowExW(ex, cls, text, WS_CHILD | WS_VISIBLE | style, 0, 0, 10, 10, wnd, (HMENU)(INT_PTR)id, inst, nullptr);
            SendMessageW(h, WM_SETFONT, (WPARAM)g.font, TRUE);
            return h;
        };
        g.source = make(L"EDIT", g.settings.source.c_str(), WS_TABSTOP | ES_AUTOHSCROLL, WS_EX_CLIENTEDGE, IDC_SOURCE);
        g.folderBtn = make(L"BUTTON", L"폴더...", WS_TABSTOP, 0, IDC_FOLDER);
        g.fileBtn = make(L"BUTTON", L"팩 파일...", WS_TABSTOP, 0, IDC_FILE);
        g.list = make(WC_LISTVIEWW, L"", WS_TABSTOP | LVS_REPORT | LVS_SHOWSELALWAYS, WS_EX_CLIENTEDGE, IDC_LIST);
        ListView_SetExtendedListViewStyle(g.list, LVS_EX_CHECKBOXES | LVS_EX_FULLROWSELECT | LVS_EX_GRIDLINES);
        const wchar_t* cols[] = { L"장치", L"판단", L"고른 드라이버 (날짜, 버전)", L"이유" };
        int widths[] = { 230, 45, 360, 600 };
        for (int i = 0; i < 4; i++) {
            LVCOLUMNW c = {};
            c.mask = LVCF_TEXT | LVCF_WIDTH;
            c.pszText = (LPWSTR)cols[i];
            c.cx = widths[i];
            ListView_InsertColumn(g.list, i, &c);
        }
        g.log = make(L"EDIT", L"", WS_VSCROLL | ES_MULTILINE | ES_READONLY | ES_AUTOVSCROLL, WS_EX_CLIENTEDGE, IDC_LOG);
        g.status = make(L"STATIC", L"", 0, 0, IDC_STATUS);
        g.installBtn = make(L"BUTTON", L"설치", WS_TABSTOP, 0, IDC_INSTALL);
        wstring os = TargetOs::Current().Str();
        AppendLog(L"drvsetupxp " APP_VERSION L" · " + os + (IsAdmin() ? L"" : L" · 관리자 아님: 설치할 수 없습니다"));
        if (IsWow64()) AppendLog(L"주의: 64비트 Windows에서는 x64 빌드로 설치하세요 (32비트 빌드는 드라이버 찾기만 됩니다).");
        // As drvsetup.exe: no 드라이버 찾기 button; they are found at start, after an install, and when the source is picked
        // (폴더... / 팩 파일..., or Enter in the source box).
        if (!g.settings.source.empty()) PostMessageW(wnd, WM_COMMAND, IDC_PREVIEW, 0);
        else SetWindowTextW(g.status, L"드라이버 폴더나 팩 파일을 고르면 설치할 드라이버를 찾습니다.");
        return 0;
    }
    case WM_SIZE:
        Layout(LOWORD(lp), HIWORD(lp));
        return 0;
    case WM_GETMINMAXINFO:
        ((MINMAXINFO*)lp)->ptMinTrackSize = { 640, 420 };
        return 0;
    case WM_COMMAND:
        if (g.busy) return 0;
        switch (LOWORD(wp)) {
        case IDC_FOLDER: BrowseFolder(); return 0;
        case IDC_FILE: BrowseFile(); return 0;
        case IDC_PREVIEW: StartPreview(); return 0;
        case IDOK: if (GetFocus() == g.source) StartPreview(); return 0;   // Enter (IsDialogMessage); not from the list, which would drop the ticks
        case IDC_INSTALL: StartInstall(true); return 0;
        }
        break;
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
        FillList();
        for (auto& e : g.preview.errors) AppendLog(L"건너뜀: " + e);
        size_t devs, infs = InstallCount(g.preview, devs);
        wstring summary = Fmt(L"설치 권장 %zu개 장치 (INF %zu개), 유지 %zu개, 소스의 맞는 INF %zu개", devs, infs, g.preview.choices.size() - devs, g.preview.hits.size());
        AppendLog(L"  → " + summary);
        SetBusy(false, summary);
        if (g.autoPending) StartInstall(false);
        return 0;
    }
    case WM_APP_INSTALLED:
        Installed((InstallJob*)lp);
        return 0;
    case WM_CLOSE:
        if (g.busy && MessageBoxW(wnd, L"작업 중입니다. 그래도 닫을까요?", L"PackLoom", MB_YESNO | MB_ICONWARNING) != IDYES) return 0;
        break;
    case WM_DESTROY:
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(wnd, msg, wp, lp);
}

static int RunWindow(const vector<wstring>& args)
{
    if (!args.empty()) g.settings.source = args[0];
    g.autoPending = g.settings.autoInstall && !g.settings.source.empty();
    // Vista+: ask for administrator rights up front, as drvsetup.exe does (XP users are usually admins).
    OSVERSIONINFOW v = { sizeof(v) };
#pragma warning(suppress : 4996)
    GetVersionExW(&v);
    if (!IsAdmin() && v.dwMajorVersion >= 6) {
        wchar_t exe[MAX_PATH * 2];
        GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
        wstring params;
        for (auto& a : args) params += L"\"" + a + L"\" ";
        if ((INT_PTR)ShellExecuteW(nullptr, L"runas", exe, params.c_str(), nullptr, SW_SHOWNORMAL) > 32) return 0;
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
    HWND wnd = CreateWindowExW(0, wc.lpszClassName, L"PackLoom - 드라이버 설치", WS_OVERLAPPEDWINDOW,
                               CW_USEDEFAULT, CW_USEDEFAULT, 1100, 700, nullptr, nullptr, inst, nullptr);
    ShowWindow(wnd, SW_SHOWNORMAL);
    MSG msg;
    while (GetMessageW(&msg, nullptr, 0, 0)) {
        if (IsDialogMessageW(wnd, &msg)) continue;
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }
    return 0;
}

// --------------------------------------------------------------------- main ---

int wmain(int argc, wchar_t** argv)
{
    vector<wstring> args(argv + 1, argv + argc);
    g.settings = LoadSettings();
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
    return RunWindow(args);
}
