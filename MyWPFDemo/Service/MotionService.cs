using cszmcaux;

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

        // 三轴反馈位置一次读齐，任一轴读失败就返回 false，由调用方决定这一帧发不发
        public static bool TryReadAxes(out float x, out float y, out float z)
        {
            x = 0;
            y = 0;
            z = 0;
            return GetMpos(AxisX, out x) == 0 && GetMpos(AxisY, out y) == 0 && GetMpos(AxisZ, out z) == 0;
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
    }
}
