// Stick2Pad - SteamVR driver that turns Valve Index trackpads into thumbsticks.
//
// How it works
//   SteamVR hands drivers an IVRDriverInput proxy whose methods are tiny forwarding stubs
//   (mov rcx,[rcx+8]; mov rax,[rcx]; jmp [rax+8*slot]) into one shared input object. Those stubs
//   are reused by other interfaces too (e.g. the headset camera), so they must NOT be inline-hooked.
//   Instead Stick2Pad patches the function table (vtable) of that inner input object only. Every
//   driver's input calls (lighthouse's Index controllers included) pass through it; nothing else does.
//
//   We watch Create*Component to learn which handles are /input/trackpad/* and /input/thumbstick/*
//   on each controller, then in Update*Component we feed trackpad values into the thumbstick handles.
//
// Settings: %LOCALAPPDATA%\Stick2Pad\settings.json (hot-reloaded). Status: status.txt next to it.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdint.h>
#include <stdarg.h>
#include <stdio.h>
#include <math.h>
#include <ctype.h>
#include <string.h>
#include <string>
#include <unordered_map>

// ---------------------------------------------------------------------------------------------
// Minimal OpenVR driver ABI (only what we use). Layout matches openvr_driver.h.
// ---------------------------------------------------------------------------------------------
namespace vr {
typedef uint64_t PropertyContainerHandle_t;
typedef uint64_t VRInputComponentHandle_t;
typedef uint64_t DriverHandle_t;
enum EVRInitError { VRInitError_None = 0, VRInitError_Init_InterfaceNotFound = 105 };

struct PropertyRead_t {
    int32_t prop;
    void* pvBuffer;
    uint32_t unBufferSize;
    uint32_t unTag;
    uint32_t unRequiredBufferSize;
    int32_t eError;
};

class IVRDriverContext {
public:
    virtual void* GetGenericInterface(const char* pchInterfaceVersion, EVRInitError* peError) = 0;
    virtual DriverHandle_t GetDriverHandle() = 0;
};

class IServerTrackedDeviceProvider {
public:
    virtual EVRInitError Init(IVRDriverContext* pDriverContext) = 0;
    virtual void Cleanup() = 0;
    virtual const char* const* GetInterfaceVersions() = 0;
    virtual void RunFrame() = 0;
    virtual bool ShouldBlockStandbyMode() = 0;
    virtual void EnterStandby() = 0;
    virtual void LeaveStandby() = 0;
};

class IVRDriverLog {
public:
    virtual void Log(const char* pchLogMessage) = 0;
};

class IVRProperties {
public:
    virtual int32_t ReadPropertyBatch(PropertyContainerHandle_t ulContainer, PropertyRead_t* pBatch, uint32_t unBatchEntryCount) = 0;
};

static const int32_t Prop_ControllerRoleHint_Int32 = 1033;
static const int32_t TrackedControllerRole_LeftHand = 1;
static const int32_t TrackedControllerRole_RightHand = 2;
}  // namespace vr

static const char* const k_InterfaceVersions[] = {
    "IVRSettings_003",           "ITrackedDeviceServerDriver_005", "IVRDisplayComponent_003",
    "IVRDriverDirectModeComponent_009", "IVRCameraComponent_003", "IServerTrackedDeviceProvider_004",
    "IVRWatchdogProvider_001",   "IVRVirtualDisplay_002",          "IVRDriverManager_001",
    "IVRResources_001",          "IVRCompositorPluginProvider_001", nullptr};

// ---------------------------------------------------------------------------------------------
// Logging / paths
// ---------------------------------------------------------------------------------------------
static vr::IVRDriverLog* g_log = nullptr;
static vr::IVRProperties* g_props = nullptr;
static std::wstring g_dir;  // %LOCALAPPDATA%\Stick2Pad

static void Log(const char* fmt, ...) {
    char buf[1024];
    va_list ap;
    va_start(ap, fmt);
    vsnprintf(buf, sizeof(buf) - 2, fmt, ap);
    va_end(ap);
    strcat_s(buf, "\n");
    if (g_log) g_log->Log(buf);
}

