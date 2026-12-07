namespace PropertyMaster.Application.Bookings.Commands
{
    /// <summary>Body of the undo check-in / undo check-out calls.</summary>
    public class UndoRequest
    {
        /// <summary>User performing the undo (for the activity log).</summary>
        public int UserId { get; set; }
    }
}
