// drvsetupxp engine. Ported from src\DriverService.cs (install path only); comments there
// explain the rules, the ones here say where the port differs.
#include "engine.h"
#include <setupapi.h>
#include <cfgmgr32.h>
#include <shlobj.h>
#include <wincrypt.h>
#include <wintrust.h>
#include <softpub.h>
#include <algorithm>
#include <cstdarg>
#include <cstdio>
#include <cwchar>

#pragma comment(lib, "setupapi.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "crypt32.lib")
#pragma comment(lib, "wintrust.lib")

vector<wstring> g_indexDirs;

// ------------------------------------------------------------------ helpers ---

wstring Fmt(const wchar_t* fmt, ...)
{
    va_list ap;
    va_start(ap, fmt);
    int n = _vscwprintf(fmt, ap);
    va_end(ap);
    if (n <= 0) return wstring();
    wstring s((size_t)n + 1, L'\0');
    va_start(ap, fmt);
    vswprintf(&s[0], s.size(), fmt, ap);
    va_end(ap);
    s.resize((size_t)n);
    return s;
}

wstring Upper(wstring s)
{
    if (!s.empty()) CharUpperBuffW(&s[0], (DWORD)s.size());
    return s;
}

static wstring Lower(wstring s)
{
    if (!s.empty()) CharLowerBuffW(&s[0], (DWORD)s.size());
    return s;
}

bool IEq(const wstring& a, const wstring& b)
{
    return a.size() == b.size() && CompareStringW(LOCALE_INVARIANT, NORM_IGNORECASE, a.c_str(), (int)a.size(), b.c_str(), (int)b.size()) == CSTR_EQUAL;
}

static bool IStarts(const wstring& s, const wchar_t* prefix)
{
    size_t n = wcslen(prefix);
    return s.size() >= n && IEq(s.substr(0, n), prefix);
}

static bool IEnds(const wstring& s, const wstring& suffix)
{
    return s.size() >= suffix.size() && IEq(s.substr(s.size() - suffix.size()), suffix);
}

static wstring Trim(const wstring& s, const wchar_t* chars = L" \t\r\n")
{
    size_t a = s.find_first_not_of(chars);
    if (a == wstring::npos) return wstring();
    size_t b = s.find_last_not_of(chars);
    return s.substr(a, b - a + 1);
}

wstring Join(const wstring& a, const wstring& b)
{
    if (a.empty()) return b;
    if (b.empty()) return a;
    return (a.back() == L'\\' || a.back() == L'/') ? a + b : a + L'\\' + b;
}

wstring DirOf(const wstring& p)
{
    size_t i = p.find_last_of(L"\\/");
    return i == wstring::npos ? L"" : p.substr(0, i);
}

wstring NameOf(const wstring& p)
{
    size_t i = p.find_last_of(L"\\/");
    return i == wstring::npos ? p : p.substr(i + 1);
}

wstring ExtOf(const wstring& p)
{
    wstring n = NameOf(p);
    size_t i = n.rfind(L'.');
    return i == wstring::npos ? L"" : Upper(n.substr(i));
}

static wstring BaseOf(const wstring& p)
{
    wstring n = NameOf(p);
    size_t i = n.rfind(L'.');
    return i == wstring::npos ? n : n.substr(0, i);
}

// "\\?\" form for long paths (deep folders in extracted packs).
static wstring LongPath(const wstring& p)
{
    if (p.size() < 240 || !p.compare(0, 4, L"\\\\?\\")) return p;
    if (p.size() > 2 && p[1] == L':' && p[2] == L'\\') return L"\\\\?\\" + p;
    if (!p.compare(0, 2, L"\\\\")) return L"\\\\?\\UNC\\" + p.substr(2);
    return p;
}

bool IsFile(const wstring& p)
{
    DWORD a = GetFileAttributesW(LongPath(p).c_str());
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

bool IsDir(const wstring& p)
{
    DWORD a = GetFileAttributesW(LongPath(p).c_str());
    return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY);
}

wstring FullPath(const wstring& p)
{
    wchar_t buf[MAX_PATH * 4];
    DWORD n = GetFullPathNameW(p.c_str(), ARRAYSIZE(buf), buf, nullptr);
    if (!n || n >= ARRAYSIZE(buf)) return p;
    wstring r = buf;
    while (r.size() > 3 && r.back() == L'\\') r.pop_back();
    return r;
}

bool MakeDirs(const wstring& p)
{
    if (IsDir(p)) return true;
    wstring parent = DirOf(p);
    if (parent.size() > 2 && !IsDir(parent)) MakeDirs(parent);
    return CreateDirectoryW(LongPath(p).c_str(), nullptr) || GetLastError() == ERROR_ALREADY_EXISTS;
}

// Never descends into junctions.
void DeleteTree(const wstring& dir)
{
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(LongPath(Join(dir, L"*")).c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE) {
        do {
            if (!wcscmp(fd.cFileName, L".") || !wcscmp(fd.cFileName, L"..")) continue;
            wstring p = Join(dir, fd.cFileName);
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_READONLY)
                SetFileAttributesW(LongPath(p).c_str(), fd.dwFileAttributes & ~FILE_ATTRIBUTE_READONLY);
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
                if (fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) RemoveDirectoryW(LongPath(p).c_str());
                else DeleteTree(p);
            } else {
                DeleteFileW(LongPath(p).c_str());
            }
        } while (FindNextFileW(h, &fd));
        FindClose(h);
    }
    RemoveDirectoryW(LongPath(dir).c_str());
}

static ULONGLONG FileSize(const wstring& p)
{
    WIN32_FILE_ATTRIBUTE_DATA d;
    if (!GetFileAttributesExW(LongPath(p).c_str(), GetFileExInfoStandard, &d)) return 0;
    return ((ULONGLONG)d.nFileSizeHigh << 32) | d.nFileSizeLow;
}

bool ReadWholeFile(const wstring& p, std::string& data)
{
    data.clear();
    HANDLE h = CreateFileW(LongPath(p).c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                           nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER size = {};
    bool ok = GetFileSizeEx(h, &size) && size.QuadPart < (256 << 20);
    if (ok && size.QuadPart) {
        data.resize((size_t)size.QuadPart);
        DWORD got = 0;
        ok = ReadFile(h, &data[0], (DWORD)data.size(), &got, nullptr) && got == data.size();
    }
    CloseHandle(h);
    return ok;
}

wstring FromUtf8(const std::string& s)
{
    if (s.empty()) return wstring();
    int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0);
    wstring w((size_t)n, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), &w[0], n);
    return w;
}

std::string ToUtf8(const wstring& s)
{
    if (s.empty()) return std::string();
    int n = WideCharToMultiByte(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0, nullptr, nullptr);
    std::string u((size_t)n, '\0');
    WideCharToMultiByte(CP_UTF8, 0, s.data(), (int)s.size(), &u[0], n, nullptr, nullptr);
    return u;
}

// INFs are UTF-16 with a BOM, or 8-bit. .NET reads BOM-less files as UTF-8 (the C# version);
// Windows reads them as ANSI: UTF-8 when it is valid, else the ANSI code page.
wstring DecodeText(const std::string& b)
{
    if (b.size() >= 2 && (unsigned char)b[0] == 0xFF && (unsigned char)b[1] == 0xFE)
        return wstring((const wchar_t*)(b.data() + 2), (b.size() - 2) / 2);
    if (b.size() >= 2 && (unsigned char)b[0] == 0xFE && (unsigned char)b[1] == 0xFF) {
        wstring w((b.size() - 2) / 2, L'\0');
        for (size_t i = 0; i < w.size(); i++) w[i] = (wchar_t)(((unsigned char)b[2 + 2 * i] << 8) | (unsigned char)b[3 + 2 * i]);
        return w;
    }
    size_t start = (b.size() >= 3 && (unsigned char)b[0] == 0xEF && (unsigned char)b[1] == 0xBB && (unsigned char)b[2] == 0xBF) ? 3 : 0;
    if (b.size() == start) return wstring();
    int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, b.data() + start, (int)(b.size() - start), nullptr, 0);
    if (n > 0) return FromUtf8(b.substr(start));
    n = MultiByteToWideChar(CP_ACP, 0, b.data(), (int)b.size(), nullptr, 0);
    wstring w((size_t)n, L'\0');
    MultiByteToWideChar(CP_ACP, 0, b.data(), (int)b.size(), &w[0], n);
    return w;
}

wstring ExeDir()
{
    wchar_t buf[MAX_PATH * 2];
    GetModuleFileNameW(nullptr, buf, ARRAYSIZE(buf));
    return DirOf(buf);
}

// ---------------------------------------------------------------- language ---

// src\Lang.cs: the Korean text is the key, lang\en.txt is in the exe (RCDATA 704), lang\<code>.txt beside it wins.
static std::map<wstring, wstring> g_texts;

static wstring Unescape(const wstring& s)
{
    wstring r;
    for (size_t i = 0; i < s.size(); i++) {
        if (s[i] != L'\\' || i + 1 == s.size()) { r += s[i]; continue; }
        wchar_t c = s[++i];
        r += c == L'n' ? L'\n' : c == L'r' ? L'\r' : c;
    }
    return r;
}

// "%04d-%s" -> "%04d%s". Arguments are read in the text's order, so a translation must have the same ones in the same order.
static wstring PrintfSpecs(const wstring& s)
{
    wstring r;
    for (size_t i = 0; i < s.size(); i++) {
        if (s[i] != L'%') continue;
        size_t end = s.find_first_of(L"%diouxXeEfgGaAcCsSpn", i + 1);
        if (end == wstring::npos) return r + L"?";
        r += s.substr(i, end - i + 1);
        i = end;
    }
    return r;
}

static void ReadTexts(const wstring& text, std::map<wstring, wstring>& into, int* keys = nullptr)
{
    wstring key;
    for (size_t at = 0; at < text.size();) {
        size_t end = text.find(L'\n', at);
        if (end == wstring::npos) end = text.size();
        wstring line = text.substr(at, end - at);
        at = end + 1;
        if (line.empty()) continue;
        if (line[0] == L'<') { key = Trim(Unescape(Trim(line.substr(1)))); if (keys) ++*keys; continue; }
        if (line[0] != L'>' || key.empty()) continue;
        wstring to = Trim(Unescape(Trim(line.substr(1))));
        if (!to.empty() && PrintfSpecs(key) == PrintfSpecs(to)) into[key] = to;
        key.clear();
    }
}

wstring ResourceText(int id)
{
    HRSRC r = FindResourceW(nullptr, MAKEINTRESOURCEW(id), MAKEINTRESOURCEW(10));
    HGLOBAL h = r ? LoadResource(nullptr, r) : nullptr;
    const char* p = h ? (const char*)LockResource(h) : nullptr;
    return p ? DecodeText(std::string(p, SizeofResource(nullptr, r))) : wstring();
}

// "en", "zh-TW": it becomes a file name, so nothing else is let through ("auto" isn't one).
static bool IsLanguageCode(const wstring& s)
{
    size_t dash = s.find(L'-'), n = dash == wstring::npos ? s.size() : dash;
    if (n < 2 || n > 3 || (dash != wstring::npos && dash + 1 == s.size())) return false;
    for (size_t i = 0; i < s.size(); i++) {
        wchar_t c = s[i];
        bool letter = (c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z');
        if (!letter && (i < n || !(c == L'-' || (c >= L'0' && c <= L'9')))) return false;
    }
    return true;
}

void LoadLanguage(const wstring& setting)
{
    const wstring dir = Join(ExeDir(), L"lang");
    auto file = [&](const wstring& code) { return Join(dir, code + L".txt"); };
    wstring code = setting;
    if (!IsLanguageCode(code)) {
        LCID ui = MAKELCID(GetUserDefaultUILanguage(), SORT_DEFAULT);
        wchar_t lang[16] = L"", country[16] = L"";
        GetLocaleInfoW(ui, LOCALE_SISO639LANGNAME, lang, ARRAYSIZE(lang));
        GetLocaleInfoW(ui, LOCALE_SISO3166CTRYNAME, country, ARRAYSIZE(country));
        code = wstring(lang) + L"-" + country;
        if (!IsFile(file(code))) code = lang;
        if (!IEq(code, L"ko") && !IsFile(file(code))) code = L"en";
    }
    g_texts.clear();
    bool ko = IEq(code, L"ko");
    if (!ko) ReadTexts(ResourceText(704), g_texts);   // English underneath, for what another language lacks
    std::string bytes;
    if (!ko && ReadWholeFile(file(L"en"), bytes)) ReadTexts(DecodeText(bytes), g_texts);
    if (!IEq(code, L"en") && ReadWholeFile(file(code), bytes)) ReadTexts(DecodeText(bytes), g_texts);
}

const wchar_t* T(const wchar_t* ko)
{
    // White space around the text is the code's and is kept. Results stay put in "done", so the pointer lasts;
    // the window and the worker thread both come here.
    static std::map<wstring, wstring> done;
    static struct Gate { CRITICAL_SECTION cs; Gate() { InitializeCriticalSection(&cs); } } gate;
    const wstring all = ko, core = Trim(all);
    auto hit = g_texts.find(core);
    if (hit == g_texts.end()) return ko;
    EnterCriticalSection(&gate.cs);
    wstring& out = done[all];
    if (out.empty()) { size_t at = all.find(core); out = all.substr(0, at) + hit->second + all.substr(at + core.size()); }
    const wchar_t* p = out.c_str();
    LeaveCriticalSection(&gate.cs);
    return p;
}

wstring ErrText(DWORD code)
{
    wchar_t buf[512] = L"";
    DWORD n = FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS, nullptr, code, 0, buf, 512, nullptr);
    while (n && (buf[n - 1] == L'\r' || buf[n - 1] == L'\n' || buf[n - 1] == L' ')) buf[--n] = 0;
    return n ? Fmt(L"0x%08X %s", code, buf) : Fmt(L"0x%08X", code);
}

static wstring GuidName(const wchar_t* prefix)
{
    GUID g;
    CoCreateGuid(&g);
    return Fmt(L"%s%08lx%04x%04x%02x%02x%02x%02x%02x%02x%02x%02x", prefix, g.Data1, g.Data2, g.Data3,
               g.Data4[0], g.Data4[1], g.Data4[2], g.Data4[3], g.Data4[4], g.Data4[5], g.Data4[6], g.Data4[7]);
}

// Temp folders of runs that are gone: run (and drvinst_7z_*) folders without an inuse file, and the job
// folders older versions put straight in %TEMP%, once a day old (an old version may still be running).
// shortcut: a run started in the same instant can lose its brand-new folder before its inuse file exists;
// its next temp folder then fails. Make the folder and the file in one step if that ever shows up.
static void DeleteStaleTempDirs(const wstring& tmp)
{
    FILETIME now;
    GetSystemTimeAsFileTime(&now);
    ULONGLONG dayAgo = (((ULONGLONG)now.dwHighDateTime << 32) | now.dwLowDateTime) - 864000000000ULL;
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(Join(tmp, L"drvinst_*").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return;
    do {
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) continue;
        wstring name = fd.cFileName, d = Join(tmp, name);
        size_t end = name.find(L'_', 8);
        wstring kind = end == wstring::npos ? wstring() : name.substr(8, end - 8);
        ULONGLONG created = ((ULONGLONG)fd.ftCreationTime.dwHighDateTime << 32) | fd.ftCreationTime.dwLowDateTime;
        bool stale = kind == L"run" || kind == L"7z" ? !IsFile(Join(d, L"inuse"))
                   : (kind == L"inf" || kind == L"idx" || kind == L"pack" || kind == L"x" || kind == L"merge") && created < dayAgo;
        if (stale) DeleteTree(d);
    } while (FindNextFileW(h, &fd));
    FindClose(h);
}

