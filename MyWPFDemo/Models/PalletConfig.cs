namespace MyWPFDemo.Models
{
    // 料盘格位参数：基准点为 (row=0, col=0) 格中心，坐标单位为 mm
    public class PalletConfig
    {
        public const string MillimeterUnit = "mm";

        public double BaseX { get; set; }
        public double BaseY { get; set; }
        public double ColumnSpacing { get; set; }
        public double RowSpacing { get; set; }
        public int Columns { get; set; }
        public int Rows { get; set; }
        public string Unit { get; set; } = "";

        public static PalletConfig CreateDefault() => new()
        {
            BaseX = -253,
            BaseY = 608,
            ColumnSpacing = 108,
            RowSpacing = -108,
            Columns = 4,
            Rows = 4,
            Unit = MillimeterUnit
        };
    }
}
