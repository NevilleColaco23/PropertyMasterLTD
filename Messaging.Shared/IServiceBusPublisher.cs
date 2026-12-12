namespace Messaging.Shared
{
    public interface IServiceBusPublisher
    {
        /// <summary>False when no connection string is set; <see cref="SendAsync{T}"/> must not be called then.</summary>
        bool IsConfigured { get; }

        /// <summary>
        /// Sends <paramref name="message"/> as JSON with the given MessageId. Throws when the message could not be
        /// sent (or <paramref name="cancellationToken"/> fires), so the caller can store it another way.
        /// </summary>
        Task SendAsync<T>(T message, string queueName, string messageId, CancellationToken cancellationToken = default);
    }
}
