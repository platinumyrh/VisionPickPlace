namespace MyWPFDemo.Models
{
    // 一个轴的基本参数，「读取设置」一次读齐
    public class AxisParams
    {
        // 轴类型 ATYPE
        public int Atype { get; init; }

        // 脉冲模式 INVERT_STEP：0-3 脉冲+方向，4-7 双脉冲
        public int PulseMode { get; init; }

        // 脉冲当量 UNITS：每个用户单位对应的脉冲数
        public float Units { get; init; }

        public float Speed { get; init; }

        public float Accel { get; init; }

        public float Decel { get; init; }

        // S 曲线时间 SRAMP
        public float Sramp { get; init; }

        // 快减速减速度 FASTDEC，急停时与 DECEL 取较大者
        public float FastDec { get; init; }

        // 正、负硬限位和告警对应的输入口编号，-1 表示不接
        public int FwdIn { get; init; }

        public int RevIn { get; init; }

        public int AlmIn { get; init; }
    }
}
