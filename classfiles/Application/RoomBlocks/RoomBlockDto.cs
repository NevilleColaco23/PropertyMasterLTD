namespace PropertyMaster.Application.RoomBlocks
{
    /// <summary>A period during which a room is blocked (e.g. for maintenance) and cannot be booked.</summary>
    public class RoomBlockDto
    {
        public string BlockId { get; set; } = string.Empty;
        public int PropertyId { get; set; }
        public string RoomNumber { get; set; } = string.Empty;

        /// <summary>First blocked day.</summary>
        public DateTime StartDate { get; set; }

        /// <summary>Day the room is back in service (like a check-out date, so the blocked nights are StartDate..EndDate-1).</summary>
        public DateTime EndDate { get; set; }

        public string Reason { get; set; } = string.Empty;
    }
}
