// JesseMode voice effect: an audio processing object (APO) that Windows runs on the user's own microphone.
// JesseMode reads the raw mic (which skips effects like this one), changes the voice, and puts it in shared memory;
// this effect then gives every other app (Discord, games) the changed voice instead of the mic's sound.
// When JesseMode is not sending, the mic passes through untouched.
//
// It is a user-mode DLL loaded by Windows' audio engine (audiodg.exe), so it needs no driver signing.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <sddl.h>
#include <objbase.h>
#include <mmreg.h>
#include <audioenginebaseapo.h>
#include <audiomediatype.h>
#include <audioengineextensionapo.h>
#include <new>
#include <stdarg.h>
#include <wctype.h>
#include <stddef.h>
#include <mmdeviceapi.h>

// {E39461F3-5344-45A7-8CE9-81E953D9DB7A}
static const CLSID CLSID_JesseApo = { 0xe39461f3, 0x5344, 0x45a7, { 0x8c, 0xe9, 0x81, 0xe9, 0x53, 0xd9, 0xdb, 0x7a } };
// KSDATAFORMAT_SUBTYPE_IEEE_FLOAT
static const GUID FloatFormat = { 0x00000003, 0x0000, 0x0010, { 0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71 } };

// ---------- what JesseMode and this effect share ----------
// JesseMode writes mono 48 kHz samples into the ring; each copy of the effect reads them at its own pace.
#define RING 32768 // samples, a power of two (0.68 s)
#pragma pack(push, 8)
struct Shared
{
    volatile LONG magic;        // 'JSV1' once set up
    volatile LONG rate;         // the ring's sample rate (JesseMode writes 48000)
    volatile LONG active;       // 1 while JesseMode sends the changed voice
    volatile LONG pad0;
    volatile LONGLONG written;  // samples written so far, never wraps
    volatile LONGLONG beat;     // GetTickCount64 of JesseMode's last write
    // what the effect reports back, so JesseMode can tell it is installed and working
    volatile LONGLONG apoBeat;  // GetTickCount64 of the effect's last block
    volatile LONG apoRate, apoChannels, apoCalls, apoFed;
    float ring[RING];
    // The real mic, for JesseMode. The effect sits where every app's sound passes, JesseMode's own too, so JesseMode
    // would hear its own voice back. The effect therefore copies what the mic gave, before replacing it, into the tap,
    // for the one mic JesseMode names in tapWant (its endpoint guid, like {1c560b41-...}).
    volatile LONG tapRate, pad1;
    volatile LONGLONG tapWritten, tapBeat;
    volatile wchar_t tapWant[64];
    float tap[RING];
};
#pragma pack(pop)
// JesseMode (Engine.cs) uses these offsets
static_assert(offsetof(Shared, ring) == 56, "layout");
static_assert(offsetof(Shared, tapRate) == 131128 && offsetof(Shared, tapWritten) == 131136 && offsetof(Shared, tapBeat) == 131144, "layout");
static_assert(offsetof(Shared, tapWant) == 131152 && offsetof(Shared, tap) == 131280, "layout");

static LONG g_objects = 0, g_locks = 0;
static HANDLE g_map = NULL;
static Shared* g_shared = NULL;
static SRWLOCK g_mapLock = SRWLOCK_INIT;

