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
            return StartsLikeAFormula(value) && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? TextCell(value) : Quoted(value);
        }

        /// <summary>
        /// As <see cref="Cell"/>, for text that is never a number, such as a phone number: Excel would show "+49301234567"
        /// as 4.93E+10, so it gets the apostrophe too.
        /// </summary>
        public static string TextCell(string? value)
        {
            value ??= "";
            return Quoted(StartsLikeAFormula(value) ? "'" + value : value);
        }

        private static bool StartsLikeAFormula(string value) => value.Length > 0 && "=+-@\t\r".Contains(value[0]);

        private static string Quoted(string value)
        {
            return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }

        /// <summary>The file's content. The byte-order mark makes Excel read accented names correctly.</summary>
        public static byte[] File(string csv) => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
    }
}
