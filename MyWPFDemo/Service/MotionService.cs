using cszmcaux;
using MyWPFDemo.Models;

namespace MyWPFDemo.Service
{
    public static class MotionService
    {
        public const int AxisX = 0;
        public const int AxisY = 1;
        public const int AxisZ = 2;
        public const int AxisConveyor = 3;

        public static IReadOnlyList<(int Axis, string Name)> Axes { get; } = Array.AsReadOnly(new[]
        {
            (AxisX, "X"), (AxisY, "Y"), (AxisZ, "Z"), (AxisConveyor, "传送带")
        });

        // 控制器句柄：打开连接后由库函数填入，之后所有指令都靠它找到那台控制器
        private static IntPtr _handle = IntPtr.Zero;

        // Unity 仿真的发帧线程和界面轮询会同时访问同一个句柄，厂家 dll 没保证线程安全，所以所有调用排队
        private static readonly object _gate = new();

        public static bool IsConnected => _handle != IntPtr.Zero;

        // 返回 0 表示成功，其余是库的错误码
        public static int Connect(string ip)
        {
            if (IsConnected) return 0;

            int error;
            lock (_gate)
            {
                error = zmcaux.ZAux_OpenEth(ip, out _handle);
            }

            if (error != 0 || _handle == IntPtr.Zero)
            {
                _handle = IntPtr.Zero;
            }
            return error;
        }

        public static int Disconnect()
        {
            if (_handle == IntPtr.Zero) return 0;

            int error;
            lock (_gate)
            {
                error = zmcaux.ZAux_Close(_handle);
            }

            _handle = IntPtr.Zero;
            return error;
        }

        public static int GetAxisPos(int axis, out float pos)
        {
            pos = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetDpos(_handle, axis, ref pos);
        }

        // 反馈位置（编码器读数），指令位置是 GetAxisPos 里的 DPOS
        public static int GetMpos(int axis, out float pos)
        {
            pos = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetMpos(_handle, axis, ref pos);
        }

        // 脉冲当量 UNITS：每单位对应的脉冲数，界面按轴显示单位换算口径
        public static int GetUnits(int axis, out float units)
        {
            units = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetUnits(_handle, axis, ref units);
        }

        // 三轴反馈位置和传送带反馈速度一次读齐，任一项读失败就返回 false，由调用方决定这一帧发不发
        public static bool TryReadAxes(out float x, out float y, out float z, out float beltSpeed)
        {
            x = 0;
            y = 0;
            z = 0;
            beltSpeed = 0;
            return GetMpos(AxisX, out x) == 0
                && GetMpos(AxisY, out y) == 0
                && GetMpos(AxisZ, out z) == 0
                && GetMspeed(AxisConveyor, out beltSpeed) == 0;
        }

        // 命令速度 VP_SPEED：主轴返回插补合成速度，非主轴返回分速度，默认没有负值
        public static int GetVpSpeed(int axis, out float speed)
        {
            speed = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetVpSpeed(_handle, axis, ref speed);
        }

        // 反馈速度 MSPEED：编码器测出来的实际速度
        public static int GetMspeed(int axis, out float speed)
        {
            speed = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetMspeed(_handle, axis, ref speed);
        }

        // 当前运动指令类型 MTYPE
        public static int GetMtype(int axis, out int moveType)
        {
            moveType = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetMtype(_handle, axis, ref moveType);
        }

        public static int SetSpeed(int axis, float speed)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetSpeed(_handle, axis, speed);
        }

        public static int GetSpeed(int axis, out float speed)
        {
            speed = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetSpeed(_handle, axis, ref speed);
        }

