// FxSound DSP → VST2 包装
// 把官方开源 DSP（dsp/ 静态库）包成 VST2 插件，供 Equalizer APO 加载。
// 参数由外部文本文件驱动（fxdsp-params.txt），这样 C# 面板可以直接改参数，
// 不需要经过 VST 参数名的约定，也不用管 EAPO 的 UI。
//
// AGPL v3：本文件与 FxSound DSP 组合后受 AGPL v3 约束。
#include <cstdio>
#include <cstring>
#include <cstdlib>
#include <cmath>
#include <string>
#include <vector>
#include <windows.h>
#define TLOG(msg) do { FILE* _f = fopen("C:/Users/Public/fxdsp-test.log", "a"); if (_f) { fprintf(_f, "%s\n", msg); fclose(_f); } } while(0)
#include <sys/stat.h>
#include "fx_vst.h"
#include "DfxDsp.h"

#define FX_NUM_FX 5
#define FX_NUM_EQ 10
#define FX_MAX_BLOCK 8192

// MinGW 的 win32 线程模型没有 std::mutex，用临界区代替
struct FxLock
{
    CRITICAL_SECTION cs;
    FxLock()  { InitializeCriticalSection(&cs); }
    ~FxLock() { DeleteCriticalSection(&cs); }
};
struct FxGuard
{
    CRITICAL_SECTION* p;
    explicit FxGuard(FxLock* l) { p = &l->cs; EnterCriticalSection(p); }
    ~FxGuard() { LeaveCriticalSection(p); }
};

static const char* kParamNames[] = {
    "Clarity", "Ambience", "Surround", "DynBoost", "Bass",
    "VolLevel", "Master",
    "EQ1", "EQ2", "EQ3", "EQ4", "EQ5", "EQ6", "EQ7", "EQ8", "EQ9", "EQ10", "Power"
};
static const int kNumParams = sizeof(kParamNames) / sizeof(kParamNames[0]);

static const double kEqFreqs[FX_NUM_EQ] = { 62.5, 115, 250, 450, 630, 1250, 2700, 5300, 7500, 13000 };

struct FxPlugin
{
    AEffect eff;
    audioMasterCallback master = nullptr;
    DfxDsp* dsp = nullptr;
    FxLock lock;

    int sampleRate = 48000;
    bool needRebuild = false;   // 采样率变了：交给音频线程重建 DSP（直接 setSignalFormat 会卡死）
    int blockSize = 512;
    bool powerOn = true;

    // 参数缓存（文件里的值）
    float fx[FX_NUM_FX] = { 0, 0, 0, 0, 0 };
    float volLevel = 0.0f;
    float masterGain = 0.0f;
    float eq[FX_NUM_EQ] = { 0 };
    bool eqActive = false;

    // 缓冲区
    std::vector<short> in16, out16;      // 旧字段（保留兼容，实际用下面的队列）
    // FXDSP_CHUNK 帧攒块用的队列与缓冲
    std::vector<short> inQ, outQ;
    std::vector<short> chunkIn, chunkOut;

    // 心跳日志（证明 DSP 真的在处理）
    long long hkLogBlocks = 0, hkLogFrames = 0;
    double hkSumIn = 0, hkSumOut = 0;
    unsigned int hkLogTicks = 0;
    volatile bool hkWriteRms = false;   // 后台线程看到就落盘一次心跳

    // 参数文件监视（关键：文件 IO 必须在后台线程做，
    // 在音频线程里 fopen 会卡住 audiodg，进而把 Audio 服务拖死）
    std::string paramsPath;
    long long lastWrite = -1;
    HANDLE watcher = nullptr;
    volatile bool shutdown = false;

    // 后台线程解析好的参数，等音频线程取用
    bool hasPending = false;
    int pendingKind = 0;          // 0=无 1=预设 2=显式值
    std::string pendingPreset;
    float pendingFx[5] = { 0, 0, 0, 0, 0 };
    float pendingVol = 0, pendingMaster = 0;
    float pendingEq[FX_NUM_EQ] = { 0 };
    bool pendingEqActive = false;
    bool pendingPower = true;
};

static long long FileMTime(const std::string& p)
{
    struct _stat st;
    if (_stat(p.c_str(), &st) != 0) return -1;
    return (long long)st.st_mtime;
}

static std::string DefaultParamsPath()
{
    const char* env = getenv("FX_DSP_PARAMS");
    if (env && *env) return std::string(env);
    // 默认跟程序数据目录一致（可用环境变量 FX_DSP_PARAMS 覆盖）
    return std::string("C:\\ProgramData\\AudioMon3tr\\fxdsp-params.txt");
}

