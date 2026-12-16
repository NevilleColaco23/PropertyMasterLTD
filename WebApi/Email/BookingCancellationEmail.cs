using System.Globalization;
using System.Net;
using System.Text;
using PropertyMaster.Application.Bookings.Queries;

namespace PropertyMaster.WebApi.Email
{
    /// <summary>Builds the booking cancellation email (HTML) from a booking and its guest.</summary>
    public static class BookingCancellationEmail
    {
        public static string Subject(BookingEditResponse b) => $"Your booking {b.BookingId} has been cancelled";

        public static string Build(BookingEditResponse b)
        {
            var g = b.Guest;
            var rows = new List<(string Label, string? Value)>
            {
                ("Booking ID", b.BookingId),
                ("Guest", $"{g.FirstName} {g.LastName}".Trim()),
                ("Room", b.RoomNumber),
                ("Check-in", b.CheckInDate.ToString("ddd, d MMM yyyy", CultureInfo.InvariantCulture)),
                ("Check-out", b.CheckOutDate.ToString("ddd, d MMM yyyy", CultureInfo.InvariantCulture)),
            };

            var sb = new StringBuilder();
            sb.Append("<div style=\"font-family:Arial,Helvetica,sans-serif;max-width:560px;margin:0 auto;color:#101828\">");
            sb.Append($"<h2 style=\"margin:0 0 4px\">Booking {Enc(b.BookingId)} cancelled</h2>");
            sb.Append($"<p style=\"margin:0 0 16px;color:#667085\">Hello {Enc(string.IsNullOrWhiteSpace(g.FirstName) ? "there" : g.FirstName)}, your booking below has been cancelled.</p>");
            sb.Append("<table style=\"width:100%;border-collapse:collapse;font-size:14px\">");
            foreach (var (label, value) in rows)
            {
                if (string.IsNullOrWhiteSpace(value)) continue;
                sb.Append("<tr>");
                sb.Append($"<td style=\"padding:8px 0;border-bottom:1px solid #eaecf0;color:#667085;width:40%\">{Enc(label)}</td>");
                sb.Append($"<td style=\"padding:8px 0;border-bottom:1px solid #eaecf0;font-weight:600\">{Enc(value)}</td>");
                sb.Append("</tr>");
            }
            sb.Append("</table></div>");
            return sb.ToString();
        }

        private static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
    }
}