// Where the run folder goes: beside %TEMP%, in %LOCALAPPDATA%. Windows' own disk cleanup deletes files with old dates
// from %TEMP%, and unpacked drivers keep theirs. A %TEMP% that is elsewhere (moved, XP's, the SYSTEM account's) is used as it is.
static wstring TempRoot(const wstring& temp, wstring local)
{
    wchar_t full[MAX_PATH + 1] = L"";   // the long form of a short (8.3) name
    DWORD n = GetLongPathNameW(temp.c_str(), full, ARRAYSIZE(full));
    wstring t = n && n < ARRAYSIZE(full) ? wstring(full) : temp;
    while (!local.empty() && local.back() == L'\\') local.pop_back();
    bool under = !local.empty() && t.size() > local.size() && t[local.size()] == L'\\' && IEq(t.substr(0, local.size()), local);
    return under ? local : temp;
}

// Every temp folder of a run lives in one drvinst_run_* folder (in TempRoot) that the run deletes at exit. The run
// keeps its "inuse" file open (no sharing, delete on close); Windows closes it even when the process is
// killed, so a run folder without one belongs to a run that is gone, and the next run deletes it.
static wstring g_runTemp;
static HANDLE g_runTempInUse = INVALID_HANDLE_VALUE;
static void DeleteRunTemp()
{
    if (g_runTempInUse != INVALID_HANDLE_VALUE) CloseHandle(g_runTempInUse);
    g_runTempInUse = INVALID_HANDLE_VALUE;
    if (!g_runTemp.empty()) DeleteTree(g_runTemp);
}

static wstring RunTempDir()
{
    static const wstring dir = [] {
        wchar_t tmp[MAX_PATH + 1] = L"";
        GetTempPathW(MAX_PATH, tmp);
        wchar_t local[MAX_PATH + 1] = L"";
        if (GetEnvironmentVariableW(L"LOCALAPPDATA", local, ARRAYSIZE(local)) >= ARRAYSIZE(local)) local[0] = 0;
        wstring root = TempRoot(tmp, local);
        DeleteStaleTempDirs(tmp);   // older versions'
        if (root != tmp) DeleteStaleTempDirs(root);
        wstring d = Join(root, GuidName(L"drvinst_run_"));
        MakeDirs(d);
        g_runTempInUse = CreateFileW(Join(d, L"inuse").c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW,
                                     FILE_ATTRIBUTE_NORMAL | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
        g_runTemp = d;
        atexit(DeleteRunTemp);
        return d;
    }();
    return dir;
}

static wstring NewTempDir(const wchar_t* prefix)
{
    wstring d = Join(RunTempDir(), GuidName(prefix));
    MakeDirs(d);
    return d;
}

// Quoting that survives trailing backslashes ("C:\").
wstring Q(const wstring& s)
{
    wstring r = L"\"";
    size_t bs = 0;
    for (wchar_t c : s) {
        if (c == L'\\') { bs++; r += c; continue; }
        if (c == L'"') r.append(bs + 1, L'\\');
        bs = 0;
        r += c;
    }
    r.append(bs, L'\\');
    return r + L'"';
}

// Runs a hidden child; stdout+stderr into output (when given). -1 = can't start, -2 = timed out.
int RunCapture(const wstring& cmdline, std::string* output, DWORD timeoutMs)
{
    SECURITY_ATTRIBUTES sa = { sizeof(sa), nullptr, TRUE };
    HANDLE rd = nullptr, wr = nullptr;
    if (!CreatePipe(&rd, &wr, &sa, 0)) return -1;
    SetHandleInformation(rd, HANDLE_FLAG_INHERIT, 0);
    STARTUPINFOW si = { sizeof(si) };
    si.dwFlags = STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;
    si.hStdOutput = wr;
    si.hStdError = wr;
    PROCESS_INFORMATION pi = {};
    wstring cmd = cmdline;
    BOOL ok = CreateProcessW(nullptr, &cmd[0], nullptr, nullptr, TRUE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi);
    CloseHandle(wr);
    if (!ok) { CloseHandle(rd); return -1; }
    char buf[4096];
    DWORD got;
    while (ReadFile(rd, buf, sizeof(buf), &got, nullptr) && got)
        if (output) output->append(buf, got);
    CloseHandle(rd);
    int rc;
    if (WaitForSingleObject(pi.hProcess, timeoutMs) == WAIT_TIMEOUT) {
        TerminateProcess(pi.hProcess, (UINT)-2);
        rc = -2;
    } else {
        DWORD code = (DWORD)-1;
        GetExitCodeProcess(pi.hProcess, &code);
        rc = (int)code;
    }
    CloseHandle(pi.hProcess);
    CloseHandle(pi.hThread);
    return rc;
}

// --------------------------------------------------------------- versions ---

wstring Ver::Str() const
{
    wstring s = Fmt(L"%d.%d", p[0], p[1]);
    for (int i = 2; i < 4 && p[i] >= 0; i++) s += Fmt(L".%d", p[i]);
    return s;
}

static bool AllDigits(const wstring& s)
{
    if (s.empty()) return false;
    for (wchar_t c : s) if (c < L'0' || c > L'9') return false;
    return true;
}

// Version.TryParse: 2-4 non-negative integers.
static bool ParseVersion(const wstring& text, Ver& v)
{
    wstring s = Trim(text);
    vector<wstring> parts;
    size_t a = 0;
    for (;;) {
        size_t dot = s.find(L'.', a);
        parts.push_back(Trim(s.substr(a, dot == wstring::npos ? wstring::npos : dot - a)));
        if (dot == wstring::npos) break;
        a = dot + 1;
    }
    if (parts.size() < 2 || parts.size() > 4) return false;
    Ver r;
    for (size_t i = 0; i < parts.size(); i++) {
        if (!AllDigits(parts[i]) || parts[i].size() > 9) return false;
        r.p[i] = _wtoi(parts[i].c_str());
    }
    v = r;
    return true;
}

// "M/d/yyyy" or "M-d-yyyy" -> yyyymmdd, 0 when not a date.
static int ParseDate(const wstring& text)
{
    wstring s = Trim(text);
    wchar_t sep = s.find(L'/') != wstring::npos ? L'/' : L'-';
    size_t a = s.find(sep), b = a == wstring::npos ? a : s.find(sep, a + 1);
    if (b == wstring::npos || s.find(sep, b + 1) != wstring::npos) return 0;
    wstring m = s.substr(0, a), d = s.substr(a + 1, b - a - 1), y = s.substr(b + 1);
    if (!AllDigits(m) || !AllDigits(d) || !AllDigits(y) || m.size() > 2 || d.size() > 2 || y.size() != 4) return 0;
    int mm = _wtoi(m.c_str()), dd = _wtoi(d.c_str()), yy = _wtoi(y.c_str());
    static const int days[] = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
    if (yy < 1 || mm < 1 || mm > 12 || dd < 1) return 0;
    bool leap = (yy % 4 == 0 && yy % 100 != 0) || yy % 400 == 0;
    if (dd > days[mm - 1] + (mm == 2 && leap ? 1 : 0)) return 0;
    return yy * 10000 + mm * 100 + dd;
}

// ---------------------------------------------------------------------- INF ---

static wstring StripComment(const wstring& s)
{
    bool quoted = false;
    for (size_t i = 0; i < s.size(); i++) {
        if (s[i] == L'"') quoted = !quoted;
        else if (s[i] == L';' && !quoted) return s.substr(0, i);
    }
    return s;
}

typedef std::map<wstring, vector<wstring>> Sections;   // upper-case name -> lines

static Sections ReadSections(const wstring& text)
{
    Sections sections;
    vector<wstring>* current = nullptr;
    wstring pending;
    size_t a = 0;
    while (a <= text.size()) {
        size_t nl = text.find(L'\n', a);
        wstring raw = text.substr(a, nl == wstring::npos ? wstring::npos : nl - a);
        a = nl == wstring::npos ? text.size() + 1 : nl + 1;
        wstring line = Trim(pending + StripComment(raw));
        pending.clear();
        if (!line.empty() && line.back() == L'\\') { pending = line.substr(0, line.size() - 1); continue; }
        if (line.empty()) continue;
        if (line[0] == L'[') {
            size_t end = line.find(L']');
            wstring name = Trim(end != wstring::npos && end > 0 ? line.substr(1, end - 1) : line.substr(1));
            current = &sections[Upper(name)];
            continue;
        }
        if (current) current->push_back(line);
    }
    return sections;
}

static wstring Value(const wstring& line)
{
    size_t eq = line.find(L'=');
    return eq == wstring::npos ? line : line.substr(eq + 1);
}

static wstring KeyOf(const wstring& line)
{
    size_t eq = line.find(L'=');
    return eq != wstring::npos && eq > 0 ? Trim(line.substr(0, eq)) : wstring();
}

static vector<wstring> Fields(const wstring& value)
{
    vector<wstring> f;
    size_t a = 0;
    for (;;) {
        size_t c = value.find(L',', a);
        f.push_back(Trim(Trim(Trim(value.substr(a, c == wstring::npos ? wstring::npos : c - a)), L"\"")));
        if (c == wstring::npos) break;
        a = c + 1;
    }
    return f;
}

static const wchar_t* kVersionKeys[] = { L"CATALOGFILE", L"CATALOGFILE.NT", L"CATALOGFILE.NTX86", L"CATALOGFILE.NTIA64",
                                         L"CATALOGFILE.NTAMD64", L"CATALOGFILE.NTARM64", L"DRIVERVER", L"CLASS", L"CLASSGUID", L"PROVIDER" };

wstring InfRecord::VersionValue(const wchar_t* key) const
{
    auto it = ver.find(Upper(key));
    return it == ver.end() ? wstring() : it->second;
}

vector<wstring> InfRecord::CatalogFiles() const
{
    vector<wstring> r;
    for (int i = 0; i < 6; i++) {
        wstring v = VersionValue(kVersionKeys[i]);
        if (v.empty()) continue;
        bool seen = false;
        for (auto& x : r) seen = seen || IEq(x, v);
        if (!seen) r.push_back(v);
    }
    return r;
}

static std::map<wstring, wstring> StringsOf(const Sections& sections)
{
    std::map<wstring, wstring> d;
    vector<wstring> names = { L"STRINGS" };
    for (auto& kv : sections) if (!kv.first.compare(0, 8, L"STRINGS.")) names.push_back(kv.first);
    for (auto& name : names) {
        auto it = sections.find(name);
        if (it == sections.end()) continue;
        for (auto& line : it->second) {
            wstring key = Upper(KeyOf(line));
            if (!key.empty() && !d.count(key)) d[key] = Trim(Trim(Value(line)), L"\"");
        }
    }
    return d;
}

static wstring Resolve(const std::map<wstring, wstring>& strings, const wstring& value)
{
    if (value.size() < 3 || value[0] != L'%' || value.back() != L'%') return value;
    auto it = strings.find(Upper(value.substr(1, value.size() - 2)));
    return it == strings.end() ? value : it->second;
}

// The install section Windows uses for a model line: "<install>.NTamd64" (the models section's
// architecture; undecorated or plain NT = x86), then "<install>.NT", then "<install>".
static wstring PickInstall(const Sections& sections, const wstring& install, const wstring& decoration)
{
    wstring arch = Trim(decoration.substr(0, decoration.find(L'.')));
    if (arch.empty() || IEq(arch, L"NT")) arch = L"NTx86";
    for (auto& s : { install + L"." + arch, install + L".nt" })
        if (sections.count(Upper(s))) return s;
    return install;
}

static int FeatureScore(const Sections& sections, const wstring& install)
{
    int feature = 0xFF;
    auto it = sections.find(Upper(install));
    if (it == sections.end()) return feature;
    for (auto& line : it->second) {
        if (!IEq(KeyOf(line), L"FeatureScore")) continue;
        wstring v = Trim(Value(line));
        if (IStarts(v, L"0x")) v = v.substr(2);
        if (v.empty() || v.size() > 8 || v.find_first_not_of(L"0123456789abcdefABCDEF") != wstring::npos) continue;
        feature = (int)wcstoul(v.c_str(), nullptr, 16);
    }
    return feature;
}

InfRecord InfRecord::Parse(const wstring& path, const wstring& text)
{
    Sections sections = ReadSections(text);
    auto strings = StringsOf(sections);
    InfRecord r;
    r.path = path;
    auto vs = sections.find(L"VERSION");
    if (vs != sections.end())
        for (auto& line : vs->second) {
            wstring key = Upper(KeyOf(line));
            for (auto k : kVersionKeys)
                if (key == k) r.ver[key] = Resolve(strings, Trim(Trim(Value(line)), L"\""));
        }
    auto ms = sections.find(L"MANUFACTURER");
    if (ms == sections.end()) return r;
    for (auto& entry : ms->second) {
        vector<wstring> f = Fields(Value(entry));
        if (f.empty() || f[0].empty()) continue;
        InfManufacturer man;
        man.decorations.assign(f.begin() + 1, f.end());
        for (size_t pos = 0; pos <= man.decorations.size(); pos++) {
            auto sec = sections.find(Upper(pos == 0 ? f[0] : f[0] + L"." + man.decorations[pos - 1]));
            if (sec == sections.end()) continue;
            vector<InfModel> list;
            for (auto& line : sec->second) {
                if (line.find(L'=') == wstring::npos) continue;
                InfModel m;
                m.fields = Fields(Value(line));
                m.picked = PickInstall(sections, m.fields[0], pos == 0 ? L"" : man.decorations[pos - 1]);
                m.feature = FeatureScore(sections, m.picked);
                m.desc = Resolve(strings, Trim(Trim(line.substr(0, line.find(L'='))), L"\""));
                list.push_back(m);
            }
            man.sections[(int)pos] = list;
        }
        r.manufacturers.push_back(man);
    }
    return r;
}

wstring InfCandidate::Str() const
{
    int y = date / 10000, m = date / 100 % 100, d = date % 100;
    if (!date) y = m = d = 1;
    return Fmt(L"%s (%04d-%02d-%02d, %s)", path.c_str(), y, m, d, version.Str().c_str());
}

// ---------------------------------------------------------------- target OS ---

typedef LONG(WINAPI* RtlGetVersionFn)(OSVERSIONINFOEXW*);

TargetOs TargetOs::Current()
{
    TargetOs t;
    OSVERSIONINFOEXW v = { sizeof(v) };
    auto fn = (RtlGetVersionFn)GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion");
#pragma warning(suppress : 4996)
    if (!fn || fn(&v) != 0) GetVersionExW((OSVERSIONINFOW*)&v);
    t.major = (int)v.dwMajorVersion; t.minor = (int)v.dwMinorVersion; t.build = (int)v.dwBuildNumber;
    t.productType = v.wProductType ? v.wProductType : 1;
    // The native architecture (a 32-bit build on 64-bit Windows, x64 emulated on ARM64).
    wchar_t arch[32] = L"AMD64";
    HKEY key;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Environment", 0, KEY_READ, &key) == ERROR_SUCCESS) {
        DWORD size = sizeof(arch) - sizeof(wchar_t), type = 0;
        if (RegQueryValueExW(key, L"PROCESSOR_ARCHITECTURE", nullptr, &type, (BYTE*)arch, &size) != ERROR_SUCCESS || type != REG_SZ)
            wcscpy_s(arch, L"AMD64");
        arch[size / sizeof(wchar_t)] = 0;
        RegCloseKey(key);
    }
    t.arch = Lower(arch);
    return t;
}