// ---------------------------------------------------------------------------------------------
// Settings
// ---------------------------------------------------------------------------------------------
enum Mode { MODE_OVERRIDE = 0, MODE_REPLACE = 1 };

struct HandCfg {
    bool enabled = false;
    int mode = MODE_OVERRIDE;     // override: stick works when pad not touched. replace: stick ignored.
    float deadzone = 0.10f;       // radial, 0..0.9
    float sensitivity = 1.0f;     // gain applied after deadzone
    float clickForce = 0.50f;     // trackpad force that counts as thumbstick click
    bool invertX = false;
    bool invertY = false;
    bool passTrackpad = false;    // false: hide the trackpad from games while it acts as a stick
};

struct Config {
    HandCfg hand[3];  // index 1 = left, 2 = right
};

static Config g_cfgSlots[2];
static volatile LONG g_cfgIdx = 0;
static const Config& Cfg() { return g_cfgSlots[g_cfgIdx & 1]; }

static std::wstring SettingsPath() { return g_dir + L"\\settings.json"; }

static bool FindValue(const std::string& s, const char* key, std::string& out) {
    std::string k = std::string("\"") + key + "\"";
    size_t p = s.find(k);
    if (p == std::string::npos) return false;
    p = s.find(':', p + k.size());
    if (p == std::string::npos) return false;
    ++p;
    while (p < s.size() && (s[p] == ' ' || s[p] == '\t' || s[p] == '\r' || s[p] == '\n')) ++p;
    if (p < s.size() && s[p] == '"') {
        size_t e = s.find('"', p + 1);
        if (e == std::string::npos) return false;
        out = s.substr(p + 1, e - p - 1);
        return true;
    }
    size_t e = p;
    while (e < s.size() && s[e] != ',' && s[e] != '}' && s[e] != '\r' && s[e] != '\n') ++e;
    out = s.substr(p, e - p);
    while (!out.empty() && out.back() == ' ') out.pop_back();
    return true;
}

static void ReadHand(const std::string& s, const char* side, HandCfg& h) {
    std::string v;
    char key[64];
    auto K = [&](const char* name) { sprintf_s(key, "%s_%s", side, name); return key; };
    if (FindValue(s, K("enabled"), v)) h.enabled = (v == "true");
    if (FindValue(s, K("mode"), v)) h.mode = (v == "replace") ? MODE_REPLACE : MODE_OVERRIDE;
    if (FindValue(s, K("deadzone"), v)) h.deadzone = (float)atof(v.c_str());
    if (FindValue(s, K("sensitivity"), v)) h.sensitivity = (float)atof(v.c_str());
    if (FindValue(s, K("clickForce"), v)) h.clickForce = (float)atof(v.c_str());
    if (FindValue(s, K("invertX"), v)) h.invertX = (v == "true");
    if (FindValue(s, K("invertY"), v)) h.invertY = (v == "true");
    if (FindValue(s, K("passTrackpad"), v)) h.passTrackpad = (v == "true");
    if (h.deadzone < 0) h.deadzone = 0;
    if (h.deadzone > 0.9f) h.deadzone = 0.9f;
    if (h.sensitivity < 0.1f) h.sensitivity = 0.1f;
    if (h.sensitivity > 5.f) h.sensitivity = 5.f;
    if (h.clickForce < 0.05f) h.clickForce = 0.05f;
    if (h.clickForce > 1.f) h.clickForce = 1.f;
}

static const char* k_DefaultSettings =
    "{\r\n"
    "  \"left_enabled\": true,\r\n  \"left_mode\": \"override\",\r\n  \"left_deadzone\": 0.10,\r\n"
    "  \"left_sensitivity\": 1.00,\r\n  \"left_clickForce\": 0.50,\r\n  \"left_invertX\": false,\r\n"
    "  \"left_invertY\": false,\r\n  \"left_passTrackpad\": false,\r\n"
    "  \"right_enabled\": false,\r\n  \"right_mode\": \"override\",\r\n  \"right_deadzone\": 0.10,\r\n"
    "  \"right_sensitivity\": 1.00,\r\n  \"right_clickForce\": 0.50,\r\n  \"right_invertX\": false,\r\n"
    "  \"right_invertY\": false,\r\n  \"right_passTrackpad\": false\r\n"
    "}\r\n";

