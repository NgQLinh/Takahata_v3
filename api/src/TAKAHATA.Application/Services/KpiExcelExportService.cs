using ClosedXML.Excel;
using Microsoft.AspNetCore.Hosting;
using TAKAHATA.Application.Common.Interface.Services;
using TAKAHATA.Contracts.Report;
using TAKAHATA.Domain.MasterData;

namespace TAKAHATA.Application.Services
{
    public sealed class KpiExcelExportService : IKpiExcelExportService
    {
        private const int HeaderRow = 4;

        public byte[] ExportMachines(
            IReadOnlyCollection<MachineKPIResponse> items,
            DateOnly from,
            DateOnly to)
        {
            using var workbook = new XLWorkbook();
            var worksheet = workbook.Worksheets.Add("Machine KPI");
            const int lastColumn = 12;

            CreateTitle(
                worksheet,
                "BÁO CÁO KPI HIỆU SUẤT MÁY",
                from,
                to,
                lastColumn);

            var headers = new[]
            {
            "STT",
            "Ngày",
            "Mã máy",
            "Tên máy",
            "Loại máy",
            "Hoạt động (giờ)",
            "Chờ (giờ)",
            "Gá đặt (giờ)",
            "Bảo trì (giờ)",
            "Lost Time (giờ)",
            "Trạng thái",
            "Hiệu suất (%)"
        };

            WriteHeaders(worksheet, headers);

            var row = HeaderRow + 1;
            var index = 1;

            foreach (var item in items)
            {
                worksheet.Cell(row, 1).Value = index++;
                worksheet.Cell(row, 2).Value = item.ReportDate.ToDateTime(TimeOnly.MinValue);
                worksheet.Cell(row, 3).Value = item.Code ?? string.Empty;
                worksheet.Cell(row, 4).Value = item.Name ?? item.Code ?? string.Empty;
                worksheet.Cell(row, 5).Value = item.Type ?? string.Empty;
                worksheet.Cell(row, 6).Value = item.WorkingTime ?? 0;
                worksheet.Cell(row, 7).Value = item.WaitingTime ?? 0;
                worksheet.Cell(row, 8).Value = item.SetupTime ?? 0;
                worksheet.Cell(row, 9).Value = item.MaintenanceTime ?? 0;
                worksheet.Cell(row, 10).Value = item.LostTime;
                worksheet.Cell(row, 11).Value = item.MachineStatus.ToString();
                worksheet.Cell(row, 12).Value = item.UtilizationRate;
                row++;
            }

            if (row > HeaderRow + 1)
            {
                worksheet.Range(HeaderRow + 1, 2, row - 1, 2)
                    .Style.DateFormat.Format = "dd/MM/yyyy";
                worksheet.Range(HeaderRow + 1, 6, row - 1, 10)
                    .Style.NumberFormat.Format = "0.00";
                worksheet.Range(HeaderRow + 1, 12, row - 1, 12)
                    .Style.NumberFormat.Format = "0.00";
            }

            FinishWorksheet(worksheet, row - 1, lastColumn);
            return Save(workbook);
        }

        private static string GetPartTypeLabel(
            TAKAHATA.Domain.Common.Enum.PartType partType) =>
            partType switch
            {
                TAKAHATA.Domain.Common.Enum.PartType.NewMold => "New Mold",
                TAKAHATA.Domain.Common.Enum.PartType.NewMoldRepairMakeNew => "New Mold Repair",
                TAKAHATA.Domain.Common.Enum.PartType.MoldEcn => "Mold ECN",
                TAKAHATA.Domain.Common.Enum.PartType.MoldMp => "Mold MP",
                TAKAHATA.Domain.Common.Enum.PartType.MoldOvershort => "Mold Overshort",
                TAKAHATA.Domain.Common.Enum.PartType.JigMoldAssyEng =>
                    "Jig / Mold / Assembly / Engineering",
                _ => partType.ToString()
            };

