using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3tr
{
    public partial class MainForm
    {
        private Timer _eapoCheckTimer;

        /// <summary>
        /// 启动后自检：Equalizer APO 有没有挂到当前输出设备。
        /// 不弹窗打扰，只写日志；发现问题才提示一次（托盘菜单里有"修复"）。
        /// 每 10 分钟再看一眼（换 USB 口/插拔设备后会变）。
        /// </summary>
        private void StartEapoCheck()
        {
            _eapoCheckTimer = new Timer { Interval = 10 * 60 * 1000 };
            _eapoCheckTimer.Tick += (s, e) => CheckEapoQuietly();
            _eapoCheckTimer.Start();

            Task.Run(() =>
            {
                try
                {
                    System.Threading.Thread.Sleep(4000);   // 等设备枚举稳定
                    string msg = EapoCheck.Run();
                    if (msg == null) { Log.Write("EAPO 自检: 正常（已挂到当前输出设备）"); return; }
                    Log.Write("EAPO 自检: " + msg);
                    Ui(() => Report(msg, true, 9000));
                }
                catch (Exception ex) { Log.Write("EAPO 自检失败: " + ex.Message); }
            });
        }

        private void CheckEapoQuietly()
        {
            Task.Run(() =>
            {
                try
                {
                    string msg = EapoCheck.Run();
                    if (msg != null) Log.Write("EAPO 自检(周期): " + msg);
                }
                catch { }
            });
        }
    }
}