// 解析 "key=value" 文本 → 填到 pending（后台线程调用，不碰 DSP）
static void ParseParamsToPending(FxPlugin* p)
{
    FILE* f = fopen(p->paramsPath.c_str(), "rb");
    if (!f) return;

    char line[512];
    bool wantPreset = false;
    std::string presetPath;
    float newFx[FX_NUM_FX];
    for (int i = 0; i < FX_NUM_FX; ++i) newFx[i] = p->fx[i];
    float newVol = p->volLevel, newMaster = p->masterGain;
    float newEq[FX_NUM_EQ];
    for (int i = 0; i < FX_NUM_EQ; ++i) newEq[i] = p->eq[i];
    bool newEqActive = false;
    bool newPower = p->powerOn;

    while (fgets(line, sizeof(line), f))
    {
        char* s = line;
        while (*s == ' ' || *s == '\t') ++s;
        if (*s == '#' || *s == ';' || *s == '\0' || *s == '\r' || *s == '\n') continue;
        char* eqs = strchr(s, '=');
        if (!eqs) continue;
        *eqs = 0;
        char* key = s;
        char* val = eqs + 1;
        char* e = key + strlen(key);
        while (e > key && (e[-1] == ' ' || e[-1] == '\t')) *--e = 0;
        char* ve = val + strlen(val);
        while (ve > val && (ve[-1] == '\r' || ve[-1] == '\n' || ve[-1] == ' ' || ve[-1] == '\t')) *--ve = 0;

        if (!strcmp(key, "preset")) { wantPreset = true; presetPath = val; }
        else if (!strcmp(key, "fidelity")) newFx[DfxDsp::Fidelity] = (float)atof(val);
        else if (!strcmp(key, "ambience")) newFx[DfxDsp::Ambience] = (float)atof(val);
        else if (!strcmp(key, "surround")) newFx[DfxDsp::Surround] = (float)atof(val);
        else if (!strcmp(key, "dynamic"))  newFx[DfxDsp::DynamicBoost] = (float)atof(val);
        else if (!strcmp(key, "bass"))     newFx[DfxDsp::Bass] = (float)atof(val);
        else if (!strcmp(key, "vollevel")) newVol = (float)atof(val);
        else if (!strcmp(key, "master"))   newMaster = (float)atof(val);
        else if (!strcmp(key, "power"))    newPower = atoi(val) != 0;
        else if (!strncmp(key, "eq", 2))
        {
            int idx = atoi(key + 2);
            if (idx >= 0 && idx < FX_NUM_EQ) { newEq[idx] = (float)atof(val); newEqActive = true; }
        }
    }
    fclose(f);

    EnterCriticalSection(&p->lock.cs);
    for (int i = 0; i < FX_NUM_FX; ++i) p->pendingFx[i] = newFx[i];
    for (int i = 0; i < FX_NUM_EQ; ++i) p->pendingEq[i] = newEq[i];
    p->pendingVol = newVol;
    p->pendingMaster = newMaster;
    p->pendingEqActive = newEqActive;
    p->pendingPower = newPower;
    p->pendingPreset = wantPreset ? presetPath : std::string();
    p->pendingKind = 2;
    p->hasPending = true;
    LeaveCriticalSection(&p->lock.cs);
}

// 后台监视线程：只做文件检查 + 解析，绝不碰 DSP
static DWORD WINAPI ParamWatcher(LPVOID lp)
{
    FxPlugin* p = (FxPlugin*)lp;
    while (!p->shutdown)
    {
        Sleep(400);
        if (p->shutdown) break;
        // 心跳落盘（音频线程只打标记，IO 在这里做）
        if (p->hkWriteRms)
        {
            p->hkWriteRms = false;
            FILE* lf = fopen("C:/Users/Public/fxdsp-vst.log", "a");
            if (lf)
            {
                double n = (double)(p->hkLogFrames * 2);
                double rmsIn = n > 0 ? sqrt(p->hkSumIn / n) : 0;
                double rmsOut = n > 0 ? sqrt(p->hkSumOut / n) : 0;
                fprintf(lf, "[fxdsp] blocks=%lld frames=%lld rmsIn=%.1f rmsOut=%.1f gain=%.2fdB fx=%.2f/%.2f/%.2f/%.2f/%.2f\n",
                        p->hkLogBlocks, p->hkLogFrames, rmsIn, rmsOut,
                        20 * log10((rmsOut + 1e-9) / (rmsIn + 1e-9)),
                        p->fx[0], p->fx[1], p->fx[2], p->fx[3], p->fx[4]);
                fclose(lf);
            }
            p->hkSumIn = p->hkSumOut = 0;
            p->hkLogFrames = 0;
        }

        long long mt = FileMTime(p->paramsPath);
        if (mt == p->lastWrite) continue;
        p->lastWrite = mt;
        ParseParamsToPending(p);
    }
    return 0;
}