        public static int SetAccel(int axis, float accel)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetAccel(_handle, axis, accel);
        }

        public static int GetAccel(int axis, out float accel)
        {
            accel = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetAccel(_handle, axis, ref accel);
        }

        public static int SetDecel(int axis, float decel)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetDecel(_handle, axis, decel);
        }

        public static int GetDecel(int axis, out float decel)
        {
            decel = 0;
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_GetDecel(_handle, axis, ref decel);
        }

        // 单轴相对移动，距离为负就是反向
        public static int MoveRel(int axis, float distance)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_Single_Move(_handle, axis, distance);
        }

        // 往运动缓冲里插一段延时（毫秒）；前面的运动结束时速度会自动降为 0
        public static int MoveDelay(int axis, int ms)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_MoveDelay(_handle, axis, ms);
        }

        // 急停：mode 2 取消当前运动和缓冲运动，减速度取 FASTDEC 与 DECEL 中较大者
        public static int RapidStop(int mode = 2)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_Rapidstop(_handle, mode);
        }

        public static int Pause(int axis)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_MovePause(_handle, axis, 0);
        }

        public static int Resume(int axis)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_MoveResume(_handle, axis);
        }

        public static int SetAxisEnable(int axis, bool enable)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetAxisEnable(_handle, axis, enable ? 1 : 0);
        }

        public static int GetAxisEnable(int axis, out bool enabled)
        {
            enabled = false;
            if (_handle == IntPtr.Zero) return -1;

            int value = 0;
            int error;
            lock (_gate)
            {
                error = zmcaux.ZAux_Direct_GetAxisEnable(_handle, axis, ref value);
            }

            enabled = error == 0 && value != 0;
            return error;
        }

        public static int GetIdle(int axis, out bool isIdle)
        {
            isIdle = false;
            if (_handle == IntPtr.Zero) return -1;

            int idle = 0;
            int error;
            lock (_gate)
            {
                error = zmcaux.ZAux_Direct_GetIfIdle(_handle, axis, ref idle);
            }

            isIdle = error == 0 && idle == -1;
            return error;
        }

        public static bool IsIdle(int axis)
        {
            return GetIdle(axis, out bool isIdle) == 0 && isIdle;
        }

        public static int GetAxisState(int axis, out float position, out bool isIdle, out int status)
        {
            isIdle = false;
            status = 0;
            int error = GetAxisPos(axis, out position);
            if (error != 0) return error;

            error = GetIdle(axis, out isIdle);
            if (error != 0) return error;

            lock (_gate) return zmcaux.ZAux_Direct_GetAxisStatus(_handle, axis, ref status);
        }

        // 传多个轴号时，控制器按直线插补同时走（不是先走完一个再走另一个）
        public static int MoveAbs(int[] axes, float[] positions)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_MoveAbs(_handle, axes.Length, axes, positions);
        }

        // 绝对三点圆弧：当前位置、中间点、终点三点定圆弧；手册规定只用轴列表的前两个轴
        public static int MoveArc3Abs(int[] axes, float mid1, float mid2, float end1, float end2)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_MoveCirc2Abs(_handle, axes.Length, axes, mid1, mid2, end1, end2);
        }

        // 一个轴的基本参数一次读齐，中途任何一项失败就返回那一项的错误码
        public static int GetAxisParams(int axis, out AxisParams parameters)
        {
            parameters = new AxisParams();
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate)
            {
                int atype = 0;
                int pulseMode = 0;
                float units = 0;
                float speed = 0;
                float accel = 0;
                float decel = 0;
                float sramp = 0;
                float fastDec = 0;
                int fwdIn = 0;
                int revIn = 0;
                int almIn = 0;

                int error = zmcaux.ZAux_Direct_GetAtype(_handle, axis, ref atype);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetInvertStep(_handle, axis, ref pulseMode);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetUnits(_handle, axis, ref units);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetSpeed(_handle, axis, ref speed);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetAccel(_handle, axis, ref accel);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetDecel(_handle, axis, ref decel);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetSramp(_handle, axis, ref sramp);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetFastDec(_handle, axis, ref fastDec);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetFwdIn(_handle, axis, ref fwdIn);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetRevIn(_handle, axis, ref revIn);
                if (error != 0) return error;
                error = zmcaux.ZAux_Direct_GetAlmIn(_handle, axis, ref almIn);
                if (error != 0) return error;

                parameters = new AxisParams
                {
                    Atype = atype,
                    PulseMode = pulseMode,
                    Units = units,
                    Speed = speed,
                    Accel = accel,
                    Decel = decel,
                    Sramp = sramp,
                    FastDec = fastDec,
                    FwdIn = fwdIn,
                    RevIn = revIn,
                    AlmIn = almIn
                };
                return 0;
            }
        }

        // 整段输入按位打包，mask 的 bit i 是第 start + i 路；库只写返回数组的第一个元素，
        // 数组长度仍要不小于 count，否则非托管侧会越界写
        public static int ReadInputMask(int start, int count, out int mask)
        {
            mask = 0;
            if (_handle == IntPtr.Zero) return -1;

            int[] values = new int[count];
            int error;
            lock (_gate)
            {
                error = zmcaux.ZAux_Direct_GetInMulti(_handle, start, start + count - 1, values);
            }

            mask = values[0];
            return error;
        }

        // 打包方式同 ReadInputMask
        public static int ReadOutputMask(int start, int count, out uint mask)
        {
            mask = 0;
            if (_handle == IntPtr.Zero) return -1;

            uint[] values = new uint[count];
            int error;
            lock (_gate)
            {
                error = zmcaux.ZAux_Direct_GetOutMulti(_handle, (ushort)start, (ushort)(start + count - 1), values);
            }

            mask = values[0];
            return error;
        }

        // 强制单路输出
        public static int SetOutput(int index, bool on)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetOp(_handle, index, on ? 1u : 0u);
        }

        // 连续运动（点动）：方向 1 正向、-1 负向；速度取 SPEED，JOGSPEED 只对外部 FWD_JOG/REV_JOG 生效
        public static int StartJog(int axis, int direction)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_Single_Vmove(_handle, axis, direction);
        }

        // 单轴停止；手册说明指定轴在插补轴列表里时，停的是整个插补组
        public static int StopAxis(int axis, int mode = 2)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_Single_Cancel(_handle, axis, mode);
        }

        public static int StopAxes(int[] axes, int mode = 2)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_CancelAxisList(_handle, axes.Length, axes, mode);
        }

        // 回零爬行速度 CREEP，units/s
        public static int SetCreep(int axis, float creep)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetCreep(_handle, axis, creep);
        }

        // 原点开关输入口，-1 表示无效
        public static int SetDatumIn(int axis, int input)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetDatumIn(_handle, axis, input);
        }

        public static int SetFwdIn(int axis, int input)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetFwdIn(_handle, axis, input);
        }

        public static int SetRevIn(int axis, int input)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetRevIn(_handle, axis, input);
        }

        // INVERT_IN 按输入口生效，不跟轴走
        public static int SetInvertIn(int input, bool invert)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetInvertIn(_handle, input, invert ? 1 : 0);
        }

        // 写 DPOS 只是换坐标偏移，电机不动
        public static int SetDpos(int axis, float position)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetDpos(_handle, axis, position);
        }

        // 控制器方式回零；mode 0 是清除该轴的错误状态
        public static int Home(int axis, int mode)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_Single_Datum(_handle, axis, mode);
        }

        // 多轴相对直线插补
        public static int MoveRel(int[] axes, float[] distances)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_Move(_handle, axes.Length, axes, distances);
        }

        // 圆心画弧（绝对）：只用轴列表前两个轴，不支持整圆
        public static int MoveCircAbs(int[] axes, float end1, float end2, float center1, float center2, int direction)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_MoveCircAbs(_handle, axes.Length, axes, end1, end2, center1, center2, direction);
        }

        public static int SetAtype(int axis, int atype)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetAtype(_handle, axis, atype);
        }

        // 脉冲输出模式 INVERT_STEP：0-3 脉冲+方向，4-7 双脉冲
        public static int SetPulseMode(int axis, int pulseMode)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetInvertStep(_handle, axis, pulseMode);
        }

        public static int SetUnits(int axis, float units)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetUnits(_handle, axis, units);
        }

        // S 曲线平滑时间，单位 ms，0 是梯形加减速
        public static int SetSramp(int axis, float sramp)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetSramp(_handle, axis, sramp);
        }

        public static int SetFastDec(int axis, float fastDec)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetFastDec(_handle, axis, fastDec);
        }

        public static int SetAlmIn(int axis, int input)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_SetAlmIn(_handle, axis, input);
        }

        // 电子齿轮：followAxis 的目标位置跟随 drivingAxis 的测量位置；ratio 是脉冲个数比例，
        // 两轴 UNITS 不同时要自己换算。取消连接是对 followAxis 发 CANCEL（StopAxis）
        public static int Connect(float ratio, int drivingAxis, int followAxis)
        {
            if (_handle == IntPtr.Zero) return -1;

            lock (_gate) return zmcaux.ZAux_Direct_Connect(_handle, ratio, drivingAxis, followAxis);
        }
    }
}