static std::string g_cfgText;   // last settings text applied
static DWORD g_lastCfgCheck = 0;
static DWORD g_cfgErrLogged = 0;
static volatile LONG g_cfgLoads = 0, g_cfgChecks = 0; static DWORD g_cfgBytes = 0, g_cfgLastErr = 0;
static volatile LONG64 g_scalarCalls = 0, g_tpRaw = 0;

// Re-reads settings.json and applies it whenever its contents change. Content comparison instead
// of timestamps: timestamps proved unreliable when the settings app atomically replaces the file.
static void LoadSettings(bool force) {
    std::wstring path = SettingsPath();
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                           nullptr, OPEN_EXISTING, 0, nullptr);
    InterlockedIncrement(&g_cfgChecks);
    if (f == INVALID_HANDLE_VALUE) {
        DWORD err = GetLastError();
        g_cfgLastErr = err;
        if (err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND) {
            CreateDirectoryW(g_dir.c_str(), nullptr);
            HANDLE w = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, 0, nullptr);
            if (w != INVALID_HANDLE_VALUE) {
                DWORD n;
                WriteFile(w, k_DefaultSettings, (DWORD)strlen(k_DefaultSettings), &n, nullptr);
                CloseHandle(w);
            }
        } else if (GetTickCount() - g_cfgErrLogged > 10000 || !g_cfgErrLogged) {
            g_cfgErrLogged = GetTickCount();  // sharing violation mid-replace is normal; retry next poll
            Log("could not open settings.json (error %lu), retrying", err);
        }
        return;
    }
    std::string s;
    char buf[4096];
    DWORD r;
    while (ReadFile(f, buf, sizeof(buf), &r, nullptr) && r) s.append(buf, r);
    CloseHandle(f);
    g_cfgBytes = (DWORD)s.size(); g_cfgLastErr = 0;
    if (s.find('}') == std::string::npos) return;  // partial write; retry
    if (!force && s == g_cfgText) return;
    g_cfgText = s;
    InterlockedIncrement(&g_cfgLoads);
    LONG next = (g_cfgIdx + 1) & 1;
    Config c;
    ReadHand(s, "left", c.hand[1]);
    ReadHand(s, "right", c.hand[2]);
    g_cfgSlots[next] = c;
    InterlockedExchange(&g_cfgIdx, next);
    Log("settings loaded: left=%s/%s right=%s/%s", c.hand[1].enabled ? "on" : "off",
        c.hand[1].mode == MODE_REPLACE ? "replace" : "override", c.hand[2].enabled ? "on" : "off",
        c.hand[2].mode == MODE_REPLACE ? "replace" : "override");
}

// ---------------------------------------------------------------------------------------------
// Component tracking
// ---------------------------------------------------------------------------------------------
enum Kind { K_NONE, TP_X, TP_Y, TP_TOUCH, TP_FORCE, TP_CLICK, TS_X, TS_Y, TS_TOUCH, TS_CLICK };

struct Pad {
    vr::PropertyContainerHandle_t container = 0;
    vr::VRInputComponentHandle_t h[10] = {};  // indexed by Kind
    volatile LONG hand = 0;                    // 0 unknown, 1 left, 2 right
    DWORD lastRoleCheck = 0;
    // live trackpad state
    float tpx = 0, tpy = 0, force = 0;
    bool touch = false, click = false;
    // last values the real thumbstick sent (for override mode)
    float tsx = 0, tsy = 0;
    bool tsTouch = false, tsClick = false;
    double lastUpdate = 0;
};

struct CompRef {
    vr::PropertyContainerHandle_t container;
    Kind kind;
};

static SRWLOCK g_lock = SRWLOCK_INIT;
static std::unordered_map<vr::VRInputComponentHandle_t, CompRef> g_comps;
static std::unordered_map<vr::PropertyContainerHandle_t, Pad*> g_pads;
static volatile LONG g_statusDirty = 1;

