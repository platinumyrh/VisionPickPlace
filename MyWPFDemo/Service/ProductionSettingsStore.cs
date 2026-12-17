using System.IO;
using System.Text.Json;
using MyWPFDemo.Models;

namespace MyWPFDemo.Service
{
    // 生产流程参数本地配置：缺文件、旧文件缺字段或内容损坏时回退到默认值，
    // 不影响 calibration.json 中的标定矩阵、像素当量和料盘数据
    public static class ProductionSettingsStore
    {
        public static string FilePath { get; } = Path.Combine(
            Path.GetDirectoryName(CalibrationStore.FilePath)!, "production-settings.json");

        public static ProductionParams Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new ProductionParams();

                var settings = JsonSerializer.Deserialize<ProductionParams>(File.ReadAllText(FilePath));
                return settings ?? new ProductionParams();
            }
            catch (Exception)
            {
                return new ProductionParams();
            }
        }

        public static void Save(ProductionParams settings)
        {
            string? directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(
                settings, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
