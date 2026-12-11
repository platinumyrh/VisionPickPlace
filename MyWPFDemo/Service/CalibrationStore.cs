using System.IO;
using System.Text.Json;
using MyWPFDemo.Models;

namespace MyWPFDemo.Service
{
    // 标定结果落成 JSON：九点标定跑完写一次，程序启动时读回来，重启不用重标
    public static class CalibrationStore
    {
        // 放在程序所在目录，和 exe 一起走
        private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "calibration.json");

        public static CalibrationState Load()
        {
            // 第一次运行还没有这个文件，返回一份空结果（Transform 为 null，页面会提示先标定）
            if (!File.Exists(FilePath)) return new CalibrationState();

            return JsonSerializer.Deserialize<CalibrationState>(File.ReadAllText(FilePath))
                   ?? new CalibrationState();
        }

        public static void Save(CalibrationState state)
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(
                state, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