wstring TargetOs::Str() const
{
    return Fmt(L"%s %d.%d.%d %s", arch.c_str(), major, minor, build, productType == 1 ? L"workstation" : L"server");
}

static int DecField(const vector<wstring>& p, size_t i)
{
    if (p.size() <= i) return 0;
    wstring s = Trim(p[i]);
    if (IStarts(s, L"0x")) {
        s = s.substr(2);
        if (s.empty() || s.size() > 7 || s.find_first_not_of(L"0123456789abcdefABCDEF") != wstring::npos) return 0;
        return (int)wcstoul(s.c_str(), nullptr, 16);
    }
    return AllDigits(s) && s.size() <= 9 ? _wtoi(s.c_str()) : 0;
}

long long TargetOs::Rank(const wstring& decoration) const
{
    vector<wstring> p;
    size_t a = 0;
    for (;;) {
        size_t dot = decoration.find(L'.', a);
        p.push_back(decoration.substr(a, dot == wstring::npos ? wstring::npos : dot - a));
        if (dot == wstring::npos) break;
        a = dot + 1;
    }
    wstring head = Lower(Trim(p[0]));
    if (head.compare(0, 2, L"nt")) return -1;
    wstring a2 = head.substr(2);
    if (a2.empty() ? arch != L"x86" : a2 != arch) return -1;
    int maj = DecField(p, 1), min = DecField(p, 2), pt = DecField(p, 3), bld = DecField(p, 5);
    if (maj > major || (maj == major && min > minor)) return -1;
    if (bld > build) return -1;
    if (pt != 0 && pt != productType) return -1;
    return ((long long)maj << 44) | ((long long)min << 36) | ((long long)bld << 4) | (a2.empty() ? 0 : 2) | (pt ? 1 : 0);
}

int TargetOs::BestDecoration(const vector<wstring>& decorations) const
{
    int best = -1;
    long long bestKey = -1;
    for (size_t i = 0; i < decorations.size(); i++) {
        long long k = Rank(decorations[i]);
        if (k > bestKey) { best = (int)i; bestKey = k; }
    }
    return best;
}

// ------------------------------------------------------------------ matching ---

void HwidSet::Build(vector<DeviceInfo>& devs, const TargetOs& t)
{
    devices = &devs;
    os = t;
    ids.clear();
    for (auto& d : devs) {
        for (auto& id : d.hardwareIds) if (!id.empty()) ids.insert(Upper(id));
        for (auto& id : d.compatibleIds) if (!id.empty()) ids.insert(Upper(id));
    }
}

// Whether an INF in %windir%\INF came with Windows (an added one is oem<N>.inf). Windows
// signs those through its system catalogs, so most name no CatalogFile of their own.
static bool IsInBox(const wstring& installedInf)
{
    wstring n = Lower(installedInf);
    return !(n.size() > 7 && IStarts(n, L"oem") && n.substr(n.size() - 4) == L".inf" && AllDigits(n.substr(3, n.size() - 7)));
}

static long long RankOf(bool isSigned, const wstring& picked, int feature)
{
    int sig = isSigned ? 0 : Lower(picked).find(L".nt") != wstring::npos ? 0x8000 : 0xC000;
    return (long long)(sig + feature) << 16;
}

wstring HwidSet::PickCatalog(const InfRecord& r, bool& isSigned) const
{
    const wchar_t* own = os.arch == L"amd64" ? L"CatalogFile.NTamd64" : os.arch == L"arm64" ? L"CatalogFile.NTarm64" : L"CatalogFile.NTx86";
    isSigned = !r.VersionValue(L"CatalogFile").empty() || !r.VersionValue(L"CatalogFile.NT").empty() || !r.VersionValue(own).empty()
               || (os.arch == L"amd64" && !r.VersionValue(L"CatalogFile.NTia64").empty());
    wstring c = r.VersionValue(own);
    if (c.empty() && os.arch == L"amd64") c = r.VersionValue(L"CatalogFile.NTx86");
    if (c.empty()) c = r.VersionValue(L"CatalogFile.NT");
    if (c.empty()) c = r.VersionValue(L"CatalogFile");
    return c;
}

void HwidSet::SetOsAttr(InfCandidate& c, const wstring& osAttr) const
{
    c.catOsAttr = osAttr;
    c.catalogOk = !osAttr.empty() && osAttr.find(Fmt(L"2:%d.%d", os.major == 11 ? 10 : os.major, os.minor)) != wstring::npos;
}

bool HwidSet::Match(const InfRecord& r, InfCandidate& c, bool inBox) const
{
    c = InfCandidate();
    c.path = r.path;
    bool isSigned;
    c.catalog = PickCatalog(r, isSigned);
    isSigned = isSigned || inBox;
    for (auto& man : r.manufacturers) {
        int best = os.BestDecoration(man.decorations);
        int pos = best >= 0 ? 1 + best : os.arch == L"x86" ? 0 : -1;
        auto sec = pos < 0 ? man.sections.end() : man.sections.find(pos);
        if (sec == man.sections.end()) continue;
        for (auto& m : sec->second) {
            bool present = false;
            for (size_t i = 1; i < m.fields.size() && !present; i++) present = ids.count(Upper(m.fields[i])) > 0;
            if (!present) continue;
            c.models.push_back(m.fields);
            c.names.push_back(m.desc);
            c.modelRanks.push_back(RankOf(isSigned, m.picked, m.feature));
        }
    }
    if (c.models.empty()) return false;
    if (!c.catalog.empty()) {
        auto it = r.cats.find(Upper(c.catalog));
        if (it != r.cats.end()) SetOsAttr(c, it->second);
    }
    wstring dv = r.VersionValue(L"DriverVer");
    if (!dv.empty()) {
        vector<wstring> f = Fields(dv);   // "mm/dd/yyyy, w.x.y.z"
        c.date = ParseDate(f[0]);
        if (f.size() > 1) ParseVersion(f[1], c.version);
    }
    return true;
}

// A .cat's OSAttr, as SDIO's findosattr: the longest "2:x.y,..." after the UTF-16 "OSAtt".
static wstring OsAttrOf(const std::string& b)
{
    static const char kOsAtt[] = { 'O', 0, 'S', 0, 'A', 0, 't', 0, 't', 0 };
    wstring best;
    for (size_t p = 0; p + sizeof(kOsAtt) <= b.size(); p++) {
        if (memcmp(b.data() + p, kOsAtt, sizeof(kOsAtt))) continue;
        for (size_t off = 0; off < 2; off++) {
            if (p + off >= b.size()) continue;
            size_t len = std::min<size_t>(800, b.size() - p - off) & ~(size_t)1;
            wstring s((const wchar_t*)(b.data() + p + off), len / 2);
            // leftmost match of \d:\d+\.\d+(,\d:\d+\.\d+)*
            auto digit = [](wchar_t c) { return c >= L'0' && c <= L'9'; };
            auto one = [&](size_t i) -> size_t {   // length of \d:\d+\.\d+ at i, 0 = none
                size_t k = i;
                if (k >= s.size() || !digit(s[k++])) return 0;
                if (k >= s.size() || s[k++] != L':') return 0;
                size_t d = k;
                while (k < s.size() && digit(s[k])) k++;
                if (k == d || k >= s.size() || s[k++] != L'.') return 0;
                d = k;
                while (k < s.size() && digit(s[k])) k++;
                return k == d ? 0 : k - i;
            };
            for (size_t i = 0; i < s.size(); i++) {
                size_t n = one(i);
                if (!n) continue;
                size_t end = i + n;
                while (end < s.size() && s[end] == L',') {
                    size_t m = one(end + 1);
                    if (!m) break;
                    end += 1 + m;
                }
                if (end - i > best.size()) best = s.substr(i, end - i);
                break;
            }
        }
    }
    return best;
}

static int IdIndex(const vector<wstring>& ids, const wstring& id)
{
    for (size_t i = 0; i < ids.size(); i++) if (IEq(ids[i], id)) return (int)i;
    return -1;
}

long long Score(const DeviceInfo& d, const InfCandidate& c, const wstring* onlyId, wstring& matched, size_t* model)
{
    long long best = LLONG_MAX;
    matched.clear();
    for (size_t m = 0; m < c.models.size(); m++) {
        auto& f = c.models[m];
        for (size_t k = 1; k < f.size(); k++) {
            if (onlyId && !IEq(f[k], *onlyId)) continue;
            int i = IdIndex(d.hardwareIds, f[k]), j = IdIndex(d.compatibleIds, f[k]);
            long long s = i >= 0 ? (k == 1 ? i : 0x1000 + i + 0x100 * (long long)(k - 1))
                        : j >= 0 ? (k == 1 ? 0x2000 + j : 0x3000 + j + 0x100 * (long long)(k - 1)) : -1;
            if (s < 0) continue;
            s += c.modelRanks[m];
            if (s < best) { best = s; matched = f[k]; if (model) *model = m; }
        }
    }
    return best;
}

static bool Better(const InfCandidate& a, long long sa, const InfCandidate& b, long long sb)
{
    if (a.catalogOk != b.catalogOk) return a.catalogOk;
    if (sa != sb) return sa < sb;
    if (a.date != b.date) return a.date > b.date;
    return b.version < a.version;
}

// Every disk drive has the ID "GenDisk", and Windows' own disk.inf runs them all: a disk INF in a pack is a filter
// (CRU's write blocker matches GenDisk, so every disk; Windows might not start after it). Only a person may pick one.
static bool IsDisk(const DeviceInfo& d) { return IdIndex(d.hardwareIds, L"GenDisk") >= 0 || IdIndex(d.compatibleIds, L"GenDisk") >= 0; }

// Disks, and a storage controller that works: Windows may run from it, and packs hold drivers that fit any maker's one
// (Enmotus' virtual AHCI: every Intel SATA controller): the PC can freeze or not start again.
bool OnlyByHand(const DeviceInfo& d) { return IsDisk(d) || (d.storage && d.hasMatchingId && (!d.HasProblem() || d.errorCode == 22)); }

// Windows calls it fine, yet no driver runs it. Without a hardware ID no INF could match it, so it doesn't count.
bool HasNoDriver(const DeviceInfo& d) { return !d.HasProblem() && !d.hasMatchingId && d.driverInf.empty() && !d.hardwareIds.empty(); }

static bool ShouldInstall(const DeviceInfo& d, const DriverChoice& ch, wstring& reason)
{
    if (IsDisk(d)) { reason = L"disk drive: never picked automatically"; return false; }
    if (OnlyByHand(d)) { reason = L"storage controller works: never switched automatically"; return false; }
    if (d.HasProblem() && d.errorCode != 22) { reason = Fmt(L"device has a problem (code %u)", d.errorCode); return true; }
    if (!d.hasMatchingId) { reason = L"no driver installed"; return true; }
    if (IEq(d.matchingId, L"PCI\\CC_0300")) { reason = L"basic display driver only"; return true; }
    if (d.currentRank == LLONG_MAX) { reason = L"current driver's rank unknown"; return false; }
    if (ch.score >= d.currentRank) {
        reason = Fmt(L"current driver ranks same or better (%08llX vs %08llX)", d.currentRank, ch.score);
        return false;
    }
    if (!ch.inf->catalogOk) {
        reason = L"better rank, but catalog not signed for this Windows (OSAttr " + (ch.inf->catOsAttr.empty() ? wstring(L"none") : ch.inf->catOsAttr) + L")";
        return false;
    }
    reason = Fmt(L"better rank than current driver (%08llX < %08llX)", ch.score, d.currentRank);
    return true;
}

// A device to install that has no driver, or only one of Windows' own, is called something like "Microsoft Basic
// Display Adapter": the new driver's name for it says what it is. A maker's driver already gave it a good name.
static wstring NameFor(const DeviceInfo& d, bool install, const wstring& desc)
{
    wstring n = Trim(desc);
    return install && !n.empty() && n[0] != L'%' && (d.driverInf.empty() || IsInBox(d.driverInf)) ? n : Trim(d.name);
}

vector<DriverChoice> ChooseDrivers(vector<DeviceInfo>& devices, const vector<InfCandidate>& cands)
{
    vector<DriverChoice> result;
    for (auto& d : devices) {
        DriverChoice best;
        bool have = false;
        for (auto& c : cands) {
            wstring matched;
            size_t model = 0;
            long long s = Score(d, c, nullptr, matched, &model);
            if (s == LLONG_MAX) continue;
            if (!have || Better(c, s, *best.inf, best.score)) {
                best.device = &d; best.inf = &c; best.score = s; best.matchedId = matched; best.name = c.names[model];
                have = true;
            }
        }
        if (!have) continue;
        best.install = ShouldInstall(d, best, best.reason);
        best.reason += Fmt(L" [matched %s; current %s]", best.matchedId.c_str(), d.hasMatchingId ? d.matchingId.c_str() : L"none");
        best.name = NameFor(d, best.install, best.name);
        result.push_back(best);
    }
    return result;
}

vector<InfCandidate> MatchAll(const vector<InfRecord>& records, const HwidSet& present)
{
    vector<InfCandidate> out;
    for (auto& r : records) {
        InfCandidate c;
        if (present.Match(r, c)) out.push_back(c);
    }
    return out;
}

// ------------------------------------------------------------------- devices ---

static bool GetMultiSz(HDEVINFO set, SP_DEVINFO_DATA& dev, DWORD prop, vector<wstring>& out)
{
    DWORD type = 0, need = 0;
    SetupDiGetDeviceRegistryPropertyW(set, &dev, prop, &type, nullptr, 0, &need);
    if (!need) return false;
    vector<BYTE> buf(need + 4, 0);
    if (!SetupDiGetDeviceRegistryPropertyW(set, &dev, prop, &type, buf.data(), need, nullptr)) return false;
    const wchar_t* p = (const wchar_t*)buf.data();
    if (type == REG_SZ) { if (*p) out.push_back(p); return !out.empty(); }
    for (; *p; p += wcslen(p) + 1) out.push_back(p);
    return !out.empty();
}

static wstring RegString(HKEY key, const wchar_t* name)
{
    wchar_t buf[1024];
    DWORD size = sizeof(buf) - sizeof(wchar_t), type = 0;
    if (RegQueryValueExW(key, name, nullptr, &type, (BYTE*)buf, &size) != ERROR_SUCCESS || (type != REG_SZ && type != REG_EXPAND_SZ)) return wstring();
    buf[size / sizeof(wchar_t)] = 0;
    return buf;
}

// SDIO calc_score_h: score the current driver's own INF on its MatchingDeviceId.
static void RankCurrentDriver(DeviceInfo& d, const TargetOs& os, std::map<wstring, InfRecord*>& infs, vector<InfRecord>& store)
{
    if (!d.hasMatchingId) return;
    if (!d.driverInf.empty()) {
        wstring key = Upper(d.driverInf);
        auto it = infs.find(key);
        if (it == infs.end()) {
            wchar_t win[MAX_PATH] = L"";
            GetWindowsDirectoryW(win, MAX_PATH);
            std::string bytes;
            InfRecord* rec = nullptr;
            if (ReadWholeFile(Join(Join(win, L"INF"), d.driverInf), bytes)) {
                store.push_back(InfRecord::Parse(d.driverInf, DecodeText(bytes)));
                rec = &store.back();
            }
            it = infs.insert({ key, rec }).first;
        }
        if (it->second) {
            vector<DeviceInfo> one(1, d);
            HwidSet h;
            h.Build(one, os);
            InfCandidate cur;
            wstring matched;
            if (h.Match(*it->second, cur, IsInBox(d.driverInf))) d.currentRank = Score(d, cur, &d.matchingId, matched);
            if (d.currentRank != LLONG_MAX) return;
        }
    }
    int i = IdIndex(d.hardwareIds, d.matchingId), j = IdIndex(d.compatibleIds, d.matchingId);
    if (i >= 0 || j >= 0) d.currentRank = (0xFFLL << 16) + (i >= 0 ? i : 0x2000 + j);
}

