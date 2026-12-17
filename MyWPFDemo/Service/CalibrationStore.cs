using System.IO;
using System.Text.Json;
using MyWPFDemo.Models;

namespace MyWPFDemo.Service
{
    // 标定结果落成 JSON：九点标定跑完写一次，程序启动时读回来，重启不用重标
    public static class CalibrationStore
    {
        public const string FilePath = @"D:\C# .net\WPF\MyWPFDemo\Files\calibration.json";

        // 旧版本写在程序所在目录，首次找不到新路径时从这里迁移
        private static readonly string LegacyFilePath = Path.Combine(AppContext.BaseDirectory, "calibration.json");

        public static CalibrationState Load()
        {
            if (File.Exists(FilePath))
                return ReadFile(FilePath) ?? new CalibrationState();

            // 第一次运行还没有新文件，返回一份空结果（Transform 为 null，页面会提示先标定）
            if (!File.Exists(LegacyFilePath))
                return new CalibrationState();

            // 迁移旧标定数据到新路径：保留像素当量、九点矩阵和标定范围，并补上料盘配置
            CalibrationState? legacy = ReadFile(LegacyFilePath);
            if (legacy == null)
                return new CalibrationState();

            Save(legacy);
            return legacy;
        }

        public static void Save(CalibrationState state)
        {
            string? directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(
                state, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static CalibrationState? ReadFile(string path)
        {
            return JsonSerializer.Deserialize<CalibrationState>(File.ReadAllText(path));
        }
    }
}