// A short log of what Windows did with the effect, so a mic where it never starts can be understood.
// It writes only when set up or changed, never while sound flows.
static void Log(const char* fmt, ...)
{
    char line[600]; SYSTEMTIME t; GetLocalTime(&t);
    int n = wsprintfA(line, "%02d:%02d:%02d.%03d [%lu] ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, GetCurrentProcessId());
    va_list a; va_start(a, fmt); n += wvsprintfA(line + n, fmt, a); va_end(a);
    line[n++] = '\r'; line[n++] = '\n';
    HANDLE f = CreateFileW(L"C:\\ProgramData\\Jesse Mode Voice\\apo.log", FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_ALWAYS, 0, NULL);
    if (f == INVALID_HANDLE_VALUE) return;
    LARGE_INTEGER size; DWORD w;
    if (GetFileSizeEx(f, &size) && size.QuadPart < 256 * 1024) WriteFile(f, line, n, &w, NULL); // never grows without end
    CloseHandle(f);
}

// The effect runs as a service in session 0, which may create names in the Global space; JesseMode opens it from the user's session.
static Shared* OpenShared()
{
    AcquireSRWLockExclusive(&g_mapLock);
    if (!g_shared)
    {
        PSECURITY_DESCRIPTOR sd = NULL;
        // everyone (and app containers) may read and write; low integrity may write too
        if (ConvertStringSecurityDescriptorToSecurityDescriptorW(L"D:(A;;GA;;;WD)(A;;GA;;;SY)(A;;GA;;;LS)(A;;GA;;;AC)S:(ML;;NW;;;LW)", SDDL_REVISION_1, &sd, NULL))
        {
            SECURITY_ATTRIBUTES sa = { sizeof(sa), sd, FALSE };
            g_map = CreateFileMappingW(INVALID_HANDLE_VALUE, &sa, PAGE_READWRITE, 0, sizeof(Shared), L"Global\\JesseModeVoice");
            Log("create Global\\JesseModeVoice: %s (error %lu)", g_map ? "ok" : "failed", GetLastError());
            LocalFree(sd);
        }
        else Log("security descriptor failed (error %lu)", GetLastError());
        if (!g_map) { g_map = OpenFileMappingW(FILE_MAP_ALL_ACCESS, FALSE, L"Global\\JesseModeVoice"); Log("open existing: %s (error %lu)", g_map ? "ok" : "failed", GetLastError()); }
        if (g_map)
        {
            g_shared = (Shared*)MapViewOfFile(g_map, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(Shared));
            if (g_shared && g_shared->magic != 'JSV1') { g_shared->rate = 48000; InterlockedExchange(&g_shared->magic, 'JSV1'); }
        }
    }
    Shared* s = g_shared;
    ReleaseSRWLockExclusive(&g_mapLock);
    return s;
}

// ---------- the effect ----------
class JesseApo : public IAudioProcessingObject, public IAudioProcessingObjectRT, public IAudioProcessingObjectConfiguration, public IAudioSystemEffects3
{
    // The audio engine wraps every effect in its own object (COM aggregation): then its IUnknown is the "outer" one,
    // and this object's own lifetime and interfaces are reached through Inner.
    struct Inner : IUnknown
    {
        JesseApo* self; LONG refs = 1;
        STDMETHODIMP QueryInterface(REFIID iid, void** pp) override
        {
            if (!pp) return E_POINTER;
            if (iid == __uuidof(IUnknown)) { *pp = static_cast<IUnknown*>(this); AddRef(); return S_OK; }
            if (iid == __uuidof(IAudioProcessingObject)) *pp = static_cast<IAudioProcessingObject*>(self);
            else if (iid == __uuidof(IAudioProcessingObjectRT)) *pp = static_cast<IAudioProcessingObjectRT*>(self);
            else if (iid == __uuidof(IAudioProcessingObjectConfiguration)) *pp = static_cast<IAudioProcessingObjectConfiguration*>(self);
            else if (iid == __uuidof(IAudioSystemEffects) || iid == __uuidof(IAudioSystemEffects2) || iid == __uuidof(IAudioSystemEffects3)) *pp = static_cast<IAudioSystemEffects3*>(self);
            else { *pp = NULL; return E_NOINTERFACE; } // Windows asks for optional ones (echo cancelling, custom formats): not offered
            self->AddRef(); return S_OK; // through the outer object, as aggregation asks
        }
        STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&refs); }
        STDMETHODIMP_(ULONG) Release() override { LONG r = InterlockedDecrement(&refs); if (r == 0) delete self; return r; }
    } inner;
    IUnknown* outer;
    bool locked = false, firstLogged = false;
    UINT32 channels = 1; float rate = 48000;
    // The sample formats: 0 float, 1 16-bit, 2 32-bit (also 24 in 32), 3 packed 24-bit. Where the mic enters Windows the effect
    // gets whole numbers and hands on floats, so what comes in and what goes out may differ.
    int inKind = 0, inBytes = 4, kind = 0, bytes = 4; // kind/bytes: what goes out
    wchar_t endpoint[64] = L"";   // the guid of the mic this copy serves, lower case
    double readPos = -1; double step = 1; // where this copy reads in the ring, in ring samples
    bool wasFed = false; float fade = 0;  // fades between the mic and the changed voice so the switch never clicks