// The class name Device Manager shows ("디스플레이 어댑터"); a device with no class is 기타 장치, as in the C# tools.
static wstring ClassDescription(GUID guid)
{
    static const GUID other = { 0x4d36e97e, 0xe325, 0x11ce, { 0xbf, 0xc1, 0x08, 0x00, 0x2b, 0xe1, 0x03, 0x18 } };
    if (guid == GUID_NULL) guid = other;
    wchar_t text[LINE_LEN];
    if (SetupDiGetClassDescriptionW(&guid, text, ARRAYSIZE(text), nullptr) && text[0]) return text;
    if (guid != other) return ClassDescription(GUID_NULL);
    return T(L"기타 장치");
}

vector<DeviceInfo> Scan(const TargetOs& os)
{
    vector<DeviceInfo> list;
    HDEVINFO set = SetupDiGetClassDevsW(nullptr, nullptr, nullptr, DIGCF_ALLCLASSES | DIGCF_PRESENT);
    if (set == INVALID_HANDLE_VALUE) return list;
    SP_DEVINFO_DATA dev = { sizeof(dev) };
    for (DWORD i = 0; SetupDiEnumDeviceInfo(set, i, &dev); i++) {
        DeviceInfo d;
        GetMultiSz(set, dev, SPDRP_HARDWAREID, d.hardwareIds);
        GetMultiSz(set, dev, SPDRP_COMPATIBLEIDS, d.compatibleIds);
        vector<wstring> name;
        if (!GetMultiSz(set, dev, SPDRP_FRIENDLYNAME, name)) GetMultiSz(set, dev, SPDRP_DEVICEDESC, name);
        d.name = name.empty() ? L"(unknown)" : name[0];
        wchar_t inst[MAX_DEVICE_ID_LEN + 1];
        if (SetupDiGetDeviceInstanceIdW(set, &dev, inst, ARRAYSIZE(inst), nullptr)) d.deviceId = inst;
        ULONG status = 0, problem = 0;
        if (CM_Get_DevNode_Status(&status, &problem, dev.DevInst, 0) == CR_SUCCESS && (status & DN_HAS_PROBLEM)) d.errorCode = problem;
        // The driver key (Control\Class\{guid}\NNNN) records the ID the driver matched on.
        vector<wstring> drv;
        if (GetMultiSz(set, dev, SPDRP_DRIVER, drv)) {
            HKEY key;
            if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, (L"SYSTEM\\CurrentControlSet\\Control\\Class\\" + drv[0]).c_str(), 0, KEY_READ, &key) == ERROR_SUCCESS) {
                d.matchingId = RegString(key, L"MatchingDeviceId");
                d.hasMatchingId = !d.matchingId.empty();
                d.driverInf = RegString(key, L"InfPath");
                d.driverVersion = RegString(key, L"DriverVersion");
                RegCloseKey(key);
            }
        }
        d.className = ClassDescription(dev.ClassGuid);
        static const GUID scsi = { 0x4d36e97b, 0xe325, 0x11ce, { 0xbf, 0xc1, 0x08, 0x00, 0x2b, 0xe1, 0x03, 0x18 } };
        static const GUID hdc = { 0x4d36e96a, 0xe325, 0x11ce, { 0xbf, 0xc1, 0x08, 0x00, 0x2b, 0xe1, 0x03, 0x18 } };
        d.storage = dev.ClassGuid == scsi || dev.ClassGuid == hdc;
        list.push_back(d);
    }
    SetupDiDestroyDeviceInfoList(set);
    std::map<wstring, InfRecord*> infs;
    vector<InfRecord> store;
    store.reserve(list.size());   // pointers into it stay valid
    for (auto& d : list) RankCurrentDriver(d, os, infs, store);
    return list;
}

// ------------------------------------------------------------------- sources ---

wstring SplitImageIndex(const wstring& path, int& image)
{
    image = 1;
    size_t c = path.rfind(L':');
    if (c != wstring::npos && c > 1 && IEnds(path.substr(0, c), L".wim") && AllDigits(path.substr(c + 1))) {
        int n = _wtoi(path.substr(c + 1).c_str());
        if (n >= 1) { image = n; return path.substr(0, c); }
    }
    return path;
}

bool SourceExists(const wstring& path)
{
    int image;
    return IsDir(path) || IsFile(SplitImageIndex(path, image));
}

static bool IsPackExt(const wstring& ext) { return ext == L".ZIP" || ext == L".7Z" || ext == L".WIM"; }

// An SDIO pack unpacked into a folder of its name ("DP_LAN_Intel_26111"), read and indexed as one pack: the C#
// version's PackFolderName, ^DP_[^.]+_\d{5}$.
static bool IsPackFolder(const wstring& dir)
{
    wstring n = Upper(NameOf(dir));
    if (n.size() < 10 || n.compare(0, 3, L"DP_") || n[n.size() - 6] != L'_' || n.find(L'.') != wstring::npos) return false;
    return n.find_first_not_of(L"0123456789", n.size() - 5) == wstring::npos;
}

// .NET's EnumerateFiles(AllDirectories) order: a folder's files, then each subfolder in turn. With packFolders, pack
// folders go there without looking into them.
static void WalkFiles(const wstring& dir, bool (*want)(const wstring&), vector<wstring>& out, vector<wstring>* packFolders = nullptr)
{
    vector<wstring> subdirs;
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(LongPath(Join(dir, L"*")).c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return;
    do {
        if (!wcscmp(fd.cFileName, L".") || !wcscmp(fd.cFileName, L"..")) continue;
        wstring p = Join(dir, fd.cFileName);
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) { if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)) (packFolders && IsPackFolder(p) ? *packFolders : subdirs).push_back(p); }
        else if (want(p)) out.push_back(p);
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    for (auto& s : subdirs) WalkFiles(s, want, out, packFolders);
}

static wstring RelSlash(const wstring& root, const wstring& p)
{
    wstring r = p.substr(root.size() + (root.back() == L'\\' ? 0 : 1));
    std::replace(r.begin(), r.end(), L'\\', L'/');
    return r;
}

static vector<InfRecord> RecordsFromFolder(const wstring& folder, vector<wstring>* packFolders = nullptr)
{
    wstring root = FullPath(folder);
    vector<wstring> files;
    WalkFiles(root, [](const wstring& p) { return ExtOf(p) == L".INF"; }, files, packFolders);
    vector<InfRecord> records;
    for (auto& inf : files) {
        std::string bytes;
        if (!ReadWholeFile(inf, bytes)) continue;
        InfRecord rec = InfRecord::Parse(RelSlash(root, inf), DecodeText(bytes));
        for (auto& cat : rec.CatalogFiles()) {
            std::string cb;
            if (ReadWholeFile(Join(DirOf(inf), cat), cb)) rec.cats[Upper(cat)] = OsAttrOf(cb);
        }
        records.push_back(rec);
    }
    return records;
}

static vector<wstring> PackFiles(const wstring& folder)
{
    vector<wstring> packs, packFolders;   // a .zip some driver in a pack folder carries is not a pack
    WalkFiles(folder, [](const wstring& p) { return IsPackExt(ExtOf(p)); }, packs, &packFolders);
    std::sort(packs.begin(), packs.end(), [](const wstring& a, const wstring& b) { return Upper(a) < Upper(b); });
    return packs;
}

// 7z.exe + 7z.dll + License.txt that build.cmd embeds (RCDATA 701-703), written once per run to a new
// drvinst_7z_* folder in the run's temp folder. Empty when built without them or when %TEMP% can't be written.
static wstring Embedded7z()
{
    static const wstring exe = [] {
        const LPCWSTR rcdata = MAKEINTRESOURCEW(10);  // RT_RCDATA, spelled out because UNICODE is not defined
        if (!FindResourceW(nullptr, MAKEINTRESOURCEW(701), rcdata)) return wstring();
        wstring dir = NewTempDir(L"drvinst_7z_");
        const wchar_t* names[] = { L"7z.exe", L"7z.dll", L"License.txt" };
        for (int i = 0; i < 3; i++) {
            HRSRC r = FindResourceW(nullptr, MAKEINTRESOURCEW(701 + i), rcdata);
            HGLOBAL h = r ? LoadResource(nullptr, r) : nullptr;
            const void* data = h ? LockResource(h) : nullptr;
            DWORD size = r ? SizeofResource(nullptr, r) : 0, written = 0;
            HANDLE f = data ? CreateFileW(Join(dir, names[i]).c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr)
                            : INVALID_HANDLE_VALUE;
            bool ok = f != INVALID_HANDLE_VALUE && WriteFile(f, data, size, &written, nullptr) && written == size;
            if (f != INVALID_HANDLE_VALUE) CloseHandle(f);
            if (!ok) { DeleteTree(dir); return wstring(); }
        }
        return Join(dir, L"7z.exe");
    }();
    return exe;
}

// 7z.exe beside this exe, installed, on PATH, or else the one built into this exe.
wstring Find7z()
{
    wstring own = Join(ExeDir(), L"7z.exe");
    if (IsFile(own)) return own;
    wchar_t pf[MAX_PATH] = L"";
    for (auto var : { L"ProgramFiles", L"ProgramW6432", L"ProgramFiles(x86)" })
        if (GetEnvironmentVariableW(var, pf, MAX_PATH) && IsFile(Join(Join(pf, L"7-Zip"), L"7z.exe")))
            return Join(Join(pf, L"7-Zip"), L"7z.exe");
    wchar_t buf[MAX_PATH * 2];
    DWORD n = SearchPathW(nullptr, L"7z.exe", nullptr, ARRAYSIZE(buf), buf, nullptr);
    if (n && n < ARRAYSIZE(buf)) return wstring(buf);
    return Embedded7z();
}

static bool Run7z(const wstring& args, wstring& error)
{
    wstring exe = Find7z();
    if (exe.empty()) { error = L"reading a .7z/.zip/.wim needs 7-Zip (the built-in one could not be written to %TEMP%)"; return false; }
    std::string out;
    int rc = RunCapture(Q(exe) + L" " + args, &out);
    if (rc == 0) return true;
    error = Fmt(L"7-Zip exit %d: ", rc) + Trim(DecodeText(out));
    return false;
}

// 7-Zip shows a multi-image WIM's images as folders "1\", "2\"...; one image sits at the root.
static bool ImagePrefix(const wstring& archive, int image, wstring& prefix, wstring& error)
{
    prefix.clear();
    if (ExtOf(archive) != L".WIM") return true;
    std::string out;
    if (RunCapture(Q(Find7z()) + L" l -slt " + Q(archive) + L" \"-x!*\"", &out) != 0) { error = L"7-Zip can't read " + archive; return false; }
    size_t at = out.find("\nImages = ");
    int images = at == std::string::npos ? 1 : atoi(out.c_str() + at + 10);
    if (image > images) { error = Fmt(L"%s has %d image(s); there is no image %d", NameOf(archive).c_str(), images, image); return false; }
    if (images > 1) prefix = Fmt(L"%d\\", image);
    return true;
}

