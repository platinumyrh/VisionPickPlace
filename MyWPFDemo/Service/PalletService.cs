using MyWPFDemo.Models;

namespace MyWPFDemo.Service
{
    // 料盘格位坐标统一计算入口：配置缺失、单位不符、行列无效或索引越界时明确返回失败
    public static class PalletService
    {
        public static bool TryValidate(PalletConfig? pallet, out string error)
        {
            if (pallet == null)
            {
                error = "料盘配置缺失，请检查 calibration.json 中的 Pallet";
                return false;
            }

            if (!string.Equals(pallet.Unit?.Trim(), PalletConfig.MillimeterUnit, StringComparison.OrdinalIgnoreCase))
            {
                error = $"料盘坐标单位无效：期望 \"{PalletConfig.MillimeterUnit}\"，实际 \"{pallet.Unit}\"";
                return false;
            }

            if (pallet.Rows <= 0 || pallet.Columns <= 0)
            {
                error = $"料盘行数/列数无效：Rows={pallet.Rows}，Columns={pallet.Columns}，必须大于 0";
                return false;
            }

            if (!double.IsFinite(pallet.BaseX) || !double.IsFinite(pallet.BaseY))
            {
                error = "料盘基准点坐标无效（NaN/Infinity）";
                return false;
            }

            if (!double.IsFinite(pallet.ColumnSpacing) || pallet.ColumnSpacing == 0)
            {
                error = $"料盘横向格距无效：{pallet.ColumnSpacing}，必须是非零有限数值";
                return false;
            }

            if (!double.IsFinite(pallet.RowSpacing) || pallet.RowSpacing == 0)
            {
                error = $"料盘纵向格距无效：{pallet.RowSpacing}，必须是非零有限数值";
                return false;
            }

            error = "";
            return true;
        }

        public static bool TryGetCellCenter(CalibrationState? state, int row, int col,
            out double x, out double y, out string error)
        {
            if (state == null)
            {
                x = 0;
                y = 0;
                error = "标定状态为空，无法计算料盘格位坐标";
                return false;
            }

            return TryGetCellCenter(state.Pallet, row, col, out x, out y, out error);
        }

        public static bool TryGetCellCenter(PalletConfig? pallet, int row, int col,
            out double x, out double y, out string error)
        {
            x = 0;
            y = 0;

            if (!TryValidate(pallet, out error)) return false;

            PalletConfig config = pallet!;
            if (row < 0 || row >= config.Rows || col < 0 || col >= config.Columns)
            {
                error = $"料盘格位越界：row={row}, col={col}，有效范围 row 0~{config.Rows - 1}、col 0~{config.Columns - 1}";
                return false;
            }

            double cellX = config.BaseX + col * config.ColumnSpacing;
            double cellY = config.BaseY + row * config.RowSpacing;
            if (!double.IsFinite(cellX) || !double.IsFinite(cellY))
            {
                error = "料盘格位坐标计算结果无效（NaN/Infinity）";
                return false;
            }

            x = cellX;
            y = cellY;
            error = "";
            return true;
        }
    }
}