// 在音频线程里把 pending 应用到 DSP（只做几次调用，毫秒级）
static void ApplyPending(FxPlugin* p)
{
    bool has = false;
    int kind = 0;
    std::string preset;
    float fxv[5], vol, master, eqv[FX_NUM_EQ];
    bool eqActive, power;

    EnterCriticalSection(&p->lock.cs);
    if (p->hasPending)
    {
        has = true; kind = p->pendingKind;
        preset = p->pendingPreset;
        for (int i = 0; i < 5; ++i) fxv[i] = p->pendingFx[i];
        for (int i = 0; i < FX_NUM_EQ; ++i) eqv[i] = p->pendingEq[i];
        vol = p->pendingVol; master = p->pendingMaster;
        eqActive = p->pendingEqActive; power = p->pendingPower;
        p->hasPending = false;
    }
    LeaveCriticalSection(&p->lock.cs);
    if (!has || !p->dsp) return;

    // 注意：这里刻意不调用 loadPreset —— 它内部要 fopen 读 .fac 文件，
    // 属于音频线程里的文件 IO，会把 audiodg 卡住。效果量改由下面的
    // setEffectValue 逐项设置（参数文件里已经写好了）。
    (void)preset;
    // Ambience(环境) 在 DSP 里实测会卡死（0.1 就挂），强制关掉保命
    fxv[DfxDsp::Ambience] = 0.0f;
    for (int i = 0; i < 5; ++i) { p->dsp->setEffectValue((DfxDsp::Effect)i, fxv[i]); p->fx[i] = fxv[i]; }
    p->dsp->setVolumeLeveling(vol); p->volLevel = vol;
    p->dsp->setMasterGain(master); p->masterGain = master;
    if (eqActive)
    {
        p->dsp->setNumBands(FX_NUM_EQ);
        for (int i = 0; i < FX_NUM_EQ; ++i)
        {
            p->dsp->setEqBandFrequency(i, (float)kEqFreqs[i]);
            p->dsp->setEqBandBoostCut(i, eqv[i]);
            p->eq[i] = eqv[i];
        }
        p->dsp->eqOn(true);
        p->eqActive = true;
    }
    p->dsp->powerOn(power);
    p->powerOn = power;
}

// ---------------- VST 回调 ----------------
static VstIntPtr VSTCALLBACK Dispatcher(AEffect* e, VstInt32 op, VstInt32 idx, VstIntPtr val, void* ptr, float opt)
{
    FxPlugin* p = (FxPlugin*)e->object;
    switch (op)
    {
    case effOpen: return 0;
    case effClose:
        if (p)
        {
            p->shutdown = true;
            if (p->watcher) { WaitForSingleObject(p->watcher, 1500); CloseHandle(p->watcher); p->watcher = nullptr; }
            // 关键：不能 delete p->dsp（析构函数会永久卡死，拖死 audiodg）
            p->dsp = nullptr;
            delete p;
        }
        return 0;
    case effSetSampleRate:
        // 关键：不能在这里对正在跑的 DSP 调 setSignalFormat —— 实测会永久卡死，
        // 进而拖死 audiodg / 音频服务。只记下采样率，交给音频线程重建。
        if (p)
        {
            int sr = (int)opt;
            if (sr >= 8000 && sr <= 384000 && sr != p->sampleRate)
            {
                p->sampleRate = sr;
                p->needRebuild = true;
            }
        }
        return 0;
    case effSetBlockSize:
        if (p) p->blockSize = (int)val > 0 ? (int)val : 512;
        return 0;
    case effMainsChanged:
        if (p && val) p->needRebuild = true;   // 恢复播放时按当前采样率重建
        return 0;
    case effGetEffectName: if (ptr) strncpy((char*)ptr, "HotkeysPro FxSound DSP", 63); return 1;
    case effGetVendorString: if (ptr) strncpy((char*)ptr, "HotkeysPro", 63); return 1;
    case effGetProductString: if (ptr) strncpy((char*)ptr, "FxSound DSP (AGPLv3)", 63); return 1;
    case effGetVendorVersion: return 1000;
    case effGetVstVersion: return 2400;
    case effGetPlugCategory: return 0;  // kPlugCategEffect
    case effGetParamName: if (ptr && idx >= 0 && idx < kNumParams) strncpy((char*)ptr, kParamNames[idx], 63); return 0;
    case effGetParamLabel: if (ptr) strncpy((char*)ptr, idx <= 4 ? "" : "dB", 63); return 0;
    case effGetParamDisplay:
        if (ptr && e->getParameter) { float v = e->getParameter(e, idx); sprintf((char*)ptr, idx <= 4 ? "%.0f%%%%" : "%.2f", v); }
        return 0;
    case effCanDo:
        if (ptr) { strncpy((char*)ptr, "supplyVstEvents", 63); }
        return 0;
    }
    return 0;
}