// What tells a changed pack: a file's size; for a pack folder a number from the names (and file sizes) right in it,
// the same as the C# version's PackSize.
static ULONGLONG PackSize(const wstring& pack)
{
    if (!IsDir(pack)) return FileSize(pack);
    ULONGLONG sum = 0;
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(LongPath(Join(pack, L"*")).c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return 0;
    do {
        if (!wcscmp(fd.cFileName, L".") || !wcscmp(fd.cFileName, L"..")) continue;
        wstring s = Lower(fd.cFileName);
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) s += Fmt(L"|%llu", ((ULONGLONG)fd.nFileSizeHigh << 32) | fd.nFileSizeLow);
        ULONGLONG f = 14695981039346656037ULL;   // FNV-1a 64
        for (wchar_t c : s) { f ^= c; f *= 1099511628211ULL; }
        sum += f;
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    return sum & 0x7FFFFFFFFFFFFFFFULL;
}

// Our index (.drvidx: gzip'd UTF-8 tab-separated lines), fresh when the pack size matches (null: not looked at).
static bool LoadIndex(const wstring& file, const ULONGLONG* packSize, vector<InfRecord>& records)
{
    std::string gz, raw;
    if (!ReadWholeFile(file, gz) || !Inflate(gz, raw)) return false;
    records.clear();
    InfRecord* rec = nullptr;
    InfManufacturer* man = nullptr;
    vector<InfModel>* sec = nullptr;
    size_t a = 0;
    bool first = true;
    while (a < raw.size()) {
        size_t nl = raw.find('\n', a);
        std::string line = raw.substr(a, nl == std::string::npos ? std::string::npos : nl - a);
        a = nl == std::string::npos ? raw.size() : nl + 1;
        vector<wstring> f;
        size_t b = 0;
        for (;;) {
            size_t t = line.find('\t', b);
            f.push_back(FromUtf8(line.substr(b, t == std::string::npos ? std::string::npos : t - b)));
            if (t == std::string::npos) break;
            b = t + 1;
        }
        if (first) {
            if (f.size() != 4 || f[0] != L"drvidx" || f[1] != L"4" || (packSize && f[2] != Fmt(L"%llu", *packSize))) return false;
            first = false;
            continue;
        }
        const wstring& k = f[0];
        if (k == L"inf" && f.size() >= 2) { records.push_back(InfRecord()); rec = &records.back(); rec->path = f[1]; man = nullptr; sec = nullptr; }
        else if (k == L"v" && rec && f.size() >= 3) rec->ver[Upper(f[1])] = f[2];
        else if (k == L"c" && rec && f.size() >= 3) rec->cats[Upper(f[1])] = f[2];
        else if (k == L"m" && rec) { rec->manufacturers.push_back(InfManufacturer()); man = &rec->manufacturers.back(); man->decorations.assign(f.begin() + 1, f.end()); sec = nullptr; }
        else if (k == L"s" && man && f.size() >= 2) sec = &man->sections[_wtoi(f[1].c_str())];
        else if (k == L"d" && sec && f.size() >= 4) {
            InfModel m;
            m.picked = f[1];
            m.feature = _wtoi(f[2].c_str());
            m.desc = f[3];
            m.fields.assign(f.begin() + 4, f.end());
            if (m.fields.empty()) m.fields.push_back(L"");
            sec->push_back(m);
        }
        else if (k == L"end") return true;
        else return false;
    }
    return false;   // cut off: no "end"
}

static wstring LocalAppData()
{
    wchar_t buf[MAX_PATH] = L"";
    return SUCCEEDED(SHGetFolderPathW(nullptr, CSIDL_LOCAL_APPDATA, nullptr, 0, buf)) ? wstring(buf) : wstring();
}

// /index: dirs, indexes\ beside or above the pack, then the C# version's automatic cache.
static vector<wstring> IndexCandidates(const wstring& pack)
{
    wstring name = BaseOf(pack) + L".drvidx";
    vector<wstring> dirs = g_indexDirs, out;
    for (wstring d = DirOf(pack); !d.empty(); ) {
        dirs.push_back(Join(d, L"indexes"));
        wstring up = DirOf(d);
        if (up == d || up.empty()) break;
        d = up;
    }
    // A pack named as another in its source has its folder's name in front (SameNameIndex in the C# version); tried
    // first, as the plain name may be the other pack's, of the same size.
    wstring other = NameOf(DirOf(FullPath(pack))) + L"_" + name;
    for (auto& d : dirs)
        for (auto& n : { other, name })
            if (IsFile(Join(d, n))) out.push_back(FullPath(Join(d, n)));
    wstring lad = LocalAppData();
    if (!lad.empty()) {
        unsigned h = 2166136261u;   // FNV-1a over the lower-case full path, as CacheIndexFile
        for (wchar_t c : Lower(FullPath(pack))) { h ^= c; h *= 16777619u; }
        wstring cache = Join(Join(Join(lad, L"drvinst"), L"indexes"), BaseOf(pack) + Fmt(L"_%08x", h) + L".drvidx");
        if (IsFile(cache)) out.push_back(cache);
    }
    return out;
}

// The index an SDIO base holds in itself, indexes\<pack folder>.drvidx for each folder at its top (src\WimBase.cs makes
// it). False when a folder has none. "[DELETED]": 7-Zip's name for what updates left behind.
static bool IndexInWim(const wstring& wim, vector<InfRecord>& records)
{
    records.clear();
    std::string out;
    wstring exe = Find7z();
    if (exe.empty() || RunCapture(Q(exe) + L" l -ba -slt " + Q(wim) + L" \"-x!*\\*\"", &out) != 0) return false;
    vector<wstring> top;
    bool own = false;
    wstring path, text = DecodeText(out);
    for (size_t a = 0; a < text.size(); ) {
        size_t nl = text.find(L'\n', a);
        wstring line = Trim(text.substr(a, nl == wstring::npos ? wstring::npos : nl - a));
        a = nl == wstring::npos ? text.size() : nl + 1;
        if (!line.compare(0, 7, L"Path = ")) path = line.substr(7);
        else if (line == L"Folder = +" && Upper(path) == L"INDEXES") own = true;
        else if (line == L"Folder = +" && path != L"[DELETED]") top.push_back(path);
    }
    if (!own || top.empty()) return false;
    wstring tmp = NewTempDir(L"drvinst_inf_"), error;
    bool ok = Run7z(L"x " + Q(wim) + L" -o" + Q(tmp) + L" -y \"indexes\\*.drvidx\"", error);
    for (size_t i = 0; ok && i < top.size(); i++) {
        vector<InfRecord> part;
        ok = LoadIndex(Join(Join(tmp, L"indexes"), top[i] + L".drvidx"), nullptr, part);
        for (auto& r : part) { r.path = top[i] + L"/" + r.path; records.push_back(r); }
    }
    DeleteTree(tmp);
    return ok;
}

// A pack's INFs: a fresh index, else its .inf/.cat files, from a pack file through 7-Zip.
// shortcut: SDIO's indexes\*.bin are not read here (the C# version uses them); index the packs with drvinst index.
static bool PackRecords(const wstring& path, vector<InfRecord>& records, wstring& error)
{
    int image;
    wstring file = SplitImageIndex(path, image);
    bool folder = IsDir(file);
    if (!folder && !IsFile(file)) { error = L"path not found: " + path; return false; }
    if (!folder && !IsPackExt(ExtOf(file))) { error = L"unsupported source type: " + ExtOf(file); return false; }
    if (image == 1) {
        ULONGLONG size = PackSize(file);
        for (auto& idx : IndexCandidates(file))
            if (LoadIndex(idx, &size, records)) return true;
        if (ExtOf(file) == L".WIM" && IndexInWim(file, records)) return true;
    }
    if (folder) { records = RecordsFromFolder(file); return true; }
    wstring tmp = NewTempDir(L"drvinst_inf_");
    bool ok = Run7z(L"x " + Q(file) + L" -o" + Q(tmp) + L" -r \"*.inf\" \"*.cat\" -y", error);
    wstring prefix;
    if (ok) ok = ImagePrefix(file, image, prefix, error);
    if (ok) {
        wstring root = Join(tmp, prefix);
        records = IsDir(root) ? RecordsFromFolder(root) : vector<InfRecord>();
    }
    DeleteTree(tmp);
    return ok;
}

vector<InfRecord> ListRecords(const wstring& source, vector<wstring>& errors)
{
    if (!IsDir(source)) {
        vector<InfRecord> r;
        wstring e;
        if (!PackRecords(source, r, e)) errors.push_back(e);
        return r;
    }
    wstring root = FullPath(source);
    vector<wstring> packFolders;
    vector<InfRecord> records = RecordsFromFolder(root, &packFolders);
    std::sort(packFolders.begin(), packFolders.end(), [](const wstring& a, const wstring& b) { return Upper(a) < Upper(b); });
    for (auto& dir : packFolders) {
        vector<InfRecord> part;
        wstring e;
        if (PackRecords(dir, part, e)) for (auto& r : part) { r.path = RelSlash(root, dir) + L"/" + r.path; records.push_back(r); }
    }
    for (auto& pack : PackFiles(root)) {
        wstring rel = RelSlash(root, pack), e;
        vector<InfRecord> part;
        if (!PackRecords(pack, part, e)) { errors.push_back(rel + L": " + e); continue; }
        for (auto& r : part) { r.path = rel + L"|" + r.path; records.push_back(r); }
    }
    return records;
}

// ------------------------------------------------------------------- install ---

bool IsAdmin()
{
    SID_IDENTIFIER_AUTHORITY nt = SECURITY_NT_AUTHORITY;
    PSID admins = nullptr;
    BOOL member = FALSE;
    if (AllocateAndInitializeSid(&nt, 2, SECURITY_BUILTIN_DOMAIN_RID, DOMAIN_ALIAS_RID_ADMINS, 0, 0, 0, 0, 0, 0, &admins)) {
        if (!CheckTokenMembership(nullptr, admins, &member)) member = FALSE;
        FreeSid(admins);
    }
    return member != FALSE;
}

typedef BOOL(WINAPI* IsWow64ProcessFn)(HANDLE, PBOOL);

bool IsWow64()
{
    auto fn = (IsWow64ProcessFn)GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "IsWow64Process");
    BOOL wow = FALSE;
    return fn && fn(GetCurrentProcess(), &wow) && wow;
}

static wstring SetupLogPath(bool& vista)
{
    wchar_t win[MAX_PATH] = L"";
    GetWindowsDirectoryW(win, MAX_PATH);
    wstring dev = Join(Join(win, L"INF"), L"setupapi.dev.log");
    vista = IsFile(dev);
    return vista ? dev : Join(win, L"setupapi.log");
}

// The failed ">>>  [... - <path>\x.inf]" sections of setupapi.dev.log: FAILURE code and "!!!" lines.
// infName null = every failed INF section (shown only for its FAILURE); else that INF's, "!!!" lines too.
wstring SetupLogErrors(const std::string& text, const wstring* infName)
{
    wstring out, header, failure;
    vector<wstring> errors;
    bool inSection = false;
    size_t a = 0;
    while (a < text.size()) {
        size_t nl = text.find('\n', a);
        std::string raw = text.substr(a, nl == std::string::npos ? std::string::npos : nl - a);
        a = nl == std::string::npos ? text.size() : nl + 1;
        while (!raw.empty() && (raw.back() == '\r' || raw.back() == ' ')) raw.pop_back();
        int n = MultiByteToWideChar(CP_ACP, 0, raw.data(), (int)raw.size(), nullptr, 0);
        wstring line((size_t)n, L'\0');
        if (n) MultiByteToWideChar(CP_ACP, 0, raw.data(), (int)raw.size(), &line[0], n);
        if (!line.compare(0, 6, L">>>  [")) {
            header = line.substr(6);
            while (!header.empty() && header.back() == L']') header.pop_back();
            inSection = true; failure.clear(); errors.clear();
        }
        else if (!inSection) continue;
        else if (!line.compare(0, 3, L"!!!")) {
            wstring e, s = Trim(line.substr(3));
            bool space = false;
            for (wchar_t c : s) { bool sp = c == L' ' || c == L'\t'; if (sp && space) continue; e += sp ? L' ' : c; space = sp; }
            errors.push_back(e);
        }
        else if (!line.compare(0, 19, L"<<<  [Exit status: ")) {
            bool ours = infName ? IEnds(header, L"\\" + *infName) : IEnds(header, L".inf");
            size_t f = line.find(L"FAILURE(0x");
            if (f != wstring::npos) {
                DWORD code = wcstoul(line.c_str() + f + 10, nullptr, 16);
                failure = ErrText(code);
            }
            if (ours && (!failure.empty() || (infName && !errors.empty()))) {
                out += L"   setupapi: " + (infName ? wstring() : NameOf(header.substr(header.rfind(L" - ") + 3)) + L" ")
                     + (failure.empty() ? wstring(L"errors logged") : failure) + L"\r\n";
                for (size_t i = 0; i < errors.size() && i < 6; i++) out += L"     " + errors[i] + L"\r\n";
            }
            inSection = false;
        }
    }
    return out;
}

static std::string ReadLogFrom(const wstring& path, ULONGLONG from)
{
    std::string text;
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return text;
    LARGE_INTEGER size = {}, pos;
    GetFileSizeEx(h, &size);
    if (from > (ULONGLONG)size.QuadPart) from = 0;
    if ((ULONGLONG)size.QuadPart - from > (8 << 20)) from = (ULONGLONG)size.QuadPart - (8 << 20);
    pos.QuadPart = (LONGLONG)from;
    SetFilePointerEx(h, pos, nullptr, FILE_BEGIN);
    text.resize((size_t)((ULONGLONG)size.QuadPart - from));
    DWORD got = 0;
    if (!text.empty() && !ReadFile(h, &text[0], (DWORD)text.size(), &got, nullptr)) got = 0;
    text.resize(got);
    CloseHandle(h);
    return text;
}

typedef BOOL(WINAPI* DiInstallDriverFn)(HWND, PCWSTR, DWORD, PBOOL);
typedef BOOL(WINAPI* UpdateDriverFn)(HWND, LPCWSTR, LPCWSTR, DWORD, PBOOL);

// One INF: DiInstallDriver on Vista+ (driver store + install where it is the best match, as
// pnputil /add-driver /install); on XP SetupCopyOEMInf and UpdateDriverForPlugAndPlayDevices per
// hardware ID it was chosen for. Returns 0, 3010 (restart needed) or a Win32 error.
static int InstallInf(const wstring& inf, const vector<wstring>& ids)
{
    HMODULE newdev = LoadLibraryW(L"newdev.dll");
    if (!newdev) return (int)GetLastError();
    auto di = (DiInstallDriverFn)GetProcAddress(newdev, "DiInstallDriverW");
    auto upd = (UpdateDriverFn)GetProcAddress(newdev, "UpdateDriverForPlugAndPlayDevicesW");
    BOOL reboot = FALSE;
    int rc = 0;
    if (di) {
        if (!di(nullptr, inf.c_str(), 0, &reboot)) rc = (int)GetLastError();
    } else if (upd) {
        if (!SetupCopyOEMInfW(inf.c_str(), nullptr, SPOST_PATH, 0, nullptr, 0, nullptr, nullptr)) rc = (int)GetLastError();
        for (size_t i = 0; rc == 0 && i < ids.size(); i++) {
            BOOL r = FALSE;
            if (!upd(nullptr, ids[i].c_str(), inf.c_str(), 0, &r)) rc = (int)GetLastError();
            reboot = reboot || r;
        }
    } else {
        rc = ERROR_PROC_NOT_FOUND;
    }
    FreeLibrary(newdev);
    return rc == 0 && reboot ? 3010 : rc;
}

struct InfRun { wstring inf; vector<wstring> ids; int rc = 0; };
static DWORD WINAPI InfThread(LPVOID arg) { InfRun* r = (InfRun*)arg; r->rc = InstallInf(r->inf, r->ids); return 0; }

// As the C# SignaturePrompt (/auto only): answers Windows' question about a driver signed by its maker, not by Microsoft,
// going by the window's process and the texts of the pnpui.dll that shows it. XP has no pnpui.dll: nothing is clicked there.
// Windows' red window looks the same for a driver with no signature and one changed after signing: there the files decide (JudgeRed).
enum Red { RedUnsigned, RedSdioLauncher, RedRefuse };

static bool IsSdioLauncher(const wstring& file)
{   // SDIO's small program in place of NVIDIA's setup programs, whose contents lie unpacked beside it; the .cat doesn't know it
    static const BYTE want[32] = { 0x05,0x8A,0x96,0xF8,0x8D,0x3A,0xDA,0xC3,0xEB,0x85,0xEA,0xDE,0xA3,0xF9,0x08,0x1C,
                                   0x86,0x10,0x4A,0x5E,0x7B,0xD2,0xC3,0x56,0xB5,0xBD,0x53,0x6E,0x4B,0x33,0x9B,0xB0 };
    std::string data;
    if (FileSize(file) != 130048 || !ReadWholeFile(file, data)) return false;
    HCRYPTPROV prov = 0;
    HCRYPTHASH hash = 0;
    BYTE got[32] = {};
    DWORD size = sizeof(got);
    bool ok = CryptAcquireContextW(&prov, nullptr, nullptr, PROV_RSA_AES, CRYPT_VERIFYCONTEXT)
              && CryptCreateHash(prov, 0x800C /* CALG_SHA_256: XP SP3, so not in the XP headers */, 0, 0, &hash) && CryptHashData(hash, (const BYTE*)data.data(), (DWORD)data.size(), 0)
              && CryptGetHashParam(hash, HP_HASHVAL, got, &size, 0) && !memcmp(got, want, sizeof(want));
    if (hash) CryptDestroyHash(hash);
    if (prov) CryptReleaseContext(prov, 0);
    return ok;
}

// shortcut: other files changed beside the launcher go unnoticed; hash all of them against the .cat if that matters.
static Red JudgeRed(const wstring& inf)
{
    std::string bytes;
    if (!ReadWholeFile(inf, bytes)) return RedRefuse;
    wstring dir = DirOf(inf);
    bool isSigned = false;
    for (auto& cat : InfRecord::Parse(inf, DecodeText(bytes)).CatalogFiles())
        isSigned = isSigned || GetFileAttributesW(Join(dir, cat).c_str()) != INVALID_FILE_ATTRIBUTES;
    if (!isSigned) return RedUnsigned;
    return IsSdioLauncher(Join(dir, L"NvContainerSetup.exe")) || IsSdioLauncher(Join(dir, L"NvCplSetupInt.exe")) ? RedSdioLauncher : RedRefuse;
}

// Signed, unchanged since, and by NVIDIA.
static bool IsNvidias(const wstring& file)
{
    WINTRUST_FILE_INFO info = { sizeof(info), file.c_str() };
    WINTRUST_DATA data = {};
    data.cbStruct = sizeof(data);
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_NONE;
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.pFile = &info;
    data.dwStateAction = WTD_STATEACTION_VERIFY;
    GUID verify = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    wchar_t name[256] = L"";
    if (!WinVerifyTrust((HWND)INVALID_HANDLE_VALUE, &verify, &data)) {
        CRYPT_PROVIDER_DATA* prov = WTHelperProvDataFromStateData(data.hWVTStateData);
        CRYPT_PROVIDER_SGNR* signer = prov ? WTHelperGetProvSignerFromChain(prov, 0, FALSE, 0) : nullptr;
        if (signer && signer->csCertChain) CertGetNameStringW(signer->pasCertChain[0].pCert, CERT_NAME_SIMPLE_DISPLAY_TYPE, 0, nullptr, name, ARRAYSIZE(name));
    }
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust((HWND)INVALID_HANDLE_VALUE, &verify, &data);
    return !wcscmp(name, L"NVIDIA Corporation");
}

