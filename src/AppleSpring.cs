using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// Apple Fluid Interfaces (WWDC 2018) 弹簧物理引擎。
    ///
    /// 核心原则：
    ///   · 使用 Apple 设计师参数 (dampingRatio, response)，而非生硬的固定时长；
    ///   · 默认临界阻尼 damping=1.0（无过冲、顺滑落位），动量交互可用 damping≈0.8；
    ///   · 随时可打断：re-target 时保留当前实时位置与速度（无"撞墙"断层）；
    ///   · 零空闲开销：所有弹簧静止后自动停表，绝不拖累 UI 看门狗；
    ///   · 自动尊重系统减弱动态效果（Reduced Motion）。
    /// </summary>
    public sealed class AppleSpring
    {
        public float Value { get; private set; }
        public float Target { get; private set; }
        public float Velocity { get; private set; }

        /// <summary>阻尼比：1.0 = 临界阻尼无弹跳；0.8 = 轻微回弹。</summary>
        public float DampingRatio { get; set; }

        /// <summary>响应时间（秒）：值越小越干脆，常规 UI 为 0.26–0.40s。</summary>
        public float Response { get; set; }

        public bool IsSettled { get; private set; } = true;

        public Action<float> OnUpdate;
        public Action OnSettled;

        private const float PosEpsilon = 0.002f;
        private const float VelEpsilon = 0.005f;

        public AppleSpring(float initial = 0f, float dampingRatio = 1.0f, float response = 0.30f)
        {
            Value = initial;
            Target = initial;
            Velocity = 0f;
            DampingRatio = Math.Max(0.1f, dampingRatio);
            Response = Math.Max(0.05f, response);
            IsSettled = true;
        }

        /// <summary>系统是否开启减弱动画（Reduced Motion）。</summary>
        public static bool ReducedMotion
        {
            get
            {
                try { return !SystemInformation.UIEffectsEnabled; }
                catch { return false; }
            }
        }

        /// <summary>直接设定静止值（无动画）。</summary>
        public void Snap(float value)
        {
            Value = value;
            Target = value;
            Velocity = 0f;
            IsSettled = true;
            AppleSpringClock.Unregister(this);
            var cb = OnUpdate;
            if (cb != null) cb(Value);
        }

        /// <summary>
        /// 设定新目标：从当前实时呈现值平滑过渡并延续当前速度（可随时打断）。
        /// </summary>
        public void AnimateTo(float target, float? initialVelocity = null)
        {
            Target = target;
            if (initialVelocity.HasValue) Velocity = initialVelocity.Value;

            if (ReducedMotion || (Math.Abs(Target - Value) < PosEpsilon && Math.Abs(Velocity) < VelEpsilon))
            {
                Value = Target;
                Velocity = 0f;
                IsSettled = true;
                AppleSpringClock.Unregister(this);
                var cb = OnUpdate;
                if (cb != null) cb(Value);
                var done = OnSettled;
                if (done != null) done();
                return;
            }

            IsSettled = false;
            AppleSpringClock.Register(this);
        }

        /// <summary>Apple 指数衰减动量预测（WWDC 2018）。</summary>
        public static float Project(float initialVelocity, float decelerationRate = 0.998f)
        {
            return (initialVelocity / 1000f) * decelerationRate / (1f - decelerationRate);
        }

        /// <summary>Apple 橡皮筋边界阻力函数。</summary>
        public static float Rubberband(float overshoot, float dimension, float constant = 0.55f)
        {
            if (dimension <= 0f) return 0f;
            return (overshoot * dimension * constant) / (dimension + constant * Math.Abs(overshoot));
        }

        internal bool Step(float dt)
        {
            if (IsSettled) return false;

            // 钳制单帧步长，防止切后台/休眠后物理发散
            if (dt > 0.05f) dt = 0.05f;
            if (dt <= 0f) return true;

            float omega = (float)(2.0 * Math.PI / Math.Max(0.05f, Response));
            float stiffness = omega * omega;
            float damping = 2f * DampingRatio * omega;

            // 半隐式欧拉分 2 个子步，保证大刚度下数值绝对稳定
            int sub = 2;
            float h = dt / sub;
            for (int i = 0; i < sub; i++)
            {
                float disp = Value - Target;
                float accel = -stiffness * disp - damping * Velocity;
                Velocity += accel * h;
                Value += Velocity * h;
            }

            bool settled = Math.Abs(Target - Value) < PosEpsilon && Math.Abs(Velocity) < VelEpsilon;
            if (settled)
            {
                Value = Target;
                Velocity = 0f;
                IsSettled = true;
            }

            var cb = OnUpdate;
            if (cb != null) cb(Value);

            if (IsSettled)
            {
                var done = OnSettled;
                if (done != null) done();
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 全局共享的 60Hz 弹簧驱动时钟（仅在有活跃弹簧时运行，空闲 0 CPU）。
    /// </summary>
    internal static class AppleSpringClock
    {
        private static readonly List<AppleSpring> _active = new List<AppleSpring>();
        private static readonly Timer _timer = new Timer { Interval = 16 };
        private static readonly Stopwatch _sw = new Stopwatch();
        private static long _lastTicks;
        private static bool _wired;

        private static void EnsureWired()
        {
            if (_wired) return;
            _wired = true;
            _timer.Tick += OnTick;
        }

        internal static void Register(AppleSpring s)
        {
            if (s == null) return;
            EnsureWired();
            if (!_active.Contains(s)) _active.Add(s);
            if (!_timer.Enabled)
            {
                _sw.Restart();
                _lastTicks = 0;
                _timer.Start();
            }
        }

        internal static void Unregister(AppleSpring s)
        {
            if (s == null) return;
            _active.Remove(s);
            if (_active.Count == 0 && _timer.Enabled)
                _timer.Stop();
        }

        private static void OnTick(object sender, EventArgs e)
        {
            if (_active.Count == 0)
            {
                _timer.Stop();
                return;
            }

            long now = _sw.ElapsedTicks;
            float dt = _lastTicks == 0 ? 0.016f : (float)(now - _lastTicks) / Stopwatch.Frequency;
            _lastTicks = now;

            // 倒序遍历允许回调中安全移除/新增
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (i >= _active.Count) continue;
                var sp = _active[i];
                try
                {
                    if (!sp.Step(dt))
                        _active.Remove(sp);
                }
                catch
                {
                    _active.Remove(sp);
                }
            }

            if (_active.Count == 0)
                _timer.Stop();
        }
    }
}
