using System.Globalization;
using System.Text;

namespace PropertyMaster.Application.Common
{
    /// <summary>What every CSV export has in common.</summary>
    public static class Csv
    {
        /// <summary>
        /// Quotes a value for CSV. A text value that starts with = + - or @ would be run as a formula by Excel
        /// (such text is typed in by staff and guests), so it is prefixed with an apostrophe.
        /// </summary>
        public static string Cell(string? value)
        {
            value ??= "";
            if (value.Length > 0 && "=+-@\t\r".Contains(value[0]) && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                value = "'" + value;
            return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }

        /// <summary>The file's content. The byte-order mark makes Excel read accented names correctly.</summary>
        public static byte[] File(string csv) => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
    }
}