static void VSTCALLBACK SetParameter(AEffect* e, VstInt32 idx, float v)
{
    FxPlugin* p = (FxPlugin*)e->object;
    if (!p || !p->dsp) return;
    FxGuard g(&p->lock);
    if (idx >= 0 && idx < FX_NUM_FX) { p->fx[idx] = v; p->dsp->setEffectValue((DfxDsp::Effect)idx, v); }
    else if (idx == 5) { p->volLevel = v * 24.0f; p->dsp->setVolumeLeveling(p->volLevel); }
    else if (idx == 6) { p->masterGain = v * 24.0f; p->dsp->setMasterGain(p->masterGain); }
    else if (idx >= 7 && idx < 7 + FX_NUM_EQ) { p->eq[idx - 7] = v * 12.0f; p->dsp->setEqBandBoostCut(idx - 7, p->eq[idx - 7]); }
    else if (idx == 7 + FX_NUM_EQ) { p->powerOn = v > 0.5f; p->dsp->powerOn(p->powerOn); }
}

static float VSTCALLBACK GetParameter(AEffect* e, VstInt32 idx)
{
    FxPlugin* p = (FxPlugin*)e->object;
    if (!p) return 0.0f;
    if (idx >= 0 && idx < FX_NUM_FX) return p->fx[idx];
    if (idx == 5) return p->volLevel / 24.0f;
    if (idx == 6) return p->masterGain / 24.0f;
    if (idx >= 7 && idx < 7 + FX_NUM_EQ) return p->eq[idx - 7] / 12.0f;
    if (idx == 7 + FX_NUM_EQ) return p->powerOn ? 1.0f : 0.0f;
    return 0.0f;
}

// 关键：DSP 的 processAudio 只吃 >=480 帧的块（实测 256 帧就卡死、永不返回），
// 而音频引擎随时可能给 64/128 的小块。所以这里把输入攒够 FXDSP_CHUNK 帧再处理，
// 输出走 FIFO。代价是约 10ms 延迟，换来绝不卡死 audiodg。
#define FXDSP_CHUNK 512

// ---------------------------------------------------------------
// DSP 单例：整个 audiodg 进程只保留一个 DfxDsp 实例，且【永不析构】。
// 原因：DfxDsp 的析构函数实测会永久卡死（delete 后不再返回），
// 而 EAPO 每结束一路音频流就会销毁插件 —— 那会把 audiodg 拖死，
// 进而被服务看门狗杀掉，表现为"所有音频设备消失"。
// 采样率变化时新建一个实例、旧的不删（泄漏很小，且换采样率不频繁）。
// ---------------------------------------------------------------
static DfxDsp* g_dsp = nullptr;
static int g_dspRate = 0;
static CRITICAL_SECTION g_dspLock;
static bool g_dspLockInit = false;

static DfxDsp* AcquireDsp(int sampleRate)
{
    if (!g_dspLockInit) { InitializeCriticalSection(&g_dspLock); g_dspLockInit = true; }
    EnterCriticalSection(&g_dspLock);
    if (!g_dsp || g_dspRate != sampleRate)
    {
        // 注意：旧实例故意不 delete（析构会卡死）
        // 采样率太低会把 10 kHz 以上直接切掉（实测 13 kHz −30 dB → 引擎按 ~22 kHz 在跑）。
        // 这里夹到 44100 起步，并把真实值写进日志。
        int rate = sampleRate;
        if (rate < 44100) rate = 48000;
        if (rate > 192000) rate = 192000;
        {
            FILE* lf = fopen("C:/Users/Public/fxdsp-vst.log", "a");
            if (lf) { fprintf(lf, "[fxdsp] init sampleRate host=%d used=%d\n", sampleRate, rate); fclose(lf); }
        }
        DfxDsp* nd = new DfxDsp();
        nd->setSignalFormat(16, 2, rate, 16);
        nd->setBalance(0.0f);
        nd->setNormalization(0.0f);
        nd->powerOn(true);
        g_dsp = nd;
        g_dspRate = sampleRate;
    }
    LeaveCriticalSection(&g_dspLock);
    return g_dsp;
}