static Kind KindFromPath(const char* p) {
    if (!p) return K_NONE;
    if (!strcmp(p, "/input/trackpad/x")) return TP_X;
    if (!strcmp(p, "/input/trackpad/y")) return TP_Y;
    if (!strcmp(p, "/input/trackpad/touch")) return TP_TOUCH;
    if (!strcmp(p, "/input/trackpad/force")) return TP_FORCE;
    if (!strcmp(p, "/input/trackpad/click")) return TP_CLICK;
    if (!strcmp(p, "/input/thumbstick/x")) return TS_X;
    if (!strcmp(p, "/input/thumbstick/y")) return TS_Y;
    if (!strcmp(p, "/input/thumbstick/touch")) return TS_TOUCH;
    if (!strcmp(p, "/input/thumbstick/click")) return TS_CLICK;
    return K_NONE;
}

static void Track(vr::PropertyContainerHandle_t container, const char* name, vr::VRInputComponentHandle_t handle) {
    Kind k = KindFromPath(name);
    if (k == K_NONE || !handle) return;
    AcquireSRWLockExclusive(&g_lock);
    Pad*& p = g_pads[container];
    if (!p) {
        p = new Pad();
        p->container = container;
    }
    p->h[k] = handle;
    g_comps[handle] = CompRef{container, k};
    ReleaseSRWLockExclusive(&g_lock);
    InterlockedExchange(&g_statusDirty, 1);
}

static Pad* Lookup(vr::VRInputComponentHandle_t handle, Kind& kind) {
    Pad* pad = nullptr;
    AcquireSRWLockShared(&g_lock);
    auto it = g_comps.find(handle);
    if (it != g_comps.end()) {
        kind = it->second.kind;
        auto pit = g_pads.find(it->second.container);
        if (pit != g_pads.end()) pad = pit->second;
    }
    ReleaseSRWLockShared(&g_lock);
    return pad;
}

static int ResolveHand(Pad* p) {
    LONG h = p->hand;
    if (h) return h;
    DWORD now = GetTickCount();
    if (now - p->lastRoleCheck < 1000 && p->lastRoleCheck) return 0;
    p->lastRoleCheck = now;
    if (!g_props) return 0;
    int32_t role = 0;
    vr::PropertyRead_t rd = {};
    rd.prop = vr::Prop_ControllerRoleHint_Int32;
    rd.pvBuffer = &role;
    rd.unBufferSize = sizeof(role);
    int32_t ret = g_props->ReadPropertyBatch(p->container, &rd, 1);
    int found = 0;
    const char* how = "role hint";
    if (rd.eError == 0 && (role == vr::TrackedControllerRole_LeftHand || role == vr::TrackedControllerRole_RightHand))
        found = role;
    // Fallback: model number ("Knuckles Left") or render model name (..._left / ..._right)
    char name[256];
    const int32_t nameProps[] = {1001 /*Prop_ModelNumber_String*/, 1003 /*Prop_RenderModelName_String*/};
    for (int i = 0; i < 2 && !found; ++i) {
        vr::PropertyRead_t sr = {};
        sr.prop = nameProps[i];
        sr.pvBuffer = name;
        sr.unBufferSize = sizeof(name) - 1;
        memset(name, 0, sizeof(name));
        g_props->ReadPropertyBatch(p->container, &sr, 1);
        if (sr.eError != 0) continue;
        for (char* c = name; *c; ++c) *c = (char)tolower((unsigned char)*c);
        if (strstr(name, "left")) found = 1;
        else if (strstr(name, "right")) found = 2;
        if (found) how = (i == 0) ? "model number" : "render model";
    }
    if (found) {
        InterlockedExchange(&p->hand, found);
        InterlockedExchange(&g_statusDirty, 1);
        Log("controller %llu is the %s hand (from %s)", (unsigned long long)p->container, found == 1 ? "left" : "right", how);
        return found;
    }
    static int s_logged = 0;
    if (s_logged < 6) {
        ++s_logged;
        Log("could not tell hand for controller %llu yet (ret=%d roleErr=%d role=%d)", (unsigned long long)p->container,
            ret, rd.eError, role);
    }
    return 0;
}

// A pad is only remapped if the device has both a trackpad and a thumbstick (Index controllers).
static const HandCfg* ActiveCfg(Pad* p) {
    if (!p->h[TP_X] || !p->h[TP_Y] || !p->h[TS_X] || !p->h[TS_Y]) return nullptr;
    int hand = ResolveHand(p);
    if (!hand) return nullptr;
    const HandCfg& c = Cfg().hand[hand];
    return c.enabled ? &c : nullptr;
}