// As the C# SdioLauncher: NVIDIA's container service and control panel. The launcher starts <its own name>\setup.exe, but Windows
// copies only the files the INF names to its driver store, so neither gets installed from there: started from here instead.
// The driver itself is in by now, so a failure is only written down. XP installs from the folder itself: not needed there.
static wstring RunNvidiaSetups(const wstring& dir, std::set<wstring>& done)
{
    wstring note;
    for (auto name : { L"NvContainerSetup", L"NvCplSetupInt" }) {
        wstring setup = Join(Join(dir, name), L"setup.exe");
        if (!IsFile(setup) || !IsSdioLauncher(Join(dir, wstring(name) + L".exe")) || !done.insert(Upper(setup)).second) continue;
        note += wstring(L"\r\n   NVIDIA ") + (name[2] == L'C' && name[3] == L'o' ? L"display container service: " : L"control panel: ");
        if (!IsNvidias(setup)) { note += L"NOT installed, its setup.exe has no valid NVIDIA signature: " + setup; continue; }
        STARTUPINFOW si = { sizeof(si) };
        PROCESS_INFORMATION pi = {};
        wstring cmd = L"\"" + setup + L"\" -s -n -ignoreConstraints:PNP,INSTALL";   // as NVIDIA's own driver does: silent, no restart
        if (!CreateProcessW(nullptr, &cmd[0], nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi)) { note += L"NOT installed, " + ErrText(GetLastError()) + L": " + setup; continue; }
        DWORD rc = ERROR_TIMEOUT;
        if (WaitForSingleObject(pi.hProcess, 15 * 60 * 1000) == WAIT_OBJECT_0) GetExitCodeProcess(pi.hProcess, &rc);
        else TerminateProcess(pi.hProcess, rc);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        note += rc ? Fmt(L"setup ended with exit code %d, it may be missing: %s", (int)rc, setup.c_str()) : wstring(L"installed");
    }
    return note;
}

struct SignaturePrompt {
    wstring title, install, anyway, dont;
    Red red;
    std::map<HWND, int> looks;
    bool answered = false, sawRed = false;
    HWND installButton, anywayButton, dontButton;   // of the window being looked at

    static wstring Line(const wstring& s) { return Trim(s.substr(0, s.find(L'\n'))); }
    static wstring Text(HWND w) { wchar_t b[2048] = L""; GetWindowTextW(w, b, ARRAYSIZE(b)); return b; }

    explicit SignaturePrompt(const wstring& inf) : red(JudgeRed(inf))
    {
        wchar_t sys[MAX_PATH] = L"";
        GetSystemDirectoryW(sys, MAX_PATH);
        HMODULE dll = LoadLibraryExW(Join(sys, L"pnpui.dll").c_str(), nullptr, LOAD_LIBRARY_AS_DATAFILE | 0x20 /* as image resource */);
        if (!dll) return;
        auto load = [&](UINT id) { wchar_t b[2048] = L""; LoadStringW(dll, id, b, ARRAYSIZE(b)); return wstring(b); };
        title = load(200); install = load(216); anyway = Line(load(240)); dont = Line(load(241));
        FreeLibrary(dll);
    }

    static bool FromRundll32(HWND w)
    {
        typedef BOOL(WINAPI* ImageNameFn)(HANDLE, DWORD, LPWSTR, PDWORD);   // Vista and later
        auto imageName = (ImageNameFn)GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "QueryFullProcessImageNameW");
        DWORD pid = 0, size = 1024;
        GetWindowThreadProcessId(w, &pid);
        HANDLE p = imageName ? OpenProcess(0x1000 /* query limited information */, FALSE, pid) : nullptr;
        if (!p) return false;
        wchar_t path[1024] = L"", sys[MAX_PATH] = L"";
        GetSystemDirectoryW(sys, MAX_PATH);
        bool ok = imageName(p, 0, path, &size) && IEq(path, Join(sys, L"rundll32.exe"));
        CloseHandle(p);
        return ok;
    }

    static BOOL CALLBACK Child(HWND w, LPARAM lp)
    {
        SignaturePrompt& me = *(SignaturePrompt*)lp;
        wstring t = Text(w);
        if (t.empty()) return TRUE;
        if (t == me.install) me.installButton = w;
        else if (!me.anyway.empty() && Line(t) == me.anyway) me.anywayButton = w;
        else if (!me.dont.empty() && Line(t) == me.dont) me.dontButton = w;
        return TRUE;
    }

    static BOOL CALLBACK Window(HWND w, LPARAM lp)
    {
        SignaturePrompt& me = *(SignaturePrompt*)lp;
        if (!IsWindowVisible(w) || Text(w) != me.title || !FromRundll32(w)) return TRUE;
        me.installButton = me.anywayButton = me.dontButton = nullptr;
        EnumChildWindows(w, Child, lp);
        bool isRed = me.anywayButton != nullptr, yes = !isRed || me.red != RedRefuse;
        HWND button = !yes ? me.dontButton : isRed ? me.anywayButton : me.installButton;
        if (!button) return TRUE;
        int look = me.looks[w]++;
        if (look == 0) return TRUE;   // just opened: answered on the next look
        if (!isRed) PostMessageW(w, WM_USER + 113 /* TDM_CLICK_VERIFICATION */, 0, 0);   // "Always trust ..." is ticked at first: off
        // Clicks on the button itself did nothing in the red window, so only in turn with the dialog's own message.
        if (look % 2 == 1) PostMessageW(w, WM_USER + 102 /* TDM_CLICK_BUTTON */, yes ? 1 : 2, 0);
        else PostMessageW(button, BM_CLICK, 0, 0);
        me.answered = true;
        me.sawRed = me.sawRed || isRed;
        return TRUE;
    }

    wstring Note() const
    {
        if (!answered) return L"";
        return wstring(L"\r\n   ")
            + (!sawRed ? L"Windows asked about this driver's publisher (not signed by Microsoft): 'Install' was clicked automatically"
               : red == RedUnsigned ? L"Windows warned that this driver has no signature: 'Install' was clicked automatically"
               : red == RedSdioLauncher ? L"Windows warned that this driver was changed after it was signed (SDIO's launcher in place of NVIDIA's setup program, a known file): 'Install' was clicked automatically"
               : L"Windows warned about this driver, which has a signature file (changed after it was signed, or a signature Windows doesn't trust): 'Don't install' was clicked automatically");
    }

    void Look() { if (!title.empty() && !install.empty()) EnumWindows(Window, (LPARAM)this); }
};

// InstallInf that gives up after timeoutMs (an unsigned driver's Windows prompt waits for ever): the thread
// can't be stopped safely, so it is left behind with its InfRun until the process ends.
static int InstallInfFor(const wstring& inf, const vector<wstring>& ids, DWORD timeoutMs, wstring& note)
{
    if (timeoutMs == INFINITE) return InstallInf(inf, ids);
    InfRun* r = new InfRun();
    r->inf = inf;
    r->ids = ids;
    HANDLE t = CreateThread(nullptr, 0, InfThread, r, 0, nullptr);
    if (!t) { delete r; return (int)GetLastError(); }
    SignaturePrompt prompt(inf);
    DWORD start = GetTickCount();
    bool done = WaitForSingleObject(t, 500) == WAIT_OBJECT_0;
    while (!done && GetTickCount() - start < timeoutMs) {
        prompt.Look();
        done = WaitForSingleObject(t, 500) == WAIT_OBJECT_0;
    }
    CloseHandle(t);
    note = prompt.Note();
    int rc = done ? r->rc : ERROR_TIMEOUT;
    if (done) delete r;
    return rc;
}

int Worse(int worst, int rc)
{
    if (rc == 3010) return worst == 0 ? rc : worst;
    return rc != 0 && (worst == 0 || worst == 3010) ? rc : worst;
}

// The devices a pack's drivers are for, as a folder name: "NVIDIA GeForce RTX 3060 Ti", "Realtek Audio, Intel LAN +3".
// At most 40 characters of names: the longest path in SDIO's packs is 160, and Windows stops at 260.
static wstring DeviceLabel(const vector<wstring>& names)
{
    const size_t Max = 40;
    vector<wstring> list;
    for (auto& name : names) {
        wstring n;
        for (wchar_t c : name) {
            if (c <= L' ' || iswspace(c) || wcschr(L"<>:\"/\\|?*", c)) c = L' ';
            if (c != L' ' || (!n.empty() && n.back() != L' ')) n += c;
        }
        n = Trim(n);
        if (!n.empty() && IdIndex(list, n) < 0) list.push_back(n);
    }
    if (list.empty()) return L"drvinst";
    wstring s = Trim(list[0].substr(0, Max));
    size_t used = 1;
    while (used < list.size() && s.size() + 2 + list[used].size() <= Max) s += L", " + list[used++];
    return used < list.size() ? s + Fmt(L" +%zu", list.size() - used) : s;
}

static wstring NewInstallDir(const wstring& extractFolder, const wstring& label)
{
    wstring root = extractFolder.empty() ? L"C:\\drivers" : extractFolder;
    SYSTEMTIME t;
    GetLocalTime(&t);
    wstring name = label + Fmt(L"_%04d%02d%02d_%02d%02d%02d", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond), d = Join(root, name);
    for (int n = 2; IsDir(d); n++) d = Join(root, name + Fmt(L"_%d", n));
    MakeDirs(d);
    return d;
}

// One pack's part in an install: its INFs, and where they were extracted to. archive empty = a folder source's loose INFs.
struct PackJob {
    wstring pack, archive, label, temp, root, err;
    vector<wstring> infs;
    bool ok = true;
    HANDLE ready = nullptr;
};
struct UnpackRun { vector<PackJob>* jobs; const InstallSettings* settings; void* ctx; volatile LONG stop; };

// Extract the folders a job needs; a failure is left in ok and err.
static void Unpack(PackJob& job, const InstallSettings& s, void* ctx)
{
    auto step = [&](InstallStep to) { for (auto& p : job.infs) if (s.step) s.step(ctx, p, to, 0); };
    step(StepExtracting);
    int image;
    wstring file = SplitImageIndex(job.archive, image), prefix, includes;
    if (job.temp.empty()) job.temp = NewInstallDir(s.extractFolder, job.label);
    std::set<wstring> dirs;
    for (auto& p : job.infs) {
        wstring d = DirOf(p.substr(job.pack.empty() ? 0 : job.pack.size() + 1));
        std::replace(d.begin(), d.end(), L'/', L'\\');
        dirs.insert(d);
    }
    job.ok = ImagePrefix(file, image, prefix, job.err);
    for (auto& d : dirs) {
        wstring p = prefix + d;
        while (!p.empty() && p.back() == L'\\') p.pop_back();
        if (p.empty()) { includes.clear(); break; }   // a root INF: everything
        includes += p + L"\\*\r\n";
    }
    // The folders go to 7-Zip in a list file: 500 of them on its command line passed Windows' 32,767-character limit.
    wstring list = job.temp + L".list";
    if (job.ok && !includes.empty()) {
        std::string u = ToUtf8(includes);
        DWORD written = 0;
        HANDLE f = CreateFileW(list.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        job.ok = f != INVALID_HANDLE_VALUE && WriteFile(f, u.data(), (DWORD)u.size(), &written, nullptr) && written == u.size();
        if (f != INVALID_HANDLE_VALUE) CloseHandle(f);
        if (!job.ok) job.err = L"can't write " + list;
    }
    if (job.ok) job.ok = Run7z(L"x " + Q(file) + L" -o" + Q(job.temp) + L" -y" + (includes.empty() ? L"" : L" -scsUTF-8 -ir@" + Q(list)), job.err);
    if (!includes.empty()) DeleteFileW(list.c_str());
    job.root = Join(job.temp, prefix);
    step(job.ok ? StepExtracted : StepWaiting);
}

static DWORD WINAPI UnpackThread(LPVOID arg)
{
    UnpackRun* run = (UnpackRun*)arg;
    for (auto& job : *run->jobs) {
        if (!job.archive.empty() && !run->stop) Unpack(job, *run->settings, run->ctx);
        SetEvent(job.ready);
    }
    return 0;
}

// False for a network share, a USB stick or a CD: installing a network or USB driver can cut those off, so
// everything is extracted before the first install.
static bool OnFixedDrive(const wstring& path)
{
    wstring full = FullPath(path);
    return full.size() > 2 && full[1] == L':' && GetDriveTypeW(full.substr(0, 3).c_str()) == DRIVE_FIXED;
}

// Packs are extracted one after another in the background while the ones that are ready get installed (one at a time).
int InstallSelected(const wstring& source, const vector<DriverChoice>& chosen, const InstallSettings& s,
                    void (*log)(void*, const wstring&), void* ctx, int& installed)
{
    installed = 0;
    if (IsWow64()) { log(ctx, L"ERROR: this is the 32-bit build on 64-bit Windows; use the x64 build to install drivers."); return ERROR_IN_WOW64; }
    // INF path -> hardware IDs it was chosen for (XP installs per ID); grouped by pack, in order.
    std::map<wstring, vector<wstring>> idsOf;
    vector<wstring> infs;
    for (auto& c : chosen) {
        if (!c.install) continue;
        auto& ids = idsOf[c.inf->path];
        if (ids.empty()) infs.push_back(c.inf->path);
        if (IdIndex(ids, c.matchedId) < 0) ids.push_back(c.matchedId);
    }
    auto step = [&](const wstring& inf, InstallStep to, int rc) { if (s.step) s.step(ctx, inf, to, rc); };
    int worst = 0;
    bool dirSource = IsDir(source);
    std::map<wstring, vector<wstring>> devicesOf;   // pack -> the devices its drivers are for
    for (auto& c : chosen) {
        size_t bar = c.inf->path.find(L'|');
        if (c.install) devicesOf[bar == wstring::npos ? L"" : c.inf->path.substr(0, bar)].push_back(c.name);
    }
    vector<PackJob> jobs;   // pack "" = loose INFs of a folder source (or the source pack itself)
    for (auto& p : infs) {
        size_t bar = p.find(L'|');
        wstring pack = bar == wstring::npos ? L"" : p.substr(0, bar);
        auto job = std::find_if(jobs.begin(), jobs.end(), [&](const PackJob& j) { return j.pack == pack; });
        if (job == jobs.end()) {
            PackJob n;
            n.pack = pack;
            n.archive = dirSource ? (pack.empty() ? L"" : Join(FullPath(source), pack)) : source;
            n.label = DeviceLabel(devicesOf[pack]);
            n.ready = CreateEventW(nullptr, TRUE, FALSE, nullptr);
            job = jobs.insert(jobs.end(), n);
        }
        job->infs.push_back(p);
    }
    UnpackRun run = { &jobs, &s, ctx, 0 };
    HANDLE unpacking = CreateThread(nullptr, 0, UnpackThread, &run, 0, nullptr);
    if (!unpacking) UnpackThread(&run);
    else if (!OnFixedDrive(source)) WaitForSingleObject(unpacking, INFINITE);
    auto finish = [&](PackJob& job, bool inUse) {
        if (job.temp.empty()) return;
        if (s.deleteExtracted && !inUse) DeleteTree(job.temp);
        else log(ctx, L"   extracted drivers kept in " + job.temp);
        job.temp.clear();
    };
    bool hung = false;
    for (auto& job : jobs) {
        if (hung) break;
        WaitForSingleObject(job.ready, INFINITE);
        // Once more: an install may have cut the source off for a moment (USB, chipset), or made room on the disk.
        if (!job.ok && &job != &jobs[0]) Unpack(job, s, ctx);
        if (!job.ok) {
            log(ctx, L"== pack " + (job.pack.empty() ? NameOf(source) : job.pack) + L": " + job.err);
            for (auto& p : job.infs) step(p, StepFailed, ERROR_FILE_NOT_FOUND);
            worst = Worse(worst, ERROR_FILE_NOT_FOUND);
            DeleteTree(job.temp);
            job.temp.clear();
            continue;
        }
        if (!job.pack.empty()) log(ctx, L"== pack " + job.pack);
        std::set<wstring> setupsDone;   // several INFs can share a folder
        for (auto& p : job.infs) {
            wstring in = p.substr(job.pack.empty() ? 0 : job.pack.size() + 1);
            std::replace(in.begin(), in.end(), L'/', L'\\');
            wstring inf = Join(job.archive.empty() ? FullPath(source) : job.root, in);
            bool vista;
            wstring logPath = SetupLogPath(vista);
            ULONGLONG from = FileSize(logPath);
            log(ctx, L"-- installing " + in);   // before it starts: when it freezes the PC, the log's last line names the driver
            step(p, StepInstalling, 0);
            wstring note;
            int rc = InstallInfFor(inf, idsOf[p], s.infTimeoutMs, note);
            if (vista && (rc == 0 || rc == 3010)) note += RunNvidiaSetups(DirOf(inf), setupsDone);
            step(p, rc == 0 || rc == 3010 ? StepDone : StepFailed, rc);
            wstring msg = Fmt(L"== %s (exit %d)", in.c_str(), rc);
            if (rc == 0) msg += L"\r\n   installed";
            else if (rc == 3010) msg += L"\r\n   installed, restart needed";
            else {
                msg += L"\r\n   " + ErrText((DWORD)rc);
                // shortcut: XP's setupapi.log has another format; only Vista+'s setupapi.dev.log is read.
                if (vista) { wstring name = NameOf(inf); msg += L"\r\n" + SetupLogErrors(ReadLogFrom(logPath, from), &name); }
            }
            log(ctx, msg + note);
            if (rc == 0 || rc == 3010) installed++;
            worst = Worse(worst, rc);
            if (rc == ERROR_TIMEOUT && s.infTimeoutMs != INFINITE) {
                log(ctx, L"   timed out; the remaining drivers are left out (that install still holds Windows' installer)");
                hung = true;
                break;
            }
        }
        finish(job, hung);
    }
    InterlockedExchange(&run.stop, 1);
    if (unpacking) { WaitForSingleObject(unpacking, INFINITE); CloseHandle(unpacking); }
    for (auto& job : jobs) { finish(job, false); CloseHandle(job.ready); }
    return worst;
}

static bool EnableShutdownPrivilege()
{
    HANDLE token;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, &token)) return false;
    TOKEN_PRIVILEGES tp = {};
    tp.PrivilegeCount = 1;
    tp.Privileges[0].Attributes = SE_PRIVILEGE_ENABLED;
    bool ok = LookupPrivilegeValueW(nullptr, SE_SHUTDOWN_NAME, &tp.Privileges[0].Luid)
              && AdjustTokenPrivileges(token, FALSE, &tp, 0, nullptr, nullptr) && GetLastError() == ERROR_SUCCESS;
    CloseHandle(token);
    return ok;
}

