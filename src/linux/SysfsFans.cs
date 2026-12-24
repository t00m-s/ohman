// SPDX-License-Identifier: GPL-3.0-or-later
// Ohman, Linux only: the hardware object for a machine without the ohman-wmi kernel module, on which the
// kernel's own hp-wmi driver can still drive the fans. This is the module-free route: nothing but the
// fans exists on it, because every other control Ohman has - modes, power, graphics, lighting, the BIOS
// sensors, the firmware's own fan table - is a mailbox command, and only the kernel can reach the mailbox
// method (there is no user-space WMI on Linux; that is the whole reason the module exists).
//
// The engine keeps its level language (RPM/100) everywhere on this route as on the mailbox one, and it is
// the engine that draws the line from a level to the pwm1 duty it writes (Engine.WriteLevelsHpWmi): one
// duty drives both fans, and a duty is not a promise of a speed. What the fans then actually do is read
// back from fan1_input and fan2_input as real RPM, so the readouts, the guard's stall check and Max's
// verdict all stay on numbers that are true. hp-wmi's own three states are the rest of the mapping:
// pwm1_enable 0 is its max (Max and the guard), 2 is the firmware's own curve (the hand-back Ohman's
// "fan control by BIOS" byte asks for), and 1 is manual, which the driver re-sends to the firmware about
// every 90 s all by itself - on this route that re-sending is wanted, and it is the keep-alive the
// mailbox's 0x10 query is on the other one.
//
// Which kernels: only those whose hp-wmi caches a fan mode of its own, the rewrite that landed for 7.0 -
// HpWmi.CachesFanMode, the pwm1 file. Before it, pwm1_enable is the firmware's live max-fan flag and may
// never be written (HpWmi.cs explains why), so on such a kernel this class is never constructed.
//
// Writes are root's, like everything that reaches hardware: as root they go straight to the files, as
// anybody else they go to ohman-helper's OpStockFan, whose allow-list is exactly these two files under
// hp-wmi's own hwmon directory. Reads are what any user may do with sysfs.
using System;
using System.IO;

namespace Ohman {

    public sealed class SysfsFansHardware : IHardware {
        readonly string hwmon;
        readonly int fans;
        readonly bool secondDuty;                     // the machine has a pwm2: fan2 has a duty of its own
        /// <summary>What this route last wrote to pwm1_enable, or 255 before it has written anything. The
        /// stock driver sends a max-fan-off and a zero level when told "2" (HpWmi.TakeOverFrom's note), so
        /// a "2" that repeats what is already set is not sent again: the heartbeat asks for the firmware's
        /// curve about once a minute while the display is off or on battery, and each of those must not
        /// cancel a level Ohman has just written.</summary>
        byte enable = 255;
        string writeError;

        SysfsFansHardware(string hwmon) {
            this.hwmon = hwmon;
            int n = 0;
            try { n = Directory.GetFiles(hwmon, "fan*_input").Length; } catch { }
            fans = n;
            // hp-wmi pairs pwm1 with fan1 and, where there is one, pwm2 with fan2. A machine with only pwm1
            // (a single fan, or a driver that will not name the second) gets the first duty and none for
            // the second; writing pwm1 alone on such a machine leaves the firmware to follow along.
            secondDuty = File.Exists(Path.Combine(hwmon, "pwm2"));
        }

        /// <summary>The hardware for a machine whose mailbox may not be there: bios unchanged while the
        /// module is (the mailbox is the richer route, and hp-wmi stays automatic beside it, as its own
        /// comment explains); this object when the module is not and the stock driver can drive the fans;
        /// bios again when neither is true, because then nothing works and the support report says why.
        ///
        /// Whether the module is there is asked of whoever can see it: the helper when there is one (its
        /// status says module=absent; a helper that cannot be asked leaves the device to speak), or the
        /// device itself when this process is root. The stock driver's files are read from the file system
        /// directly: they are this route's whole existence, and they say what the helper's status does not.
        /// </summary>
        public static IHardware Wrap(IHardware bios) {
            if (bios == null || bios.IsDemo || bios.FansOnly) return bios;
            if (KernelModule.Usable) return bios;                    // the mailbox is right there
            bool module;
            if (Native.IsRoot) module = KernelModule.Present;
            else {
                try {
                    var st = HelperClient.Status();
                    string m;
                    module = st.TryGetValue("module", out m) && !string.Equals(m, "absent", StringComparison.Ordinal);
                } catch { module = KernelModule.Present; }
            }
            if (module) return bios;                                  // loaded but not openable as this user: the helper carries it
            if (!HpWmi.FanControl()) return bios;                     // no module and no stock fan control: nothing this route can do
            string hwmon = HpWmi.Hwmon();
            if (hwmon == null) return bios;
            Log.Write("fans-only route: the ohman-wmi module is not there; the fans go through hp-wmi's own interface (" + hwmon + ")");
            return new SysfsFansHardware(hwmon);
        }