// ---------------------------------------------------------------------------------------------
// Hooks (inner input object methods; first arg is the object)
// ---------------------------------------------------------------------------------------------
typedef int (*CreateBoolFn)(void* self, uint64_t container, const char* name, uint64_t* pHandle);
typedef int (*UpdateBoolFn)(void* self, uint64_t comp, bool value, double timeOffset);
typedef int (*CreateScalarFn)(void* self, uint64_t container, const char* name, uint64_t* pHandle, int type, int units);
typedef int (*UpdateScalarFn)(void* self, uint64_t comp, float value, double timeOffset);

static CreateBoolFn o_CreateBool = nullptr;
static UpdateBoolFn o_UpdateBool = nullptr;
static CreateScalarFn o_CreateScalar = nullptr;
static UpdateScalarFn o_UpdateScalar = nullptr;
static void** g_hookedVtable = nullptr;
static const char* g_hookMode = "not installed";
static volatile LONG64 g_padUpdates = 0;

static void ComputeStick(const Pad* p, const HandCfg* c, float& ox, float& oy) {
    float x = p->tpx, y = p->tpy;
    float mag = sqrtf(x * x + y * y);
    if (mag <= c->deadzone || mag < 1e-6f) {
        ox = oy = 0;
        return;
    }
    float m = (mag - c->deadzone) / (1.f - c->deadzone) * c->sensitivity;
    if (m > 1.f) m = 1.f;
    ox = x / mag * m;
    oy = y / mag * m;
    if (c->invertX) ox = -ox;
    if (c->invertY) oy = -oy;
}

static void PushStick(void* self, Pad* p, const HandCfg* c, double t) {
    float ox, oy;
    ComputeStick(p, c, ox, oy);
    o_UpdateScalar(self, p->h[TS_X], ox, t);
    o_UpdateScalar(self, p->h[TS_Y], oy, t);
}

// Called when the trackpad is released: hand the stick back to the real thumbstick (override mode)
// or centre it (replace mode).
static void ReleaseStick(void* self, Pad* p, const HandCfg* c, double t) {
    bool real = (c->mode == MODE_OVERRIDE);
    o_UpdateScalar(self, p->h[TS_X], real ? p->tsx : 0.f, t);
    o_UpdateScalar(self, p->h[TS_Y], real ? p->tsy : 0.f, t);
    if (p->h[TS_TOUCH]) o_UpdateBool(self, p->h[TS_TOUCH], real ? p->tsTouch : false, t);
    if (p->h[TS_CLICK] && p->click) {
        p->click = false;
        o_UpdateBool(self, p->h[TS_CLICK], real ? p->tsClick : false, t);
    }
}

static void UpdateClick(void* self, Pad* p, const HandCfg* c, bool pressed, double t) {
    if (pressed == p->click || !p->h[TS_CLICK]) return;
    p->click = pressed;
    o_UpdateBool(self, p->h[TS_CLICK], pressed, t);
}

static int H_CreateBool(void* self, uint64_t container, const char* name, uint64_t* pHandle) {
    int r = o_CreateBool(self, container, name, pHandle);
    if (r == 0 && pHandle) Track(container, name, *pHandle);
    return r;
}

static int H_CreateScalar(void* self, uint64_t container, const char* name, uint64_t* pHandle, int type, int units) {
    int r = o_CreateScalar(self, container, name, pHandle, type, units);
    if (r == 0 && pHandle) Track(container, name, *pHandle);
    return r;
}