// Windows' own restart countdown (warns the signed-in user; "shutdown /a" or CancelReboot stops it).
bool Reboot(int seconds, const wstring& message, wstring& error, bool force)
{
    EnableShutdownPrivilege();
    wstring m = message;
    if (!InitiateSystemShutdownExW(nullptr, &m[0], (DWORD)std::max(0, seconds), force, TRUE,
                                   SHTDN_REASON_MAJOR_SOFTWARE | SHTDN_REASON_MINOR_INSTALLATION | SHTDN_REASON_FLAG_PLANNED)) {
        error = ErrText(GetLastError());
        return false;
    }
    return true;
}

bool CancelReboot()
{
    EnableShutdownPrivilege();
    return AbortSystemShutdownW(nullptr) != FALSE;
}

// ------------------------------------------------------------------- inflate ---
// RFC 1951 decoder: enough for the .drvidx gzip files. An altered version of zlib's puff.c, not the original; its notice:
//
// puff.h
//   Copyright (C) 2002-2013 Mark Adler, all rights reserved
//   version 2.3, 21 Jan 2013
//
//   This software is provided 'as-is', without any express or implied
//   warranty.  In no event will the author be held liable for any damages
//   arising from the use of this software.
//
//   Permission is granted to anyone to use this software for any purpose,
//   including commercial applications, and to alter it and redistribute it
//   freely, subject to the following restrictions:
//
//   1. The origin of this software must not be misrepresented; you must not
//      claim that you wrote the original software. If you use this software
//      in a product, an acknowledgment in the product documentation would be
//      appreciated but is not required.
//   2. Altered source versions must be plainly marked as such, and must not be
//      misrepresented as being the original software.
//   3. This notice may not be removed or altered from any source distribution.
//
//   Mark Adler    madler@alumni.caltech.edu

namespace {
struct Bits {
    const unsigned char* in; size_t len, pos = 0; unsigned buf = 0, cnt = 0; bool bad = false;
    int Need(unsigned n) {
        unsigned v = buf;
        while (cnt < n) {
            if (pos >= len) { bad = true; return 0; }
            v |= (unsigned)in[pos++] << cnt;
            cnt += 8;
        }
        buf = v >> n; cnt -= n;
        return (int)(v & ((1u << n) - 1));
    }
};
struct Huff { short count[16]; short symbol[288]; };

int Decode(Bits& s, const Huff& h)
{
    int code = 0, first = 0, index = 0;
    for (int len = 1; len < 16; len++) {
        code |= s.Need(1);
        int count = h.count[len];
        if (code - count < first) return h.symbol[index + (code - first)];
        index += count; first += count; first <<= 1; code <<= 1;
        if (s.bad) return -1;
    }
    return -1;
}

int Construct(Huff& h, const short* length, int n)
{
    memset(h.count, 0, sizeof(h.count));
    for (int s = 0; s < n; s++) h.count[length[s]]++;
    if (h.count[0] == n) return 0;
    int left = 1;
    for (int len = 1; len < 16; len++) { left <<= 1; left -= h.count[len]; if (left < 0) return left; }
    short offs[16];
    offs[1] = 0;
    for (int len = 1; len < 15; len++) offs[len + 1] = offs[len] + h.count[len];
    for (int s = 0; s < n; s++) if (length[s]) h.symbol[offs[length[s]]++] = (short)s;
    return left;
}

bool Codes(Bits& s, std::string& out, const Huff& lencode, const Huff& distcode)
{
    static const short lbase[29] = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
    static const short lext[29] = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
    static const short dbase[30] = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
    static const short dext[30] = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
    for (;;) {
        int sym = Decode(s, lencode);
        if (sym < 0 || s.bad) return false;
        if (sym < 256) { out += (char)sym; continue; }
        if (sym == 256) return true;
        sym -= 257;
        if (sym >= 29) return false;
        int len = lbase[sym] + s.Need(lext[sym]);
        int ds = Decode(s, distcode);
        if (ds < 0 || ds >= 30) return false;
        size_t dist = (size_t)(dbase[ds] + s.Need(dext[ds]));
        if (s.bad || dist > out.size()) return false;
        size_t from = out.size() - dist;
        for (int i = 0; i < len; i++) out += out[from + i];
    }
}
}

bool Inflate(const std::string& gz, std::string& out)
{
    const unsigned char* b = (const unsigned char*)gz.data();
    size_t n = gz.size(), p = 10;
    if (n < 18 || b[0] != 0x1f || b[1] != 0x8b || b[2] != 8) return false;
    int flags = b[3];
    if (flags & 4) { if (p + 2 > n) return false; p += 2 + (b[p] | (b[p + 1] << 8)); }
    if (flags & 8) { while (p < n && b[p]) p++; p++; }
    if (flags & 16) { while (p < n && b[p]) p++; p++; }
    if (flags & 2) p += 2;
    if (p >= n) return false;
    Bits s;
    s.in = b + p; s.len = n - p;
    out.clear();
    int last;
    do {
        last = s.Need(1);
        int type = s.Need(2);
        if (s.bad) return false;
        if (type == 0) {
            s.buf = 0; s.cnt = 0;
            if (s.pos + 4 > s.len) return false;
            unsigned len = s.in[s.pos] | (s.in[s.pos + 1] << 8);
            s.pos += 4;
            if (s.pos + len > s.len) return false;
            out.append((const char*)s.in + s.pos, len);
            s.pos += len;
        } else if (type == 1) {
            static Huff lencode, distcode;
            static bool built = false;
            if (!built) {
                short lengths[288];
                int i = 0;
                for (; i < 144; i++) lengths[i] = 8;
                for (; i < 256; i++) lengths[i] = 9;
                for (; i < 280; i++) lengths[i] = 7;
                for (; i < 288; i++) lengths[i] = 8;
                Construct(lencode, lengths, 288);
                for (i = 0; i < 30; i++) lengths[i] = 5;
                Construct(distcode, lengths, 30);
                built = true;
            }
            if (!Codes(s, out, lencode, distcode)) return false;
        } else if (type == 2) {
            static const short order[19] = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };
            int nlen = s.Need(5) + 257, ndist = s.Need(5) + 1, ncode = s.Need(4) + 4;
            if (s.bad || nlen > 286 || ndist > 30) return false;
            short lengths[320] = {};
            for (int i = 0; i < ncode; i++) lengths[order[i]] = (short)s.Need(3);
            Huff lencode, distcode;
            if (Construct(lencode, lengths, 19) != 0) return false;
            int index = 0;
            memset(lengths, 0, sizeof(lengths));
            while (index < nlen + ndist) {
                int sym = Decode(s, lencode);
                if (sym < 0 || s.bad) return false;
                if (sym < 16) { lengths[index++] = (short)sym; continue; }
                int len = 0, rep;
                if (sym == 16) { if (index == 0) return false; len = lengths[index - 1]; rep = 3 + s.Need(2); }
                else if (sym == 17) rep = 3 + s.Need(3);
                else rep = 11 + s.Need(7);
                if (index + rep > nlen + ndist) return false;
                while (rep--) lengths[index++] = (short)len;
            }
            if (lengths[256] == 0) return false;
            int err = Construct(lencode, lengths, nlen);
            if (err < 0 || (err > 0 && nlen - lencode.count[0] != 1)) return false;
            err = Construct(distcode, lengths + nlen, ndist);
            if (err < 0 || (err > 0 && ndist - distcode.count[0] != 1)) return false;
            if (!Codes(s, out, lencode, distcode)) return false;
        } else {
            return false;
        }
    } while (!last);
    return true;
}

// ------------------------------------------------------------------ selftest ---
// The C# SelfTest's matcher and choice cases, plus this port's own parsers.

static wstring TestInf(const wstring& decorations, std::initializer_list<wstring> sections)
{
    wstring s = L"[Version]\r\nSignature=\"$WINDOWS NT$\"\r\n[Manufacturer]\r\n%Mfg%=Dev" + decorations + L"\r\n";
    bool first = true;
    for (auto& x : sections) { if (!first) s += L"\r\n"; s += x; first = false; }
    return s + L"\r\n";
}

static DeviceInfo TestDevice(const wchar_t* matchingId, unsigned error = 0)
{
    DeviceInfo d;
    d.name = L"test"; d.deviceId = L"TEST\\1"; d.errorCode = error;
    d.hardwareIds = { L"PCI\\VEN_1234&DEV_5678&SUBSYS_1", L"PCI\\VEN_1234&DEV_5678" };
    d.compatibleIds = { L"*PNP0C0A", L"PCI\\CC_0604" };
    if (matchingId) { d.matchingId = matchingId; d.hasMatchingId = true; }
    return d;
}

static const unsigned char kGzSample[] = { 0x1f,0x8b,0x08,0x00,0x00,0x00,0x00,0x00,0x04,0x00,0x85,0xd4,0x31,0x0e,0x83,0x40,0x10,0x43,0xd1,0x1a,0xce,0x12,0xc1,0xda,0x06,0x92,0xf4,0x39,0x43,0x4e,0x10,0x90,0x68,0x28,0x28,0x50,0x8e,0x9f,0x2a,0x5a,0x57,0xeb,0xfe,0x57,0xf3,0xe4,0xd9,0x8f,0xad,0xfb,0x9c,0xd7,0xf8,0xc5,0xb0,0x1f,0x5b,0x7f,0x75,0xaf,0x73,0xbf,0xd6,0xf3,0xbd,0x9e,0x5d,0xc1,0x58,0x38,0xb2,0xb0,0xdc,0x30,0xa0,0xdf,0xff,0x25,0xdb,0x25,0x6b,0xa9,0x76,0xa9,0x5a,0x4e,0xed,0x72,0xaa,0xe5,0xdc,0x2e,0xe7,0x5a,0x2e,0xed,0x72,0xa9,0xe5,0xbd,0x5d,0xde,0x6b,0xf9,0x68,0x97,0x8f,0x5a,0x3e,0xdb,0xe5,0xb3,0x96,0x28,0xe1,0xf4,0xc5,0xda,0xc4,0x64,0x4e,0x08,0x50,0x30,0x29,0x04,0x2a,0x98,0x15,0x02,0x16,0x4c,0x0b,0x81,0x0b,0xe6,0x85,0x00,0x06,0x13,0x43,0x20,0x83,0x99,0x21,0xa0,0xc1,0xd4,0x10,0xd8,0x60,0x6e,0x0c,0x6e,0x34,0x37,0x06,0x37,0xfa,0xbe,0xd2,0xc0,0xcc,0x8d,0xc1,0x8d,0xe6,0xc6,0xe0,0x46,0x73,0x63,0x70,0xa3,0xb9,0x31,0xb8,0xd1,0xdc,0x18,0xdc,0x68,0x6e,0x0c,0x6e,0x34,0x37,0x06,0x37,0x9a,0x9b,0x82,0x9b,0xcc,0x4d,0xc1,0x4d,0xe6,0xa6,0xe0,0x26,0xff,0x8c,0xe9,0x35,0x9a,0x9b,0x82,0x9b,0xcc,0x4d,0xc1,0x4d,0xe6,0xa6,0xe0,0x26,0x73,0x53,0x70,0x93,0xb9,0x29,0xb8,0xc9,0xdc,0x14,0xdc,0x64,0x6e,0x53,0x70,0x9b,0x4a,0xff,0x03,0xab,0x60,0x85,0xab,0xce,0x06,0x00,0x00 };