public:
    JesseApo(IUnknown* o) { inner.self = this; outer = o ? o : &inner; InterlockedIncrement(&g_objects); }
    ~JesseApo() { InterlockedDecrement(&g_objects); }
    IUnknown* Own() { return &inner; }

    // IUnknown: always the outer object's
    STDMETHODIMP QueryInterface(REFIID iid, void** pp) override { return outer->QueryInterface(iid, pp); }
    STDMETHODIMP_(ULONG) AddRef() override { return outer->AddRef(); }
    STDMETHODIMP_(ULONG) Release() override { return outer->Release(); }

    // IAudioProcessingObject
    STDMETHODIMP Reset() override { readPos = -1; fade = 0; wasFed = false; return S_OK; }
    STDMETHODIMP GetLatency(HNSTIME* t) override { if (!t) return E_POINTER; *t = 0; return S_OK; }
    STDMETHODIMP GetRegistrationProperties(APO_REG_PROPERTIES** pp) override
    {
        if (!pp) return E_POINTER;
        auto p = (APO_REG_PROPERTIES*)CoTaskMemAlloc(sizeof(APO_REG_PROPERTIES)); if (!p) return E_OUTOFMEMORY;
        ZeroMemory(p, sizeof(*p));
        p->clsid = CLSID_JesseApo; p->Flags = (APO_FLAG)(APO_FLAG_SAMPLESPERFRAME_MUST_MATCH | APO_FLAG_FRAMESPERSECOND_MUST_MATCH); // the bit depth may change
        lstrcpynW(p->szFriendlyName, L"Jesse Mode Voice", 256); lstrcpynW(p->szCopyrightInfo, L"Jesse Mode", 256);
        p->u32MajorVersion = 1; p->u32MinorVersion = 0;
        p->u32MinInputConnections = 1; p->u32MaxInputConnections = 1; p->u32MinOutputConnections = 1; p->u32MaxOutputConnections = 1;
        p->u32MaxInstances = 0xffffffff; p->u32NumAPOInterfaces = 1; p->iidAPOInterfaceList[0] = __uuidof(IAudioProcessingObject);
        *pp = p; return S_OK;
    }
    DWORD mode = 0; // the first part of the processing mode this copy serves (C18E2F7E default, 9E90EA20 raw, ...)
    STDMETHODIMP Initialize(UINT32 n, BYTE* data) override
    {
        IMMDeviceCollection* devs = NULL;
        if (data && n == sizeof(APOInitSystemEffects3)) { auto p = (APOInitSystemEffects3*)data; mode = p->AudioProcessingMode.Data1; devs = p->pDeviceCollection; }
        else if (data && n == sizeof(APOInitSystemEffects2)) { auto p = (APOInitSystemEffects2*)data; mode = p->AudioProcessingMode.Data1; devs = p->pDeviceCollection; }
        // the last device in the list is the mic itself: keep the guid part of its id, "{0.0.1.00000000}.{guid}"
        UINT c = 0; IMMDevice* d = NULL; LPWSTR id = NULL;
        if (devs && SUCCEEDED(devs->GetCount(&c)) && c && SUCCEEDED(devs->Item(c - 1, &d)) && d)
        {
            if (SUCCEEDED(d->GetId(&id)) && id)
            {
                const wchar_t* g = id; for (const wchar_t* q = id; *q; q++) if (*q == L'.') g = q + 1;
                int i = 0; for (; g[i] && i < 63; i++) endpoint[i] = (wchar_t)towlower(g[i]); endpoint[i] = 0;
                CoTaskMemFree(id);
            }
            d->Release();
        }
        OpenShared(); return S_OK;
    }
    // Float, or whole numbers as the mic gives them at the endpoint: 16, 24 or 32 bit
    static int Kind(const UNCOMPRESSEDAUDIOFORMAT& f)
    {
        if (f.guidFormatType == FloatFormat) return f.dwBytesPerSampleContainer == 4 ? 0 : -1;
        if (f.guidFormatType.Data1 != 1) return -1; // KSDATAFORMAT_SUBTYPE_PCM
        return f.dwBytesPerSampleContainer == 2 ? 1 : f.dwBytesPerSampleContainer == 4 ? 2 : f.dwBytesPerSampleContainer == 3 ? 3 : -1;
    }
    HRESULT Supported(IAudioMediaType* in, IAudioMediaType** out, const char* side)
    {
        if (!in) return E_POINTER;
        UNCOMPRESSEDAUDIOFORMAT f; HRESULT hr = in->GetUncompressedAudioFormat(&f); if (FAILED(hr)) return hr;
        if (Kind(f) < 0 || f.dwSamplesPerFrame == 0) { Log("%s format refused: type %08lX, %lu bytes, %lu ch", side, f.guidFormatType.Data1, f.dwBytesPerSampleContainer, f.dwSamplesPerFrame); return APOERR_FORMAT_NOT_SUPPORTED; }
        if (out) { in->AddRef(); *out = in; }
        return S_OK;
    }
    STDMETHODIMP IsInputFormatSupported(IAudioMediaType*, IAudioMediaType* req, IAudioMediaType** sup) override { if (!sup) return E_POINTER; *sup = NULL; return Supported(req, sup, "in"); }
    STDMETHODIMP IsOutputFormatSupported(IAudioMediaType*, IAudioMediaType* req, IAudioMediaType** sup) override { if (!sup) return E_POINTER; *sup = NULL; return Supported(req, sup, "out"); }
    STDMETHODIMP GetInputChannelCount(UINT32* n) override { if (!n) return E_POINTER; *n = channels; return S_OK; }

    // IAudioProcessingObjectConfiguration
    STDMETHODIMP LockForProcess(UINT32 nIn, APO_CONNECTION_DESCRIPTOR** in, UINT32 nOut, APO_CONNECTION_DESCRIPTOR** out) override
    {
        if (nIn != 1 || nOut != 1 || !in || !out || !in[0] || !in[0]->pFormat || !out[0] || !out[0]->pFormat) return E_INVALIDARG;
        UNCOMPRESSEDAUDIOFORMAT f, g; HRESULT hr = in[0]->pFormat->GetUncompressedAudioFormat(&f); if (FAILED(hr)) return hr;
        hr = out[0]->pFormat->GetUncompressedAudioFormat(&g); if (FAILED(hr)) return hr;
        if (Kind(f) < 0 || Kind(g) < 0 || f.dwSamplesPerFrame == 0 || f.dwSamplesPerFrame != g.dwSamplesPerFrame) { Log("LockForProcess: format refused"); return APOERR_FORMAT_NOT_SUPPORTED; }
        inKind = Kind(f); inBytes = (int)f.dwBytesPerSampleContainer; kind = Kind(g); bytes = (int)g.dwBytesPerSampleContainer;
        channels = f.dwSamplesPerFrame; rate = f.fFramesPerSecond > 0 ? f.fFramesPerSecond : 48000;
        Log("LockForProcess: mic %S, mode %08lX, %lu ch, %lu Hz, kind %d -> %d", endpoint, mode, (DWORD)channels, (DWORD)rate, inKind, kind);
        OpenShared(); Reset(); locked = true; return S_OK;
    }
    STDMETHODIMP UnlockForProcess() override { locked = false; return S_OK; }

    // IAudioSystemEffects2: it offers no switchable effects
    STDMETHODIMP GetEffectsList(LPGUID* ids, UINT* n, HANDLE) override { if (!ids || !n) return E_POINTER; *ids = NULL; *n = 0; return S_OK; }
    // IAudioSystemEffects3 (Windows 11): nothing the user can switch either
    STDMETHODIMP GetControllableSystemEffectsList(AUDIO_SYSTEMEFFECT** fx, UINT* n, HANDLE) override { if (!fx || !n) return E_POINTER; *fx = NULL; *n = 0; return S_OK; }
    STDMETHODIMP SetAudioSystemEffectState(GUID, AUDIO_SYSTEMEFFECT_STATE) override { return E_NOTIMPL; }

    // IAudioProcessingObjectRT: runs in real time, so no waiting, no allocation, no locks
    STDMETHODIMP_(UINT32) CalcInputFrames(UINT32 n) override { return n; }
    STDMETHODIMP_(UINT32) CalcOutputFrames(UINT32 n) override { return n; }
    STDMETHODIMP_(void) APOProcess(UINT32 nIn, APO_CONNECTION_PROPERTY** in, UINT32 nOut, APO_CONNECTION_PROPERTY** out) override
    {
        if (nIn < 1 || nOut < 1) return;
        if (!firstLogged) { firstLogged = true; Log("first block: %lu frames, shared %s", (DWORD)in[0]->u32ValidFrameCount, g_shared ? "ready" : "missing"); }
        BYTE* src = (BYTE*)in[0]->pBuffer; BYTE* dst = (BYTE*)out[0]->pBuffer;
        UINT32 frames = in[0]->u32ValidFrameCount, ch = channels; size_t n = (size_t)frames * ch, size = n * bytes;
        bool silent = in[0]->u32BufferFlags == BUFFER_SILENT;
        if (silent) memset(dst, 0, size);
        else if (inKind == kind) { if (src != dst) memcpy(dst, src, size); }
        else if (src != dst || bytes <= inBytes) { for (size_t k = 0; k < n; k++) Put(dst, k, Get(src, k, inKind)); }
        else { for (size_t k = n; k-- > 0;) Put(dst, k, Get(src, k, inKind)); } // the same buffer and wider samples: from the end
        out[0]->u32ValidFrameCount = frames; out[0]->u32BufferFlags = in[0]->u32BufferFlags;

        Shared* s = g_shared; if (!s || s->magic != 'JSV1') return;
        ULONGLONG now = GetTickCount64();
        s->apoBeat = (LONGLONG)now; s->apoRate = (LONG)rate; s->apoChannels = (LONG)ch; InterlockedIncrement(&s->apoCalls);

        // the real mic for JesseMode, before anything is replaced (mono, at the mic's own rate)
        if (endpoint[0] && Same(s->tapWant, endpoint))
        {
            LONGLONG w = s->tapWritten;
            for (UINT32 i = 0; i < frames; i++)
            {
                float m = 0; if (!silent) { for (UINT32 c = 0; c < ch; c++) m += Get(dst, (size_t)i * ch + c); m /= (float)ch; }
                s->tap[(w + i) & (RING - 1)] = m;
            }
            s->tapRate = (LONG)rate; MemoryBarrier(); s->tapWritten = w + frames; s->tapBeat = (LONGLONG)now;
        }
        bool fed = s->active == 1 && now - (ULONGLONG)s->beat < 250;
        if (!fed && fade <= 0) { wasFed = false; return; } // the mic as it is

        // where to read: about 30 ms behind JesseMode, so small timing differences never run it dry
        double ringRate = s->rate > 0 ? s->rate : 48000, written = (double)s->written, want = ringRate * 0.03;
        if (fed && (!wasFed || readPos < 0 || written - readPos > ringRate * 0.2 || written - readPos < 0)) readPos = written - want;
        wasFed = fed;
        double lag = written - readPos; step = ringRate / rate;
        if (lag > want * 2) step *= 1.003; else if (lag < want * 0.5) step *= 0.997; // follow JesseMode's clock gently
        float target = fed ? 1.f : 0.f, glide = 1.f / (rate * 0.02f); // 20 ms cross-fade
        for (UINT32 i = 0; i < frames; i++)
        {
            fade += fade < target ? glide : (fade > target ? -glide : 0); if (fade < 0) fade = 0; if (fade > 1) fade = 1;
            float v = 0;
            if (readPos >= 0 && readPos + 1 < written)
            {
                LONGLONG a = (LONGLONG)readPos; float t = (float)(readPos - (double)a);
                float x = s->ring[a & (RING - 1)], y = s->ring[(a + 1) & (RING - 1)];
                v = x + (y - x) * t; readPos += step;
            }
            for (UINT32 c = 0; c < ch; c++) { size_t k = (size_t)i * ch + c; Put(dst, k, Get(dst, k) * (1 - fade) + v * fade); }
        }
        if (fade > 0) { out[0]->u32BufferFlags = BUFFER_VALID; InterlockedIncrement(&s->apoFed); }
    }

    // One sample as -1..1, and back, in the stream's own format
    float Get(const BYTE* b, size_t k) const { return Get(b, k, kind); }
    static float Get(const BYTE* b, size_t k, int kind)
    {
        switch (kind)
        {
            case 0: return ((const float*)b)[k];
            case 1: return ((const short*)b)[k] / 32768.f;
            case 2: return ((const int*)b)[k] / 2147483648.f;
            default: { const BYTE* p = b + k * 3; int v = (int)((UINT32)p[0] << 8 | (UINT32)p[1] << 16 | (UINT32)p[2] << 24); return v / 2147483648.f; }
        }
    }
    void Put(BYTE* b, size_t k, float v) const
    {
        if (kind == 0) { ((float*)b)[k] = v; return; }
        if (v > 0.9999999f) v = 0.9999999f; else if (v < -1.f) v = -1.f;
        switch (kind)
        {
            case 1: ((short*)b)[k] = (short)(v * 32767.f); break;
            case 2: ((int*)b)[k] = (int)((double)v * 2147483647.0); break;
            default: { int x = (int)((double)v * 2147483647.0); BYTE* p = b + k * 3; p[0] = (BYTE)(x >> 8); p[1] = (BYTE)(x >> 16); p[2] = (BYTE)(x >> 24); }
        }
    }
    static bool Same(volatile const wchar_t* a, const wchar_t* b)
    {
        for (int i = 0; i < 64; i++) { wchar_t x = (wchar_t)towlower(a[i]); if (x != b[i]) return false; if (!x) return true; }
        return false;
    }
};

