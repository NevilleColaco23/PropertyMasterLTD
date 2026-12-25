// Unlock-User.js
//
// Unlocks a login that is locked after too many wrong passwords. It clears the lock and the failed sign-in count and
// changes nothing else: the password stays the same. (System admins can also do this in the app: User Accounts >
// Unlock login.)
//
// How to use it, in the shell inside MongoDB Compass:
//   1. Paste this whole file and press Enter. That only defines the command; nothing changes yet.
//   2. Run ONE of these:
//        unlockUser("name@example.com")        by email
//        unlockUser("someusername")            by username
//        unlockUser(7)                         by user id
//        unlockUser("someusername", true)      also activates a login that an admin deactivated
//
// The database is ListingDB, the app's default (AppSettings:MongoDbDatabaseName). Change it below if yours differs.

function unlockUser(who, activate) {
  var users = db.getSiblingDB("ListingDB").getCollection("Users");
  var filter = typeof who === "number" ? { _id: who } : { $or: [{ Email: who }, { UserName: who }] };
  var found = users.find(filter).collation({ locale: "en", strength: 2 }).toArray();   // ignores capital letters
  if (found.length !== 1) return "Nothing changed: found " + found.length + " users for " + who;

  // The app stores the end of the lock as [.NET ticks, offset]
  var u = found[0], end = u.LockoutEnd;
  if (Array.isArray(end)) end = new Date((Number(end[0]) - 621355968000000000) / 10000);
  var name = u.UserName + " (id " + u._id + ")";

  if (!end || end <= new Date()) return "Nothing changed: " + name + " is not locked.";
  // A lock that ends decades from now is an admin's "Deactivate login", not wrong passwords
  if (end.getFullYear() > 2070 && activate !== true)
    return "Nothing changed: " + name + " was deactivated by an admin. To activate it, run unlockUser(" + JSON.stringify(who) + ", true)";

  var r = users.updateOne({ _id: u._id }, { $set: { LockoutEnd: null, AccessFailedCount: 0 } });
  return r.matchedCount === 1 ? "Unlocked " + name + ". It was locked until " + end : "Nothing changed.";
}
