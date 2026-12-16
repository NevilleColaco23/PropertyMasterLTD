namespace PropertyMaster.Application.Bookings.Services
{
    /// <summary>Tells the guest their booking was cancelled. Implementations must not throw: the booking is already cancelled.</summary>
    public interface IBookingCancellationNotifier
    {
        Task NotifyGuestAsync(string bookingId, int propertyId);
    }
}
