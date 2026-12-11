namespace MyWPFDemo.Models
{
    // AXISSTATUS 状态码按位翻译成文字。位号和含义来自正运动 RTBasic 手册 AXISSTATUS 页，
    // 数值 = 2^位号（例：位 4 正向硬限位 = 16）。原始码仍保留在表格里，方便和 RTSys 核对。
    public static class AxisStatus
    {
        private static readonly (int Bit, string Name)[] Bits =
        {
            (1, "随动误差超限告警"),
            (2, "与远程轴通讯出错"),
            (3, "远程驱动器报错"),
            (4, "正向硬限位"),
            (5, "负向硬限位"),
            (6, "找原点中"),
            (7, "HOLD速度保持信号输入"),
            (8, "随动误差超限出错"),
            (9, "超过正向软限位"),
            (10, "超过负向软限位"),
            (11, "CANCEL执行中"),
            (12, "脉冲频率超过MAX_SPEED"),
            (14, "机械手指令坐标错误"),
            (18, "电源异常"),
            (19, "精准输出缓冲溢出"),
            (20, "轴速度保护或叠加轴报警"),
            (21, "运动中触发特殊运动指令失败"),
            (22, "告警信号输入"),
            (23, "轴已进入暂停状态")
        };

        public static string Describe(int status)
        {
            if (status == 0) return "正常";

            var names = new List<string>();
            int rest = status;

            foreach (var (bit, name) in Bits)
            {
                int mask = 1 << bit;
                if ((status & mask) == 0) continue;

                names.Add(name);
                rest &= ~mask;
            }

            // 手册位表里没有的位：只报位号，不猜含义
            for (int bit = 0; bit < 32; bit++)
            {
                if ((rest & (1 << bit)) != 0) names.Add($"未定义位{bit}");
            }

            return string.Join("、", names);
        }
    }
}