// ---------- COM plumbing ----------
class Factory : public IClassFactory
{
public:
    STDMETHODIMP QueryInterface(REFIID iid, void** pp) override
    {
        if (!pp) return E_POINTER;
        if (iid == __uuidof(IUnknown) || iid == __uuidof(IClassFactory)) { *pp = this; return S_OK; }
        *pp = NULL; return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return 2; }
    STDMETHODIMP_(ULONG) Release() override { return 1; }
    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID iid, void** pp) override
    {
        if (!pp) return E_POINTER; *pp = NULL;
        if (outer && iid != __uuidof(IUnknown)) { Log("CreateInstance: wrapped but asked for %08lX", iid.Data1); return CLASS_E_NOAGGREGATION; }
        auto a = new (std::nothrow) JesseApo(outer); if (!a) return E_OUTOFMEMORY;
        HRESULT hr = a->Own()->QueryInterface(iid, pp); a->Own()->Release();
        if (FAILED(hr)) Log("CreateInstance: %s, interface %08lX, failed %08lX", outer ? "wrapped" : "alone", iid.Data1, (DWORD)hr);
        return hr;
    }
    STDMETHODIMP LockServer(BOOL lock) override { if (lock) InterlockedIncrement(&g_locks); else InterlockedDecrement(&g_locks); return S_OK; }
};
static Factory g_factory;

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** pp)
{
    HRESULT hr = clsid != CLSID_JesseApo ? CLASS_E_CLASSNOTAVAILABLE : g_factory.QueryInterface(iid, pp);
    if (FAILED(hr)) Log("DllGetClassObject: class %08lX, interface %08lX-%04X, failed %08lX", clsid.Data1, iid.Data1, iid.Data2, (DWORD)hr);
    return hr;
}
STDAPI DllCanUnloadNow() { return g_objects == 0 && g_locks == 0 ? S_OK : S_FALSE; }

BOOL WINAPI DllMain(HINSTANCE h, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(h);
        char exe[MAX_PATH] = ""; GetModuleFileNameA(NULL, exe, MAX_PATH); Log("loaded into %s", exe);
    }
    else if (reason == DLL_PROCESS_DETACH) Log("unloaded");
    return TRUE;
}
