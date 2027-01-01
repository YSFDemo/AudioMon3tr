// 最小 VST2.4 ABI 定义（只为把 FxSound DSP 包成插件用，不依赖官方 SDK）
#pragma once
#include <cstdint>

#ifndef VSTCALLBACK
#define VSTCALLBACK __cdecl
#endif

typedef intptr_t VstIntPtr;
typedef int32_t VstInt32;

struct AEffect;

typedef VstIntPtr (*audioMasterCallback)(AEffect* effect, VstInt32 opcode, VstInt32 index,
                                         VstIntPtr value, void* ptr, float opt);
typedef VstIntPtr (*AEffectDispatcherProc)(AEffect*, VstInt32 opcode, VstInt32 index,
                                           VstIntPtr value, void* ptr, float opt);
typedef void (*AEffectProcessProc)(AEffect*, float** inputs, float** outputs, VstInt32 sampleFrames);
typedef void (*AEffectProcessDoubleProc)(AEffect*, double** inputs, double** outputs, VstInt32 sampleFrames);
typedef void (*AEffectSetParameterProc)(AEffect*, VstInt32 index, float parameter);
typedef float (*AEffectGetParameterProc)(AEffect*, VstInt32 index);

struct AEffect
{
    VstInt32 magic;                              // kEffectMagic
    AEffectDispatcherProc dispatcher;
    AEffectProcessProc process;
    AEffectSetParameterProc setParameter;
    AEffectGetParameterProc getParameter;
    VstInt32 numPrograms;
    VstInt32 numParams;
    VstInt32 numInputs;
    VstInt32 numOutputs;
    VstInt32 flags;
    VstIntPtr ptr1;                              // 内部/宿主用
    VstIntPtr ptr2;
    VstInt32 initialDelay;
    VstInt32 realQualities;
    VstInt32 offQualities;
    float ioRatio;
    void* object;
    void* user;
    VstInt32 uniqueID;
    VstInt32 version;
    AEffectProcessProc processReplacing;
    AEffectProcessDoubleProc processDoubleReplacing;
    char future[56];
};

static const VstInt32 kEffectMagic = 0x56737450;   // 'VstP'

// 插件 → 宿主
enum {
    effOpen = 0, effClose, effSetProgram, effGetProgram, effSetProgramName, effGetProgramName,
    effGetParamLabel, effGetParamDisplay, effGetParamName, effGetVu, effSetSampleRate,
    effSetBlockSize, effMainsChanged, effEditGetRect, effEditOpen, effEditClose, effEditIdle,
    effEditTop = 42, effGetChunk = 23, effSetChunk = 24,
    effGetEffectName = 45, effGetVendorString = 47, effGetProductString = 48,
    effGetVendorVersion = 49, effCanDo = 51, effGetPlugCategory = 35, effGetVstVersion = 58,
    effGetInputLatency = 52, effGetOutputLatency = 53
};

// 宿主 → 插件
enum {
    audioMasterAutomate = 0, audioMasterVersion = 1, audioMasterGetTime = 7,
    audioMasterIdle = 10, audioMasterGetSampleRate = 14, audioMasterGetBlockSize = 15,
    audioMasterGetVendorString = 32, audioMasterGetProductString = 33,
    audioMasterGetVendorVersion = 34, audioMasterCanDo = 37, audioMasterGetCurrentProcessLevel = 23
};

enum { effFlagsCanReplacing = 1, effFlagsProgramChunks = 32, effFlagsIsSynth = 256 };