static int H_UpdateScalar(void* self, uint64_t comp, float value, double t) {
    Kind k = K_NONE;
    InterlockedIncrement64(&g_scalarCalls);
    Pad* p = Lookup(comp, k);
    if (p && (k == TP_X || k == TP_Y)) InterlockedIncrement64(&g_tpRaw);
    if (!p) return o_UpdateScalar(self, comp, value, t);
    const HandCfg* c = ActiveCfg(p);
    if (!c) return o_UpdateScalar(self, comp, value, t);

    switch (k) {
        case TP_X:
        case TP_Y: {
            if (k == TP_X) p->tpx = value; else p->tpy = value;
            InterlockedIncrement64(&g_padUpdates);
            g_statusDirty = 1;  // feeds the live preview in the settings app
            if (p->touch) PushStick(self, p, c, t);
            return o_UpdateScalar(self, comp, c->passTrackpad ? value : 0.f, t);
        }
        case TP_FORCE: {
            p->force = value;
            if (p->touch) {
                // hysteresis so a press doesn't chatter around the threshold
                bool pressed = p->click ? (value > c->clickForce * 0.8f) : (value >= c->clickForce);
                UpdateClick(self, p, c, pressed, t);
            }
            return o_UpdateScalar(self, comp, c->passTrackpad ? value : 0.f, t);
        }
        case TS_X:
        case TS_Y: {
            if (k == TS_X) p->tsx = value; else p->tsy = value;
            if (c->mode == MODE_REPLACE || p->touch) return 0;  // swallow real stick
            return o_UpdateScalar(self, comp, value, t);
        }
        default:
            return o_UpdateScalar(self, comp, value, t);
    }
}

static int H_UpdateBool(void* self, uint64_t comp, bool value, double t) {
    Kind k = K_NONE;
    Pad* p = Lookup(comp, k);
    if (!p) return o_UpdateBool(self, comp, value, t);
    const HandCfg* c = ActiveCfg(p);
    if (!c) return o_UpdateBool(self, comp, value, t);

    switch (k) {
        case TP_TOUCH: {
            bool was = p->touch;
            p->touch = value;
            g_statusDirty = 1;
            if (value && !was) {
                if (p->h[TS_TOUCH]) o_UpdateBool(self, p->h[TS_TOUCH], true, t);
                PushStick(self, p, c, t);
            } else if (!value && was) {
                ReleaseStick(self, p, c, t);
            }
            return o_UpdateBool(self, comp, c->passTrackpad ? value : false, t);
        }
        case TP_CLICK: {  // controllers with a clicky pad (not Index, but harmless)
            if (p->touch) UpdateClick(self, p, c, value, t);
            return o_UpdateBool(self, comp, c->passTrackpad ? value : false, t);
        }
        case TS_TOUCH:
        case TS_CLICK: {
            if (k == TS_TOUCH) p->tsTouch = value; else p->tsClick = value;
            if (c->mode == MODE_REPLACE || p->touch) return 0;
            return o_UpdateBool(self, comp, value, t);
        }
        default:
            return o_UpdateBool(self, comp, value, t);
    }
}

// ---------------------------------------------------------------------------------------------
// Hook installation
// ---------------------------------------------------------------------------------------------
// Forwarding stub pattern: 48 8B 49 XX  (mov rcx,[rcx+XX]) then a jmp through the vtable slot.
static bool ParseStub(const uint8_t* f, int slot, int& off) {
    if (!(f[0] == 0x48 && f[1] == 0x8B && f[2] == 0x49)) return false;
    off = f[3];
    const uint8_t* j = f + 4;
    // slot 0: 48 8B 01 48 FF 20 | slot n: 48 8B 01 48 FF 60 8n | slot2 variant: 4C 8B 11 49 FF 62 10
    if (j[0] == 0x48 && j[1] == 0x8B && j[2] == 0x01 && j[3] == 0x48 && j[4] == 0xFF) {
        if (slot == 0) return j[5] == 0x20;
        return j[5] == 0x60 && j[6] == slot * 8;
    }
    if (j[0] == 0x4C && j[1] == 0x8B && j[2] == 0x11 && j[3] == 0x49 && j[4] == 0xFF) {
        if (slot == 0) return j[5] == 0x22;
        return j[5] == 0x62 && j[6] == slot * 8;
    }
    return false;
}

