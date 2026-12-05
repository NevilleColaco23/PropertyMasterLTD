using System.Globalization;
using System.Net;
using System.Text;
using PropertyMaster.Application.Bookings.Queries;

namespace PropertyMaster.WebApi.Email
{
    /// <summary>Builds the booking confirmation email (HTML) from a booking and its guest.</summary>
    public static class BookingConfirmationEmail
    {
        public static string Subject(BookingEditResponse b) => $"Your booking {b.BookingId}";

        public static string Build(BookingEditResponse b)
        {
            var g = b.Guest;
            var name = $"{g.FirstName} {g.LastName}".Trim();
            var currency = string.IsNullOrWhiteSpace(b.Currency) ? "" : b.Currency + " ";
            var nights = b.Nights > 0 ? b.Nights : Math.Max(0, (int)(b.CheckOutDate.Date - b.CheckInDate.Date).TotalDays);
            var guests = b.Adults > 0
                ? $"{b.Adults} adult{(b.Adults == 1 ? "" : "s")}" + (b.Children > 0 ? $", {b.Children} child{(b.Children == 1 ? "" : "ren")}" : "")
                : b.NumberOfGuests.ToString(CultureInfo.InvariantCulture);

            var rows = new List<(string Label, string? Value)>
            {
                ("Booking ID", b.BookingId),
                ("Guest", name),
                ("Room", b.RoomNumber),
                ("Check-in", b.CheckInDate.ToString("ddd, d MMM yyyy", CultureInfo.InvariantCulture)),
                ("Check-out", b.CheckOutDate.ToString("ddd, d MMM yyyy", CultureInfo.InvariantCulture)),
                ("Nights", nights > 0 ? nights.ToString(CultureInfo.InvariantCulture) : null),
                ("Guests", guests),
                ("Price", currency + b.TotalPrice.ToString("N2", CultureInfo.InvariantCulture)),
                ("Tax", b.TaxAmount > 0 ? currency + b.TaxAmount.ToString("N2", CultureInfo.InvariantCulture) : null),
                ("Total", currency + (b.TotalPrice + b.TaxAmount).ToString("N2", CultureInfo.InvariantCulture)),
                ("Special requests", b.SpecialRequests),
                ("Room preferences", b.RoomPreferences),
            };

            var sb = new StringBuilder();
            sb.Append("<div style=\"font-family:Arial,Helvetica,sans-serif;max-width:560px;margin:0 auto;color:#101828\">");
            sb.Append($"<h2 style=\"margin:0 0 4px\">Booking {Enc(b.BookingId)}</h2>");
            sb.Append($"<p style=\"margin:0 0 16px;color:#667085\">Hello {Enc(string.IsNullOrWhiteSpace(g.FirstName) ? "there" : g.FirstName)}, here are the details of your booking.</p>");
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
