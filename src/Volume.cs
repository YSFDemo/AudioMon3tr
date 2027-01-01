using System;

namespace AudioMon3tr
{
    /// <summary>
    /// 系统主音量的薄封装，真正的 COM 实现在 AudioEndpoints 里。
    /// （以前这里自己又声明了一份 MMDeviceEnumeratorComObject，和 AudioEndpoints 里那份
    ///   同一个 CLSID 但类型不同，运行时会报 "Unable to cast object of type ..."，
    ///   所以统一收拢到 AudioEndpoints，避免类型冲突。）
    /// </summary>
    public static class Volume
    {
        public static int Get() { return AudioEndpoints.GetMasterVolume(); }

        public static bool Set(int percent) { return AudioEndpoints.SetMasterVolume(percent); }

        public static bool Step(int delta)
        {
            int cur = AudioEndpoints.GetMasterVolume();
            if (cur < 0) return false;
            return AudioEndpoints.SetMasterVolume(cur + delta);
        }

        public static bool IsMuted() { return AudioEndpoints.IsMasterMuted(); }
    }
}
