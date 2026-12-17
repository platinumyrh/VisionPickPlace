using System.IO;
using System.Text.Json;
using MyWPFDemo.Models;

namespace MyWPFDemo.Service
{
    // 九点标定流程参数本地配置：缺文件、旧文件缺字段或内容损坏时回退到默认值，
    // 与 calibration.json 中的标定矩阵、像素当量和料盘数据完全分开
    public static class NinePointSettingsStore
    {
        public static string FilePath { get; } = Path.Combine(
            Path.GetDirectoryName(CalibrationStore.FilePath)!, "nine-point-settings.json");

        public static NinePointParams Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new NinePointParams();

                var settings = JsonSerializer.Deserialize<NinePointParams>(File.ReadAllText(FilePath));
                return settings ?? new NinePointParams();
            }
            catch (Exception)
            {
                return new NinePointParams();
            }
        }

        public static void Save(NinePointParams settings)
        {
            string? directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(
                settings, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
