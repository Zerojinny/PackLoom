// drvsetupxp engine: the C# DriverService's install path ported to C++ for Windows XP..11.
// Same INF matching, SDIO-style ranking and install decision as src\DriverService.cs, so
// both pick the same drivers (compare "drvinst list" with "drvsetupxp list").
#pragma once
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <climits>
#include <map>
#include <set>
#include <string>
#include <vector>

using std::wstring;
using std::vector;

// .NET System.Version: 2-4 parts; parts not given are -1 and sort first.
struct Ver {
    int p[4] = { 0, 0, -1, -1 };
    bool operator<(const Ver& o) const { for (int i = 0; i < 4; i++) if (p[i] != o.p[i]) return p[i] < o.p[i]; return false; }
    bool operator==(const Ver& o) const { for (int i = 0; i < 4; i++) if (p[i] != o.p[i]) return false; return true; }
    wstring Str() const;
};

struct DeviceInfo {
    wstring name, deviceId;
    vector<wstring> hardwareIds, compatibleIds;
    unsigned errorCode = 0;              // CM problem code; 0 = ok, 28 = no driver, 22 = disabled
    bool HasProblem() const { return errorCode != 0; }
    wstring matchingId, driverInf;       // current driver ("" = none / unknown)
    wstring driverVersion;               // its DriverVersion as the registry has it ("" = none)
    wstring className;                   // Device Manager's class name (기타 장치 when the device has none)
    bool hasMatchingId = false;
    bool storage = false;                // class SCSIAdapter or HDC: a storage controller
    long long currentRank = LLONG_MAX;   // SDIO-style score of the current driver, MAX = unknown
};
bool OnlyByHand(const DeviceInfo& d);    // never picked automatically, nor by ticking a whole class
bool HasNoDriver(const DeviceInfo& d);   // works without a driver, as far as Windows is concerned

struct InfModel {
    vector<wstring> fields;   // install section, hardware ID, compatible IDs...
    wstring picked;           // install section used: see PickInstall
    int feature = 0xFF;
    wstring desc;             // device description, [Strings] resolved
};

struct InfManufacturer {
    vector<wstring> decorations;
    std::map<int, vector<InfModel>> sections;   // 0 = undecorated, k = decorations[k-1]
};

struct InfRecord {
    wstring path;                                // relative, '/' separators; "pack.7z|dir/x.inf" in a folder source
    std::map<wstring, wstring> ver;              // upper-case VersionKeys -> value
    std::map<wstring, wstring> cats;             // upper-case catalog name -> OSAttr ("" = none)
    vector<InfManufacturer> manufacturers;
    wstring VersionValue(const wchar_t* key) const;   // "" = none
    vector<wstring> CatalogFiles() const;
    static InfRecord Parse(const wstring& path, const wstring& text);
};

struct InfCandidate {
    wstring path;
    int date = 0;                // yyyymmdd, 0 = none (0001-01-01)
    Ver version;
    vector<vector<wstring>> models;   // applicable model lines: install section, hardware ID, compatible IDs...
    vector<wstring> names;            // per model line: its device description
    vector<long long> modelRanks;     // per model line: (signature + FeatureScore) << 16
    wstring catalog, catOsAttr;       // "" = none
    bool catalogOk = false;
    wstring Str() const;
};

struct TargetOs {
    wstring arch;   // amd64, x86, arm64
    int major = 0, minor = 0, build = 0, productType = 1;
    static TargetOs Current();
    wstring Str() const;
    long long Rank(const wstring& decoration) const;
    int BestDecoration(const vector<wstring>& decorations) const;   // index, -1 = none
};

struct HwidSet {
    TargetOs os;
    vector<DeviceInfo>* devices = nullptr;
    std::set<wstring> ids;   // upper-case
    void Build(vector<DeviceInfo>& devs, const TargetOs& t);
    bool Match(const InfRecord& r, InfCandidate& c, bool inBox = false) const;
    wstring PickCatalog(const InfRecord& r, bool& isSigned) const;
    void SetOsAttr(InfCandidate& c, const wstring& osAttr) const;
};

