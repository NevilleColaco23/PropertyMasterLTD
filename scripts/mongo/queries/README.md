# Everyday database queries

Ready-to-use queries for the app's MongoDB database. Open the shell inside MongoDB Compass, connected to the database
the API uses, paste the whole file and press Enter. Each file explains at the top how to use it.

| I want to | File | Changes data? |
|---|---|---|
| See who cannot sign in, and why | `Show-Locked-Users.js` | No |
| Unlock a user after too many wrong passwords | `Unlock-User.js`, then `unlockUser("name@example.com")` | Yes: that user's lock and failed sign-in count |

When you add a query, add a row here. Take the user, booking or other record as input, never write real emails,
passwords or connection strings in a file, and change nothing when the record is not found.