static void RebuildDsp(FxPlugin* p)
{
    if (!p) return;
    p->dsp = AcquireDsp(p->sampleRate);   // 复用/新建，不析构旧实例
    p->inQ.clear(); p->outQ.clear();
    p->hasPending = true;
    p->pendingKind = 2;
}

static void ProcessReplacing(AEffect* e, float** in, float** out, VstInt32 frames)
{
    FxPlugin* p = (FxPlugin*)e->object;
    if (!p || !p->dsp) { for (int c = 0; c < 2; ++c) if (in && in[c] && out && out[c]) memcpy(out[c], in[c], frames * sizeof(float)); return; }
    if (frames <= 0) return;
    if (frames > FX_MAX_BLOCK) frames = FX_MAX_BLOCK;

    if (p->needRebuild) { p->needRebuild = false; RebuildDsp(p); }

    ApplyPending(p);   // 只做内存里的一次交换，不做文件 IO

    FxGuard g(&p->lock);

    // 1) 输入攒进队列（统一成 2 声道交错 short）
    for (int i = 0; i < frames; ++i)
    {
        float l = (in && in[0]) ? in[0][i] : 0.0f;
        float r = (in && in[1]) ? in[1][i] : l;
        if (l > 1.0f) l = 1.0f; if (l < -1.0f) l = -1.0f;
        if (r > 1.0f) r = 1.0f; if (r < -1.0f) r = -1.0f;
        p->inQ.push_back((short)(l * 32767.0f));
        p->inQ.push_back((short)(r * 32767.0f));
    }

    // 2) 够一块就处理，固定 512 帧
    if ((int)p->chunkIn.size() < FXDSP_CHUNK * 2) { p->chunkIn.resize(FXDSP_CHUNK * 2); p->chunkOut.resize(FXDSP_CHUNK * 2); }
    while ((int)p->inQ.size() >= FXDSP_CHUNK * 2)
    {
        memcpy(&p->chunkIn[0], &p->inQ[0], FXDSP_CHUNK * 2 * sizeof(short));
        p->dsp->processAudio(&p->chunkIn[0], &p->chunkOut[0], FXDSP_CHUNK, 0);
        p->outQ.insert(p->outQ.end(), p->chunkOut.begin(), p->chunkOut.end());
        p->inQ.erase(p->inQ.begin(), p->inQ.begin() + FXDSP_CHUNK * 2);

        // 统计（用于心跳日志）
        p->hkLogBlocks++;
        p->hkLogFrames += FXDSP_CHUNK;
        for (int k = 0; k < FXDSP_CHUNK * 2; ++k) {
            double a = p->chunkIn[k], b = p->chunkOut[k];
            p->hkSumIn += a * a; p->hkSumOut += b * b;
        }
    }

    // 3) 输出（不够就用静音顶上，只发生在刚开始那一瞬间）
    bool enough = ((int)p->outQ.size() >= frames * 2);
    for (int i = 0; i < frames; ++i)
    {
        float l = 0.0f, r = 0.0f;
        if (enough)
        {
            l = p->outQ[i * 2 + 0] / 32768.0f;
            r = p->outQ[i * 2 + 1] / 32768.0f;
            if (l > 1.0f) l = 1.0f; if (l < -1.0f) l = -1.0f;
            if (r > 1.0f) r = 1.0f; if (r < -1.0f) r = -1.0f;
        }
        if (out && out[0]) out[0][i] = l;
        if (out && out[1]) out[1][i] = r;
    }
    if (enough) p->outQ.erase(p->outQ.begin(), p->outQ.begin() + frames * 2);

    // 4) 队列自保（异常时不要无限增长）
    if ((int)p->inQ.size() > FXDSP_CHUNK * 2 * 16) p->inQ.clear();
    if ((int)p->outQ.size() > FXDSP_CHUNK * 2 * 16) p->outQ.clear();

    // 5) 心跳：音频线程只更新内存计数 + 打标记，文件写入交给后台监视线程
    //    （音频线程里 fopen 会卡住 audiodg —— 之前音频服务被杀的直接原因之一）
    if ((++p->hkLogTicks % 400) == 0)
    {
        p->hkWriteRms = true;
        p->hkLogTicks = 1;
    }

    // 多声道直通
    if (e->numOutputs > 2)
        for (int c = 2; c < e->numOutputs; ++c)
            if (in && out && in[c] && out[c]) memcpy(out[c], in[c], frames * sizeof(float));
}

