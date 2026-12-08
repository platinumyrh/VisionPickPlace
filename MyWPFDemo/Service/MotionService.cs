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

        public static bool IsConnected => _handle != IntPtr.Zero;

        // 返回 0 表示成功，其余是库的错误码
        public static int Connect(string ip)
        {
            if (IsConnected) return 0;

            int error = zmcaux.ZAux_OpenEth(ip, out _handle);
            if (error != 0 || _handle == IntPtr.Zero)
            {
                _handle = IntPtr.Zero;
            }
            return error;
        }

        public static int Disconnect()
        {
            if (_handle == IntPtr.Zero) return 0;

            int error = zmcaux.ZAux_Close(_handle);
            _handle = IntPtr.Zero;
            return error;
        }

        public static int GetAxisPos(int axis, out float pos)
        {
            pos = 0;
            if (_handle == IntPtr.Zero) return -1;

            return zmcaux.ZAux_Direct_GetDpos(_handle, axis, ref pos);
        }

        public static int SetSpeed(int axis, float speed)
        {
            if (_handle == IntPtr.Zero) return -1;

            return zmcaux.ZAux_Direct_SetSpeed(_handle, axis, speed);
        }

        public static int GetIdle(int axis, out bool isIdle)
        {
            isIdle = false;
            if (_handle == IntPtr.Zero) return -1;

            int idle = 0;
            int error = zmcaux.ZAux_Direct_GetIfIdle(_handle, axis, ref idle);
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

            return zmcaux.ZAux_Direct_GetAxisStatus(_handle, axis, ref status);
        }

        // 传多个轴号时，控制器按直线插补同时走（不是先走完一个再走另一个）
        public static int MoveAbs(int[] axes, float[] positions)
        {
            if (_handle == IntPtr.Zero) return -1;

            return zmcaux.ZAux_Direct_MoveAbs(_handle, axes.Length, axes, positions);
        }
    }
}