        public async Task<byte[]> ExportPartProcesses(
            IWebHostEnvironment environment,
            IReadOnlyCollection<PartProcessKPIResponse> items,
            DateOnly from,
            DateOnly to,
            List<Machine> machines)
        {
            ArgumentNullException.ThrowIfNull(environment);
            ArgumentNullException.ThrowIfNull(items);

            if (from > to)
            {
                throw new ArgumentException(
                    "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.",
                    nameof(from));
            }

            const int firstDataRow = 8;
            const int lastColumn = 19; // S

            if (items.Count > 1_048_576 - firstDataRow + 1)
            {
                throw new ArgumentException(
                    "Số lượng dữ liệu vượt quá giới hạn dòng của Excel.",
                    nameof(items));
            }

            var templatePath = Path.Combine(
                environment.ContentRootPath,
                "templates",
                "detail_template.xlsx");

            // Copy template vào RAM, đóng file trước khi xử lý workbook.
            // Các request có thể cùng đọc template.
            using var templateStream = new MemoryStream();

            using (var fileStream = new FileStream(
                templatePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read))
            {
                fileStream.CopyTo(templateStream);
            }

            templateStream.Position = 0;

            // Mỗi lần gọi tạo workbook riêng, không chia sẻ giữa các request.
            using var workbook = new XLWorkbook(templateStream);

            var worksheet = workbook.Worksheets.FirstOrDefault(
                x => string.Equals(
                    x.Name.Trim(),
                    "DETAIL",
                    StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(
                    "Template không có worksheet DETAIL.");

            // Kỳ báo cáo.
            worksheet.Range("A4:F4").Unmerge();
            worksheet.Range("A4:F4").Clear(XLClearOptions.Contents);
            worksheet.Range("A4:F4").Merge();

            worksheet.Cell("A4").Value =
                $"PERIOD: {from:dd/MM/yyyy} - {to:dd/MM/yyyy}";

            worksheet.Range("A4:F4").Style.Alignment.Horizontal =
                XLAlignmentHorizontalValues.Left;

            worksheet.Range("H4:J4").Unmerge();
            worksheet.Range("H4:J4").Clear(XLClearOptions.Contents);
            worksheet.Range("H4:J4").Merge();

            // Điều chỉnh tên cột để khớp ý nghĩa dữ liệu DTO.
            worksheet.Cell("M6").Value = "WORKING TIME\n(h)";
            worksheet.Cell("R7").Value = "Processed Qty";

            var row = firstDataRow;

            foreach (var machine in machines)
            {
                for (var date = from; date <= to; date = date.AddDays(1))
                {
                    var itemsOfDay = items
                        .Where(x =>
                            x.MachineId == machine.Id &&
                            (x.ReportDate == date ||
                             (!x.ReportDate.HasValue &&
                              x.StartTime.HasValue &&
                              DateOnly.FromDateTime(x.StartTime.Value) == date)))
                        .OrderBy(x => x.StartTime)
                        .ToList();

                    // Ngày không có dữ liệu: dành đúng một hàng trắng.
                    if (itemsOfDay.Count == 0)
                    {
                        worksheet.Row(row).Height = 32;
                        worksheet.Cell(row, 1).Value = date.ToDateTime(TimeOnly.MinValue);
                        row++;
                        continue;
                    }

                    // Tính một lần cho mỗi máy/ngày.
                    var totalTimeOfDay = itemsOfDay.Sum(
                        item => GetTotalTime(item) ?? 0);
                    var h = Math.Round(
                        Math.Min(Math.Max(totalTimeOfDay, 0), 24) / 24 * 100,
                        2);
                    var lostTime = Math.Max(24 - totalTimeOfDay, 0);
                    var isFirstRowOfDay = true;

                    foreach (var item in itemsOfDay)
                    {
                        worksheet.Row(row).Height = 32;

                        // Chỉ hiển thị ngày và tỷ lệ ở hàng đầu tiên của ngày.
                        if (isFirstRowOfDay)
                        {
                            worksheet.Cell(row, 1).Value =
                                (item.ReportDate ?? date).ToDateTime(TimeOnly.MinValue);

                            worksheet.Cell(row, 15).Value = h;
                            worksheet.Cell(row, 16).Value =
                                Math.Round(lostTime / 24 * 100, 2);

                            isFirstRowOfDay = false;
                        }

                        worksheet.Cell(row, 1).Style.DateFormat.Format = "dd/MM/yyyy";

                        worksheet.Cell(row, 3).Value = item.MachineCode ?? "";
                        worksheet.Cell(row, 4).Value = item.MachineName ?? "";
                        worksheet.Cell(row, 5).Value = GetPartTypeLabel(item.PartType);
                        worksheet.Cell(row, 6).Value = item.IndexCode ?? "";
                        worksheet.Cell(row, 7).Value = item.PartCode;
                        worksheet.Cell(row, 14).Value = item.PerformedBy ?? "";
                        worksheet.Cell(row, 17).Value = item.NewRepair?.ToString() ?? "";

                        // H, I: Thời gian bắt đầu và kết thúc.
                        if (item.StartTime.HasValue)
                            worksheet.Cell(row, 8).Value = item.StartTime.Value;
                        else if (item.IsMultiDay)
                            worksheet.Cell(row, 8).Value = "-";

                        if (item.EndTime.HasValue)
                            worksheet.Cell(row, 9).Value = item.EndTime.Value;
                        else if (item.IsMultiDay)
                            worksheet.Cell(row, 9).Value = "-";

                        worksheet.Range(row, 8, row, 9)
                            .Style.DateFormat.Format = "hh:mm:ss";

                        // J: Tổng thời gian.
                        var totalTime = GetTotalTime(item);
                        if (totalTime.HasValue)
                            worksheet.Cell(row, 10).Value = totalTime.Value;

                        // K: Setup; L: Waiting; M: Working.
                        SetNumber(worksheet.Cell(row, 11), item.SetupTime);
                        SetNumber(worksheet.Cell(row, 12), item.WaitingTime);
                        SetNumber(worksheet.Cell(row, 13), item.WorkingTime);

                        worksheet.Range(row, 15, row, 16)
                            .Style.NumberFormat.Format = "0.00";

                        worksheet.Cell(row, 18).Value = item.ProcessedQuantity;

                        row++;
                    }
                }
            }


            // Xác định hàng cuối thực tế, bao gồm cả các ngày trống.

            var lastDataRow = row - 1;
            var lastReportRow = Math.Max(firstDataRow, lastDataRow);

            // Áp dụng style và border cho toàn bộ các hàng đã tạo.
            var dataRange = worksheet.Range(
                 firstDataRow, 1,
                 lastReportRow, lastColumn);

            dataRange.Style.Font.FontName = "Arial";
            dataRange.Style.Font.FontSize = 10;
            dataRange.Style.Font.Bold = false;

            dataRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            dataRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            dataRange.Style.Alignment.WrapText = true;

            dataRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            dataRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

            worksheet.Range(firstDataRow, 19, lastReportRow, 19)
                .Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

            worksheet.Range(firstDataRow, 1, lastReportRow, 1)
                .Style.NumberFormat.Format = "dd/MM/yyyy";

            worksheet.Range(firstDataRow, 8, lastReportRow, 9)
                .Style.NumberFormat.Format = "hh:mm";

            worksheet.Range(firstDataRow, 10, lastReportRow, 13)
                .Style.NumberFormat.Format = "#,##0.00";

            worksheet.Range(firstDataRow, 15, lastReportRow, 16)
                .Style.NumberFormat.Format = "0.00";

            worksheet.Range(firstDataRow, 18, lastReportRow, 18)
                .Style.NumberFormat.Format = "#,##0";

            worksheet.SheetView.FreezeRows(7);

            if (items.Count > 0)
            {
                worksheet.Range(7, 1, lastDataRow, lastColumn)
                    .SetAutoFilter();
            }

            // Giữ chiều rộng cột của template.
            worksheet.PageSetup.PageOrientation =
                XLPageOrientation.Landscape;

            worksheet.PageSetup.FitToPages(1, 0);
            worksheet.PageSetup.SetRowsToRepeatAtTop(1, 7);

            worksheet.PageSetup.PrintAreas.Clear();
            worksheet.PageSetup.PrintAreas.Add(
                $"A1:S{lastReportRow}");

            using var outputStream = new MemoryStream();

            workbook.SaveAs(outputStream);

            return outputStream.ToArray();

            static void SetNumber(IXLCell cell, double? value)
            {
                if (value.HasValue)
                {
                    cell.Value = value.Value;
                }
            }
        }

        public async Task<byte[]> ExportPartProcessComparison(
            IWebHostEnvironment environment,
            IReadOnlyCollection<PartProcessKPIResponse> items,
            DateOnly from,
            DateOnly to,
            List<Machine> machines,
            string? machineKeyword)
        {
            ArgumentNullException.ThrowIfNull(environment);
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(machines);

            if (from > to)
            {
                throw new ArgumentException(
                    "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.",
                    nameof(from));
            }

            var templatePath = Path.Combine(
                environment.ContentRootPath,
                "templates",
                "detail_template.xlsx");

            using var templateStream = new MemoryStream();

            using (var fileStream = new FileStream(
                templatePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read))
            {
                fileStream.CopyTo(templateStream);
            }

            templateStream.Position = 0;

            using var workbook = new XLWorkbook(templateStream);
            var worksheet = workbook.Worksheets.FirstOrDefault(
                sheet => string.Equals(
                    sheet.Name.Trim(),
                    "DETAIL",
                    StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(
                    "Template không có worksheet DETAIL.");

            var titleStyle = worksheet.Cell("A1").Style;
            var periodStyle = worksheet.Cell("A4").Style;
            var machineStyle = worksheet.Cell("G4").Style;
            var departmentStyle = worksheet.Cell("K4").Style;
            var headerStyles = new[]
            {
                worksheet.Cell("A6").Style,
                worksheet.Cell("D6").Style,
                worksheet.Cell("E6").Style,
                worksheet.Cell("F6").Style,
                worksheet.Cell("G6").Style,
                worksheet.Cell("J6").Style,
                worksheet.Cell("J6").Style,
                worksheet.Cell("J6").Style,
            };

            foreach (var sheet in workbook.Worksheets
                .Where(sheet => sheet != worksheet)
                .ToList())
            {
                sheet.Delete();
            }

            worksheet.Range("A4:F4").Unmerge();
            worksheet.Range("H4:J4").Unmerge();
            worksheet.Range("A6:S7").Unmerge();
            worksheet.Range("A1:S7").Clear(XLClearOptions.Contents);
            worksheet.Name = "TIME COMPARISON";

            worksheet.Range("A1:H1").Merge();
            worksheet.Cell("A1").Value = "DAILY MACHINE OPERATION CHECK SHEET";
            worksheet.Cell("A1").Style = titleStyle;
            worksheet.Cell("A1").Style.Alignment.Horizontal =
                XLAlignmentHorizontalValues.Center;

            worksheet.Range("A4:D4").Merge();
            worksheet.Range("E4:F4").Merge();
            worksheet.Range("G4:H4").Merge();
            worksheet.Cell("A4").Value =
                $"PERIOD: {from:dd/MM/yyyy} - {to:dd/MM/yyyy}";
            worksheet.Cell("A4").Style = periodStyle;
            worksheet.Cell("A4").Style.Alignment.Horizontal =
                XLAlignmentHorizontalValues.Left;
            worksheet.Cell("E4").Value =
                $"MACHINE: {(string.IsNullOrWhiteSpace(machineKeyword) ? "All machines" : machineKeyword.Trim())}";
            worksheet.Cell("E4").Style = machineStyle;
            worksheet.Cell("G4").Value = "DEPT         :  Tooling";
            worksheet.Cell("G4").Style = departmentStyle;

            var headers = new[]
            {
                "DATE",
                "MACHINE",
                "CLASSIFICATION",
                "INDEX",
                "PART",
                "TOTAL TIME\n(h)",
                "ESTIMATED TIME\n(h)",
                "DIFFERENCE\n(h)",
            };
            const int firstDataRow = 8;

            for (var column = 1; column <= headers.Length; column++)
            {
                var headerRange = worksheet.Range(
                    6, column,
                    7, column);
                headerRange.Merge();

                var headerCell = worksheet.Cell(6, column);
                headerCell.Value = headers[column - 1];
                headerCell.Style = headerStyles[column - 1];
                headerCell.Style.Alignment.Horizontal =
                    XLAlignmentHorizontalValues.Center;
                headerCell.Style.Alignment.Vertical =
                    XLAlignmentVerticalValues.Center;
                headerCell.Style.Alignment.WrapText = true;
                headerCell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

                if (column >= 6)
                {
                    headerRange.Style.Fill.BackgroundColor =
                        XLColor.FromHtml("#FFF2CC");
                }
            }

            var machineOrder = machines
                .Select((machine, index) => (machine.Id, index))
                .ToDictionary(item => item.Id, item => item.index);
            var comparisonItems = items
                .Select(item => new
                {
                    Item = item,
                    ReportDate = item.ReportDate ??
                        item.PlantDate ??
                        (item.StartTime.HasValue
                            ? DateOnly.FromDateTime(item.StartTime.Value)
                            : (DateOnly?)null),
                })
                .Where(item =>
                    item.ReportDate.HasValue &&
                    item.ReportDate.Value >= from &&
                    item.ReportDate.Value <= to)
                .OrderBy(item => machineOrder.GetValueOrDefault(
                    item.Item.MachineId,
                    int.MaxValue))
                .ThenBy(item => item.ReportDate)
                .ThenBy(item => item.Item.StartTime)
                .ToList();

            if (comparisonItems.Count > 1_048_576 - firstDataRow + 1)
            {
                throw new ArgumentException(
                    "Số lượng dữ liệu vượt quá giới hạn dòng của Excel.",
                    nameof(items));
            }

            var row = firstDataRow;
            var thinBorder = XLBorderStyleValues.Thin;

            foreach (var comparisonItem in comparisonItems)
            {
                var item = comparisonItem.Item;
                var actualTime = GetTotalTime(item);
                var estimatedTime = item.EstimatedTime;
                var values = new object?[]
                {
                    comparisonItem.ReportDate!.Value.ToDateTime(TimeOnly.MinValue),
                    item.MachineName ?? item.MachineCode ?? string.Empty,
                    GetPartTypeLabel(item.PartType),
                    item.IndexCode ?? string.Empty,
                    item.PartCode,
                    actualTime,
                    estimatedTime,
                    actualTime.HasValue && estimatedTime.HasValue
                        ? actualTime.Value - estimatedTime.Value
                        : null,
                };

                for (var column = 1; column <= values.Length; column++)
                {
                    var cell = worksheet.Cell(row, column);
                    if (values[column - 1] is not null)
                    {
                        cell.Value = XLCellValue.FromObject(values[column - 1]);
                    }

                    cell.Style.Font.FontName = "Arial";
                    cell.Style.Font.FontSize = 10;
                    cell.Style.Alignment.Horizontal =
                        XLAlignmentHorizontalValues.Center;
                    cell.Style.Alignment.Vertical =
                        XLAlignmentVerticalValues.Center;
                    cell.Style.Alignment.WrapText = true;
                    cell.Style.Border.OutsideBorder = thinBorder;
                }

                worksheet.Cell(row, 1).Style.DateFormat.Format = "dd/MM/yyyy";
                worksheet.Range(row, 6, row, 8)
                    .Style.NumberFormat.Format = "+0.00;-0.00;0.00";
                worksheet.Row(row).Height = 32;
                row++;
            }

            worksheet.Column(1).Width = 16;
            worksheet.Column(2).Width = 22;
            worksheet.Column(3).Width = 22;
            worksheet.Column(4).Width = 16;
            worksheet.Column(5).Width = 14;
            worksheet.Column(6).Width = 18;
            worksheet.Column(7).Width = 20;
            worksheet.Column(8).Width = 18;
            worksheet.Row(6).Height = 28;
            worksheet.Row(7).Height = 24;
            worksheet.SheetView.FreezeRows(7);

            var lastDataRow = Math.Max(firstDataRow, row - 1);
            if (comparisonItems.Count > 0)
            {
                worksheet.Range(7, 1, lastDataRow, headers.Length)
                    .SetAutoFilter();
            }

            worksheet.PageSetup.PageOrientation =
                XLPageOrientation.Landscape;
            worksheet.PageSetup.FitToPages(1, 0);
            worksheet.PageSetup.SetRowsToRepeatAtTop(1, 7);
            worksheet.PageSetup.PrintAreas.Clear();
            worksheet.PageSetup.PrintAreas.Add($"A1:H{lastDataRow}");

            using var outputStream = new MemoryStream();
            workbook.SaveAs(outputStream);
            return outputStream.ToArray();
        }

        private static double? GetTotalTime(PartProcessKPIResponse item)
        {
            if (item.TotalTime.HasValue)
                return item.TotalTime.Value;

            if (!item.WorkingTime.HasValue &&
                !item.SetupTime.HasValue &&
                !item.WaitingTime.HasValue &&
                !item.ProgrammingTime.HasValue)
            {
                return null;
            }

            return (item.WorkingTime ?? 0)
                + (item.SetupTime ?? 0)
                + (item.WaitingTime ?? 0)
                + (item.ProgrammingTime ?? 0);
        }

        private static void CreateTitle(
            IXLWorksheet worksheet,
            string title,
            DateOnly from,
            DateOnly to,
            int lastColumn)
        {
            var titleRange = worksheet.Range(1, 1, 1, lastColumn);
            titleRange.Merge();
            titleRange.Value = title;
            titleRange.Style.Font.Bold = true;
            titleRange.Style.Font.FontSize = 16;
            titleRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var filterRange = worksheet.Range(2, 1, 2, lastColumn);
            filterRange.Merge();
            filterRange.Value = $"Từ ngày {from:dd/MM/yyyy} đến ngày {to:dd/MM/yyyy}";
            filterRange.Style.Font.Italic = true;
            filterRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        private static void WriteHeaders(IXLWorksheet worksheet, string[] headers)
        {
            for (var column = 0; column < headers.Length; column++)
            {
                worksheet.Cell(HeaderRow, column + 1).Value = headers[column];
            }

            var headerRange = worksheet.Range(HeaderRow, 1, HeaderRow, headers.Length);
            headerRange.Style.Font.Bold = true;
            headerRange.Style.Font.FontColor = XLColor.White;
            headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#1677FF");
            headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            headerRange.Style.Alignment.WrapText = true;
        }

        private static void FinishWorksheet(
            IXLWorksheet worksheet,
            int lastDataRow,
            int lastColumn)
        {
            var effectiveLastRow = Math.Max(lastDataRow, HeaderRow);
            var usedRange = worksheet.Range(HeaderRow, 1, effectiveLastRow, lastColumn);

            usedRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            usedRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            usedRange.SetAutoFilter();

            worksheet.SheetView.FreezeRows(HeaderRow);
            worksheet.Columns(1, lastColumn).AdjustToContents();

            for (var columnIndex = 1; columnIndex <= lastColumn; columnIndex++)
            {
                var column = worksheet.Column(columnIndex);
                if (column.Width > 35)
                {
                    column.Width = 35;
                }
            }
        }

        private static byte[] Save(XLWorkbook workbook)
        {
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return stream.ToArray();
        }
    }
}