static bool InstallHooks(void* proxy) {
    void** pvt = *(void***)proxy;
    void* target = proxy;
    void** vt = pvt;
    int off = -1;
    bool stubs = true;
    for (int s = 0; s < 4; ++s) {
        int o;
        if (!ParseStub((const uint8_t*)pvt[s], s, o) || (off >= 0 && o != off)) { stubs = false; break; }
        off = o;
    }
    if (stubs) {
        target = *(void**)((uint8_t*)proxy + off);
        vt = *(void***)target;
        g_hookMode = "inner input object vtable";
    } else {
        g_hookMode = "proxy vtable (fallback)";
    }
    Log("hooking %s (proxy=%p inner=%p vtable=%p)", g_hookMode, proxy, target, vt);

    o_CreateBool = (CreateBoolFn)vt[0];
    o_UpdateBool = (UpdateBoolFn)vt[1];
    o_CreateScalar = (CreateScalarFn)vt[2];
    o_UpdateScalar = (UpdateScalarFn)vt[3];

    DWORD old;
    if (!VirtualProtect(vt, sizeof(void*) * 4, PAGE_READWRITE, &old)) {
        Log("VirtualProtect failed: %lu", GetLastError());
        g_hookMode = "failed";
        return false;
    }
    InterlockedExchangePointer(&vt[0], (void*)&H_CreateBool);
    InterlockedExchangePointer(&vt[1], (void*)&H_UpdateBool);
    InterlockedExchangePointer(&vt[2], (void*)&H_CreateScalar);
    InterlockedExchangePointer(&vt[3], (void*)&H_UpdateScalar);
    VirtualProtect(vt, sizeof(void*) * 4, old, &old);
    FlushInstructionCache(GetCurrentProcess(), nullptr, 0);
    g_hookedVtable = vt;
    return true;
}

static void RemoveHooks() {
    void** vt = g_hookedVtable;
    if (!vt) return;
    DWORD old;
    if (VirtualProtect(vt, sizeof(void*) * 4, PAGE_READWRITE, &old)) {
        InterlockedExchangePointer(&vt[0], (void*)o_CreateBool);
        InterlockedExchangePointer(&vt[1], (void*)o_UpdateBool);
        InterlockedExchangePointer(&vt[2], (void*)o_CreateScalar);
        InterlockedExchangePointer(&vt[3], (void*)o_UpdateScalar);
        VirtualProtect(vt, sizeof(void*) * 4, old, &old);
    }
    g_hookedVtable = nullptr;
}

// ---------------------------------------------------------------------------------------------
// Status file for the settings app
// ---------------------------------------------------------------------------------------------
static DWORD g_lastStatus = 0;