struct DriverChoice {
    DeviceInfo* device = nullptr;
    const InfCandidate* inf = nullptr;
    long long score = 0;
    wstring matchedId, reason;
    wstring name;                // the device's name in the list: see NameFor
    bool install = false;
};

// ---- helpers shared with the app ----
wstring Upper(wstring s);
bool IEq(const wstring& a, const wstring& b);
wstring Join(const wstring& a, const wstring& b);
wstring DirOf(const wstring& p);
wstring NameOf(const wstring& p);
wstring ExtOf(const wstring& p);   // upper-case, with dot
bool IsFile(const wstring& p);
bool IsDir(const wstring& p);
wstring FullPath(const wstring& p);
bool MakeDirs(const wstring& p);
void DeleteTree(const wstring& dir);
bool ReadWholeFile(const wstring& p, std::string& data);
wstring DecodeText(const std::string& bytes);   // BOM UTF-16/UTF-8, else UTF-8 if valid, else ANSI
wstring ExeDir();
wstring ErrText(DWORD code);
wstring Fmt(const wchar_t* fmt, ...);
void LoadLanguage(const wstring& setting);      // the ini's Language: "auto"/"" = as Windows; once, before any other thread
const wchar_t* T(const wchar_t* ko);            // the text in that language, or the Korean itself
wstring ResourceText(int id);   // a text build.cmd embeds (RCDATA)
std::string ToUtf8(const wstring& s);
wstring FromUtf8(const std::string& s);
bool Inflate(const std::string& gz, std::string& out);   // gzip member -> bytes

// ---- engine ----
extern vector<wstring> g_indexDirs;   // /index:<dir>
wstring Find7z();
vector<DeviceInfo> Scan(const TargetOs& os);
long long Score(const DeviceInfo& d, const InfCandidate& c, const wstring* onlyId, wstring& matched, size_t* model = nullptr);   // model = the model line it came from
vector<DriverChoice> ChooseDrivers(vector<DeviceInfo>& devices, const vector<InfCandidate>& cands);
// Every INF in a source (folder with loose INFs and packs, or one pack[.wim:N]); errors get "<pack>: why".
vector<InfRecord> ListRecords(const wstring& source, vector<wstring>& errors);
vector<InfCandidate> MatchAll(const vector<InfRecord>& records, const HwidSet& present);
bool SourceExists(const wstring& path);
wstring SplitImageIndex(const wstring& path, int& image);
int RunCapture(const wstring& cmdline, std::string* output, DWORD timeoutMs = INFINITE);

// Install the chosen INFs (paths as ListRecords gives them) from a source; log gets one block per INF.
// Returns 0, 3010 (restart needed) or the first failure code. installed = INFs that went in.
enum InstallStep { StepNone, StepWaiting, StepExtracting, StepExtracted, StepInstalling, StepDone, StepFailed };
struct InstallSettings {
    wstring extractFolder;
    bool deleteExtracted = false;
    DWORD infTimeoutMs = INFINITE;   // timeout (/auto): ERROR_TIMEOUT, the rest is left out; Windows' publisher question is answered too
    void (*step)(void* ctx, const wstring& inf, InstallStep step, int rc) = nullptr;   // where each INF (InfCandidate::path) is
};
int InstallSelected(const wstring& source, const vector<DriverChoice>& chosen, const InstallSettings& s,
                    void (*log)(void*, const wstring&), void* ctx, int& installed);
wstring SetupLogErrors(const std::string& text, const wstring* infName);   // parsed failure lines
int Worse(int worst, int rc);   // the exit code that says more: a failure, then 3010, then 0
bool IsAdmin();
wstring Q(const wstring& s);   // one quoted command-line argument
bool IsWow64();
bool Reboot(int seconds, const wstring& message, wstring& error, bool force = true);   // force: programs with unsaved work are closed too
bool CancelReboot();
bool SelfTest(wstring& msg);