        public bool IsDemo { get { return false; } }
        public bool FansOnly { get { return true; } }

        /// <summary>The fans that are there. No keep-alive lives in this call on this route: the stock
        /// driver re-sends its own manual state, which is what makes manual mode persist here.</summary>
        public int GetFanCount() { return fans; }
        public int GetFanCountPassive() { return fans; }
        public int GetFanTableMax() { return -1; }                    // the firmware's own table is a mailbox query

        public int[] GetFanLevels() { return HpWmi.ReadFanLevels(hwmon); }

        public int GetTemperature() { return -1; }                    // 0x23 is a mailbox query; there is no chassis sensor here

        public bool GetMaxFan() { return HpWmi.ReadStockFan(hwmon, HelperProtocol.StockFanEnable) == 0; }

        // Everything below either throws the way a mailbox that cannot be reached throws - which the
        // engine reads as "not on this machine", and which is what keeps the modes, the power rows, the
        // graphics switch and the lighting off the window - or does nothing, for the writes whose rows
        // the fans-only profile does not show in the first place.
        public SystemInfo GetSystemInfo() { throw new IOException("the firmware mailbox is unreachable: the ohman-wmi kernel module is not loaded"); }
        public GpuPowerState GetGpuPower() { throw new IOException("the firmware mailbox is unreachable: the ohman-wmi kernel module is not loaded"); }
        public int GetGpuMode() { throw new IOException("the firmware mailbox is unreachable: the ohman-wmi kernel module is not loaded"); }

        public void SetMode(byte mode, bool fanControlByBios) {
            // A mode byte is a mailbox command and there is no mailbox. The one thing this call carries
            // on this route is "fan control by BIOS": the engine sends it on the way out, on battery, and
            // with the display off, and here it means the stock driver's own automatic mode.
            if (fanControlByBios) WriteEnable(2);
        }
        public void SetMaxFan(bool on) { WriteEnable(on ? (byte)0 : (byte)2); }
        public void SetFanLevels(int duty1, int duty2) {
            // The engine has already drawn the line from its levels to duties (WriteLevelsHpWmi). Each
            // fan has a duty of its own where the driver names a second one; a machine without pwm2
            // gets the first, and its second fan follows the firmware as before. Level 0 is a real
            // setting on this interface (a fan may be asked to stop), so it goes through as it comes.
            int d1 = Math.Max(0, Math.Min(255, duty1)), d2 = Math.Max(0, Math.Min(255, duty2));
            WriteEnable(1);
            Write(HelperProtocol.StockFanDuty, (byte)d1);
            if (secondDuty) Write(HelperProtocol.StockFanSecondDuty, (byte)d2);
        }
        public void SetConcurrentTdp(int watts) { }
        public void SetCpuPowerLimits(int pl1, int pl2) { }
        public void SetGpuPower(bool customTgp, bool ppab, int peakTemp) { }
        public void SetGpuMode(int mode) { }

        void WriteEnable(byte value) {
            if (value == enable) return;
            Write(HelperProtocol.StockFanEnable, value);
            enable = value;                                           // kept only when the write was taken
        }

        /// <summary>One of the two files, as root straight to it, otherwise through ohman-helper. The
        /// sentence the helper or the file system gives is kept for the diagnostics: the engine's Try
        /// turns the throw into a toast and a log line with it.</summary>
        void Write(byte which, byte value) {
            if (Native.IsRoot) {
                try { HpWmi.WriteStockFan(hwmon, which, value); return; }
                catch (Exception ex) { writeError = ex.Message; throw Wrap(ex); }
            }
            string why;
            int e = HelperClient.StockFan(which, value, out why);
            if (e != 0) { writeError = why; throw Wrap(new IOException(why)); }
        }
        static Exception Wrap(Exception ex) { return ex is IOException ? ex : new IOException(ex.Message); }

        /// <summary>The last thing a write failed with, for the support report.</summary>
        public string WriteError { get { return writeError ?? ""; } }
    }
}
