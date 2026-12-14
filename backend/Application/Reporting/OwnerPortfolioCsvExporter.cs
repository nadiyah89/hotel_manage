using System.Globalization;
using System.Text;

namespace Dotnetdashboard.Application.Reporting;

public static class OwnerPortfolioCsvExporter
{
    public static byte[] Create(OwnerPortfolioViewModel report)
    {
        var csv = new StringBuilder();
        WriteRow(csv, "Group portfolio", report.TenantName);
        WriteRow(csv, "Business date", report.BusinessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        WriteRow(csv, "Period", report.Period);
        csv.AppendLine();
        WriteRow(csv, "Hotel code", "Hotel", "Rooms", "Occupied rooms (live)", "Occupancy % (live)",
            "Posted revenue", "Room revenue", "Food revenue", "Other revenue", "Collected", "ADR", "RevPAR");

        foreach (var hotel in report.Properties)
        {
            WriteRow(csv, hotel.Code, hotel.Name, Number(hotel.TotalRooms), Number(hotel.OccupiedRooms),
                Number(hotel.OccupancyPercent), Number(hotel.Revenue), Number(hotel.RoomRevenue),
                Number(hotel.FoodRevenue), Number(hotel.OtherRevenue), Number(hotel.Collected),
                Number(hotel.RoomNights == 0 ? 0 : Math.Round(hotel.RoomRevenue / hotel.RoomNights, 2)),
                Number(hotel.AvailableRoomNights == 0 ? 0 : Math.Round(hotel.RoomRevenue / hotel.AvailableRoomNights, 2)));
        }

        WriteRow(csv, "", "TOTAL", Number(report.TotalRooms), Number(report.OccupiedRooms),
            Number(report.OccupancyPercent), Number(report.Revenue), Number(report.RoomRevenue),
            Number(report.Properties.Sum(p => p.FoodRevenue)), Number(report.Properties.Sum(p => p.OtherRevenue)),
            Number(report.Collected), Number(report.Adr), Number(report.RevPar));

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static void WriteRow(StringBuilder csv, params string[] cells)
    {
        csv.AppendLine(string.Join(',', cells.Select(Escape)));
    }

    private static string Escape(string value)
    {
        var trimmed = value.TrimStart();
        if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]) &&
            !(trimmed[0] == '-' && decimal.TryParse(trimmed, NumberStyles.Number,
                CultureInfo.InvariantCulture, out _)))
            value = "'" + value;
        return '"' + value.Replace("\"", "\"\"") + '"';
    }
}