static VstIntPtr VSTCALLBACK HostCallback(AEffect* e, VstInt32 op, VstInt32 idx, VstIntPtr val, void* ptr, float opt)
{
    switch (op)
    {
    case audioMasterVersion: return 2400;
    case audioMasterIdle: return 0;
    case audioMasterCanDo: return 0;
    case audioMasterGetSampleRate: return 48000;
    case audioMasterGetBlockSize: return 4096;
    case audioMasterGetCurrentProcessLevel: return 2;
    }
    return 0;
}

extern "C" __declspec(dllexport) AEffect* VSTPluginMain(audioMasterCallback master)
{
    FxPlugin* p = new FxPlugin();
    p->master = master;
    p->paramsPath = DefaultParamsPath();
    p->dsp = AcquireDsp(p->sampleRate);   // 进程内单例，不新造也不析构

    AEffect* e = &p->eff;
    memset(e, 0, sizeof(AEffect));
    e->magic = kEffectMagic;
    e->dispatcher = Dispatcher;
    e->process = ProcessReplacing;          // 兼容老宿主
    e->setParameter = SetParameter;
    e->getParameter = GetParameter;
    e->numPrograms = 1;
    e->numParams = kNumParams;
    e->numInputs = 2;
    e->numOutputs = 2;
    e->flags = effFlagsCanReplacing;
    e->object = p;
    e->uniqueID = 'FXD1';
    e->version = 1000;
    e->processReplacing = ProcessReplacing;
    e->processDoubleReplacing = nullptr;

    // 后台线程负责读参数文件；音频线程只做 ApplyPending
    ParseParamsToPending(p);
    ApplyPending(p);
    p->watcher = CreateThread(nullptr, 0, ParamWatcher, p, 0, nullptr);
    return e;
}

/* 说明：VST2 老宿主也会找 "main" 这个导出，但 C++ 里 main 是保留名，
   这里改用链接器的别名方式导出（见构建脚本的 --defsym），源码里不定义。 */

// ---------------- 测试用导出（供离线宿主验证小块不卡死） ----------------

extern "C" __declspec(dllexport) int fxdsp_test_run(int blocks_per_sec, int seconds)
{
    AEffect* e = VSTPluginMain(nullptr);
    if (!e) return -1;

    e->dispatcher(e, 0 /*effOpen*/, 0, 0, nullptr, 0.0f);
    e->dispatcher(e, 10 /*effSetSampleRate*/, 0, 0, nullptr, 48000.0f);
    e->dispatcher(e, 11 /*effSetBlockSize*/, 0, blocks_per_sec, nullptr, 0.0f);
    e->dispatcher(e, 12 /*effMainsChanged*/, 0, 1, nullptr, 0.0f);

    std::vector<float> l(blocks_per_sec), r(blocks_per_sec), ol(blocks_per_sec), orr(blocks_per_sec);
    for (int i = 0; i < blocks_per_sec; ++i) { float v = (float)(0.2 * sin(2*3.14159265358979*440.0*i/48000.0)); l[i]=v; r[i]=v; }
    float* ins[2] = { l.data(), r.data() };
    float* outs[2] = { ol.data(), orr.data() };
    long long total = (long long)48000 * seconds;
    long long calls = 0;
    for (long long off = 0; off < total; off += blocks_per_sec)
    {
        e->processReplacing(e, ins, outs, blocks_per_sec);
        if (++calls == 1) TLOG("6 第一次 process 返回");
        if (calls == 50) TLOG("7 第 50 次返回");
    }

    float peak = 0;
    for (int i = 0; i < blocks_per_sec; ++i) { float a = fabsf(ol[i]); if (a > peak) peak = a; }
    e->dispatcher(e, 12 /*mainsChanged off*/, 0, 0, nullptr, 0.0f);
    e->dispatcher(e, 1 /*effClose*/, 0, 0, nullptr, 0.0f);   // 模拟 EAPO 结束一路流
    int ok = (peak > 0.0001f) ? 1 : 0;
    return ok * 100000 + (int)(peak * 10000);
}