static void WriteStatus() {
    std::string s = "hook=";
    s += g_hookMode;
    s += "\r\n";
    char line[256];
    AcquireSRWLockShared(&g_lock);
    for (auto& kv : g_pads) {
        Pad* p = kv.second;
        if (!p->h[TP_X] || !p->h[TS_X]) continue;
        int hand = p->hand;
        const HandCfg* c = hand ? &Cfg().hand[hand] : nullptr;
        float ox = 0, oy = 0;
        bool active = c && c->enabled;
        if (active && p->touch) ComputeStick(p, c, ox, oy);
        sprintf_s(line, "controller=%s active=%d touch=%d click=%d tp=%.3f,%.3f out=%.3f,%.3f\r\n",
                  hand == 1 ? "left" : hand == 2 ? "right" : "unknown", active ? 1 : 0, p->touch ? 1 : 0,
                  p->click ? 1 : 0, p->tpx, p->tpy, ox, oy);
        s += line;
    }
    ReleaseSRWLockShared(&g_lock);
    sprintf_s(line, "trackpad_updates=%lld\r\ntrackpad_raw=%lld\r\nscalar_calls=%lld\r\n", (long long)g_padUpdates, (long long)g_tpRaw, (long long)g_scalarCalls);
    s += line;
    for (int hnd = 1; hnd <= 2; ++hnd) {
        const HandCfg& hc = Cfg().hand[hnd];
        sprintf_s(line, "cfg_%s=%s,%s,dz%.2f,pass%d\r\n", hnd == 1 ? "left" : "right", hc.enabled ? "on" : "off",
                  hc.mode == MODE_REPLACE ? "replace" : "override", hc.deadzone, hc.passTrackpad ? 1 : 0);
        s += line;
    }
    char pathA[MAX_PATH * 2] = {};
    WideCharToMultiByte(CP_UTF8, 0, SettingsPath().c_str(), -1, pathA, sizeof(pathA) - 1, nullptr, nullptr);
    s += "settings_path="; s += pathA; s += "\r\n";
    sprintf_s(line, "settings_bytes=%lu settings_checks=%ld settings_loads=%ld settings_err=%lu\r\nupdated=%lu\r\n",
              g_cfgBytes, g_cfgChecks, g_cfgLoads, g_cfgLastErr, GetTickCount());
    s += line;
    std::wstring tmp = g_dir + L"\\status.tmp", dst = g_dir + L"\\status.txt";
    HANDLE f = CreateFileW(tmp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    DWORD w;
    WriteFile(f, s.data(), (DWORD)s.size(), &w, nullptr);
    CloseHandle(f);
    MoveFileExW(tmp.c_str(), dst.c_str(), MOVEFILE_REPLACE_EXISTING);
}

// ---------------------------------------------------------------------------------------------
// Provider
// ---------------------------------------------------------------------------------------------
class Stick2PadProvider : public vr::IServerTrackedDeviceProvider {
public:
    vr::EVRInitError Init(vr::IVRDriverContext* ctx) override {
        vr::EVRInitError e = vr::VRInitError_None;
        g_log = (vr::IVRDriverLog*)ctx->GetGenericInterface("IVRDriverLog_001", &e);
        e = vr::VRInitError_None;
        g_props = (vr::IVRProperties*)ctx->GetGenericInterface("IVRProperties_001", &e);
        if (e != vr::VRInitError_None) g_props = nullptr;

        wchar_t la[MAX_PATH];
        DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", la, MAX_PATH);
        g_dir = (n && n < MAX_PATH) ? std::wstring(la) + L"\\Stick2Pad" : L"C:\\Stick2Pad";
        CreateDirectoryW(g_dir.c_str(), nullptr);

        Log("Stick2Pad 1.0 starting");
        LoadSettings(true);

        // Never let this DLL unload while SteamVR could still call into our hooks.
        HMODULE self;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                           (LPCWSTR)&H_UpdateScalar, &self);

        e = vr::VRInitError_None;
        void* input = ctx->GetGenericInterface("IVRDriverInput_004", &e);
        if (!input || e != vr::VRInitError_None) {
            Log("IVRDriverInput_004 not available (error %d); trackpad remapping disabled", (int)e);
            g_hookMode = "IVRDriverInput_004 unavailable";
        } else if (InstallHooks(input)) {
            Log("hooks installed");
        }
        WriteStatus();
        return vr::VRInitError_None;
    }
    void Cleanup() override {
        RemoveHooks();
        Log("Stick2Pad stopped");
    }
    const char* const* GetInterfaceVersions() override { return k_InterfaceVersions; }
    void RunFrame() override {
        DWORD now = GetTickCount();
        if (now - g_lastCfgCheck > 500) {
            g_lastCfgCheck = now;
            LoadSettings(false);
        }
        if (now - g_lastStatus > 2000 || (g_statusDirty && now - g_lastStatus > 66)) {
            // work out left/right for controllers that haven't been touched yet
            Pad* pending[16];
            int n = 0;
            AcquireSRWLockShared(&g_lock);
            for (auto& kv : g_pads)
                if (!kv.second->hand && kv.second->h[TP_X] && kv.second->h[TS_X] && n < 16) pending[n++] = kv.second;
            ReleaseSRWLockShared(&g_lock);
            for (int i = 0; i < n; ++i) ResolveHand(pending[i]);
            g_lastStatus = now;
            InterlockedExchange(&g_statusDirty, 0);
            WriteStatus();
        }
    }
    bool ShouldBlockStandbyMode() override { return false; }
    void EnterStandby() override {}
    void LeaveStandby() override {}
};

static Stick2PadProvider g_provider;

extern "C" __declspec(dllexport) void* HmdDriverFactory(const char* pInterfaceName, int* pReturnCode) {
    if (pInterfaceName && !strcmp(pInterfaceName, "IServerTrackedDeviceProvider_004")) return &g_provider;
    if (pReturnCode) *pReturnCode = vr::VRInitError_Init_InterfaceNotFound;
    return nullptr;
}
