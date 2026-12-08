using cszmcaux;

namespace MyWPFDemo.Motion
{
    public static class MotionService
    {
        // 控制器句柄：打开连接后由库函数填入，之后所有指令都靠它找到那台控制器
        private static IntPtr _handle = IntPtr.Zero;

        public static bool IsConnected => _handle != IntPtr.Zero;

        // 返回 0 表示成功，其余是库的错误码
        public static int Connect(string ip)
        {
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

        // 控制器返回 1 表示该轴已经停稳，0 表示还在运动
        public static bool IsIdle(int axis)
        {
            if (_handle == IntPtr.Zero) return false;

            int idle = 0;
            zmcaux.ZAux_Direct_GetIfIdle(_handle, axis, ref idle);
            return idle != 0;
        }

        // 传多个轴号时，控制器按直线插补同时走（不是先走完一个再走另一个）
        public static int MoveAbs(int[] axes, float[] positions)
        {
            if (_handle == IntPtr.Zero) return -1;

            return zmcaux.ZAux_Direct_MoveAbs(_handle, axes.Length, axes, positions);
        }
    }
}
