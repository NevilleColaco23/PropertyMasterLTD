/** New Booking keeps one draft per user and property in localStorage: this prefix plus the property id. */
export const bookingDraftPrefix = (userId: number) => `bookingDraft:${userId}:`;