bool SelfTest(wstring& msg)
{
    std::map<wstring, wstring> texts;
    ReadTexts(L"# x\r\n<가\\n%04d %s\r\n>a\\n%04d %s\r\n<나 %s %d\n>%d %s\n<다\n>100%\n<라\n> b ", texts);
    if (texts.size() != 2 || texts[L"가\n%04d %s"] != L"a\n%04d %s" || texts[L"라"] != L"b") { msg = L"selftest FAIL: language file"; return false; }
    if (IsLanguageCode(L"auto") || IsLanguageCode(L"..\\x") || !IsLanguageCode(L"zh-TW")) { msg = L"selftest FAIL: language code"; return false; }
    int keys = 0;
    texts.clear();
    ReadTexts(ResourceText(704), texts, &keys);
    if (!keys || (int)texts.size() != keys) { msg = Fmt(L"selftest FAIL: en.txt, %d of %d texts usable", (int)texts.size(), keys); return false; }

    if (TempRoot(L"C:\\U\\Local\\Temp\\", L"c:\\u\\local\\") != L"c:\\u\\local" || TempRoot(L"D:\\Temp\\", L"C:\\U\\Local") != L"D:\\Temp\\"
        || TempRoot(L"C:\\U\\Local2\\", L"C:\\U\\Local") != L"C:\\U\\Local2\\" || TempRoot(L"D:\\Temp\\", L"") != L"D:\\Temp\\")
    { msg = L"selftest FAIL: temp root"; return false; }

    if (!IsPackFolder(L"D:\\sdio\\DP_LAN_Intel_26111") || IsPackFolder(L"D:\\DP_LAN_2611") || IsPackFolder(L"D:\\DP_A_26111.x_26111") || IsPackFolder(L"D:\\LAN_Intel_26111"))
    { msg = L"selftest FAIL: pack folder names"; return false; }

    {   // the index with the pack's folder in its name before the plain one, which may be another pack's
        wstring root = NewTempDir(L"drvinst_x_"), idx = Join(root, L"indexes");
        CreateDirectoryW(idx.c_str(), nullptr);
        for (auto n : { L"Driver.drvidx", L"AMD_Driver.drvidx" })
            CloseHandle(CreateFileW(Join(idx, n).c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr));
        auto amd = IndexCandidates(Join(Join(root, L"AMD"), L"Driver.zip")), intel = IndexCandidates(Join(Join(root, L"Intel"), L"Driver.zip"));
        DeleteTree(root);
        if (amd.size() != 2 || NameOf(amd[0]) != L"AMD_Driver.drvidx" || intel.size() != 1 || NameOf(intel[0]) != L"Driver.drvidx")
        { msg = L"selftest FAIL: index of a pack named as another"; return false; }
    }

    const wstring Id = L"PCI\\VEN_1234&DEV_5678";
    TargetOs os;
    os.arch = L"amd64"; os.major = 10; os.minor = 0; os.build = 19045; os.productType = 1;
    vector<DeviceInfo> devs(1, TestDevice(nullptr));
    HwidSet present;
    present.Build(devs, os);
    auto matches = [&](const wstring& text) { InfCandidate c; return present.Match(InfRecord::Parse(L"", text), c); };
    struct { const wchar_t* name; wstring inf; bool want; } cases[] = {
        { L"present ID, NTamd64", TestInf(L",NTamd64", { L"[Dev.NTamd64]", L"%D%=Inst, " + Id }), true },
        { L"absent ID", TestInf(L",NTamd64", { L"[Dev.NTamd64]", L"%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB" }), false },
        { L"ID without backslash", TestInf(L",NTamd64", { L"[Dev.NTamd64]", L"%D%=Inst,*PNP0C0A" }), true },
        { L"x86-only section", TestInf(L",NTx86", { L"[Dev.NTx86]", L"%D%=Inst, " + Id }), false },
        { L"undecorated section on amd64", TestInf(L"", { L"[Dev]", L"%D%=Inst, " + Id }), false },
        { L"section for a newer build", TestInf(L",NTamd64.10.0...99999", { L"[Dev.NTamd64.10.0...99999]", L"%D%=Inst, " + Id }), false },
        { L"server-only section", TestInf(L",NTamd64.10.0.3", { L"[Dev.NTamd64.10.0.3]", L"%D%=Inst, " + Id }), false },
        { L"best decoration only", TestInf(L",NTamd64,NTamd64.10.0", { L"[Dev.NTamd64]", L"%D%=Inst, " + Id, L"[Dev.NTamd64.10.0]", L"%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB" }), false },
        { L"too-new decoration falls back", TestInf(L",NTamd64,NTamd64.10.0...99999", { L"[Dev.NTamd64]", L"%D%=Inst, " + Id, L"[Dev.NTamd64.10.0...99999]", L"%D%=Inst, PCI\\VEN_AAAA&DEV_BBBB" }), true },
        { L"comment and continuation", TestInf(L",NTamd64 ; c", { L"[Dev.NTamd64]", L"%D%=Inst, \\\r\n  " + Id + L" ; c" }), true },
    };
    for (auto& c : cases)
        if (matches(c.inf) != c.want) { msg = wstring(L"selftest FAIL: matcher case '") + c.name + L"'"; return false; }

    auto cand = [&](const wchar_t* name, const wstring& id, const wchar_t* date, bool isSigned, bool catOk, const wstring& install) {
        InfCandidate c;
        present.Match(InfRecord::Parse(name, TestInf(L",NTamd64", { L"[Dev.NTamd64]", L"%D%=Inst, " + id, install, L"[Version]",
                                                     wstring(L"DriverVer=") + date + L",1.0" + (isSigned ? L"\r\nCatalogFile=x.cat" : L"") })), c);
        c.catalogOk = catOk;
        return c;
    };
    const wstring Specific = Id + L"&SUBSYS_1";
    InfCandidate A = cand(L"A", Id, L"01/01/2020", true, true, L""), B = cand(L"B", Specific, L"01/01/2019", true, true, L""),
                 C = cand(L"C", Id, L"01/01/2021", true, true, L""), X = cand(L"X", Specific, L"01/01/2025", true, false, L""),
                 U = cand(L"U", Specific, L"01/01/2025", false, true, L""), F = cand(L"F", Id, L"01/01/2018", true, true, L"[Inst]\r\nFeatureScore=0x00"),
                 unsignedCur = cand(L"u", Id, L"01/01/2006", false, false, L"");
    InfCandidate inBoxCur;
    present.Match(InfRecord::Parse(L"tdibth.inf", TestInf(L",NTamd64", { L"[Dev.NTamd64]", L"%D%=Inst, " + Id })), inBoxCur, IsInBox(L"tdibth.inf"));
    if (IsInBox(L"OEM38.inf")) { msg = L"selftest FAIL: an added INF taken for one of Windows"; return false; }
    InfCandidate G = cand(L"G", Id, L"01/01/2018", true, true, L"[Inst]\r\n[Inst.NT]\r\nFeatureScore=0x20\r\n[Inst.NTx86]\r\nFeatureScore=0x10\r\n[Inst.NTAMD64]\r\nFeatureScore=0x00");
    if (G.modelRanks.empty() || G.modelRanks[0] != 0) { msg = L"selftest FAIL: FeatureScore of the .NTamd64 install section"; return false; }
    InfRecord nt = InfRecord::Parse(L"nt.inf", TestInf(L",NT.6.1", { L"[Dev.NT.6.1]", L"%D%=Inst, " + Id, L"[Inst.NT]\r\n[Inst.NTx86]\r\nFeatureScore=0x10" }));
    if (nt.manufacturers[0].sections[1][0].feature != 0x10) { msg = L"selftest FAIL: install section of an NT.6.1 models section"; return false; }
    auto running = [&](const InfCandidate& cur, unsigned error) {
        DeviceInfo d = TestDevice(Id.c_str(), error);
        wstring m;
        d.currentRank = Score(d, cur, &Id, m);
        return d;
    };
    struct Pick { const wchar_t* name; DeviceInfo dev; vector<InfCandidate> cands; wstring want; bool install; };
    vector<Pick> picks = {
        { L"more specific beats newer", TestDevice(nullptr), { A, B, C }, L"B", true },
        { L"newer wins at the same score", TestDevice(nullptr), { A, C }, L"C", true },
        { L"catalog for this Windows first", TestDevice(nullptr), { X, A }, L"A", true },
        { L"signed beats more specific unsigned", TestDevice(nullptr), { U, A }, L"A", true },
        { L"lower FeatureScore beats newer", TestDevice(nullptr), { A, F }, L"F", true },
        { L"newer alone is not enough", running(A, 0), { C }, L"C", false },
        { L"better rank, signed for this Windows", running(A, 0), { B }, L"B", true },
        { L"better rank, catalog for older Windows", running(A, 0), { X }, L"X", false },
        { L"signed replaces unsigned on the same ID", running(unsignedCur, 0), { A }, L"A", true },
        { L"Windows' own driver counts as signed", running(inBoxCur, 0), { A }, L"A", false },
        { L"missing driver takes any match", TestDevice(nullptr, 28), { X }, L"X", true },
        { L"disabled device is not missing", running(A, 22), { C }, L"C", false },
    };
    auto named = [](const wchar_t* name, const wchar_t* inf, bool install, const wchar_t* desc) {
        DeviceInfo d;
        d.name = name; d.driverInf = inf;
        return NameFor(d, install, desc);
    };
    if (named(L"Basic", L"display.inf", true, L"GeForce") != L"GeForce" || named(L"Basic", L"display.inf", false, L"GeForce") != L"Basic"
        || named(L"CH340 (COM3)", L"oem3.inf", true, L"CH340") != L"CH340 (COM3)" || named(L"PCI", L"", true, L"%x%") != L"PCI") {
        msg = L"selftest FAIL: name of a device to install";
        return false;
    }
    if (DeviceLabel({ L"Realtek: Audio ", L"realtek audio", L"Intel LAN" }) != L"Realtek Audio, Intel LAN"
        || DeviceLabel({ wstring(50, L'a'), L"b" }) != wstring(40, L'a') + L" +1" || DeviceLabel({ L" " }) != L"drvinst") {
        msg = L"selftest FAIL: folder name of extracted drivers";
        return false;
    }
    DeviceInfo noId = TestDevice(nullptr);
    noId.hardwareIds.clear();
    if (!HasNoDriver(TestDevice(nullptr)) || HasNoDriver(noId) || HasNoDriver(TestDevice(nullptr, 28)) || HasNoDriver(TestDevice(Id.c_str(), 0))) {
        msg = L"selftest FAIL: devices without a driver";
        return false;
    }
    for (unsigned error : { 0u, 28u }) {
        DeviceInfo disk = TestDevice(nullptr, error);
        disk.compatibleIds = { L"gendisk" };
        picks.push_back({ L"disk drives are left to a person", disk, { A }, L"A", false });
    }
    for (unsigned error : { 0u, 22u, 28u }) {
        DeviceInfo sata = running(A, error);
        sata.storage = true;
        picks.push_back({ L"only a storage controller without a driver gets one", sata, { B }, L"B", error == 28 });
    }
    for (auto& p : picks) {
        vector<DeviceInfo> one(1, p.dev);
        auto ch = ChooseDrivers(one, p.cands);
        if (ch.size() != 1 || ch[0].inf->path != p.want || ch[0].install != p.install) {
            msg = wstring(L"selftest FAIL: choice case '") + p.name + L"' got " + (ch.empty() ? L"nothing" : ch[0].inf->path + L" " + ch[0].reason);
            return false;
        }
    }

    int img;
    if (SplitImageIndex(L"D:\\p\\pack.wim:2", img) != L"D:\\p\\pack.wim" || img != 2 || SplitImageIndex(L"C:\\a.zip:2", img) != L"C:\\a.zip:2" || img != 1)
    { msg = L"selftest FAIL: wim:N parse"; return false; }

    Ver v;
    if (ParseDate(L"01/21/2021") != 20210121 || ParseDate(L"2-30-2020") != 0 || ParseDate(L"1-2-2020") != 20200102
        || !ParseVersion(L"16.14.37.861", v) || v.Str() != L"16.14.37.861" || !ParseVersion(L"1.0", v) || v.Str() != L"1.0" || ParseVersion(L"1", v))
    { msg = L"selftest FAIL: date/version parse"; return false; }

    std::string cat = std::string("xx") + std::string((const char*)L"OSAttr", 12) + std::string(1, '\0') + std::string((const char*)L"2:6.1,2:10.0x", 26);
    if (OsAttrOf(cat) != L"2:6.1,2:10.0") { msg = L"selftest FAIL: catalog OSAttr [" + OsAttrOf(cat) + L"]"; return false; }

    std::string gz((const char*)kGzSample, sizeof(kGzSample)), raw, want;
    for (int i = 1; i <= 40; i++) {
        char line[96];
        sprintf_s(line, "inf\tdrv/x%d.inf\nv\tDriverVer\t01/02/2020,1.%d\n", i, i);
        want += line;
    }
    if (!Inflate(gz, raw) || raw != want) { msg = L"selftest FAIL: inflate"; return false; }

    const std::string setupLog = ">>>  [Driver Install (DrvSetupInstallDriver) - C:\\d\\x\\a.inf]\r\n     sto: copy\r\n"
        "!!!  sig:      Catalog   is not valid.\r\n!!!  dvs:   Failed to import driver package.\r\n<<<  [Exit status: FAILURE(0x800B0100)]\r\n"
        ">>>  [Driver Install (DrvSetupInstallDriver) - C:\\d\\y\\b.inf]\r\n!!!  idb: Failed to open object. Error = 0x00000005\r\n<<<  [Exit status: SUCCESS]\r\n"
        ">>>  [Delete Device - SWD\\X]\r\n<<<  [Exit status: FAILURE(0x00000103)]\r\n";
    wstring a = L"A.inf", b = L"b.inf";
    wstring one = SetupLogErrors(setupLog, &a), all = SetupLogErrors(setupLog, nullptr);
    if (one.find(L"0x800B0100") == wstring::npos || one.find(L"sig: Catalog is not valid.") == wstring::npos || one.find(L"idb:") != wstring::npos
        || all.find(L"a.inf 0x800B0100") == wstring::npos || all.find(L"b.inf") != wstring::npos || all.find(L"SWD") != wstring::npos
        || SetupLogErrors(setupLog, &b).find(L"idb: Failed") == wstring::npos)
    { msg = L"selftest FAIL: setupapi log [" + one + L"] [" + all + L"]"; return false; }

    // Windows' red signature window: no .cat beside the INF = no signature; a .cat and no known launcher = never let in.
    wstring redDir = NewTempDir(L"drvinst_red_"), redInf = Join(redDir, L"r.inf");
    auto put = [&](const wchar_t* name, const std::string& data) {
        DWORD n = 0;
        HANDLE f = CreateFileW(Join(redDir, name).c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
        if (f != INVALID_HANDLE_VALUE) { WriteFile(f, data.data(), (DWORD)data.size(), &n, nullptr); CloseHandle(f); }
    };
    put(L"r.inf", "[Version]\r\nSignature=\"$Windows NT$\"\r\nCatalogFile=r.cat\r\n");
    Red redNoCat = JudgeRed(redInf);
    put(L"r.cat", "x");
    put(L"NvCplSetupInt.exe", std::string(130048, '\0'));   // the launcher's size, not its contents
    Red redCat = JudgeRed(redInf), redNoInf = JudgeRed(Join(redDir, L"none.inf"));
    for (auto name : { L"r.inf", L"r.cat", L"NvCplSetupInt.exe" }) DeleteFileW(Join(redDir, name).c_str());
    RemoveDirectoryW(redDir.c_str());
    wchar_t sysDir[MAX_PATH] = L"";
    GetSystemDirectoryW(sysDir, MAX_PATH);
    if (IsNvidias(Join(sysDir, L"ntdll.dll")) || IsNvidias(Join(sysDir, L"none.dll"))) { msg = L"selftest FAIL: NVIDIA's signature"; return false; }
    if (redNoCat != RedUnsigned || redCat != RedRefuse || redNoInf != RedRefuse)
    { msg = L"selftest FAIL: answer to Windows' red signature window"; return false; }

    msg = L"selftest OK: matcher + one driver per device (SDIO rules) + wim:N parse + date/version + catalog OSAttr + inflate + setupapi log";
    return true;
}