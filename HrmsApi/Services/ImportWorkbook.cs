using System.Text;
using ClosedXML.Excel;
using ExcelDataReader;

namespace HrmsApi.Services;

/// <summary>Opens an uploaded list as a workbook: .xlsx as it is; old .xls and .csv files are copied into one.</summary>
public static class ImportWorkbook
{
    private const int MaxColumns = 200, MaxRows = 5000;

    /// <summary>Null when the file isn't one of these.</summary>
    public static XLWorkbook? Open(Stream file)
    {
        var start = new byte[8];
        var n = file.ReadAtLeast(start, 8, throwOnEndOfStream: false);
        file.Position = 0;
        try
        {
            if (n >= 2 && start[0] == 'P' && start[1] == 'K') return new XLWorkbook(file);
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);   // old .xls text
            if (n == 8 && start[0] == 0xD0 && start[1] == 0xCF)
            {
                using var xls = ExcelReaderFactory.CreateBinaryReader(file, new ExcelReaderConfiguration { LeaveOpen = true });
                return Copy(xls);
            }
            if (!LooksLikeCsv(file)) return null;
            using var csv = ExcelReaderFactory.CreateCsvReader(file, new ExcelReaderConfiguration { LeaveOpen = true });
            return Copy(csv);
        }
        catch { return null; }   // damaged, or locked with a password
    }

    /// <summary>Text with commas, semicolons or tabs on its first lines (not a PDF, picture or web page).</summary>
    private static bool LooksLikeCsv(Stream file)
    {
        var buffer = new byte[4096];
        var n = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        file.Position = 0;
        var text = Encoding.UTF8.GetString(buffer, 0, n).TrimStart('\uFEFF', ' ', '\r', '\n');
        return text.Length > 0 && !text.Contains('\0') && !text.StartsWith('<') && !text.StartsWith('%')
            && text.Contains('\n') && text.IndexOfAny(new[] { ',', ';', '\t', '|' }) >= 0;
    }

    private static XLWorkbook Copy(IExcelDataReader reader)
    {
        var wb = new XLWorkbook();
        do
        {
            var name = string.IsNullOrWhiteSpace(reader.Name) ? $"Sheet{wb.Worksheets.Count + 1}" : reader.Name;
            var ws = wb.AddWorksheet(name.Length > 31 ? name[..31] : name);
            if (reader.VisibleState is not (null or "visible")) ws.Hide();
            for (var r = 1; reader.Read() && r <= MaxRows; r++)
                for (var c = 0; c < Math.Min(reader.FieldCount, MaxColumns); c++)
                    switch (reader.GetValue(c))
                    {
                        case null: break;
                        case DateTime d: ws.Cell(r, c + 1).Value = d; break;
                        case double x: ws.Cell(r, c + 1).Value = x; break;
                        case int i: ws.Cell(r, c + 1).Value = i; break;
                        case var v when v.ToString() is { Length: > 0 and <= 32767 } s: ws.Cell(r, c + 1).Value = s; break;
                    }
        } while (reader.NextResult());
        return wb;
    }
}
